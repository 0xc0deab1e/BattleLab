import assert from 'node:assert/strict';
import { readFile, readdir, writeFile } from 'node:fs/promises';
import { createServer } from 'node:http';
import { once } from 'node:events';
import { cpus, platform, release } from 'node:os';
import { resolve, sep } from 'node:path';
import { chromium } from '../web/node_modules/playwright/index.mjs';
import { nativeRuntime } from '../web/scripts/native-runtime.mjs';

const root = resolve(process.argv[2] ?? 'src/BattleLab.Wasm/bin/Release/net11.0/publish/wwwroot');
const destination = process.argv[3] ?? 'benchmarks/results/c09-host.json';
const doc = async file => ({ file, source: await readFile(file, 'utf8') });
const statusFiles = (await readdir('content/packs/outerplane/statuses')).filter(file => file.endsWith('.battle')).sort();
const statuses = await Promise.all(statusFiles.map(file => readFile('content/packs/outerplane/statuses/' + file, 'utf8')));
const ame = [
    'content/packs/outerplane/units/mystic-sage-ame.battle', 'content/packs/outerplane/equipment/talisman-mages-charm.battle',
    'content/packs/outerplane/rules/class-ap-gv1.11.801.battle', 'content/packs/synthetic/units/reserve.battle',
    'examples/recipes/d5-ame-class-ap.battle'
];
const synthetic = await Promise.all(['benchmarks/fixtures/c09-effect-ir.battle'].map(doc));
const batch = documents => ({ op: 'research_c09', documents });
const exact = { ...batch(synthetic), mode: 'exact', horizon: { maxDepth: 1 }, goals: [{ name: 'quantified damage',
    condition: { kind: 'compare', operator: 'gte', value: 0, metric: { kind: 'damage' } } }] };
const cases = [
    ['synthetic', batch(synthetic)], ['synthetic-exact', exact],
    ['ame', batch([{ file: 'ame-statuses.battle', source: statuses.join('\n') }, ...await Promise.all(ame.map(doc))])],
    ['relay', batch(await Promise.all(['examples/content/relay.battle', 'examples/scenarios/relay.battle'].map(doc)))]
];
const server = createServer(async (request, response) => {
    if (request.url === '/') return response.end('<!doctype html><title>C09 runtime measurement</title>');
    const path = resolve(root, '.' + new URL(request.url, 'http://localhost').pathname);
    if (!path.startsWith(root + sep)) return response.writeHead(404).end();
    try {
        const data = await readFile(path);
        response.setHeader('Content-Type', path.endsWith('.wasm') ? 'application/wasm' :
            /\.m?js$/.test(path) ? 'text/javascript' : 'application/octet-stream');
        response.end(data);
    } catch { response.writeHead(404).end(); }
});
const native = nativeRuntime('Release');
let browser;
try {
    server.listen(0, '127.0.0.1');
    await once(server, 'listening');
    browser = await chromium.launch();
    const page = await browser.newPage();
    await page.goto(`http://127.0.0.1:${server.address().port}/`);
    await page.evaluate(async () => {
        const { dotnet } = await import('/_framework/dotnet.js');
        const runtime = await dotnet.create();
        const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
        globalThis.handleResearch = exports.BattleLab.Wasm.Exports.Handle;
    });
    const wasm = request => page.evaluate(input => JSON.parse(handleResearch(JSON.stringify(input))), request);
    const observations = [];
    const runners = [['native', native.request], ['wasm', wasm]];
    for (const [id, request] of cases) {
        let reference;
        const rows = [];
        for (let round = -2; round < 7; round++) {
            const passes = round % 2 === 0 ? ['baseline', 'flatten'] : ['flatten', 'baseline'];
            for (const variant of passes) for (const [host, run] of runners) {
                const result = await run({ ...request, variant });
                assert(result.ok, JSON.stringify(result.error));
                const { engine, ...observable } = result.data;
                if (observable.input) {
                    assert.equal(observable.input.variant, variant);
                    const { variant: _, ...input } = observable.input;
                    observable.input = input;
                }
                if (reference) assert.deepEqual(observable, reference, `${id} ${host} ${variant}`);
                else reference = observable;
                if (round >= 0) rows.push({ round, variant, host, ...result.timings, runtimeMs: result.runtimeMs });
            }
        }
        observations.push({ id, rows });
    }
    await writeFile(destination, JSON.stringify({ referenceMain: 'e547d2f99860e117ea41072a35a9d5e418500e12',
        environment: { node: process.version, os: platform() + ' ' + release(), cpu: cpus()[0].model, chromium: browser.version() }, observations }, null, 2));
    console.log(`C09: ${observations.length} Native/WASM comparisons passed`);
} finally {
    native.close();
    await browser?.close();
    server.close();
}
