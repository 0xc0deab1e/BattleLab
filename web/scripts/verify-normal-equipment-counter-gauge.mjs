import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { pathToFileURL } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';
import { startServer } from './http-runtime.mjs';
import { opponentSpecExample } from './verify-opponent-specs.mjs';

// Synthetic statistics; published GV802 equipment tiers and original ID 1646.
const fixture = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
const gearId = 'outerplane-accessory-1646';
const amounts = [5, 6.2, 7.5, 8.7, 10];
const units = `
(unit striker (stats (speed 100) (max_hp 10000) (attack 1000))
 (skill hit (slot 1) (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (integer_damage 100 normal)))))
(unit wearer (stats (speed 1) (max_hp 10000) (attack 1000))
 (passive (trigger reply attack_contact enemy (per_action 1) (target owner) (counter_basic)))
 (skill hit (slot 1) (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (integer_damage 100 normal))))
 (skill second (slot 2) (input_targets none))
 (skill ultimate (slot 3) (input_targets none)))
`;
const goal = (who, amount) => ({ name: `${who} gauge ${amount}`, condition: {
    kind: 'compare', operator: 'eq', value: amount, metric: { kind: 'state', actorId: who, field: 'gauge' }
} });
const gain = (result, who) => {
    const { numerator, denominator } = result.state.units.find(u => u.id === who).gauge;
    return Number(numerator) / Number(denominator);
};
const procs = result => result.events.filter(e => e.kind === 'effect_activated' &&
    e.data.triggerId === `equipment/${gearId}/passive`).length;
const docs = (body, defs = units) => [{ file: 'counter-gauge-equipment.battle',
    source: defs + `(scenario (seed 7) (max_turns 1) ${body})` }];
