import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { pathToFileURL } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';

function editInventory(request, filename, change) {
    const document = request.inventory.files.find(row => row.file === filename);
    const source = JSON.parse(document.source);
    change(source);
    document.source = JSON.stringify(source);
}

function measurable(input) {
    return { ...structuredClone(input), goals: [{ name: 'nonnegative initial attack',
        condition: { kind: 'compare', metric: { kind: 'state', field: 'stat', stat: 'attack', actorId: 'santa' },
            operator: 'gte', value: 0 } }] };
}

export async function jointExample() {
    const gear = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
    editInventory(gear, 'user_character.json', ({ CharList }) => {
        CharList.push({ ...CharList[0], CharUID: 111, Exp: 500 });
    });
    editInventory(gear, 'user_item.json', ({ ItemList }) => {
        for (const item of ItemList) {
            if ([301, 302, 306].includes(item.ItemUID)) item.CharUID = 0;
        }
    });
    const definitionId = 'santa-sweetheart-luna';
    const fighter = '(fighter santa santa-sweetheart-luna blue (gauge 90) (ap 120))';
    const party = { teamId: 'blue', duplicates: 'instance', baselineInstances: { santa: '101', delta: '102' },
        slots: [{ actorId: 'santa', candidates: ['111', '101'].map(id => ({ id, instanceId: id, definitionId, fighter })) }] };
    const policy = { kind: 'priorities', actors: [{ actorId: 'santa', choices: [
        { skillId: 'santas-spree', burstLevel: 0, targets: [] }
    ] }] };
    return { ...gear, actors: undefined, op: 'optimize_joint', party, policy, budget: { ...gear.budget, maxCombinations: 12 }, evidenceDetail: 'summary' };
}

export async function verifyJoint(native, wasm) {
    const input = await jointExample();
    const query = async request => {
        const reply = await native(request);
        assert(reply.ok, JSON.stringify(reply.error));
        if (wasm) {
            const other = await wasm(request);
            assert(other.ok, JSON.stringify(other.error));
            const compare = ({ engine, ...row }) => row;
            assert.deepEqual(compare(other.data), compare(reply.data));
        }
        return reply.data;
    };
    const joint = await query(input);
    assert.equal(joint.candidateAssignments, 12);
    assert.equal(joint.candidates.length, 12);
    assert.equal(joint.isProvenOptimal, false);
    const value = row => row?.result.objective && Number(row.result.objective.numerator) / Number(row.result.objective.denominator);
    const best = joint.candidates.find(row => row.index === joint.bestIndex);
    assert.equal(value(best), 141);
    assert.equal(best.loadoutStatus, 'unconfirmed');
    assert(best.result.specEvidence.santa.diagnostics.includes('spec-snapshot-special-reassignment-not-established'));
    assert.equal(joint.candidates.filter(row => row.loadoutStatus === 'evaluatable').length, 4);
    const highest = joint.candidates.reduce((best, row) => value(row) > value(best) ? row : best);
    assert.equal(value(highest), 176);
    assert.equal(highest.result.verdict, 'failure');
    const baseline = [];
    for (const owner of ['111', '101']) {
        const gear = await query({ ...input, op: 'optimize_gear', party: undefined,
            actors: [{ actorId: 'santa', characterId: owner }, { actorId: 'delta', characterId: '102' }] });
        for (const row of gear.candidates) baseline.push({ owner, row });
    }
    assert.deepEqual(joint.candidates.map(r => {
        const { evaluationInputs, ...row } = r.result;
        assert(evaluationInputs.santa && evaluationInputs.delta);
        return { owner: r.party.find(unit => unit.actorId === 'santa').instanceId,
            row: { ...row, assignment: row.assignment.map(({ actorId, ...placement }) => placement) } };
    }), baseline);
    const configured = measurable(input);
    const santa = configured.party.slots[0].candidates.find(row => row.id === '101');
    santa.fighter = '(fighter santa santa-sweetheart-luna blue (hp 120) (gauge 90.125) (ap 120) (levels (santas-spree 3)))';
    configured.party.slots[0].candidates = [santa];
    configured.slots = [{ actorId: 'santa', slot: 'talisman', candidates: ['306'] }];
    const witness = (await query(configured)).candidates[0].result.evaluationInputs.santa;
    assert.deepEqual(witness, { growth: 5, hp: 120, ap: 120, gauge: '90.125',
        levels: { 'santas-spree': 3 }, equipment: { 'talisman-mages-charm': { stars: 6, enhancement: 0 } } });

    const expectedVisits = { party_first: [0, 6, 7, 8, 9, 10, 11], gear_first: [0, 1, 2, 3, 4, 5, 9],
        alternating: [0, 6, 7, 8, 9, 10, 11], joint: [0, 1, 2] };
    const variants = [];
    for (const strategy of ['party_first', 'gear_first', 'alternating', 'joint']) {
        const request = { ...input, strategy, budget: { ...input.budget, maxCombinations: strategy === 'joint' ? 3 : 12 } };
        const begin = performance.now();
        const report = await query(request);
        const elapsed = performance.now() - begin;
        assert.equal(report.evaluatedCount + report.untested.length, 12);
        const optimum = value(report.candidates.find(row => row.index === report.bestIndex)) ?? null;
        assert.deepEqual(report.candidates.map(row => row.index), expectedVisits[strategy]);
        assert.equal(report.isProvenOptimal, false);
        variants.push({ strategy, evaluated: report.evaluatedCount, optimum, proven: report.isProvenOptimal, elapsed });
    }
    const gearFirst = variants.find(row => row.strategy === 'gear_first');
    assert.equal(gearFirst.optimum, null, 'Seed 77 sequential optimization counterexample');
    const exact = await query({ ...input, mode: 'exact', seeds: undefined });
    assert.equal(value(exact.candidates.find(row => row.index === exact.bestIndex)), 141);
    assert.equal(exact.isProvenOptimal, false);
    await verifyLoadouts(input, query);
    await verifyAxes(input, query);
    return { best: value(best), exhaustive: joint.evaluatedCount, variants };
}

