import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { pathToFileURL } from 'node:url';
import { loadLibrary, withManifest } from './library-assets.mjs';

const roots = {
    'ame-split': ['mystic-sage-ame', 'luna', 'demiurge-luna'],
    'dianne-direct': ['dianne', 'luna', 'demiurge-luna'],
    'viella-reaction': ['dianne', 'viella', 'demiurge-luna', 'midnight-rush-skadi'],
    'luna-revenge': ['luna', 'demiurge-stella', 'demiurge-luna', 'demiurge-lambda'],
    'ame-reorder': ['mystic-sage-ame', 'demiurge-stella', 'demiurge-luna', 'demiurge-lambda'],
    'skadi-drop': ['midnight-rush-skadi', 'valentine', 'delta', 'demiurge-luna'],
    'snow-freeze': ['snow', 'delta', 'demiurge-luna'],
    'synthetic-freeze': ['outerplane-freeze'],
    'synthetic-reentry': []
};
const batch = documents => ({ op: 'batch', documents });
const occurs = (actorId, skillId, actionKind = 'selected') => ({
    kind: 'occurs', event: { kind: 'skill_used', actorId, skillId, actionKind }
});
const compare = (metric, operator, value) => ({ kind: 'compare', metric, operator, value });
const gaugeGoal = (actorId, operator, value, skillId) => ({
    name: `${actorId} gauge ${operator} ${value} after ${skillId}`,
    checkpointAfter: { event: occurs('opener', skillId).event, number: 1 },
    condition: compare({ kind: 'state', actorId, field: 'gauge' }, operator, value)
});
const scenarios = async () => withManifest(async schema => {
    const { resolver, files } = await loadLibrary(schema);
    return async (name, transform = source => source) => {
        assert(Object.hasOwn(roots, name), `Unknown D27 case: ${name}`);
        const file = `examples/analysis/d27/${name}.battle`;
        const source = await readFile(new URL(`../../${file}`, import.meta.url), 'utf8');
        return [...resolver.resolve(roots[name].map(id => `outerplane/${id}`)).map(({ pack, entry }) => ({
            file: schema.documentName(pack, entry.file), source: files.get(schema.assetPath(pack, entry.file)).toString('utf8')
        })), { file, source: transform(source) }];
    };
});
function prefix(source, turns) {
    const plan = source.indexOf('\n (act ');
    assert(plan !== -1);
    const actions = source.slice(plan).trimEnd().slice(0, -1).split('\n').slice(1, turns + 1);
    return source.slice(0, plan).replace(/\(max_turns \d+\)/, `(max_turns ${turns})`) +
        '\n' + actions.join('\n') + ')\n';
}
const nonMirrorCounter = source => source
    .replace('(fighter blue demiurge-luna', '(fighter blue midnight-rush-skadi')
    .replace('(equipment demiurge-luna-ee)', '(equipment midnight-rush-skadi-ee)')
    .replace('(act blue heavens-fall red)', '(act blue hit-and-hit red)');
const lambdaResponse = source => source.replace('fighter responder demiurge-stella', 'fighter responder demiurge-lambda');
const ameSixWithLambda = source => lambdaResponse(source).replace('(growth 3)', '(growth 6)');
const valentineDrop = source => source
    .replace('fighter opener midnight-rush-skadi', 'fighter opener valentine')
    .replace('(growth 5)', '(growth 5) (levels (my-bloody-valentine 5))')
    .replace('(speed 270)', '(speed 285)').replace('(speed 225)', '(speed 204)')
    .replace('(act opener sweetie-driver)', '(act opener my-bloody-valentine)');
const highReentry = source => source
    .replace('(gauge 26%p)', '(gauge 40%p)')
    .replace('(act blue hold)\n (act red hold)', '(act red hold)\n (act blue hold)');
const equippedSnow = source => source.replace('(speed 285)', '(speed 180)')
    .replace('(resilience 0))', '(resilience 0) (equipment demiurge-luna-ee))');
