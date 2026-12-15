import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { spawn, spawnSync } from 'node:child_process';
import { readFile } from 'node:fs/promises';
import { createInterface } from 'node:readline';
import path from 'node:path';
import { chromium } from '../web/node_modules/playwright/index.mjs';

const [fixturesFile, baselineRoot, projectionRoot, nativeFixturesFile, plansFile] = process.argv.slice(2);
const mixed = nativeFixturesFile === '--mixed';
assert(fixturesFile && baselineRoot && projectionRoot,
    'Usage: evaluation-matrix.mjs R5_FIXTURES BASELINE_ROOT SUMMARY_ROOT [NATIVE_FIXTURES | --mixed PLANS]');
const fixtures = new Map(JSON.parse(await readFile(fixturesFile, 'utf8')).map(row => [row.id, row.request]));
const repeat = (id, count) => ({ ...fixtures.get(id), seeds: Array.from({ length: count }, (_, seed) => String(seed)) });
const release = path.join('src', 'BattleLab.Console', 'bin', 'Release', 'net11.0', 'BattleLab.Console.dll');
const bundle = path.join('src', 'BattleLab.Wasm', 'bin', 'Release', 'net11.0', 'publish', 'wwwroot');
const r4 = await readFile(new URL('../examples/analysis/expectiminimax-pvp.battle', import.meta.url), 'utf8');
const d16 = fixtures.get('battle-7').documents;
const [, actorId, skillId] = d16.at(-1).source.match(/\(act ([^ ]+) ([^ )]+)/);
const cases = [
    ['inverse-8x8', repeat('speed-inverse-8', 8)], ['inverse-32x32', repeat('speed-inverse-32', 32)],
    ['gear-small-8', repeat('gear-2-slots', 8)], ['gear-large-16', repeat('gear-4-slots', 16)],
    ['party-small-8', repeat('party-2', 8)], ['party-large-16', repeat('party-8', 16)],
    ['policy-exact', {
        op: 'analyze_conditions', mode: 'exact', documents: d16, horizon: { maxDepth: 3 },
        goals: [{ name: 'opening skill', condition: { kind: 'occurs', event: {
            kind: 'skill_used', actorId, skillId, actionKind: 'selected'
        } } }]
    }],
    ['policy-prefix-control', {
        op: 'analyze_prefix', documents: [{ file: 'expectiminimax-pvp.battle', source: r4 }], prefix: 0, depth: 2
    }]
];
const arms = mixed ? [
    { label: 'mixed-baseline', root: baselineRoot, optimized: false, grouped: false },
    { label: 'mixed-prior-optimizations', root: projectionRoot, optimized: true, grouped: false },
    { label: 'mixed-all', root: projectionRoot, optimized: true, grouped: true }
] : [
    { label: 'baseline', root: baselineRoot, full: true },
    { label: 'summary-alone', root: projectionRoot, summary: true },
    { label: 'current', root: '.', full: true, summary: true, goalOnly: true }
];
const plain = (input, name) => Object.fromEntries(Object.entries(input).filter(([key]) => key !== name));
const resourceType = name => name.endsWith('.js') ? 'application/javascript'
    : name.endsWith('.json') ? 'application/json'
    : name.endsWith('.wasm') ? 'application/wasm' : 'application/octet-stream';

function native(root) {
    const proc = spawn('dotnet', [path.resolve(root, release), '--runtime-jsonl'], { stdio: ['pipe', 'pipe', 'inherit'] });
    const stream = createInterface({ input: proc.stdout })[Symbol.asyncIterator]();
    return {
        async handle(request) {
            proc.stdin.write(JSON.stringify(request) + '\n');
            const line = await stream.next();
            assert(!line.done);
            return { text: line.value, memoryBytes: null };
        },
        peak() {
            if (process.platform !== 'win32') return null;
            const result = spawnSync('powershell.exe', ['-NoProfile', '-Command',
                '(Get-Process -Id ' + proc.pid + ').PeakWorkingSet64'], { encoding: 'utf8', windowsHide: true });
            return result.status === 0 ? Number(result.stdout.trim()) || null : null;
        },
        close() { proc.kill(); }
    };
}