const normalize = ({ engine, ...rest }) => {
    if (rest.evaluation?.engine) {
        const { engine: _, ...evaluation } = rest.evaluation;
        return { ...rest, evaluation };
    }
    return rest;
};
function update(inventory, file, edit) {
    const row = inventory.files.find(x => x.file === file);
    const data = JSON.parse(row.source);
    edit(data);
    row.source = JSON.stringify(data);
}
function inventoryWithRank(source, tier) {
    const inventory = structuredClone(source);
    update(inventory, 'equipment.json', data => {
        data[1646] = { ...data[207], grade: 'unique', star: 5 };
    });
    update(inventory, 'enhance.json', data => {
        data.expCurves['accessory|unique|5'] = Array.from({ length: 11 }, (_, i) => i * 100);
    });
    update(inventory, 'equipment-passives.json', data => {
        data[1646] = { textByTier: amounts.map(x => `Priority of wearer +${x}% on counterattack once per turn`) };
    });
    update(inventory, 'user_item.json', data => {
        const base = data.ItemList.find(x => x.ItemUID === 301);
        data.ItemList = data.ItemList.filter(x => x.ItemUID !== 306);
        data.ItemList.push({ ...base, ItemUID: 308, ItemID: 1646, CharUID: 101,
            BreakLimitLevel: tier, OptionList: [], SubOptionList: [] });
    });
    return inventory;
}
const remove = inventory => update(inventory, 'user_item.json', ({ ItemList }) => {
    ItemList.find(x => x.ItemUID === 308).CharUID = 0;
});
export async function verifyNormalEquipmentCounterGauge(native, peers = []) {
    const run = async request => {
        const unwrap = r => { assert(r.ok, JSON.stringify(r.error)); return r.data; };
        const result = unwrap(await native(request));
        for (const peer of peers) assert.deepEqual(normalize(unwrap(await peer(request))), normalize(result));
        return result;
    };
    const batch = documents => run({ op: 'batch', documents });
    const exact = (documents, goals) => run({ op: 'analyze_conditions', mode: 'exact',
        documents, horizon: { maxDepth: 1 }, goals });
    const battle = equipment => `(fighter a striker red (gauge 100)) (fighter h wearer blue ${equipment})`;
    const importedActor = result => result.characters.find(x => x.position === 1);
    for (const [tier, amount] of amounts.entries()) {
        const equipment = `(equipment (${gearId} (breakthrough ${tier})))`;
        const seed = await batch(docs(battle(equipment) + '(act a hit h)'));
        assert.equal(gain(seed, 'h'), amount);
        assert.equal(procs(seed), 1);
        assert.deepEqual((await exact(docs(battle(equipment)), [goal('h', amount)])).statistics.success,
            { numerator: '1', denominator: '1' });
        const inventory = inventoryWithRank(fixture.inventory, tier);
        const character = importedActor(await run({ ...inventory, op: 'import_outerplane' }));
        assert.equal(character.equipmentRanks[gearId].breakthrough, tier);
        assert(!character.unsupported.includes('equipment-passive/1646'));
        const gearCandidate = await run({ ...fixture, inventory, actors: [fixture.actors[0]],
            slots: [{ actorId: 'santa', slot: 'accessory', candidates: ['308', null] }],
            documents: docs('(fighter a striker red (gauge 100)) (fighter santa santa-sweetheart-luna blue)',
                units.replace('(unit wearer ', '(unit santa-sweetheart-luna ')),
            goals: [goal('santa', amount)], policy: { kind: 'priorities', actors: [
                { actorId: 'a', choices: [{ skillId: 'hit', burstLevel: 0, targets: ['santa'] }] }
            ] } });
        assert.equal(gearCandidate.candidates.length, 2);
        for (const row of gearCandidate.candidates) {
            assert(!row.deferred.santa.includes('equipment-passive/1646'));
            assert.equal(row.goalObservations[0].observed[0],
                row.assignment.some(x => x.itemId === '308') ? 'Yes' : 'No');
        }
        remove(inventory);
        assert(!importedActor(await run({ ...inventory, op: 'import_outerplane' })).equipment.includes(gearId));
    }
    const bare = await batch(docs(battle('') + '(act a hit h)'));
    assert.equal(gain(bare, 'h'), 0);
    assert.equal(procs(bare), 0);

    const opponent = await opponentSpecExample();
    opponent.documents = docs(`(fighter a striker blue (gauge 100))
        ${opponent.teamSpec.actors.map(({ actorId }) => `(fighter ${actorId} santa-sweetheart-luna red)`).join(' ')}`,
        units.replace('(unit wearer ', '(unit santa-sweetheart-luna '));
    opponent.policies = [{ id: 'hit', actors: [{ actorId: 'a', choices: [
        { skillId: 'hit', burstLevel: 0, targets: ['r1'] }
    ] }] }];
    opponent.teamSpec.actors = opponent.teamSpec.actors.map(({ actorId }) => ({
        actorId, choices: [{ skillId: 'hit', burstLevel: 0, targets: ['a'] }]
    }));
    opponent.goals = [goal('r1', 10)];
    opponent.teamSpec.inventory = inventoryWithRank(opponent.teamSpec.inventory, 4);
    const observations = report => {
        assert(report.evaluation, JSON.stringify(report));
        const observed = report.evaluation.policies[0].results.map(row => row.goalObservations[0].observed[0]);
        assert(observed.length);
        return observed;
    };
    for (const mode of ['exact', 'seed']) {
        const request = { ...opponent, mode, ...(mode === 'seed' ? { seeds: ['7'] } : {}) };
        assert(observations(await run(request)).every(x => x === 'Yes'));
        const stripped = structuredClone(request);
        remove(stripped.teamSpec.inventory);
        assert(observations(await run(stripped)).every(x => x === 'No'));
    }
    console.log('Counter gauge: all 5 tiers Seed/Exact, Import/removal, reassembly, opponent hypotheses');
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const native = nativeRuntime('Release');
    let server;
    try {
        if (process.argv.includes('--http')) server = await startServer({}, 'Release');
        await verifyNormalEquipmentCounterGauge(native.request, server ? [server.request] : []);
    } finally { native.close(); await server?.close(); }
}
