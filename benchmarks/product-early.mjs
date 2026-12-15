import assert from 'node:assert/strict';
import { readFile, writeFile } from 'node:fs/promises';
import { nativeRuntime } from '../web/scripts/native-runtime.mjs';

const args = process.argv.slice(2);
const checkOnly = args.includes('--check-only');
const [profilesFile, d27File, exportFile] = args.filter(arg => arg !== '--check-only');
assert(profilesFile && d27File, 'Expected R5 fixture JSON and the D27 batch request');
const profiles = new Map(JSON.parse(await readFile(profilesFile, 'utf8')).map(row => [row.id, row.request]));
const d27 = JSON.parse(await readFile(d27File, 'utf8'));
const runtime = nativeRuntime('Release');
const rational = (numerator, denominator = 1) => ({ numerator: String(numerator), denominator: String(denominator) });
const ap = { kind: 'compare', metric: { kind: 'state', actorId: 'a', field: 'ap' }, operator: 'gte', value: 0 };
const skill = (actorId, skillId) => ({ kind: 'skill_used', actorId, skillId, actionKind: 'selected' });
const occurs = event => ({ kind: 'occurs', event });
const goal = (condition, extra = {}) => ({ name: 'goal', condition, ...extra });
const mark = { kind: 'status_applied', actorId: 'a', statusId: 'mark' };
const documents = [{ file: 'proof.battle', source: `
(status mark)
(unit probe (stats (speed 100) (max_hp 100))
  (skill opening (input_targets none) (effect signal (each self (chance 50% (apply mark) (ap 0)))))
  (skill filler (input_targets none) (effect toss (each self (chance 50% (ap 1) (ap 0))))))
(unit other (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 0) (max_turns 6) (fighter a probe blue (gauge 100)) (fighter b other red)
 (act a opening) ${'(act a filler) '.repeat(5)})` }];

const query = (sources, depth, condition, extra = {}) => ({
    op: 'analyze_conditions', mode: 'exact', documents: sources,
    horizon: { maxDepth: depth }, budget: { maxNodes: 1024, maxAttempts: 2048, maxSplits: 512 },
    goals: [condition], ...extra
});
const proof = query(documents, 6, goal(occurs(mark)));
const request = (fixture, actor, selected, depth) =>
    query(fixture.documents, depth, goal(occurs(skill(actor, selected))));
const d16 = profiles.get('battle-7');
const [_, firstActor, firstSkill] = d16.documents.at(-1).source.match(/\(act ([^ ]+) ([^ )]+)/);
const cases = [
    { id: 'proof-random-success', request: proof, success: rational(1, 2), stopped: rational(1, 2) },
    { id: 'proof-reversed-order', request: query(documents, 6, goal({ kind: 'precedes',
        first: { event: skill('a', 'filler'), number: 1 }, last: { event: skill('a', 'opening'), number: 1 } })),
        success: rational(0), stopped: rational(1) },
    { id: 'proof-prefix-mismatch', request: query(documents, 6, goal({
        kind: 'action_prefix', actions: [{ actorId: 'a', skillId: 'filler' }] })),
        success: rational(0), stopped: rational(1) },
    { id: 'proof-checkpoint', request: query(documents, 6, goal(ap, { checkpointAfter: {
        event: skill('a', 'filler'), number: 2 } })), success: rational(1), stopped: rational(1) },
    { id: 'proof-deferred', request: query(documents, 6, goal({ kind: 'and', items: [occurs(mark), ap] })),
        success: rational(1, 2), stopped: rational(0) },
    { id: 'proof-pending', request: query(documents, 6, goal(occurs(skill('a', 'never')))),
        success: rational(0), stopped: rational(0) },
    { id: 'proof-d27', request: request(d27, 'opener', 'sacred-paw', 2), success: rational(1), stopped: rational(1) },
    { id: 'proof-d16', request: request(d16, firstActor, firstSkill, 3), success: rational(1), stopped: rational(1) }
];
const run = async request => {
    const reply = await runtime.request(request);
    assert(reply.ok, JSON.stringify(reply.error));
    return reply;
};
const keys = ['success', 'failure', 'indeterminate', 'total', 'unexplored', 'error',
    'policyRejected', 'constraintExcluded', 'successLowerBound', 'successUpperBound', 'complete', 'determinate'];
const semantics = report => Object.fromEntries(keys.map(key => [key, report.statistics[key]]));
const light = query => ({ ...query, conditionResult: 'goal_only' });
async function measure(query) {
    const start = performance.now();
    const reply = await run(query);
    return { roundTripMs: performance.now() - start, runtimeMs: reply.runtimeMs,
        analysisMs: reply.timings.analysisMs, bytes: Buffer.byteLength(JSON.stringify(reply)) };
}