async function serve() {
    const server = createServer(async (request, response) => {
        const route = new URL(request.url, 'http://localhost');
        const [label, ...segments] = route.pathname.slice(1).split('/');
        const arm = arms.find(row => row.label === label);
        if (!arm) { response.writeHead(404).end(); return; }
        const file = segments.join('/');
        if (file === 'index.html') {
            response.writeHead(200, { 'Content-Type': 'text/html' }).end('<!doctype html><meta charset="UTF-8">');
            return;
        }
        if (!file.startsWith('_framework/') || segments.includes('..')) { response.writeHead(404).end(); return; }
        try {
            const bytes = await readFile(path.resolve(arm.root, bundle, file));
            response.writeHead(200, { 'Content-Type': resourceType(file) }).end(bytes);
        } catch {
            response.writeHead(404).end();
        }
    });
    await new Promise((resolve, reject) => server.listen(0, '127.0.0.1', resolve).once('error', reject));
    return server;
}

async function wasm(browser, address, arm) {
    const page = await browser.newPage();
    await page.goto(`http://127.0.0.1:${address.port}/${arm.label}/index.html`);
    await page.evaluate(async () => {
        const { dotnet } = await import('./_framework/dotnet.js');
        const runtime = await dotnet.create();
        const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
        globalThis.callBattleLab = json => {
            const text = exports.BattleLab.Wasm.Exports.Handle(json);
            const heap = runtime.Module?.HEAPU8 ?? runtime.localHeapViewU8?.();
            return { text, memoryBytes: heap?.buffer?.byteLength ?? null };
        };
    });
    return { handle: request => page.evaluate(input => callBattleLab(input), JSON.stringify(request)), close: () => page.close() };
}

function groups(row) {
    const evidence = row.evidence;
    if (evidence.kind === 'seed_summary') return row;
    if (evidence.kind !== 'seed') return row;
    const totals = new Map();
    for (const sample of evidence.samples) {
        if (!totals.has(sample.status)) totals.set(sample.status, { status: sample.status, count: 0, representativeSeed: sample.seed });
        totals.get(sample.status).count++;
    }
    return {
        ...row, evidence: {
            kind: 'seed_summary', complete: evidence.complete, sampleCount: evidence.samples.length,
            groups: [...totals.values()].sort((a, b) => a.status < b.status ? -1 : Number(a.status !== b.status)),
            unrunSeedCount: evidence.unrunSeeds.length, firstUnrunSeed: evidence.unrunSeeds[0] ?? null,
            successLowerBound: evidence.successLowerBound, successUpperBound: evidence.successUpperBound
        }
    };
}

function comparable(data) {
    const result = plain(data, 'engine');
    if (result.input) result.input = plain(plain(result.input, 'evidenceDetail'), 'conditionResult');
    if (result.candidates) result.candidates = result.candidates.map(groups);
    if (result.baseline) result.baseline = groups(result.baseline);
    if (result.kind === 'analysis_conditions') {
        const keys = ['stoppedMass', 'attempts', 'splits', 'choiceNodes', 'settledTurns', 'settledEvents'];
        result.statistics = Object.fromEntries(Object.entries(result.statistics).filter(([key]) => !keys.includes(key)));
        delete result.counterexamples; // Goal-only requests omit witnesses by contract.
    }
    return result;
}
function work(data) {
    const rows = [...(data.baseline ? [data.baseline] : []), ...(data.candidates ?? [])];
    const sampleCount = row => groups(row).evidence.sampleCount ?? 0;
    const seeds = rows.reduce((total, row) => total + sampleCount(row), 0);
    const reused = data.kind === 'gear_optimization'
        ? data.candidates.filter(row => JSON.stringify(row.assignment) === JSON.stringify(data.baseline.assignment))
            .reduce((total, row) => total + sampleCount(row), 0)
        : 0;
    return { candidates: data.candidates?.length ?? null, seeds, seedEvaluations: seeds - reused, visited: data.visited ?? null,
        paths: data.paths ?? null, attempts: data.statistics?.attempts ?? null, splits: data.statistics?.splits ?? null,
        turns: data.statistics?.settledTurns ?? null, events: data.statistics?.settledEvents ?? null,
        stoppedMass: data.statistics?.stoppedMass ?? null };
}

