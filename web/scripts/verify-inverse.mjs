import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { loadLibrary, withManifest } from './library-assets.mjs';

const lineups = () => withManifest(async schema => {
    const { packs, resolver, files } = await loadLibrary(schema);
    const pack = packs.find(item => item.id === 'outerplane');
    const document = (pack, file) => ({ file: schema.documentName(pack, file),
        source: files.get(schema.assetPath(pack, file)).toString('utf8') });
    return name => {
        const scenario = pack.scenarios.find(item => item.id === name);
        return [document(pack, scenario.file), ...resolver.resolve(scenario.definitions)
            .map(({ pack, entry }) => document(pack, entry.file))];
    };
});

const choice = (skillId, targets = [], burstLevel = 0) => ({ skillId, targets, burstLevel });
const priorities = entries => ({ kind: 'priorities',
    actors: entries.map(([actorId, ...choices]) => ({ actorId, choices })) });
const skill = (actorId, skillId, actionKind = 'selected') => ({ kind: 'skill_used', actorId, skillId, actionKind });
const occurrence = (event, number = 1) => ({ event, number });
const compare = (metric, operator, value) => ({ kind: 'compare', metric, operator, value });
const count = (event, operator, value, range) => compare({ kind: 'count', event, range }, operator, value);
const before = (first, last) => ({ kind: 'precedes', first: occurrence(first), last: occurrence(last) });
const and = (...items) => ({ kind: 'and', items });
const values = (actorId, field, ...values) => ({ actorId, field, values });
const range = (actorId, field, start, end, step) => ({ actorId, field, range: { start, end, step } });
const verdicts = report => report.candidates.map(row => row.verdict);
const rational = (numerator, denominator = 1) => ({ numerator: String(numerator), denominator: String(denominator) });

