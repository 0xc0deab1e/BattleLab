import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import { d27Request } from './verify-d27-gauge.mjs';
import { loadLibrary, withManifest } from './library-assets.mjs';
import { nativeRuntime } from './native-runtime.mjs';

const skill = (actorId, skillId, actionKind = 'selected') => ({ kind: 'skill_used', actorId, skillId, actionKind });
const occurrence = (event, number = 1) => ({ event, number });
const occurs = event => ({ kind: 'occurs', event });
const compare = (metric, operator, value) => ({ kind: 'compare', metric, operator, value });
const goal = (name, condition, checkpointAfter) => ({ name, condition, ...(checkpointAfter ? { checkpointAfter } : {}) });
const state = (actorId, field, operator, value, extra = {}) => compare({ kind: 'state', actorId, field, ...extra }, operator, value);
const rational = (numerator, denominator = 1) => ({ numerator: String(numerator), denominator: String(denominator) });
const batch = documents => ({ op: 'batch', documents });
const changeScenario = (documents, marker, replacement) => {
    const scenario = documents.at(-1);
    const original = scenario.source.replaceAll('\r\n', '\n');
    const source = original.replace(marker, replacement);
    assert.notEqual(source, original, 'Expected contrast input pattern is missing');
    return [...documents.slice(0, -1), { ...scenario, source }];
};

async function outerplaneScenarios(ids) {
    return withManifest(async schema => {
        const { packs, resolver, files } = await loadLibrary(schema);
        const pack = packs.find(item => item.id === 'outerplane');
        const document = (sourcePack, filename) => ({
            file: schema.documentName(sourcePack, filename),
            source: files.get(schema.assetPath(sourcePack, filename)).toString('utf8')
        });
        return Object.fromEntries(ids.map(id => {
            const row = pack.scenarios.find(entry => entry.id === id);
            assert(row, id);
            return [id, [...resolver.resolve(row.definitions).map(({pack, entry}) => document(pack, entry.file)),
                document(pack, row.file)]];
        }));
    });
}
function analysis(documents, goals, { depth, seed, ...extra }) {
    return { op: 'analyze_conditions', mode: 'seed', documents, seeds: [String(seed)],
        horizon: { maxDepth: depth }, budget: { maxNodes: 120 }, goals, ...extra };
}

export async function observationRequests() {
    const ids = ['d18-santa-delta-ap200', 'd18-santa-delta-ap199', 'd18-vlada-strip-immortality',
        'd18-vlada-keep-immortality'];
    const registered = await outerplaneScenarios(ids);
    const [santa, control, strip, keep] = ids.map(id => registered[id]);
    const s3 = skill('santa', 'gifty-holiday');
    const finishing = skill('delta', 'forbidden-technique');
    const ame = await d27Request('ame-split');
    const freeze = await d27Request('snow-freeze', 'exact');
    const speed = await d27Request('ame-split', 'speed-grid');
    const openerS3 = skill('opener', 'sacred-paw'), openerS2 = skill('opener', 'time-of-enlightenment');
    const blue = skill('blue', 'moonlight-slash');
    const bracketing = [
        goal('blue not ready after S3', state('blue', 'gauge', 'lt', 100), occurrence(openerS3)),
        goal('red ready after S3', state('red', 'gauge', 'gte', 100), occurrence(openerS3)),
        goal('blue gauge 115 after S2', state('blue', 'gauge', 'eq', 115), occurrence(openerS2)),
        goal('red gauge 107 after S2', state('red', 'gauge', 'eq', 107), occurrence(openerS2))
    ];
    const blueBoundary = goal('no red selection before first observed blue action',
        compare({ kind: 'count', event: skill('red'), range: { kind: 'before', anchor: occurrence(blue) } }, 'eq', 0));
    const full = [...bracketing, blueBoundary];
    const compareUltimate = [goal('two Santa ultimates', compare({kind:'count', event:s3}, 'eq', 2))];
    const opposingAttack = [goal('finish Ame', state('ame', 'hp', 'eq', 0), occurrence(finishing))];
    // Retain the existing legal prefix; an out-of-order fixed plan would measure a plan error.
    const prefix = changeScenario(ame.documents, /\n \(act blue moonlight-slash red\)\)/, ')');
    assert(!prefix.at(-1).source.includes('(act blue moonlight-slash red)'));
    return {
        'ap200': analysis(santa, compareUltimate, { depth: 4, seed: 77 }),
        'ap199': analysis(control, compareUltimate, { depth: 4, seed: 77 }),
        'growth4': batch(changeScenario(changeScenario(santa, '(growth 5)', '(growth 4)'),
            '(act santa santa-cannon (burst 3) foe)\n (act santa gifty-holiday foe)',
            '(act santa santa-cannon foe)\n (act delta delta-burst foe)')),
        'battle200': batch(santa), 'battle199': batch(control),
        'strip': analysis(strip, opposingAttack, { depth: 2, seed: 23 }),
        'keep': analysis(keep, opposingAttack, { depth: 2, seed: 23 }),
        'strip-battle': batch(strip), 'keep-battle': batch(keep),
        'gauge-match': analysis(ame.documents, full, {depth: 3, seed: 35}),
        'gauge-other': analysis(prefix, [...bracketing, goal('red already moved', occurs(skill('red')))], {depth: 3, seed: 35}),
        'gauge-boundary-missing': analysis(prefix, full, {depth: 2, seed: 35}),
        'gauge-budget': analysis(ame.documents, full, {depth: 3, seed: 35, budget:{maxNodes:1}}),
        'gauge-speed': speed, 'freeze-exact': freeze,
        'freeze-budget': {...freeze, budget:{...freeze.budget, maxSplits: 0}}
    };
}