function requests(arm) {
    return cases.flatMap(([id, request]) => {
        if (request.op === 'analyze_conditions') return [
            ...(arm.full ? [{ id, variant: 'full', request }] : []),
            ...(arm.goalOnly ? [{ id, variant: 'goal-only', request: { ...request, conditionResult: 'goal_only' } }] : [])
        ];
        if (request.op === 'analyze_prefix') return arm.full ? [{ id, variant: 'full', request }] : [];
        return [
            ...(arm.full ? [{ id, variant: 'full', request }] : []),
            ...(arm.summary ? [{ id, variant: 'summary', request: { ...request, evidenceDetail: 'summary' } }] : [])
        ];
    });
}

function singlePlanRequests(planBatch) {
    const documents = planBatch.documents;
    const last = documents.at(-1), source = last.source.trimEnd();
    assert(source.endsWith(')'));
    return planBatch.plans.map(({ actions }) => ({
        op: 'batch', documents: [...documents.slice(0, -1), { ...last,
            source: source.slice(0, -1) + '\n' + actions.map(action => {
                const burst = action.burstLevel ? ' (burst ' + action.burstLevel + ')' : '';
                return '(act ' + action.actorId + ' ' + action.skillId + burst + ' ' + action.targets.join(' ') + ')';
            }).join('\n') + ')' }]
    }));
}

async function mixedMatrix(browser, address) {
    assert(plansFile, 'Expected generated plan requests');
    const planBatches = new Map(JSON.parse(await readFile(plansFile, 'utf8')).map(row => [row.id, row.request]));
    const byId = new Map(cases);
    const suites = [
        { id: 'small', candidateIds: ['inverse-8x8', 'gear-small-8', 'party-small-8'], planId: 'diverge-at-four' },
        { id: 'large', candidateIds: ['inverse-32x32', 'gear-large-16', 'party-large-16'], planId: 'r4-depth-six' }
    ];
    const reference = new Map();
    const output = [];
    for (const arm of arms) {
        for (const mode of ['native', 'wasm']) {
            const host = mode === 'native' ? native(arm.root) : await wasm(browser, address, arm);
            const rows = [];
            try {
                for (const suite of suites) {
                    const candidateRequests = suite.candidateIds.map(id => {
                        const request = byId.get(id);
                        return arm.optimized ? { ...request, evidenceDetail: 'summary' } : request;
                    });
                    const exact = byId.get('policy-exact');
                    const diagnostic = arm.optimized ? { ...exact, conditionResult: 'goal_only' } : exact;
                    const planBatch = planBatches.get(suite.planId);
                    assert(planBatch, suite.planId);
                    const planRequests = arm.grouped ? [planBatch] : singlePlanRequests(planBatch);
                    const samples = [];
                    for (let i = 0; i < 5; i++) {
                        const since = performance.now();
                        const results = [];
                        let runtimeMs = 0, bytes = 0, heap = 0;
                        for (const request of [...candidateRequests, diagnostic, ...planRequests]) {
                            const response = await host.handle(request);
                            const json = JSON.parse(response.text);
                            assert(json.ok, JSON.stringify(json.error));
                            results.push(json.data);
                            runtimeMs += json.runtimeMs;
                            bytes += Buffer.byteLength(response.text);
                            heap = Math.max(heap, response.memoryBytes ?? 0);
                        }
                        const elapsedMs = performance.now() - since;
                        const candidates = results.slice(0, candidateRequests.length);
                        const proof = results[candidateRequests.length];
                        const rawPlans = results.slice(candidateRequests.length + 1);
                        const shared = arm.grouped ? rawPlans[0] : null;
                        const plans = shared ? shared.results.map(row => {
                            assert(row.ok, JSON.stringify(row));
                            return row.data;
                        }) : rawPlans;
                        const facts = { candidates: candidates.map(comparable), proof: comparable(proof), plans };
                        if (!reference.has(suite.id)) reference.set(suite.id, facts);
                        else assert.deepEqual(facts, reference.get(suite.id), arm.label + '/' + mode + '/' + suite.id);
                        samples.push({
                            runtimeMs, elapsedMs, bytes, memoryBytes: heap || null, requests: results.length,
                            seedEvaluations: candidates.reduce((total, data) => total + work(data).seedEvaluations, 0),
                            policyCandidates: plans.length, planWork: shared?.statistics ?? null, proofWork: work(proof)
                        });
                    }
                    rows.push({ arm: arm.label, mode, id: suite.id, samples: samples.slice(2) });
                    process.stderr.write(arm.label + '/' + mode + '/' + suite.id + '\n');
                }
                const nativePeakWorkingSetBytes = host.peak?.() ?? null;
                output.push(...rows.map(row => ({ ...row, nativePeakWorkingSetBytes })));
            } finally { await host.close(); }
        }
    }
    return output;
}

