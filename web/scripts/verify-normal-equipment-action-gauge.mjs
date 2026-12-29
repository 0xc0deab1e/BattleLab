import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { opponentSpecExample } from './verify-opponent-specs.mjs';

// Synthetic stats and account rows. Expected grants follow GV1.11.802 and #717.
const source = `
(status outerplane-defense-down (category debuff))
(status curse (category debuff))
(unit santa-sweetheart-luna (stats (speed 1000) (max_hp 10000))
 (passive (trigger curse-self entered_battle owner 1 (targets self (apply curse))))
 (skill hit (slot 1) (input_targets enemies 1) (effect strike (targets chosen (damage 10))))
 (skill clean (slot 2) (input_targets none) (effect cleanse (targets allies (clear_debuffs all))))
 (skill risky (slot 3) (input_targets none)
  (effect cleanse (each allies (chance 50% (clear_debuffs all) (heal 1))))))
(unit down (stats (speed 1) (max_hp 10000))
 (passive (trigger setup entered_battle owner 1 (targets self (apply outerplane-defense-down))))
 (skill wait (input_targets none)))
(unit dummy (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
`;

const gearId = (slot, id) => `outerplane-${slot}-${id}`;
const fighter = (id, unit, team, options = '') => `(fighter ${id} ${unit} ${team} ${options})`;
const wearer = (id, team, options = '') => fighter(id, 'santa-sweetheart-luna', team, options);
const documents = (body, seed = 7) => [{ file: 'action-gauge.battle',
    source: source + `(scenario (seed ${seed}) (max_turns 1) ${body})` }];
const action = (skillId, targets = []) => ({ skillId, targets, burstLevel: 0 });
const goal = (actorId, value) => ({ name: 'action finish gauge',
    condition: { kind: 'compare', metric: { kind: 'state', field: 'gauge', actorId }, operator: 'eq', value } });
const comparable = ({ engine, ...result }) => {
    if (!result.evaluation?.engine) return result;
    const { engine: _, ...evaluation } = result.evaluation;
    return { ...result, evaluation };
};

function edit(inventory, file, update) {
    const entry = inventory.files.find(row => row.file === file);
    const value = JSON.parse(entry.source);
    update(value);
    entry.source = JSON.stringify(value);
}

function equip(inventory, slot, id) {
    const accessory = slot === 'accessory';
    const template = accessory ? 207 : 201;
    const stars = accessory ? 5 : 6;
    const uid = accessory ? 308 : 301;
    edit(inventory, 'equipment.json', rows => { rows[id] = { ...rows[template], grade: 'unique', star: stars }; });
    edit(inventory, 'enhance.json', rows => {
        rows.expCurves[`${slot}|unique|${stars}`] = Array.from({ length: 11 }, (_, index) => index * 100);
    });
    edit(inventory, 'equipment-passives.json', rows => { rows[id] = { textByTier: ['opaque'] }; });
    edit(inventory, 'user_item.json', rows => {
        const weapon = rows.ItemList.find(item => item.ItemUID === 301);
        const replaced = accessory ? [306, 308] : [301, 306];
        rows.ItemList = rows.ItemList.filter(item => !replaced.includes(item.ItemUID));
        rows.ItemList.push({ ...weapon, ItemUID: uid, ItemID: id, BreakLimitLevel: 4,
            OptionList: [], SubOptionList: [], SmeltingCount: 0 });
    });
    return uid;
}

function unequip(inventory, uid) {
    edit(inventory, 'user_item.json', rows => { rows.ItemList.find(item => item.ItemUID === uid).CharUID = 0; });
}

