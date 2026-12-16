import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { once } from 'node:events';
import { readFile, writeFile } from 'node:fs/promises';
import { createServer } from 'node:http';
import { cpus, platform, release } from 'node:os';
import { resolve, sep } from 'node:path';
import { chromium } from '../web/node_modules/playwright/index.mjs';

const nativeDll = resolve('benchmarks/c22-host/native/bin/Release/net11.0/C22Native.dll');
const browserRoot = resolve('benchmarks/c22-host/browser/bin/Release/net11.0/publish/wwwroot');
const profiles = ['non-tail', 'tail', 'fold', 'composition', 'computation-expression', 'loop'];
const depths = [512, 4096, 32768, 100000];
const overflow = /stack overflow|maximum call stack|stack exhausted/i;
const timeoutMs = 45_000;
const destination = process.argv.find((value, i) => i > 1 && !value.startsWith('--')) ?? 'benchmarks/results/c22-host.json';

function native(args) {
    const child = spawnSync('dotnet', [nativeDll, ...args], { encoding: 'utf8', timeout: timeoutMs, maxBuffer: 16 << 20 });
    if (child.status === 0) return { status: 'complete', result: JSON.parse(child.stdout.trim()) };
    const report = String(child.error ?? '') + '\n' + child.stderr;
    if (overflow.test(report)) return { status: 'stack-overflow', evidence: report.trim().slice(0, 280) };
    throw new Error('Native exit ' + child.status + ' for ' + args.slice(0, 2) + ': ' + report.slice(0, 3000));
}

const server = createServer(async (request, response) => {
    if (request.url === '/') return response.end('<!doctype html><title>BattleLab C22</title>');
    const path = resolve(browserRoot, '.' + new URL(request.url, 'http://localhost').pathname);
    if (!path.startsWith(browserRoot + sep)) return response.writeHead(404).end();
    try {
        response.setHeader('Content-Type', path.endsWith('.wasm') ? 'application/wasm' :
            /\.m?js$/.test(path) ? 'text/javascript' : 'application/octet-stream');
        response.end(await readFile(path));
    } catch { response.writeHead(404).end(); }
});

function deadline(work) {
    let timer;
    const timeout = new Promise((_, reject) => {
        timer = setTimeout(() => reject(new Error('Browser probe timed out.')), timeoutMs);
    });
    return Promise.race([work, timeout]).finally(() => clearTimeout(timer));
}

async function browserProbe(browser, args) {
    const page = await browser.newPage();
    const errors = [];
    page.on('console', message => { if (message.type() === 'error') errors.push(message.text()); });
    page.on('pageerror', error => errors.push(String(error)));
    try {
        await page.goto('http://127.0.0.1:' + server.address().port + '/');
        const result = await deadline(page.evaluate(async parameters => {
            const { dotnet } = await import('/_framework/dotnet.js');
            const runtime = await dotnet.create();
            const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
            return JSON.parse(exports.Program.Run(...parameters));
        }, args));
        return { status: 'complete', result };
    } catch (error) {
        const evidence = [String(error), ...errors].join('\n');
        const hit = evidence.split('\n').find(line => overflow.test(line));
        if (hit) return { status: 'stack-overflow', evidence: hit.slice(0, 280) };
        throw new Error('Browser failure for ' + args.slice(0, 2) + ': ' + evidence.slice(0, 3000));
    } finally { await page.close(); }
}

const document = async file => ({ File: file, Source: await readFile(file, 'utf8') });
const relay = await Promise.all(['examples/content/relay.battle', 'examples/scenarios/relay.battle'].map(document));
const contact = [await document('benchmarks/fixtures/c09-effect-ir.battle')];
let browser;
try {
    server.listen(0, '127.0.0.1');
    await once(server, 'listening');
    browser = await chromium.launch();
    const browserVersion = browser.version();
    const battlesOnly = process.argv.includes('--battles-only');
    const cases = battlesOnly ? JSON.parse(await readFile(destination, 'utf8')).depths : [];
    const failed = new Set();
    for (const variant of battlesOnly ? [] : profiles) for (const depth of depths) {
        const args = ['depth', variant, String(depth)];
        const row = { variant, depth };
        for (const [host, run] of [['native', native], ['wasm', input => browserProbe(browser, input)]]) {
            const key = variant + '/' + host;
            row[host] = failed.has(key) ? { status: 'beyond-first-failure' } : await run(args);
            if (row[host].status === 'stack-overflow') failed.add(key);
        }
        cases.push(row);
    }
    const battles = [];
    for (const [name, documents] of [['relay', relay], ['unquantified', contact], ['missing-action', relay]]) {
        const args = ['battle', name, JSON.stringify(documents)];
        const { result: left } = native(args);
        const { result: right } = await browserProbe(browser, args);
        assert.deepEqual(left.observation, right.observation, name + ': host mismatch');
        const { observation, ...nativeData } = left;
        const { observation: _, ...wasmData } = right;
        battles.push({ name, eventCount: observation.events.length, ending: observation.ending,
            signature: createHash('sha256').update(JSON.stringify(observation)).digest('hex'),
            native: nativeData, wasm: wasmData });
    }
    const result = { referenceMain: 'fd895761a561cf6999809663cab58a8521669391',
        environment: { chromium: browserVersion, node: process.version, os: platform() + ' ' + release(), cpu: cpus()[0].model },
        depths: cases, battles };
    await writeFile(destination, JSON.stringify(result, null, 2));
    console.log('C22: isolated ' + cases.length + ' depth pairs and confirmed ' + battles.length + ' battle observations');
} finally {
    await browser?.close();
    server.close();
}