const exactFreeze = (documents, success) => ({
    op: 'analyze_conditions', mode: 'exact', documents, horizon: { maxDepth: 1 },
    budget: { maxNodes: 30, maxAttempts: 80, maxSplits: 30 },
    goals: [{ name: success, condition: { kind: 'compare', metric: {
        kind: 'state', actorId: 'red', field: 'status_count', statusId: 'outerplane-freeze'
    }, operator: 'eq', value: 1 } }]
});
const choice = (skillId, targets = []) => ({ skillId, targets, burstLevel: 0 });
const priorities = entries => ({ kind: 'priorities', actors: entries.map(([actorId, ...choices]) => ({ actorId, choices })) });
const variable = (actorId, field, values) => ({ actorId, field, values });
const ameOpening = priorities([
    ['opener', choice('sacred-paw'), choice('time-of-enlightenment')],
    ['blue', choice('moonlight-slash', ['red'])], ['red', choice('heavens-fall', ['blue'])]
]);
const cleanAmeQualification = [
    gaugeGoal('red', 'gte', 100, 'sacred-paw'),
    gaugeGoal('blue', 'lt', 100, 'sacred-paw'),
    gaugeGoal('blue', 'gte', 100, 'time-of-enlightenment')
];
const inverse = (documents, variables, seeds, extra = {}) => ({
    op: 'inverse_search', mode: 'seed', documents, variables, seeds, horizon: { maxDepth: 3 },
    budget: { maxNodes: 30, maxCombinations: 128 }, minSuccess: 1, policy: ameOpening,
    constraints: cleanAmeQualification, goals: [{ name: 'blue is first after extra turn', condition: occurs('blue') }],
    ...extra
});
function jitter(documents) {
    return inverse(documents, ['opener', 'blue', 'red'].map(actor => variable(actor, 'initial_gauge', [0, 2.5, 5])),
        ['0', '1', '35', '77']);
}
function speedGrid(documents) {
    return inverse(documents, [variable('blue', 'speed', [246, 258, 270]), variable('red', 'speed', [153, 165, 177])], ['35']);
}
function expectGauge(result, id, value, denominator = 1) {
    assert.deepEqual(result.state.units.find(unit => unit.id === id)?.gauge,
        { numerator: String(value), denominator: String(denominator) }, id);
}
function expectNext(result, actor, anchoredAt = 1) {
    const order = result.events.filter(event => event.kind === 'turn_started').map(event => event.data.actorId);
    assert.equal(order[anchoredAt], actor, JSON.stringify(order));
}
function response(result, actor, skill, kind) {
    return result.events.filter(event => event.kind === 'skill_used' && event.data.action.actorId === actor &&
        event.data.action.skillId === skill && event.data.action.actionKind === kind);
}
function expectRedSkippedAndConsumed(result) {
    const skipped = result.events.findIndex(event => event.kind === 'action_skipped' && event.data.turn.actorId === 'red');
    assert(skipped >= 0);
    assert.equal(result.events[skipped].data.reason, 'ActionBlocked');
    assert(result.events.slice(skipped + 1).some(event => event.kind === 'turn_consumed' && event.data.actorId === 'red'));
}

