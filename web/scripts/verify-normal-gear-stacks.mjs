import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { opponentSpecExample } from './verify-opponent-specs.mjs';

// GV802 normal gear stacking: synthetic stable skill/turn sequences, the
// actual normal equipment IDs and the exact registered tier modifiers.
const definitions = `
(unit striker (stats (speed 100) (max_hp 100000) (attack 100)
                     (critical_rate 0.1) (critical_damage 1.5) (penetration 0.05) (effectiveness 150) (resilience 120))
 (skill hit (slot 1) (input_targets enemies 1)
  (effect strike (targets chosen (integer_damage 1000 normal))))
 (skill critical (input_targets enemies 1)
  (effect strike (targets chosen (integer_damage 1000 critical))))
 (skill repeated (input_targets enemies 1)
  (effect strike1 (targets chosen (integer_damage 1000 critical)))
  (effect strike2 (targets chosen (integer_damage 1000 critical))))
 (skill wait (input_targets none)))
(unit idle (stats (speed 1) (max_hp 100000) (attack 10))
 (skill hit (slot 1) (input_targets enemies 1)
  (effect strike (targets chosen (integer_damage 1000 normal)))))
`;
function documents(gearA, gearB, skill, turns) {
    const act = skill === 'wait' ? '(act a wait)' : `(act a ${skill} b)`;
    return [{ file: 'normal-gear-stacks.battle', source: definitions + `
        (scenario (seed 42) (max_turns ${turns})
            (fighter a striker blue (gauge 100) ${gearA})
            (fighter b idle red ${gearB})
            ${Array(turns).fill(act).join(' ')})
    ` }];
}
const rational = (n, d = 1) => ({ numerator: String(n), denominator: String(d) });
const compareData = ({ engine, ...data }) => {
    if (data.evaluation?.engine) {
        const { engine: _, ...evaluation } = data.evaluation;
        return { ...data, evaluation };
    }
    return data;
};
const unwrap = (response) => {
    assert(response.ok, JSON.stringify(response.error));
    return response.data;
};

function edit(inventory, name, fn) {
    const row = inventory.files.find(file => file.file === name);
    const source = JSON.parse(row.source);
    fn(source);
    row.source = JSON.stringify(source);
}

function attach(inventory, id, slot, stars) {
    edit(inventory, 'equipment.json', data => {
        data[id] = { ...data[slot === 'weapon' ? 201 : 207], grade: 'unique', star: stars, armorSetId: null, enchantCostRate: 0 };
    });
    edit(inventory, 'enhance.json', data => {
        data.expCurves[`${slot}|unique|${stars}`] = Array.from({length:11},(_,i)=>i*100);
    });
    edit(inventory, 'equipment-passives.json', data => { data[id] = { textByTier: ['opaque'] }; });
    const itemId = slot === 'weapon' ? 301 : 308;
    edit(inventory, 'user_item.json', ({ ItemList }) => {
        const talisman = ItemList.findIndex(x => x.ItemUID === 306);
        if (talisman >= 0) ItemList.splice(talisman, 1);
        const base = ItemList.find(x => x.ItemUID === 301);
        if (slot === 'weapon') Object.assign(base, { ItemID: id, BreakLimitLevel: 4 });
        else ItemList.push({ ...base, ItemID: id, ItemUID: itemId, BreakLimitLevel: 4, OptionList: [], SubOptionList: [] });
    });
    return String(itemId);
}
function detach(inventory, itemId) {
    edit(inventory, 'user_item.json', ({ ItemList }) => {
        ItemList.find(item => String(item.ItemUID) === itemId).CharUID = 0;
    });
}

const accountDefinitions = `
(unit santa-sweetheart-luna (stats (speed 100) (max_hp 10000) (attack 1000))
  (skill wait (slot 1) (input_targets none))
  (skill second (slot 2) (input_targets none))
  (skill ultimate (slot 3) (input_targets none)))
(unit target (stats (speed 1) (max_hp 10000))
  (skill wait (slot 1) (input_targets none)))
`;
const accountDocs = fighters => [{file:'event-stack.battle',source: accountDefinitions +
    `(scenario (seed 7) (max_turns 1) ${fighters})`}];
const wait = {skillId:'wait',burstLevel:0,targets:[]};
const stackGoal = (actorId, name) => ({ name: 'equipment grants one stack',
    condition: { kind: 'compare', metric: { kind: 'state', actorId, field: 'status_stacks',
        statusId: 'outerplane-normal-stack-' + name }, operator: 'eq', value: 1 } });

