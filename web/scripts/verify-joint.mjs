import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { pathToFileURL } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';

export async function jointExample() {
    const gear = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
    const edit = (filename, change) => {
        const document = gear.inventory.files.find(row => row.file === filename);
        const source = JSON.parse(document.source);
        change(source);
        document.source = JSON.stringify(source);
    };
    edit('user_character.json', ({ CharList }) => {
        CharList.push({ ...CharList[0], CharUID: 111, Exp: 500 });
    });
    edit('user_item.json', ({ ItemList }) => {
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
    assert.equal(joint.legalAssignments, 12);
    assert.equal(joint.candidates.length, 12);
    assert(joint.isProvenOptimal);
    const value = row => row?.result.objective && Number(row.result.objective.numerator) / Number(row.result.objective.denominator);
    const best = joint.candidates.find(row => row.index === joint.bestIndex);
    assert.equal(value(best), 141);
    const highest = joint.candidates.reduce((best, row) => value(row) > value(best) ? row : best);
    assert.equal(value(highest), 176);
    assert.equal(highest.result.verdict, 'failure');
    const baseline = [];
    for (const owner of ['111', '101']) {
        const gear = await query({ ...input, op: 'optimize_gear', party: undefined,
            actors: [{ actorId: 'santa', characterId: owner }, { actorId: 'delta', characterId: '102' }] });
        for (const row of gear.candidates) baseline.push({ owner, row });
    }
    assert.deepEqual(joint.candidates.map(r => ({ owner: r.party.find(unit => unit.actorId === 'santa').instanceId, row: r.result })), baseline);

    const variants = [];
    for (const strategy of ['party_first', 'gear_first', 'alternating', 'joint']) {
        const request = { ...input, strategy, budget: { ...input.budget, maxCombinations: strategy === 'joint' ? 3 : 12 } };
        const begin = performance.now();
        const report = await query(request);
        const elapsed = performance.now() - begin;
        assert.equal(report.evaluatedCount + report.untested.length, 12);
        const optimum = value(report.candidates.find(row => row.index === report.bestIndex)) ?? null;
        if (report.isProvenOptimal) assert.equal(optimum, 141);
        variants.push({ strategy, evaluated: report.evaluatedCount, optimum, proven: report.isProvenOptimal, elapsed });
    }
    const gearFirst = variants.find(row => row.strategy === 'gear_first');
    assert.equal(gearFirst.optimum, null, 'Seed 77 sequential optimization counterexample');
    const exact = await query({ ...input, mode: 'exact', seeds: undefined });
    assert.equal(value(exact.candidates.find(row => row.index === exact.bestIndex)), 141);
    assert(exact.isProvenOptimal);
    return { best: value(best), exhaustive: joint.evaluatedCount, variants };
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const host = nativeRuntime('Release');
    try {
        if (process.argv.includes('--request')) console.log(JSON.stringify(await jointExample(), null, 2));
        else console.log(JSON.stringify(await verifyJoint(host.request)));
    } finally { host.close(); }
}
