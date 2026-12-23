import assert from 'node:assert/strict';
import { writeFile } from 'node:fs/promises';
import { cpus, platform, release } from 'node:os';
import { performance } from 'node:perf_hooks';
import { fileURLToPath } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';
import { fixtures, request, result, value, coverage, verifyInitialGauge } from './verify-initial-gauge.mjs';

const [command = 'verify', output, repetitions = '16'] = process.argv.slice(2);
const native = nativeRuntime('Release');
let server;
let browser;
try {
    const setup = await fixtures();
    let wasm;
    if (command === 'wasm') {
        const { createServer } = await import('vite');
        const { chromium } = await import('playwright');
        const root = fileURLToPath(new URL('../', import.meta.url));
        server = await createServer({ root, server: { host: '127.0.0.1', port: 0, hmr: false, watch: null } });
        await server.listen();
        browser = await chromium.launch();
        const page = await browser.newPage();
        await page.goto(server.resolvedUrls.local[0]);
        await page.evaluate(async () => {
            const { BattleLabClient } = await import('/src/wasm/client.ts');
            globalThis.analysisClient = new BattleLabClient();
            await analysisClient.initialize();
        });
        wasm = input => page.evaluate(async input => (await analysisClient.request(input)).response, input);
    }
    const verification = await verifyInitialGauge(native.request, wasm, setup);
    console.log(`Initial AG verification passed (${wasm ? 'Native/WASM' : 'Native'})`);
    if (command === 'measure') {
        assert(output && Number.isInteger(Number(repetitions)) && Number(repetitions) > 1);
        const seeds = Array.from({ length: Number(repetitions) }, (_, i) => String(20261223 + i * 104729));
        const budgets = [
            { id: 'battles', maxSamples: 24 },
            { id: 'time', maxSamples: 1024, maxMilliseconds: 20 }
        ];
        const inputs = setup.cases.map(fixture => fixture.id === 'dense' ?
            { ...fixture, truth: verification.denseTruth } : fixture);
        const rows = [];
        const modes = ['seed', 'stratified'];
        for (const [i, seed] of seeds.entries()) {
            for (const { id: budget, ...limits } of budgets) {
                for (const fixture of inputs) {
                    // Alternate the order to reduce systematic warm-cache bias.
                    for (const mode of i % 2 === 0 ? modes : [...modes].reverse()) {
                        const start = performance.now();
                        const response = await native.request(request(fixture.input, { seed, mode, ...limits }));
                        const roundTripMs = performance.now() - start;
                        const data = result(response);
                        const trials = data.strata.flatMap(layer => layer.trials);
                        const win = value(data.mass.win);
                        const known = coverage(data.mass);
                        const discovered = fixture.rare ? trials.some(row => row.outcome === fixture.rare) : null;
                        rows.push({ fixture: fixture.id, budget, seed, mode, strategy: data.strategy, win, known,
                            error: fixture.truth !== undefined && Math.abs(known - 1) < 1e-12 ? win - fixture.truth : null,
                            discovered, samples: data.samples, nodes: trials.reduce((n, row) => n + Number(row.nodes), 0),
                            classificationAssignments: data.classificationAssignments, gridPoints: data.gridPoints,
                            firstActorCompared: data.firstActorCompared, orderMismatches: data.firstActorMismatches,
                            unquantifiedSamples: trials.filter(row => row.unquantifiedContacts > 0).length,
                            strata: data.strata.length, mass: data.mass,
                            classificationMs: data.classificationMs, samplingMs: data.samplingMs,
                            runtimeMs: response.runtimeMs, parseMs: response.timings.parseMs, roundTripMs });
                    }
                }
            }
        }
        const selections = [];
        for (const { id: budget } of budgets) {
            for (const seed of seeds) {
                for (const mode of modes) {
                    const options = rows.filter(r => r.budget === budget && r.seed === seed && r.mode === mode &&
                        ['rare-duel', 'alternative'].includes(r.fixture));
                    const [preferred, alternative] = options;
                    const selected = Math.abs(preferred.known - 1) > 1e-12 || Math.abs(alternative.known - 1) > 1e-12
                        ? null : preferred.win > alternative.win ? preferred.fixture : alternative.fixture;
                    selections.push({ budget, seed, mode, selected, correct: selected === preferred.fixture });
                }
            }
        }
        const machine = { os: platform(), release: release(), cpu: cpus()[0]?.model, node: process.version };
        const metadata = { machine, seeds, budgets, inputs: inputs.map(({ id, truth, rare }) => ({ id, truth, rare })),
            sensitivity: Object.fromEntries(Object.entries(verification.results).map(([id, row]) =>
                [id, { battles: row.sensitivity.length, unrun: row.unrunSensitivity, milliseconds: row.sensitivityMs,
                    changedOutcome: row.sensitivity.filter(p => p.changedOutcome).length }])),
            selection: 'Prefer higher complete win mass. On ties choose alternative.' };
        await writeFile(output, [JSON.stringify(metadata), ...rows.map(row => JSON.stringify(row)),
            ...selections.map(row => JSON.stringify(row))].join('\n') + '\n');
        const mean = values => values.reduce((sum, n) => sum + n, 0) / values.length;
        const summary = budgets.flatMap(({ id: budget }) => modes.map(mode => {
            const set = rows.filter(r => r.budget === budget && r.mode === mode);
            const peer = rows.filter(r => r.budget === budget && r.mode !== mode && r.error !== null);
            const paired = set.filter(r => r.error !== null && peer.some(p => p.fixture === r.fixture && p.seed === r.seed));
            return {
                budget, mode, meanSamples: mean(set.map(row => row.samples)).toFixed(1),
                meanRuntimeMs: mean(set.map(row => row.runtimeMs)).toFixed(2),
                meanClassificationMs: mean(set.map(row => row.classificationMs)).toFixed(2),
                pairedRmse: Math.sqrt(mean(paired.map(row => row.error ** 2))).toFixed(4), pairedScored: paired.length,
                completeScored: set.filter(row => row.error !== null).length,
                rareDuel: set.filter(row => row.fixture === 'rare-duel' && row.discovered).length,
                sparseAllied: set.filter(row => row.fixture === 'sparse-allied' && row.discovered).length,
                correctSelections: selections.filter(row => row.budget === budget && row.mode === mode && row.correct).length
            };
        }));
        console.table(summary);
        const entryCases = ['entry-gauge-shift', 'registered-entry-4v4'];
        console.table(entryCases.flatMap(fixture => budgets.flatMap(({ id: budget }) => modes.map(mode => {
            const set = rows.filter(row => row.fixture === fixture && row.budget === budget && row.mode === mode);
            const total = key => set.reduce((sum, row) => sum + row[key], 0);
            const errors = set.flatMap(row => row.error === null ? [] : [row.error ** 2]);
            return { fixture, budget, mode, meanSamples: mean(set.map(row => row.samples)).toFixed(1),
                meanRuntimeMs: mean(set.map(row => row.runtimeMs)).toFixed(2),
                meanClassificationMs: mean(set.map(row => row.classificationMs)).toFixed(2),
                rmse: errors.length ? Math.sqrt(mean(errors)).toFixed(4) : null, completeScored: errors.length,
                orderMismatches: `${total('orderMismatches')}/${total('firstActorCompared')}`,
                discovered: set.filter(row => row.discovered).length };
        }))));
    } else assert(['verify', 'wasm'].includes(command), 'Expected verify, wasm, or measure');
} finally {
    native.close();
    await browser?.close();
    await server?.close();
}