try {
    const records = [];
    for (const entry of cases) {
        const full = await run(entry.request);
        const short = await run(light(entry.request));
        assert.deepEqual(semantics(short.data), semantics(full.data), entry.id);
        assert.deepEqual(short.data.statistics.success, entry.success, entry.id);
        assert.deepEqual(short.data.statistics.stoppedMass, entry.stopped, entry.id);
        assert.deepEqual(short.data.counterexamples, []);
        if (checkOnly) continue;
        const detailed = [], goalOnly = [];
        for (let i = 0; i < 8; i++) {
            detailed.push(await measure(entry.request));
            goalOnly.push(await measure(light(entry.request)));
        }
        records.push({ id: entry.id, detailed: detailed.slice(1), goalOnly: goalOnly.slice(1),
            statistics: short.data.statistics, detailedWitnesses: full.data.counterexamples.length });
    }
    const negative = query(documents, 6, goal({ kind: 'not', item: occurs(mark) }));
    const complement = (await run(light(negative))).data.statistics;
    assert.deepEqual(complement.failure, rational(1, 2));
    assert.deepEqual(complement.stoppedMass, rational(1, 2));
    const unknown = query(documents, 6, goal({
        ...ap, metric: { ...ap.metric, actorId: 'missing' }
    }, { checkpointAfter: { event: skill('a', 'opening'), number: 1 } }));
    assert.deepEqual((await run(light(unknown))).data.statistics.indeterminate, rational(1));
    const missingAp = { ...ap, metric: { ...ap.metric, actorId: 'missing' } };
    const disjunction = query(documents, 6, goal({ kind: 'or', items: [occurs(mark), missingAp] }));
    const exactOr = (await run(light(disjunction))).data;
    assert.deepEqual(semantics(exactOr), semantics((await run(disjunction)).data));
    assert.deepEqual(exactOr.statistics.indeterminate, rational(1, 2));
    assert.deepEqual(exactOr.statistics.stoppedMass, rational(1, 2));
    const count = query(documents, 6, goal({ kind: 'compare', metric: {
        kind: 'count', event: skill('a', 'opening')
    }, operator: 'gte', value: 1 }));
    assert.deepEqual((await run(light(count))).data.statistics.stoppedMass, rational(1));
    const contactDocs = documents.map(row => ({ ...row,
        source: row.source.replace('(skill filler', '(skill contact (input_targets none) (effect touch (targets enemies (attack_contact)))) (skill filler')
            .replace('(act a opening)', '(act a contact)') }));
    const hpAfterContact = query(contactDocs, 6, goal({
        ...ap, metric: { kind: 'state', actorId: 'b', field: 'hp' }
    }, { checkpointAfter: { event: skill('a', 'contact'), number: 1 } }));
    const hp = (await run(light(hpAfterContact))).data;
    assert.deepEqual(semantics(hp), semantics((await run(hpAfterContact)).data));
    assert.deepEqual(hp.statistics.indeterminate, rational(1));
    const constraint = { ...goal({ kind: 'not', item: occurs(mark) }), name: 'eligible' };
    const constrained = { ...proof, constraints: [constraint] };
    assert.deepEqual(semantics((await run(light(constrained))).data), semantics((await run(constrained)).data));
    for (const budget of [{ maxAttempts: 1 }, { maxSplits: 0 }]) {
        const limited = { ...proof, budget };
        const full = (await run(limited)).data, result = (await run(light(limited))).data;
        assert.deepEqual(semantics(result), semantics(full));
        assert.deepEqual(result.statistics.unexplored, rational(1));
    }
    const errorDocs = documents.map(row => ({ ...row,
        source: row.source.replace('(max_hp 100))', '(max_hp 100) (attack 2))')
            .replace('(apply mark) (ap 0)', '(apply mark) (chance (stat actor attack) (ap 1) (ap 0))') }));
    const executionError = query(errorDocs, 6, goal(occurs(skill('a', 'opening'))));
    const errorResult = (await run(light(executionError))).data;
    assert.deepEqual(semantics(errorResult), semantics((await run(executionError)).data));
    assert.deepEqual(errorResult.statistics.error, rational(1, 2));
    assert.deepEqual(errorResult.statistics.stoppedMass, rational(1, 2));
    const invalidSuffix = query(documents.map(row => ({ ...row, source: row.source.replace('(act a filler)', '(act b wait)') })),
        6, goal(occurs(skill('a', 'opening'))));
    assert.deepEqual((await run(invalidSuffix)).data.statistics.policyRejected, rational(1));
    const decided = (await run(light(invalidSuffix))).data.statistics;
    assert.deepEqual(decided.stoppedMass, rational(1));
    // Seed enumerates paths, so the option falls back without changing path counts or witnesses.
    const seed = { ...proof, mode: 'seed', budget: { maxNodes: 15 } };
    const { input, ...fallback } = (await run(light(seed))).data;
    const { input: originalInput, ...original } = (await run(seed)).data;
    assert.deepEqual(fallback, original);
    if (exportFile) await writeFile(exportFile, JSON.stringify(cases.flatMap(row => [
        { id: row.id + '-full', request: row.request }, { id: row.id + '-goals', request: light(row.request) }
    ])));
    if (checkOnly) console.log("Exact goal-only checks passed.");
    else console.log(JSON.stringify({ node: process.version, platform: process.platform, records }, null, 2));
} finally {
    runtime.close();
}