const selected = result => result.events.filter(row => row.kind === 'skill_used')
    .map(row => row.data.action).filter(action => action.actionKind === 'Selected');
const unit = (result, id) => result.state.units.find(row => row.id === id);
function santaDamage(events) {
    assert(!events.some(row => row.kind === 'unquantified_attack_hit'));
    return events.filter(row => row.kind === 'damage_resolved' && row.data.context.actorId === 'santa'
        && row.data.context.targetId === 'foe').reduce((sum, event) => {
        assert(Number.isSafeInteger(event.data.hpLost));
        return sum + event.data.hpLost;
    }, 0);
}

export async function verifyObservationCases(runtime, requests) {
    const results = {};
    for (const [name, request] of Object.entries(requests)) {
        const response = await runtime(request);
        assert(response.ok, name + ': ' + JSON.stringify(response.error));
        results[name] = response.data;
    }
    const stats = name => results[name].statistics;
    assert.equal(stats('ap200').successPaths, 1);
    assert.equal(stats('ap199').failurePaths, 1);
    const saved = JSON.parse(JSON.stringify({ request: requests.ap199, result: results.ap199 }));
    const replayed = await runtime(saved.request);
    assert.deepEqual(replayed.data, saved.result);
    assert.equal(saved.result.counterexamples[0].replay.seed, '77');
    assert.deepEqual(['battle200', 'battle199', 'growth4'].map(name => selected(results[name])
        .filter(action => action.actorId === 'santa' && action.skillId === 'gifty-holiday').length), [2, 1, 1]);
    assert.equal(unit(results.growth4, 'santa').actionPoints, 200);
    const damage = Object.fromEntries(['battle200', 'battle199', 'growth4'].map(name => [name, santaDamage(results[name].events)]));
    assert(damage.battle200 > damage.battle199);
    // This event JSON is a fixture for a future scoped metric, not a second engine.
    const betweenUltimates = battle => {
        const events = results[battle].events;
        const anchors = events.flatMap((event, index) => event.kind === 'skill_used' &&
            event.data.action.actorId === 'santa' && event.data.action.skillId === 'gifty-holiday' &&
            event.data.action.actionKind === 'Selected' ? [index] : []);
        return anchors.length === 2 ? events.slice(anchors[0] + 1, anchors[1]) : undefined;
    };
    const window = betweenUltimates('battle200');
    assert(window);
    const windowDamage = santaDamage(window);
    assert.equal(windowDamage, 465 + 369 + 600); // First S3, B3 S1, gift settlement. No Delta or second S3.
    assert.equal(betweenUltimates('battle199'), undefined);
    assert(window.some(row => row.kind === 'damage_resolved' && row.data.context.actorId === 'delta'));
    for (const name of Object.keys(damage)) {
        const result = results[name];
        assert(!result.events.some(row => (row.kind === 'healed' || row.kind === 'revived') && row.data.targetId === 'foe'));
        const foeDamage = result.events.filter(row => row.kind === 'damage_resolved' && row.data.context.targetId === 'foe')
            .reduce((sum, row) => sum + row.data.hpLost, 0);
        assert.equal(foeDamage, 20_000 - unit(result, 'foe').hp);
        assert(foeDamage >= damage[name]);
    }
    assert.equal(stats('strip').successPaths, 1);
    assert.equal(stats('keep').failurePaths, 1);
    const opponentHp = ['strip-battle', 'keep-battle'].map(name => unit(results[name], 'ame').hp);
    assert.deepEqual(opponentHp, [0, 1]);
    assert.equal(stats('gauge-match').successPaths, 1);
    assert(stats('gauge-other').failurePaths > 0);
    assert.equal(stats('gauge-other').successPaths, 0);
    assert.equal(stats('gauge-other').failurePaths, stats('gauge-other').completedPaths);
    assert.equal(stats('gauge-other').complete, true);
    assert.equal(stats('gauge-boundary-missing').indeterminatePaths, 1);
    assert.equal(results['gauge-boundary-missing'].counterexamples[0].conditions.at(-1).verdict, 'Unknown');
    assert.equal(stats('gauge-budget').complete, false);
    assert.equal(stats('gauge-budget').failurePaths, 0);
    assert.equal(results['gauge-budget'].counterexamples[0].reason, 'limit_reached');
    assert.equal(results['gauge-speed'].complete, true);
    assert.equal(results['gauge-speed'].candidates.filter(row => row.verdict === 'success').length, 8);
    assert.deepEqual(stats('freeze-exact').successLowerBound, rational(4, 5));
    assert.deepEqual(stats('freeze-exact').successUpperBound, rational(4, 5));
    assert.deepEqual(stats('freeze-budget').unexplored, rational(1));
    assert.deepEqual(stats('freeze-budget').successLowerBound, rational(0));
    assert.deepEqual(stats('freeze-budget').successUpperBound, rational(1));
    return { damage, windowDamage, santaS3: [2, 1, 1], replaySeed: '77', opponentHp,
        gauge: { matched: 1, incompatible: stats('gauge-other').failurePaths, unobserved: 1, budgetLimited: true, speedGrid: '8/9' },
        freeze: { exact: '4/5', budgetRange: '[0,1]' } };
}