export async function verifyD27Gauge(native, wasm) {
    const docs = await scenarios();
    const run = async request => {
        const a = await native(request);
        assert(a.ok, JSON.stringify(a.error));
        if (wasm) {
            const b = await wasm(request);
            assert(b.ok, JSON.stringify(b.error));
            const stripEngine = ({ engine, ...data }) => data;
            assert.deepEqual(stripEngine(a.data), stripEngine(b.data), request.documents.at(-1).file + '/' + request.op);
        }
        return a.data;
    };
    const opening = async (name, turns) => run(batch(await docs(name, s => prefix(s, turns))));
    let result = await opening('ame-split', 1);
    expectGauge(result, 'blue', 90); expectGauge(result, 'red', 107);
    result = await opening('ame-split', 2);
    expectGauge(result, 'blue', 115); expectGauge(result, 'red', 107);
    expectNext(await run(batch(await docs('ame-split'))), 'blue', 2);

    result = await opening('dianne-direct', 1);
    expectGauge(result, 'blue', 110); expectGauge(result, 'red', 105);
    expectNext(await run(batch(await docs('dianne-direct'))), 'blue');

    result = await opening('viella-reaction', 1);
    expectGauge(result, 'blue', 140); expectGauge(result, 'red', 105);
    assert.equal(response(result, 'responder', 'frail-but-deadly', 'Counter').length, 1);
    expectNext(await run(batch(await docs('viella-reaction'))), 'blue');

    result = await run(batch(await docs('viella-reaction', s => prefix(nonMirrorCounter(s), 1))));
    expectGauge(result, 'blue', 120); expectGauge(result, 'red', 105);
    expectNext(await run(batch(await docs('viella-reaction', nonMirrorCounter))), 'blue');

    result = await opening('luna-revenge', 1);
    expectGauge(result, 'blue', 140); expectGauge(result, 'red', 105);
    assert.equal(response(result, 'responder', 'merciless-god', 'Revenge').length, 1);
    expectNext(await run(batch(await docs('luna-revenge'))), 'blue');

    result = await run(batch(await docs('luna-revenge', s => prefix(lambdaResponse(s), 1))));
    expectGauge(result, 'blue', 140); expectGauge(result, 'red', 105);
    assert.equal(response(result, 'responder', 'maximum-depth', 'Reaction').length, 1);
    expectNext(await run(batch(await docs('luna-revenge', lambdaResponse))), 'blue');

    result = await opening('ame-reorder', 1);
    expectGauge(result, 'blue', 108); expectGauge(result, 'red', 120);
    assert.equal(response(result, 'responder', 'merciless-god', 'Revenge').length, 1);
    result = await opening('ame-reorder', 2);
    expectGauge(result, 'blue', 133); expectGauge(result, 'red', 120);
    expectNext(await run(batch(await docs('ame-reorder'))), 'blue', 2);

    result = await run(batch(await docs('ame-reorder', s => prefix(ameSixWithLambda(s), 1))));
    expectGauge(result, 'blue', 108); expectGauge(result, 'red', 120);
    assert.equal(response(result, 'responder', 'maximum-depth', 'Reaction').length, 1);
    result = await run(batch(await docs('ame-reorder', s => prefix(ameSixWithLambda(s), 2))));
    expectGauge(result, 'blue', 133); expectGauge(result, 'red', 120);
    expectNext(await run(batch(await docs('ame-reorder', ameSixWithLambda))), 'blue', 2);

    result = await opening('skadi-drop', 1);
    expectGauge(result, 'blue', 90); expectGauge(result, 'red', 85);
    expectNext(await run(batch(await docs('skadi-drop'))), 'blue');
    result = await run(batch(await docs('skadi-drop', s => prefix(s.replace('(growth 5)', '(growth 4)'), 1))));
    expectGauge(result, 'red', 105);

    result = await run(batch(await docs('skadi-drop', s => prefix(valentineDrop(s), 1))));
    expectGauge(result, 'red', 93);
    expectNext(await run(batch(await docs('skadi-drop', valentineDrop))), 'blue');

    result = await opening('synthetic-reentry', 1);
    expectGauge(result, 'red', 110);
    result = await opening('synthetic-reentry', 2);
    expectGauge(result, 'red', 80); expectGauge(result, 'blue', 114);
    result = await opening('synthetic-reentry', 3);
    expectGauge(result, 'red', 106);
    expectNext(await run(batch(await docs('synthetic-reentry'))), 'blue', 3);
    result = await run(batch(await docs('synthetic-reentry', highReentry)));
    expectNext(result, 'red', 3);

    result = await run(batch(await docs('snow-freeze')));
    expectNext(result, 'red');
    expectRedSkippedAndConsumed(result);
    result = await run(batch(await docs('snow-freeze', s => prefix(equippedSnow(s), 1))));
    expectGauge(result, 'red', 60);
    result = await opening('synthetic-freeze', 2);
    expectGauge(result, 'red', 110);
    result = await run(batch(await docs('synthetic-freeze')));
    expectNext(result, 'red', 2);
    expectRedSkippedAndConsumed(result);

    const exactReport = await run(exactFreeze(await docs('snow-freeze'), 'Lv5 base freeze'));
    const { statistics: mass } = exactReport;
    assert.equal(mass.complete, true);
    assert.deepEqual(mass.successLowerBound, { numerator: '4', denominator: '5' });
    assert.deepEqual(mass.successUpperBound, mass.successLowerBound);
    assert.deepEqual(mass.total, { numerator: '1', denominator: '1' });
    const speeds = await run(speedGrid(await docs('ame-split')));
    assert(speeds.complete);
    assert.deepEqual(speeds.candidates.map(row => row.verdict), [
        'success', 'success', 'failure', 'success', 'success', 'success', 'success', 'success', 'success'
    ]);
    return { fixtures: Object.keys(roots).length, speedGrid: '8/9', snowExact: '4/5' };
}

export async function d27Request(name, variant = 'batch') {
    const docs = await scenarios();
    if (variant === 'batch') return batch(await docs(name));
    if (variant === 'at1' || variant === 'at2' || variant === 'at3')
        return batch(await docs(name, source => prefix(source, Number(variant.at(-1)))));
    if (variant === 'non-mirror' && name === 'viella-reaction') return batch(await docs(name, nonMirrorCounter));
    if (variant === 'lambda' && name === 'luna-revenge') return batch(await docs(name, lambdaResponse));
    if ((variant === 'ame-six' || variant === 'ame-six-at1' || variant === 'ame-six-at2') && name === 'ame-reorder')
        return batch(await docs(name, s => variant === 'ame-six' ? ameSixWithLambda(s) :
            prefix(ameSixWithLambda(s), Number(variant.at(-1)))));
    if (variant === 'valentine' && name === 'skadi-drop') return batch(await docs(name, valentineDrop));
    if (variant === 'high' && name === 'synthetic-reentry') return batch(await docs(name, highReentry));
    if (variant === 'exact' && name === 'snow-freeze') return exactFreeze(await docs(name), 'Lv5 base freeze');
    if (variant === 'equipped-at1' && name === 'snow-freeze')
        return batch(await docs(name, source => prefix(equippedSnow(source), 1)));
    if (variant === 'jitter' && name === 'ame-split') return jitter(await docs(name));
    if (variant === 'speed-grid' && name === 'ame-split') return speedGrid(await docs(name));
    throw new Error(`Unsupported D27 mode: ${name}/${variant}`);
}

if (process.argv[1] && pathToFileURL(process.argv[1]).href === import.meta.url) {
    const [name, variant] = process.argv.slice(2);
    if (name === '--verify') {
        const { nativeRuntime } = await import('./native-runtime.mjs');
        const runtime = nativeRuntime();
        try { console.log(await verifyD27Gauge(runtime.request)); }
        finally { runtime.close(); }
    } else console.log(JSON.stringify(await d27Request(name, variant)));
}