async function verifyLoadouts(input, query) {
    const whole = measurable(input);
    whole.slots = [{ actorId: 'santa', slot: 'weapon', candidates: ['301'] }];
    whole.party.slots[0].candidates.reverse(); // The rejected, faster owner is visited first.
    whole.objective = { kind: 'speed', actorId: 'santa' };
    editInventory(whole, 'user_item.json', ({ ItemList }) => {
        const helmet = ItemList.find(item => item.ItemUID === 303);
        assert.equal(helmet.CharUID, 101);
        ItemList.push({ ...helmet, ItemUID: 399 });
    });
    const both = await query(whole);
    assert.equal(both.candidateAssignments, 2);
    assert.deepEqual(both.candidates.map(row => row.loadoutStatus), ['rejected', 'evaluatable']);
    assert.equal(both.candidates[0].result, null);
    assert(both.candidates[0].specEvidence.santa.diagnostics.includes('spec-repeated-equipment-slot'));
    assert.equal(both.bestIndex, 1);
    assert(both.isProvenOptimal, 'A rejected combination eliminates a contender without a battle.');
    const exact = await query({ ...whole, mode: 'exact', seeds: undefined });
    assert.equal(exact.candidates[0].result, null);
    assert.equal(exact.bestIndex, both.bestIndex);
    assert(exact.isProvenOptimal);
    for (const removed of [303, 399]) {
        const single = structuredClone(whole);
        editInventory(single, 'user_item.json', inventory => {
            inventory.ItemList = inventory.ItemList.filter(item => item.ItemUID !== removed);
        });
        const report = await query(single);
        assert.deepEqual(report.candidates.map(row => row.loadoutStatus), ['evaluatable', 'evaluatable']);
        assert.equal(report.bestIndex, 0);
        assert(report.isProvenOptimal);
    }
    const limited = await query({ ...whole, budget: { ...whole.budget, maxCombinations: 1 } });
    assert.equal(limited.bestIndex, null);
    assert.equal(limited.untested.length, 1);
    assert.equal(limited.isProvenOptimal, false);

    const classes = measurable(input);
    classes.party.slots[0].candidates = classes.party.slots[0].candidates.filter(candidate => candidate.id === '101');
    classes.slots = ['santa', 'delta'].map(actorId => ({ actorId, slot: 'weapon', candidates: [null, '301', '302', '309'] }));
    editInventory(classes, 'characters.json', rows => {
        rows[2000125].cls = 'CCT_MAGE';
        rows[2000099].cls = 'CCT_DEFENDER';
    });
    editInventory(classes, 'equipment.json', rows => { rows[201].classLimit = 'CCT_MAGE'; });
    editInventory(classes, 'user_item.json', ({ ItemList }) => {
        ItemList.push({ ...ItemList.find(item => item.ItemUID === 301), ItemUID: 309, CharUID: 111 });
    });
    const known = await query(classes);
    assert.equal(known.candidateAssignments, 7, 'Exclude fixed 309 and two duplicated-item placements.');
    assert.equal(known.candidates.filter(row => row.loadoutStatus === 'rejected').length, 4);
    for (const row of known.candidates.filter(row => row.loadoutStatus === 'rejected')) {
        assert.equal(row.result, null);
        assert(row.specEvidence.delta.diagnostics.includes('spec-equipment-class-mismatch'));
    }
    assert(known.isProvenOptimal);
    const unknown = structuredClone(classes);
    editInventory(unknown, 'characters.json', rows => { delete rows[2000125].cls; });
    const mixed = await query(unknown);
    assert.equal(mixed.untested.length, 0);
    assert.deepEqual(mixed.candidates.filter(row => row.loadoutStatus === 'unconfirmed')
        .map(row => row.gear.find(item => item.actorId === 'santa').itemId), ['301', '302']);
    assert(mixed.candidates.filter(row => row.loadoutStatus === 'unconfirmed').every(row =>
        row.result.specEvidence.santa.diagnostics.includes('spec-equipment-class-not-mapped')));
    assert.equal(mixed.isProvenOptimal, false);
}