async function verifyBrowser(native, location) {
    const { chromium } = await import('playwright');
    const { createServer } = await import('vite');
    const { browserHost } = await import('./execution-hosts.mjs');
    const { verifyRunComparison } = await import('./verify-run-comparison.mjs');
    const { verifyWorkspace } = await import('./verify-workspace.mjs');
    const { verifyCombatContributions } = await import('./verify-combat-contributions.mjs');
    const web = fileURLToPath(new URL('../', import.meta.url));
    const host = location === 'server' ? await browserHost(web, true)
        : await createServer({ root: web, server: {host:'127.0.0.1', port:0, hmr:false, watch:null} });
    let browser;
    try {
        await host.listen();
        browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH });
        const url = host.resolvedUrls.local[0];
        await verifyRunComparison(browser, url, native, undefined, location);
        console.log(`Chromium (${location}): recorded and batch run comparison, settled damage, and goal replay.`);
        if (location === 'wasm') {
            await verifyWorkspace(browser, url, native);
            await verifyCombatContributions(browser, url, native);
            console.log('Chromium/WASM: Builder, goal and batch save/rerun, comparison restore, kifu and contribution checks.');
        }
    } finally {
        try { await browser?.close(); }
        finally { await host.close(); }
    }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
    const requests = await observationRequests();
    if (process.argv[2] === '--request') {
        assert(Object.hasOwn(requests, process.argv[3]), 'Unknown case');
        console.log(JSON.stringify(requests[process.argv[3]]));
    } else {
        assert([undefined, '--browser', '--browser-native'].includes(process.argv[2]), 'Use --browser, --browser-native or --request CASE');
        const native = nativeRuntime();
        try {
            console.log(JSON.stringify(await verifyObservationCases(native.request, requests), null, 2));
            if (process.argv[2]) await verifyBrowser(native.request, process.argv[2] === '--browser-native' ? 'server' : 'wasm');
        } finally { native.close(); }
    }
}
