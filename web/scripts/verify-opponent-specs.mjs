import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { pathToFileURL } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';
import { startServer } from './http-runtime.mjs';

export async function opponentSpecExample() {
    const { documents, inventory } = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
    const document = inventory.files.find(row => row.file === 'user_character.json');
    const { CharList } = JSON.parse(document.source);
    const actors = ['r1', 'r2', 'r3', 'r4'];
    document.source = JSON.stringify({ CharList: actors.map((_, index) => ({
        ...CharList[0], CharUID: index === 0 ? 101 : 110 + index, Second: index === 0 ? undefined : 1
    })) });
    inventory.files = inventory.files.filter(({ file }) => !['user_archive.json', 'user_gift.json'].includes(file));
    const items = inventory.files.find(row => row.file === 'user_item.json');
    items.source = JSON.stringify({ ItemList: JSON.parse(items.source).ItemList.filter(row => row.CharUID === 101) });
    inventory.overrides = [{ position: 2, level: 10 }, { position: 3, level: 10 }, { position: 4, level: 10 }];
    const action = (skillId, targets) => [{ skillId, targets, burstLevel: 0 }];
    return {
        op: 'evaluate_opponent_team_specs', teamId: 'blue', mode: 'exact',
        documents: [...documents.filter(row => row.file !== 'candidate.battle'), { file: 'team-spec.battle', source: `
          (unit target (stats (speed 1) (max_hp 1)) (skill wait (input_targets none)))
          (scenario (seed 17) (max_turns 1) (fighter a target blue)
            ${actors.map((actor, i) => `(fighter ${actor} santa-sweetheart-luna red (gauge ${i === 0 ? 100 : 0}))`).join(' ')})
        ` }],
        policies: [{ id: 'wait', actors: [{ actorId: 'a', choices: action('wait', []) }] }],
        horizon: { maxDepth: 1 }, minSuccess: 0.5,
        goals: [{ name: 'enhanced cooldown', condition: { kind: 'compare',
            metric: { kind: 'state', field: 'cooldown', skillId: 'santas-spree', actorId: 'r1' }, operator: 'eq', value: 2 } }],
        teamSpec: {
            inventory,
            actors: actors.map(actorId => ({ actorId, choices: action('santas-spree', []) })),
            slots: actors.map((actorId, index) => ({ actorId, position: index + 1, profiles: index > 0 ? [{ id: 'match' }] : [
                { id: 'first', effectiveLevel: 10, skills: { second: 1 } },
                { id: 'max', effectiveLevel: 12, skills: { second: 5 } },
                { id: 'conflict', effectiveLevel: 10, skills: { first: 2, second: 1 } }
            ] })),
            accountProfiles: [{ id: 'unresolved' }, { id: 'archive-profile', archiveLevel: 1, gifts: {} }],
            budget: 5
        }
    };
}

export async function verifyOpponentSpecs(native, other) {
    const input = await opponentSpecExample();
    const data = reply => { assert(reply.ok, JSON.stringify(reply.error)); return reply.data; };
    const compare = ({ evaluation, ...result }) => ({
        ...result, evaluation: evaluation && Object.fromEntries(Object.entries(evaluation).filter(([key]) => key !== 'engine'))
    });
    async function run(request) {
        const report = data(await native(request));
        if (other) assert.deepEqual(compare(data(await other(request))), compare(report));
        return report;
    }
    const report = await run(input);
    assert.deepEqual(report.coverage, { total: 6, attempted: 5, unexplored: 1, unassemblable: 1 });
    assert.deepEqual(report.candidates.map(row => row.status),
        ['evaluated_unconfirmed', 'evaluated_unconfirmed', 'unassemblable', 'evaluated_unconfirmed', 'evaluated_unconfirmed']);
    const [low, high, conflict, withAccount] = report.candidates;
    assert.deepEqual(conflict.errors, [{ actorId: 'r1', reason: 'profile-conflicts-with-observed-input' }]);
    assert(low.accountUncertainty.includes('archive: unresolved') && low.accountUncertainty.includes('geas: unresolved'));
    assert(withAccount.accountUncertainty.includes('archive: profile'));
    assert.equal(low.slots.length, 4);
    assert.deepEqual(low.slots[0].confirmed, { effectiveLevel: null, transcendence: 5, skillLevels: [1, null, 1] });
    assert.deepEqual(high.slots[0].skillLevels, [1, 5, 1]);
    assert.equal(high.slots[0].effectiveLevel, 12);
    assert.deepEqual(low.slots.slice(1), high.slots.slice(1));
    assert(withAccount.slots.every(slot => !slot.diagnostics.includes('archive-level-unverified')));
    const normalized = structuredClone(input.teamSpec.inventory);
    normalized.overrides.push({ position: 1, level: 10 });
    const characters = normalized.files.find(row => row.file === 'user_character.json');
    const parsed = JSON.parse(characters.source);
    parsed.CharList[0].Second = 1;
    characters.source = JSON.stringify(parsed);
    const direct = data(await native({ op: 'import_outerplane', ...normalized }));
    for (const [index, slot] of low.slots.entries())
        for (const [stat, value] of Object.entries(slot.stats)) assert.equal(value, direct.characters[index].stats[stat]);
    assert.deepEqual(report.evaluation.hypotheses.map(row => row.id),
        report.candidates.filter(row => row.status !== 'unassemblable').map(row => row.id));
    assert(report.evaluation.policies[0].results.every(row => row.evidence.complete && row.victoryRate?.numerator === '0'));
    assert.deepEqual(report.evaluation.policies[0].results.map(row => row.goalObservations[0].observed), [['No'], ['Yes'], ['No'], ['Yes']]);
    const { actors: _, ...teamSpec } = input.teamSpec;
    const ranked = await run({ ...input, policies: [{ id: 'wait', firstLegal: true }],
        teamSpec: { ...teamSpec, legalPolicy: { skillSlots: [2] } } });
    assert.deepEqual(ranked, report);
    const seed = await run({ ...input, mode: 'seed', seeds: ['17'] });
    assert.deepEqual(seed.coverage, report.coverage);
    assert(seed.evaluation.policies[0].results.every(row => row.victoryRate?.numerator === '0'));
    const invalid = structuredClone(input);
    invalid.teamSpec.slots[0].profiles = [{ id: 'missing-second' }, { id: 'out-of-range', effectiveLevel: 120, skills: { second: 1 } }];
    const unavailable = await run(invalid);
    assert.equal(unavailable.coverage.unassemblable, 4);
    assert.equal(unavailable.evaluation, null);
    return report.coverage;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const native = nativeRuntime('Release');
    let server;
    try {
        if (process.argv.includes('--http')) server = await startServer({}, 'Release');
        console.log(JSON.stringify(await verifyOpponentSpecs(native.request, server?.request)));
    } finally { native.close(); await server?.close(); }
}