async function verifyEventStackAssembly(run) {
    const fixture = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
    for (const [id, slot, stars, stackId] of [
        [479, 'weapon', 4, 'minds-eye-20'],
        [645, 'weapon', 5, 'minds-eye-20'],
        [1651, 'accessory', 5, 'shining-barrel-20'],
        [1641, 'accessory', 5, 'irregular-inspection-40'],
        [1644, 'accessory', 5, 'blade-sharpening-50']
    ]) {
        const inventory = structuredClone(fixture.inventory);
        const itemId = attach(inventory, id, slot, stars);
        const gearId = `outerplane-${slot}-${id}`;
        const imported = (await run({ ...inventory, op:'import_outerplane' })).characters.find(row => row.position===1);
        assert.equal(imported.equipmentRanks[gearId].breakthrough, 4);
        assert(!imported.unsupported.includes(`equipment-passive/${id}`));
        const candidates = await run({ ...fixture, inventory, actors:[fixture.actors[0]],
            slots:[{ actorId:'santa', slot, candidates:[itemId,null] }],
            documents:accountDocs('(fighter santa santa-sweetheart-luna blue (gauge 100)) (fighter foe target red)'),
            policy:{kind:'priorities',actors:[{actorId:'santa',choices:[wait]}]}, goals:[stackGoal('santa',stackId)] });
        assert.equal(candidates.candidates.length, 2);
        for (const row of candidates.candidates)
            assert.equal(row.goalObservations[0].observed[0], row.assignment.some(x=>x.itemId===itemId)?'Yes':'No', JSON.stringify(row));
        detach(inventory, itemId);
        const removed = (await run({ ...inventory, op:'import_outerplane' })).characters.find(row => row.position===1);
        assert(!removed.equipment.includes(gearId));

        const opponent = await opponentSpecExample();
        const opponentItem = attach(opponent.teamSpec.inventory, id, slot, stars);
        opponent.documents = accountDocs('(fighter a target blue)' + opponent.teamSpec.actors.map(({actorId},i)=>
            `(fighter ${actorId} santa-sweetheart-luna red (gauge ${i===0?100:0}))`).join(' '));
        opponent.teamSpec.actors = opponent.teamSpec.actors.map(({actorId})=>({actorId,choices:[wait]}));
        opponent.goals = [stackGoal('r1',stackId)];
        for (const expected of ['Yes','No']) {
            if (expected === 'No') detach(opponent.teamSpec.inventory, opponentItem);
            const result = await run(opponent);
            const selected = result.evaluation?.policies[0].results;
            assert(selected?.length && selected.every(row=>row.goalObservations[0].observed[0]===expected), JSON.stringify(result));
        }
    }
}

