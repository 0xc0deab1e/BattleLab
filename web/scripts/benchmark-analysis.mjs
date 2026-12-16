import assert from 'node:assert/strict';
import { readFile, writeFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { cpus, platform, release } from 'node:os';
import { parseArgs } from 'node:util';
import { chromium } from 'playwright';
import { createServer } from 'vite';
import { loadLibrary, withManifest } from './library-assets.mjs';
import { nativeRuntime } from './native-runtime.mjs';
import { browserHost } from './execution-hosts.mjs';
import { profilingFixtures, workSummary } from './profiling-fixtures.mjs';

const { values } = parseArgs({ options: {
    samples: { type: 'string', default: '7' }, warmup: { type: 'string', default: '2' },
    export: { type: 'string' }, extended: { type: 'boolean' }, http: { type: 'boolean' },
    profiling: { type: 'boolean' }, 'exact-profile': { type: 'boolean' }, case: { type: 'string', multiple: true },
    input: { type: 'string' }, output: { type: 'string' }
} });
const samples = Number(values.samples), warmup = Number(values.warmup);
assert(Number.isInteger(samples) && samples >= 3 && samples <= 40, 'Expected 3–40 samples');
assert(Number.isInteger(warmup) && warmup >= 1 && warmup <= 10, 'Expected 1–10 warm-ups');

const fixtures = values.input ? JSON.parse(await readFile(values.input, 'utf8')) : await withManifest(async schema => {
    const { packs, resolver, files } = await loadLibrary(schema);
    const pack = packs.find(item => item.id === 'outerplane');
    const docs = scenarioId => {
        const scenario = pack.scenarios.find(item => item.id === scenarioId);
        const defined = resolver.resolve(scenario.definitions).map(({ pack, entry }) => ({
            file: schema.documentName(pack, entry.file),
            source: files.get(schema.assetPath(pack, entry.file)).toString('utf8')
        }));
        return [...defined, {
            file: schema.documentName(pack, scenario.file),
            source: files.get(schema.assetPath(pack, scenario.file)).toString('utf8')
        }];
    };
    if (values['exact-profile']) {
        const fixtures = await profilingFixtures(docs);
        const selected = fixtures.filter(({ id }) => id.startsWith('exact-'));
        const documents = docs('d16-ame-delta-polar-loop');
        const request = {
            op: 'analyze_conditions', mode: 'exact', documents, horizon: { maxDepth: 7 },
            budget: { maxNodes: 4096, maxAttempts: 256, maxSplits: 32 },
            goals: [{ name: 'Luna AP', condition: { kind: 'compare',
                metric: { kind: 'state', field: 'ap', actorId: 'luna' }, operator: 'gte', value: 51 } }]
        };
        return [...selected, { id: 'exact-polar', request }, {
            id: 'exact-polar-capped', request: { ...request,
                budget: { ...request.budget, maxAttempts: 96, maxSplits: 8 } }
        }];
    }
    if (values.profiling) return profilingFixtures(docs);
    const goal = (actorId, skillId, minimum = 1) => ({ name: skillId, event: 'skill_used', actorId, skillId, minimum });
    const probe = (id, depth, mode, documents, goal) =>
        ({ id, request: { op: 'diagnose_analysis', mode, depth, documents, goals: [goal] } });
    return [
        probe('d16-notia', 3, 'seed', docs('d16-notia-mandala'), goal('notia', 'swift-support')),
        probe('d16-polar', 5, 'seed', docs('d16-ame-delta-polar-loop'), goal('luna', 'moonlight-heralding-dawn')),
        probe('d17-lisha', 2, 'exact', docs('lisha-attack-up-cycle'), goal('l', 'lightning-bolt', 2)),
        probe('synthetic-coin', 1, 'exact', [{ file: 'seed-coin.battle',
            source: await readFile(new URL('../../examples/analysis/seed-coin.battle', import.meta.url), 'utf8') }],
        goal('a', 'toss', 2))
    ];
});
assert(Array.isArray(fixtures) && fixtures.every(row => typeof row.id === 'string' && row.request?.op), 'Expected a fixture array');

if (values.extended) {
    for (const [id, file] of [['inverse-grid', 'inverse-request.json'], ['gear-assignment', 'gear-request.json']]) {
        const request = JSON.parse(await readFile(new URL(`../../examples/analysis/${file}`, import.meta.url), 'utf8'));
        fixtures.push({ id, request });
    }
}

const selected = values.case ? fixtures.filter(({ id }) => values.case.includes(id)) : fixtures;
if (values.case) {
    for (const id of values.case) assert(selected.some(row => row.id === id), `Unknown fixture ${id}`);
}
if (values.export) await writeFile(values.export, JSON.stringify(selected));
else await compareHosts(selected);

function summary(rows) {
    const result = {};
    for (const key of Object.keys(rows[0])) {
        const values = rows.map(row => row[key]).filter(Number.isFinite).sort((a, b) => a - b);
        if (!values.length) continue;
        const center = Math.floor(values.length / 2);
        const mean = values.reduce((sum, value) => sum + value, 0) / values.length;
        const stddev = Math.sqrt(values.reduce((sum, value) => sum + (value - mean) ** 2, 0) / (values.length - 1));
        result[key] = { min: values[0], median: values.length % 2 ? values[center] : (values[center - 1] + values[center]) / 2,
            max: values.at(-1), stddev };
    }
    return result;
}

async function compareHosts(fixtures) {
    const web = fileURLToPath(new URL('../', import.meta.url));
    const server = values.input && !values.http
        ? await createServer({ root: web, configFile: false, optimizeDeps: { noDiscovery: true, include: [] },
            server: { host: '127.0.0.1', port: 0, hmr: false, watch: null } })
        : await browserHost(web, values.http, 'Release');
    if (values.input) server.middlewares.use('/__benchmark', (_request, response) => {
        response.setHeader('Content-Type', 'text/html');
        response.end('<!doctype html><title>BattleLab runtime benchmark</title>');
    });
    const nativeStart = performance.now();
    const native = nativeRuntime('Release');
    let browser;
    try {
        assert((await native.request({ op: 'ping' })).ok);
        const nativeInitMs = performance.now() - nativeStart;
        await server.listen();
        browser = await chromium.launch();
        const page = await browser.newPage();
        await page.goto(new URL(values.input ? '/__benchmark' : '/', server.resolvedUrls.local[0]).href);
        const workerInit = await page.evaluate(async () => {
            const { BattleLabClient } = await import('/src/wasm/client.ts');
            globalThis.analysisBenchmark = new BattleLabClient();
            const result = await analysisBenchmark.initialize();
            if (!result.response.ok) throw new Error('WASM initialization failed');
            return { roundTripMs: result.roundTripMs, workerInitMs: result.workerInitMs, workerCreateMs: result.workerCreateMs };
        });
        const httpPing = values.http ? await page.evaluate(async () => {
            const { ServerExecutionClient } = await import('/src/execution/client.ts');
            globalThis.httpBenchmark = new ServerExecutionClient();
            return (await httpBenchmark.request({ op: 'ping' })).timing;
        }) : undefined;
        const results = [];
        for (const { id, request } of fixtures) {
            let expected;
            let first;
            const nativeRows = [], wasmRows = [], httpRows = [];
            for (let index = -warmup; index < samples; index++) {
                async function onNative() {
                    const start = performance.now();
                    const response = await native.request(request);
                    return { response, roundTripMs: performance.now() - start };
                }
                const onWasm = () => page.evaluate(input => analysisBenchmark.request(input), request);
                const runners = [
                    ['native', onNative], ['wasm', onWasm]
                ];
                if (values.http) runners.push(['http', () => page.evaluate(input => httpBenchmark.request(input), request)]);
                const replies = {};
                for (let j = 0; j < runners.length; j++) {
                    const [name, execute] = runners[(j + index + warmup) % runners.length];
                    replies[name] = await execute();
                }
                const { native: host, wasm: worker, http } = replies;
                const data = response => {
                    assert(response.ok, JSON.stringify(response.error));
                    const { engine, ...comparable } = response.data;
                    if (!['batch', 'analyze_turn_order'].includes(request.op)) assert(engine);
                    return comparable;
                };
                const actual = data(host.response);
                assert.deepEqual(data(worker.response), actual, id);
                if (http) assert.deepEqual(data(http.response), actual, id);
                if (expected) assert.deepEqual(actual, expected, id);
                else expected = actual;
                const nativeTiming = { roundTripMs: host.roundTripMs, runtimeMs: host.response.runtimeMs,
                    ...host.response.timings };
                const wasmTiming = { roundTripMs: worker.roundTripMs, runtimeMs: worker.response.runtimeMs,
                    ...worker.response.timings, interopMs: worker.interopMs,
                    decodeMs: worker.decodeMs, bytes: worker.bytes };
                const httpTiming = http && { ...http.timing, ...http.response.timings };
                if ((values.profiling || values['exact-profile']) && index === -warmup) {
                    first = { native: nativeTiming, wasm: wasmTiming, http: httpTiming };
                }
                if (index < 0) continue;
                nativeRows.push(nativeTiming);
                wasmRows.push(wasmTiming);
                if (httpTiming) httpRows.push(httpTiming);
            }
            const work = expected.candidates?.map(({ evidence }) => ({
                kind: evidence.kind, samples: evidence.samples?.length, attempts: evidence.attempts,
                choiceNodes: evidence.choiceNodes, splits: evidence.splits
            }));
            results.push({ id, ...(values.profiling ? workSummary(expected) : {}), first, statistics: expected.statistics, counterexamples: expected.counterexamples?.length,
                assignmentNodes: expected.assignmentNodes, work,
                native: summary(nativeRows), wasm: summary(wasmRows), http: httpRows.length ? summary(httpRows) : undefined,
                raw: values.input ? { native: nativeRows, wasm: wasmRows, http: httpRows } : undefined });
        }
        const report = JSON.stringify({ samples, warmup, browser: browser.version(),
            platform: platform(), release: release(), cpu: cpus()[0]?.model, nativeInitMs, workerInit, httpPing, results }, null, 2);
        if (values.output) await writeFile(values.output, report);
        else console.log(report);
    } finally {
        native.close();
        await browser?.close();
        await server.close();
    }
}