async function verifyAxes(input, query) {
    const swapped = measurable(input);
    const original = swapped.party.slots[0].candidates;
    swapped.party.slots.push({ actorId: 'delta', candidates: original.map(candidate =>
        ({ ...candidate, fighter: candidate.fighter.replace('(fighter santa ', '(fighter delta ') })) });
    swapped.slots = [
        { actorId: 'santa', slot: 'weapon', candidates: ['301', null] },
        { actorId: 'delta', slot: 'weapon', candidates: [null, '301'] }
    ];
    const joint = await query(swapped);
    assert.equal(joint.candidateAssignments, 6);
    assert(joint.isProvenOptimal);
    const weaponAt = (index, actor) => joint.candidates[index].gear.find(row => row.actorId === actor);
    assert.deepEqual([weaponAt(0, 'santa'), weaponAt(3, 'santa'), weaponAt(5, 'delta')], [
        { actorId: 'santa', characterId: '111', slot: 'weapon', itemId: '301' },
        { actorId: 'santa', characterId: '101', slot: 'weapon', itemId: '301' },
        { actorId: 'delta', characterId: '111', slot: 'weapon', itemId: '301' }
    ]);
    for (const [strategy, expected] of Object.entries({ party_first: [0, 3], gear_first: [0, 1], alternating: [0, 3] })) {
        const partial = await query({ ...swapped, strategy, budget: { ...swapped.budget, maxCombinations: 2 } });
        assert.deepEqual(partial.candidates.map(row => row.index), expected, strategy);
        assert.equal(partial.isProvenOptimal, false);
    }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const host = nativeRuntime('Release');
    try {
        if (process.argv.includes('--request')) console.log(JSON.stringify(await jointExample(), null, 2));
        else console.log(JSON.stringify(await verifyJoint(host.request)));
    } finally { host.close(); }
}
