import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { readFile } from 'node:fs/promises';
import { cpus, platform, release } from 'node:os';
import path from 'node:path';
import { createInterface } from 'node:readline';
import { fileURLToPath } from 'node:url';
import { brotliCompressSync, constants, gzipSync } from 'node:zlib';
import { chromium } from 'playwright';
import { createServer } from 'vite';

const web = fileURLToPath(new URL('../', import.meta.url));
const dll = fileURLToPath(new URL('../../src/BattleLab.Console/bin/Debug/net11.0/BattleLab.Console.dll', import.meta.url));
const publicDir = process.env.BATTLELAB_WEB_PUBLIC ?? path.join(web, 'public');
const fixtures = JSON.parse(await readFile(path.join(publicDir, 'fixtures.json'), 'utf8'));
const relay = fixtures['relay.battle'];
const dotnet = spawn(process.env.BATTLELAB_DOTNET ?? 'dotnet', [dll, '--runtime-jsonl'],
    { stdio: ['pipe', 'pipe', 'inherit'] });
const failures = new Promise((_, reject) => dotnet.once('error', reject));
failures.catch(() => {});
const lines = createInterface({ input: dotnet.stdout })[Symbol.asyncIterator]();
async function native(request) {
    dotnet.stdin.write(JSON.stringify(request) + '\n');
    const line = await Promise.race([lines.next(), failures]);
    assert(!line.done, 'Native host closed without a response');
    return JSON.parse(line.value);
}
const data = response => {
    assert(response.ok, JSON.stringify(response.error));
    return response.data;
};
const comparable = frame => {
    const { simulationId, decisionId, ...details } = frame;
    return details;
};
const capture = reply => ({
    roundTripMs: reply.roundTripMs, interopMs: reply.interopMs, decodeMs: reply.decodeMs,
    bytes: reply.bytes, runtimeMs: reply.response.runtimeMs, ...reply.response.timings
});
function medianMetrics(samples) {
    return Object.fromEntries(Object.keys(samples[0]).map(key => {
        const values = samples.map(s => s[key]).sort((a, b) => a - b);
        const i = Math.floor(values.length / 2);
        return [key, values.length % 2 ? values[i] : (values[i - 1] + values[i]) / 2];
    }));
}