export async function verifyNormalGearStacks(native, peers = []) {
    const run = async request => {
        const expected = unwrap(await native(request));
        for (const peer of peers) assert.deepEqual(compareData(unwrap(await peer(request))), compareData(expected));
        return expected;
    };
    const batch = (a, b, skill, turns) => run({ op: 'batch', documents: documents(a, b, skill, turns) });
    const unit = (result, id) => result.state.units.find(row => row.id === id);
    const stacks = (result, id, state, expected) => assert.equal(unit(result, id).statuses.find(s => s.id === state)?.stacks, expected);
    const damage = result => result.events.filter(e => e.kind === 'damage_resolved').map(e => e.data.hpLost);

    const both = await batch('(equipment (outerplane-accessory-93512 (breakthrough 4)) (outerplane-weapon-759 (breakthrough 4)))', '', 'wait', 7);
    stacks(both, 'a', 'outerplane-normal-stack-minds-eye-60', 5);
    stacks(both, 'a', 'outerplane-normal-stack-organization-70', 5);
    assert.deepEqual(unit(both, 'a').effectiveStats.criticalRate, rational(3, 4));
    const blade = await batch('(equipment (outerplane-weapon-92123 (breakthrough 4)))', '', 'repeated', 7);
    stacks(blade, 'a', 'outerplane-normal-stack-sword-dance-100', 5);
    assert.deepEqual(damage(blade), [150,150,160,160,170,170,180,180,190,190,200,200,200,200]);
    const revenge = await batch('', '(equipment (outerplane-accessory-93402 (breakthrough 4)))', 'repeated', 9);
    stacks(revenge, 'b', 'outerplane-normal-stack-revenge-30', 7);
    assert.deepEqual(unit(revenge, 'b').effectiveStats.penetration, rational(21, 100));
    const maturity = await batch('(equipment (outerplane-accessory-93523 (breakthrough 4)))', '', 'hit', 7);
    stacks(maturity, 'a', 'outerplane-normal-stack-maturation-80', 5);
    assert.deepEqual(unit(maturity, 'a').effectiveStats.attack, rational(140));
    assert.deepEqual(damage(maturity), [108,116,124,132,140,140,140]);

    const eventBoth = await batch('(equipment (outerplane-accessory-1641 (breakthrough 4)) (outerplane-weapon-645 (breakthrough 4)))', '', 'wait', 7);
    stacks(eventBoth, 'a', 'outerplane-normal-stack-irregular-inspection-40', 5);
    stacks(eventBoth, 'a', 'outerplane-normal-stack-minds-eye-20', 5);
    assert.deepEqual(unit(eventBoth, 'a').effectiveStats.criticalRate, rational(2, 5));
    const eventBlade = await batch('(equipment (outerplane-accessory-1644 (breakthrough 4)))', '', 'hit', 10);
    stacks(eventBlade, 'a', 'outerplane-normal-stack-blade-sharpening-50', 8);
    assert.deepEqual(unit(eventBlade, 'a').effectiveStats.attack, rational(140));
    assert.deepEqual(damage(eventBlade), [105,110,115,120,125,130,135,140,140,140]);
    const eventMind = await batch('(equipment (outerplane-weapon-479 (breakthrough 1)))', '', 'repeated', 1);
    stacks(eventMind, 'a', 'outerplane-normal-stack-minds-eye-12', 1);
    assert.deepEqual(unit(eventMind, 'a').effectiveStats.criticalRate, rational(14, 125));

    const barrelOne = await batch('(equipment (outerplane-accessory-1651 (breakthrough 4)))', '', 'repeated', 1);
    stacks(barrelOne, 'a', 'outerplane-normal-stack-shining-barrel-20', 1);
    assert.deepEqual(unit(barrelOne, 'a').effectiveStats.resilience, rational(612, 5));
    assert.deepEqual(unit(barrelOne, 'a').effectiveStats.effectiveness, rational(150));
    const barrelCap = await batch('(equipment (outerplane-accessory-1651 (breakthrough 4)) (outerplane-weapon-479 (breakthrough 4)))', '', 'wait', 7);
    stacks(barrelCap, 'a', 'outerplane-normal-stack-shining-barrel-20', 5);
    stacks(barrelCap, 'a', 'outerplane-normal-stack-minds-eye-20', 5);
    assert.deepEqual(unit(barrelCap, 'a').effectiveStats.resilience, rational(132));
    assert.deepEqual(unit(barrelCap, 'a').effectiveStats.effectiveness, rational(150));
    const barrelExact = await run({
        op: 'analyze_conditions', mode: 'exact', horizon: {maxDepth: 1},
        documents: documents('(equipment (outerplane-accessory-1651 (breakthrough 4)))', '', 'wait', 1),
        policy: {kind: 'priorities', actors: [{actorId: 'a', choices: [{skillId: 'wait', burstLevel: 0, targets: []}]}]},
        goals: [stackGoal('a', 'shining-barrel-20')]
    });
    assert.deepEqual(barrelExact.statistics.successLowerBound, rational(1));
    assert.deepEqual(barrelExact.statistics.successUpperBound, rational(1));

    const eventExact = await run({
        op: 'analyze_conditions', mode: 'exact', horizon: {maxDepth: 1},
        documents: documents('(equipment (outerplane-accessory-1641 (breakthrough 4)) (outerplane-weapon-645 (breakthrough 4)))', '', 'wait', 1),
        policy: {kind: 'priorities', actors: [{actorId: 'a', choices: [{skillId: 'wait', burstLevel: 0, targets: []}]}]},
        goals: [{name: 'Guaranteed inspection stack', condition: {kind: 'compare',
            metric: {kind: 'state', actorId: 'a', field: 'status_stacks', statusId: 'outerplane-normal-stack-irregular-inspection-40'},
            operator: 'gte', value: 1}}]
    });
    assert.deepEqual(eventExact.statistics.successLowerBound, rational(1));
    assert.deepEqual(eventExact.statistics.successUpperBound, rational(1));

    const exact = await run({
        op: 'analyze_conditions', mode: 'exact', horizon: {maxDepth: 1},
        documents: documents('(equipment (outerplane-weapon-766 (breakthrough 1)))', '', 'critical', 1),
        policy: {kind: 'priorities', actors: [{actorId: 'a', choices: [{skillId: 'critical', burstLevel: 0, targets: ['b']}]}]},
        goals: [{name: 'Sword Dance at T1', condition: {kind: 'compare',
            metric: {kind: 'state', actorId: 'a', field: 'status_stacks', statusId: 'outerplane-normal-stack-sword-dance-100'},
            operator: 'gte', value: 1}}]
    });
    assert.deepEqual(exact.statistics.successLowerBound, rational(5,8));
    assert.deepEqual(exact.statistics.successUpperBound, rational(5,8));
    await verifyEventStackAssembly(run);
}