export async function verifyNormalEquipmentActionGauge(native, peers = []) {
    const unwrap = response => {
        assert(response.ok, JSON.stringify(response.error));
        return response.data;
    };
    const run = async request => {
        const result = unwrap(await native(request));
        for (const peer of peers) assert.deepEqual(comparable(unwrap(await peer(request))), comparable(result));
        return result;
    };
    const gauge = (result, actor) => {
        const { numerator, denominator } = result.state.units.find(unit => unit.id === actor).gauge;
        return Number(numerator) / Number(denominator);
    };
    const example = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
    for (const [slot, id] of [['weapon', 629], ['weapon', 998], ['accessory', 1647]]) {
        const isCleanse = slot === 'accessory';
        const actionChoice = isCleanse ? action('clean') : action('hit', ['e']);
        const body = gear => wearer('santa', 'blue', `(gauge 100) ${gear}`)
            + fighter('h', 'dummy', 'blue', '(gauge 70)') + fighter('e', 'down', 'red');
        const actor = isCleanse ? 'h' : 'santa';
        const baseline = isCleanse ? 70 : 0;
        for (const [tier, grant] of [[null, 0], [0, 2.5], [1, 3.1], [2, 3.7], [3, 4.3], [4, 5]]) {
            const gear = tier === null ? '' : `(equipment (${gearId(slot, id)} (breakthrough ${tier})))`;
            const script = `(act santa ${actionChoice.skillId} ${actionChoice.targets.join(' ')})`;
            const result = await run({ op: 'batch', documents: documents(body(gear) + script) });
            assert.equal(gauge(result, actor), baseline + grant, `ID ${id}, tier ${tier}`);
        }

        const exactChoice = isCleanse ? action('risky') : actionChoice;
        const exactDocuments = documents(body(`(equipment (${gearId(slot, id)} (breakthrough 4)))`))
            .map(doc => ({ ...doc, source: doc.source.replace(/\(skill (hit|clean|risky) /g,
                (match, skill) => skill === exactChoice.skillId ? match : `${match}(selectable false) `) }));
        const exact = await run({ op: 'analyze_conditions', mode: 'exact', horizon: { maxDepth: 1 },
            documents: exactDocuments, goals: [goal(actor, baseline + 5)] });
        assert.deepEqual(exact.statistics.success, { numerator: '1', denominator: isCleanse ? '2' : '1' }, `Exact ID ${id}`);

        const inventory = structuredClone(example.inventory);
        const uid = equip(inventory, slot, id);
        const imported = (await run({ ...inventory, op: 'import_outerplane' })).characters.find(row => row.position === 1);
        assert.equal(imported.equipmentRanks[gearId(slot, id)].breakthrough, 4);
        assert(!imported.unsupported.includes(`equipment-passive/${id}`));
        const removed = structuredClone(inventory);
        unequip(removed, uid);
        const off = (await run({ ...removed, op: 'import_outerplane' })).characters.find(row => row.position === 1);
        assert(!off.equipment.includes(gearId(slot, id)));

        const candidates = await run({ ...example, inventory, actors: [example.actors[0]],
            slots: [{ actorId: 'santa', slot, candidates: [String(uid), null] }],
            documents: documents(body('')), goals: [goal(actor, baseline + 5)],
            policy: { kind: 'priorities', actors: [{ actorId: 'santa', choices: [actionChoice] }] } });
        assert.equal(candidates.candidates.length, 2);
        for (const row of candidates.candidates) {
            const equipped = row.assignment.some(item => item.itemId === String(uid));
            assert.equal(row.goalObservations[0]?.observed[0], equipped ? 'Yes' : 'No', JSON.stringify(row));
        }

        const opponent = await opponentSpecExample();
        const opponentUid = equip(opponent.teamSpec.inventory, slot, id);
        opponent.documents = documents(fighter('e', 'down', 'blue') +
            opponent.teamSpec.actors.map(({ actorId }) => wearer(actorId, 'red',
                actorId === 'r1' ? '(gauge 100)' : actorId === 'r2' ? '(gauge 70)' : '')).join(' '));
        opponent.teamSpec.actors = opponent.teamSpec.actors.map(({ actorId }) => ({ actorId, choices: [actionChoice] }));
        opponent.policies = [{ id: 'wait', actors: [{ actorId: 'e', choices: [action('wait')] }] }];
        opponent.goals = [goal(isCleanse ? 'r2' : 'r1', baseline + 5)];
        const observations = result => result.evaluation.policies[0].results.map(row => row.goalObservations[0].observed[0]);
        const equipped = observations(await run(opponent));
        assert(equipped.length && equipped.every(value => value === 'Yes'), JSON.stringify(equipped));
        unequip(opponent.teamSpec.inventory, opponentUid);
        const unequipped = observations(await run(opponent));
        assert(unequipped.length && unequipped.every(value => value === 'No'), JSON.stringify(unequipped));
    }
    console.log('Normal equipment action gauge: 3 IDs, T0–T4, Seed/Exact, Import, candidates and opponents passed');
}