const server = await serve();
let browser;
const expected = new Map();
const records = [];
try {
    browser = await chromium.launch();
    if (mixed) {
        const results = await mixedMatrix(browser, server.address());
        console.log(JSON.stringify({ platform: process.platform, node: process.version, chromium: browser.version(), records: results }, null, 2));
    } else {
        for (const arm of arms) {
            for (const mode of ['native', 'wasm']) {
                const host = mode === 'native' ? native(arm.root) : await wasm(browser, server.address(), arm);
                try {
                    for (const batch of requests(arm)) {
                        const samples = [];
                        for (let i = 0; i < 5; i++) {
                            const start = performance.now();
                            const { text, memoryBytes } = await host.handle(batch.request);
                            const json = JSON.parse(text);
                            const elapsed = performance.now() - start;
                            assert(json.ok, `${batch.id}: ${JSON.stringify(json.error)}`);
                            const common = comparable(json.data);
                            if (!expected.has(batch.id)) expected.set(batch.id, common);
                            else assert.deepEqual(common, expected.get(batch.id), `${arm.label}/${mode}/${batch.id}`);
                            samples.push({ roundTripMs: elapsed, runtimeMs: json.runtimeMs, analysisMs: json.timings.analysisMs ?? null,
                                bytes: Buffer.byteLength(text), memoryBytes, work: work(json.data) });
                        }
                        records.push({ arm: arm.label, mode, id: batch.id, variant: batch.variant, samples: samples.slice(2) });
                        process.stderr.write(`${arm.label}/${mode}/${batch.id}/${batch.variant}\n`);
                    }
                } finally { await host.close(); }
            }
        }
        if (nativeFixturesFile) {
            const { writeFile } = await import('node:fs/promises');
            for (const arm of arms) {
                const file = arm.label === 'current' ? nativeFixturesFile : nativeFixturesFile + '.' + arm.label + '.json';
                await writeFile(file, JSON.stringify(requests(arm).map(row => ({
                    id: row.id + '-' + row.variant, request: row.request
                }))));
            }
        }
        console.log(JSON.stringify({ platform: process.platform, node: process.version,
            chromium: browser.version(), wasmMemory: 'linear heap capacity', records }, null, 2));
    }
} finally {
    await browser?.close();
    await new Promise(resolve => server.close(resolve));
}