let server;
let browser;
try {
    server = await createServer({ root: web, publicDir, server: { host: '127.0.0.1', port: 0, hmr: false, watch: null } });
    await server.listen();
    const url = server.resolvedUrls.local[0];
    browser = await chromium.launch();
    const page = await browser.newPage();
    page.on('pageerror', error => console.error('Browser page error:', error));
    const resources = new Map();
    page.on('response', response => {
        const pathname = new URL(response.url()).pathname;
        if (pathname.includes('/wasm/_framework/')) resources.set(pathname, response);
    });
    await page.goto(url);
    await page.waitForFunction(() => document.querySelector('#fixture').options.length === 8);
    assert.equal(resources.size, 0, 'WASM must not load before first request');
    const init = await page.evaluate(async () => {
        const { BattleLabClient } = await import('/src/wasm/client.ts');
        globalThis.testClient = new BattleLabClient();
        const first = testClient.initialize();
        if (first !== testClient.initialize()) throw new Error('Duplicate startup');
        return first;
    });
    assert(init.response.ok);
    const wasm = request => page.evaluate(request => testClient.request(request), request);
    console.log('Chromium WASM initialized');
    const coldAssets = [...resources.keys()];
    assert(coldAssets.some(name => name.endsWith('.wasm')), 'Browser did not load WASM');
    const first = await wasm({ op: 'batch', documents: relay });
    assert.deepEqual(data(first.response), data(await native({ op: 'batch', documents: relay })));
    const broken = { op: 'validate', documents: [{ file: '잘못된-예제.battle', source: '(scenario' }] };
    const parallel = await Promise.all([wasm({ op: 'validate', documents: relay }), wasm(broken)]);
    assert.equal(data(parallel[0].response).seed, '42');
    assert.equal(parallel[1].response.error.location.file, broken.documents[0].file);
    const normalizeError = error => ({ ...error, message: error.message.replaceAll('\r\n', '\n') });
    assert.deepEqual(normalizeError(parallel[1].response.error), normalizeError((await native(broken)).error));
    assert.notEqual(parallel[0].requestId, parallel[1].requestId);
    const outcomes = {};
    for (const [name, documents] of Object.entries(fixtures)) {
        const request = { op: 'batch', documents };
        const frame = data((await wasm(request)).response);
        assert.deepEqual(frame, data(await native(request)), name);
        assert.equal(typeof frame.state.time.numerator, 'string');
        assert.equal(typeof frame.state.time.denominator, 'string');
        assert.equal(typeof frame.state.nextStatusId, 'string');
        outcomes[name] = { outcome: frame.outcome.kind, events: frame.events.length };
    }
    console.log('Seven Native/WASM batch comparisons passed');
    const terminal = fixtures['basic-battle.battle'].map(doc =>
        ({ ...doc, source: doc.source.replace('(speed 80) (max_hp 100)', '(speed 80) (max_hp 100) (hp 1)') }));
    const finishing = { op: 'batch', documents: terminal };
    const victory = data((await wasm(finishing)).response);
    assert.deepEqual(victory, data(await native(finishing)));
    assert.deepEqual(victory.outcome, { kind: 'victory', team: 'red' });
    assert(victory.events.some(event => event.kind === 'died' && event.data.targetId === 'b'));
    const large = relay.map(doc => ({ ...doc, source: doc.source.replace('(seed 42)', '(seed 18446744073709551615)') }));
    const largeReq = { op: 'batch', documents: large };
    const largeFrame = data((await wasm(largeReq)).response);
    assert.equal(largeFrame.state.seed, '18446744073709551615');
    assert.deepEqual(largeFrame, data(await native(largeReq)));
    const preciseDocs = relay.map(doc => ({ ...doc, source: doc.source.replace('(speed 120)', '(speed 120.000000000000001)') }));
    const precise = { op: 'prepare', documents: preciseDocs };
    const preciseBrowser = data((await wasm(precise)).response);
    const preciseNative = data(await native(precise));
    assert.deepEqual(comparable(preciseBrowser), comparable(preciseNative));
    assert.deepEqual(preciseBrowser.state.units[0].baseStats.speed,
        { numerator: '120000000000000001', denominator: '1000000000000000' });
    assert.equal((await wasm({ op: 'advance', simulationId: 4 })).response.error.code, 'invalid_request');
    const unknown = { op: 'missing' };
    assert.equal((await wasm(unknown)).response.error.code, 'unknown_operation');
    assert.equal((await native(unknown)).error.code, 'unknown_operation');

    async function both(request, makeNative = request) {
        const reply = await wasm(request);
        const a = data(reply.response);
        const b = data(await native(makeNative));
        assert.deepEqual(comparable(a), comparable(b));
        return { a, b, metrics: capture(reply) };
    }
    const prepare = await both({ op: 'prepare', documents: relay });
    const advance = frames => both({ op: 'advance', simulationId: frames.a.simulationId },
        { op: 'advance', simulationId: frames.b.simulationId });
    const submit = (frames, skillId, targets) => both({ op: 'submit', decisionId: frames.a.decisionId, skillId, targets },
        { op: 'submit', decisionId: frames.b.decisionId, skillId, targets });
    const firstDecision = await advance(prepare);
    const edits = (before, after) => relay.map(doc => ({ ...doc, source: doc.source.replace(before, after) }));
    async function errorCode(request, expected, nativeRequest = request) {
        assert.equal((await wasm(request)).response.error?.code, expected);
        assert.equal((await native(nativeRequest)).error?.code, expected);
    }
    await errorCode({ op: 'batch', documents: edits('(act b mend d)', '') }, 'missing_action');
    await errorCode({ op: 'batch', documents: edits('(act a focus c)', '(act b mend d)') }, 'action_order_mismatch');
    const unknownPlan = edits('(act a focus c)', '(act a unknown c)');
    await errorCode({ op: 'batch', documents: unknownPlan }, 'unknown_skill');
    assert.equal((await wasm({ op: 'validate', documents: unknownPlan })).response.error.location.file, 'scenarios/relay.battle');
    const invalidSkill = frame => ({ op: 'submit', decisionId: frame.decisionId, skillId: 'unknown', targets: ['c'] });
    await errorCode(invalidSkill(firstDecision.a), 'unknown_skill', invalidSkill(firstDecision.b));
    await errorCode({ op: 'batch', documents: edits('(act a focus c)', '(act a focus r)') }, 'invalid_action');
    const wrong = frames => ({ op: 'submit', decisionId: frames.decisionId, skillId: 'focus', targets: ['absent'] });
    const invalid = (await wasm(wrong(firstDecision.a))).response;
    assert.equal(invalid.ok, false);
    assert.deepEqual(invalid.error, (await native(wrong(firstDecision.b))).error);
    const focus = await submit(firstDecision, 'focus', ['c']);
    const second = await advance(focus);
    const blitz = await submit(second, 'blitz', ['z']);
    const third = await advance(blitz);
    const onCooldown = frame => ({ op: 'submit', decisionId: frame.decisionId, skillId: 'blitz', targets: ['z'] });
    await errorCode(onCooldown(third.a), 'unavailable_skill', onCooldown(third.b));
    await errorCode({ op: 'batch', documents: edits('(act c reset)', '(act c blitz z)') }, 'unavailable_skill');
    const reset = await submit(third, 'reset', []);
    const hold = await submit(third, 'hold', []);
    const resetAgain = await submit(third, 'reset', []);
    assert.deepEqual(comparable(reset.a), comparable(resetAgain.a));
    assert.notDeepEqual(reset.a.state, hold.a.state);
    const cooldown = frame => frame.state.units.find(unit => unit.id === 'c').cooldowns.blitz ?? 0;
    assert.equal(cooldown(reset.a), 0);
    assert.equal(cooldown(hold.a), 1);
    await both({ op: 'inspect', id: third.a.decisionId }, { op: 'inspect', id: third.b.decisionId });
    await both({ op: 'release', id: third.a.decisionId }, { op: 'release', id: third.b.decisionId });
    assert.equal((await wasm({ op: 'inspect', id: third.a.decisionId })).response.error.code, 'unknown_handle');
    assert.equal((await native({ op: 'inspect', id: third.b.decisionId })).error.code, 'unknown_handle');

    console.log('Native/WASM decisions, branches and handle checks passed');
    const ping = capture(await wasm({ op: 'ping' }));
    const request = { op: 'batch', documents: relay };
    const warm = [];
    const warmNative = [];
    for (let i = 0; i < 10; i++) {
        warm.push(capture(await wasm(request)));
        const reply = await native(request);
        warmNative.push({ runtimeMs: reply.runtimeMs, ...reply.timings });
    }
    const fourth = await advance(reset);
    const barrage = await submit(fourth, 'barrage', []);
    const fifth = await advance(barrage);
    const mend = await submit(fifth, 'mend', ['d']);
    const final = await advance(mend);
    const batch = data(first.response);
    assert.deepEqual(final.a.state, batch.state);
    assert.deepEqual(final.a.outcome, batch.outcome);
    assert.equal(final.a.kind, batch.kind);
    assert.deepEqual([firstDecision, focus, second, blitz, third, reset, fourth, barrage, fifth, mend, final]
        .flatMap(row => row.a.events), batch.events);
    const sizes = { files: coldAssets.length, raw: 0, gzip: 0, brotli: 0 };
    for (const pathname of coldAssets) {
        const bytes = await readFile(path.join(publicDir, pathname));
        sizes.raw += bytes.length;
        sizes.gzip += gzipSync(bytes).length;
        sizes.brotli += brotliCompressSync(bytes, { params: { [constants.BROTLI_PARAM_QUALITY]: 5 } }).length;
    }
    await page.evaluate(async () => { testClient.terminate(); await testClient.initialize(); });
    assert.equal((await wasm({ op: 'inspect', id: prepare.a.simulationId })).response.error.code, 'unknown_handle');

    const retry = await browser.newPage();
    const loader = '**/wasm/_framework/dotnet.js';
    await retry.route(loader, route => route.abort());
    await retry.goto(url);
    await retry.locator('#initialize').click();
    await retry.waitForFunction(() => document.querySelector('#status').textContent === 'Worker 오류');
    assert.match(await retry.getByTestId('runtime-error').textContent(), /fetch|module/i);
    await retry.unroute(loader);
    await retry.locator('#batch').click();
    await retry.getByText('턴 한도 도달', { exact: true }).waitFor();
    await retry.close();

    console.log(JSON.stringify({
        browser: browser.version(), os: platform() + ' ' + release(), cpu: cpus()[0].model,
        outcomes, sizes, workerCreateMs: init.workerCreateMs, workerInitMs: init.workerInitMs, startupRoundTripMs: init.roundTripMs,
        ping, firstBatch: capture(first), warmBatchMedian: medianMetrics(warm), warmNativeMedian: medianMetrics(warmNative),
        prepare: prepare.metrics, firstAdvance: firstDecision.metrics,
        reset: reset.metrics, hold: hold.metrics, resetAgain: resetAgain.metrics
    }, null, 2));
} finally {
    await browser?.close();
    await server?.close();
    dotnet.kill();
}