export async function verifyInverse(native, wasm = native) {
    const run = async request => {
        const a = await native(request);
        assert(a.ok, JSON.stringify(a.error));
        const { engine, ...data } = a.data;
        assert(engine);
        if (wasm !== native) {
            const b = await wasm(request);
            assert(b.ok, JSON.stringify(b.error));
            const { engine, ...browser } = b.data;
            assert(engine);
            assert.deepEqual(browser, data);
        }
        return data;
    };
    const request = (documents, maxDepth, variables, condition, policy = { kind: 'first_legal' }) => ({
        op: 'inverse_search', mode: 'seed', seeds: ['0'], documents, variables,
        horizon: { maxDepth }, budget: { maxNodes: 30 },
        minSuccess: 1, policy, goals: [{ name: 'goal', condition }]
    });
    const lineup = await lineups();
    const polar = lineup('d18-ame-delta-polar-early');
    const polarPolicy = priorities([
        ['ame', choice('time-of-enlightenment')], ['delta', choice('forbidden-technique', ['foe'])],
        ['luna', choice('moonlight-heralding-dawn'), choice('abraxas')], ['foe', choice('hold')]
    ]);
    const moonlight = skill('luna', 'moonlight-heralding-dawn');
    const polarGoal = and(count(moonlight, 'gte', 2),
        count(skill('foe'), 'eq', 0, { kind: 'before', anchor: occurrence(moonlight, 2) }));
    const polarRequest = { ...request(polar, 5, [
        range('luna', 'speed', 180, 210, 10), range('luna', 'initial_gauge', 43, 45, 1)
    ], polarGoal, polarPolicy), seeds: ['35'] };
    const polarReport = await run(polarRequest);
    assert.deepEqual(verdicts(polarReport), [
        'failure', 'failure', 'success', 'failure', 'failure', 'success',
        'failure', 'failure', 'success', 'failure', 'success', 'success'
    ]);
    assert.deepEqual(polarReport.minimumObserved, ['180', '45']);
    assert(polarReport.isProvenMinimumOnGrid);

    const orderDocs = polar.map((doc, index) => index === 0 ?
        { ...doc, source: doc.source.replace('(gauge 98)', '(gauge 96)') } : doc);
    const foe = skill('foe');
    const delta = skill('delta');
    const order = { ...request(orderDocs, 3, [
        values('delta', 'speed', 120, 160, 200), values('delta', 'initial_gauge', 65),
        values('luna', 'initial_gauge', 63)
    ], and(count(foe, 'eq', 1), count(delta, 'eq', 1), before(foe, delta)), polarPolicy), seeds: ['35'] };
    const orderReport = await run(order);
    assert.deepEqual(verdicts(orderReport), ['failure', 'success', 'failure']);
    assert.equal(orderReport.boundaries.length, 2);
    const partial = await run({ ...order, variables: [values('delta', 'speed', 160, 120, 200), ...order.variables.slice(1)],
        budget: { ...order.budget, maxCombinations: 1 } });
    assert.deepEqual(partial.minimumObserved, ['160', '65', '63']);
    assert.equal(partial.isProvenMinimumOnGrid, false);
    assert.deepEqual(partial.untested, [['120', '65', '63'], ['200', '65', '63']]);

    const notia = lineup('d16-notia-mandala');
    const swift = skill('notia', 'swift-support', 'follow_up');
    const repent = skill('ame', 'repent', 'reaction');
    const notiaRequest = request(notia, 3, [range('notia', 'initial_gauge', 70, 80, 2)],
        and(before(swift, repent), before(repent, foe)), priorities([
            ['ame', choice('time-of-enlightenment')], ['notia', choice('nimble-dance', [], 3)], ['foe', choice('wait')]
        ]));
    const notiaReport = await run({ ...notiaRequest, seeds: ['44'] });
    assert.deepEqual(verdicts(notiaReport), ['failure', 'failure', 'success', 'success', 'success', 'success']);
    assert.deepEqual(notiaReport.minimumObserved, ['74']);

    const santa = lineup('d18-santa-delta-ap200');
    const santaRequest = request(santa, 4, [values('santa', 'initial_ap', 149, 150)],
        count(skill('santa', 'gifty-holiday'), 'eq', 2), priorities([
            ['santa', choice('gifty-holiday', ['foe']), choice('santa-cannon', ['foe'], 3), choice('santa-cannon', ['foe'])],
            ['delta', choice('forbidden-technique', ['foe']), choice('delta-burst', ['foe'])], ['foe', choice('hold')]
        ]));
    const santaReport = await run({ ...santaRequest, seeds: ['77'] });
    assert.deepEqual(verdicts(santaReport), ['failure', 'success']);
    assert.deepEqual(santaReport.minimumObserved, ['150']);

    const boxes = request(santa, 1, [{ ...values('santa', 'skill_level', 1, 3, 5), skillId: 'santa-cannon' }],
        compare({ kind: 'state', field: 'status_stacks', actorId: 'santa', statusId: 'santa-luna-gift-boxes' }, 'eq', 3),
        priorities([['santa', choice('santa-cannon', ['foe'])]]));
    const { seeds, ...exactBase } = boxes;
    const sampled = await run({ ...boxes, minSuccess: 0.75, seeds: Array.from({ length: 16 }, (_, index) => String(index)) });
    const exact = await run({ ...exactBase, mode: 'exact', minSuccess: 0.75, budget: { maxNodes: 30, maxAttempts: 64, maxSplits: 32 } });
    assert.deepEqual(sampled.minimumObserved, ['1']);
    assert.deepEqual(exact.minimumObserved, ['3']);
    assert.deepEqual(exact.candidates.map(row => row.evidence.success), [rational(3, 5), rational(4, 5), rational(1)]);

    const coin = JSON.parse(await readFile(new URL('../../examples/analysis/inverse-request.json', import.meta.url), 'utf8'));
    const coinReply = await run(coin);
    const { engine: sampleEngine, ...example } = JSON.parse(await readFile(
        new URL('../../examples/analysis/inverse-result.json', import.meta.url), 'utf8'));
    assert(sampleEngine);
    assert.deepEqual(coinReply, example);
    const limited = await run({ ...coin, budget: { ...coin.budget, maxSplits: 0 } });
    assert.deepEqual(verdicts(limited), ['undetermined', 'undetermined']);
    assert.equal(limited.complete, false);
    const excluded = await run({ ...coin, constraints: [{
        name: 'exclude', condition: compare({ kind: 'state', field: 'ap', actorId: 'a' }, 'gt', 9)
    }] });
    assert.deepEqual(verdicts(excluded), ['constraint_excluded', 'constraint_excluded']);
    assert.deepEqual(excluded.boundaries, []);
}
