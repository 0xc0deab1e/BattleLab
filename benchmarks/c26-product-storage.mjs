import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { createHash } from 'node:crypto';
import { once } from 'node:events';
import { readFile, readdir, writeFile } from 'node:fs/promises';
import { createServer } from 'node:http';
import { cpus, platform, release } from 'node:os';
import { createInterface } from 'node:readline';
import { resolve, sep } from 'node:path';
import { pathToFileURL } from 'node:url';

const trees = resolve(process.argv[2] ?? '.local/c26-product');
const output = process.argv[3] ?? 'benchmarks/results/c26-product-storage.json';
const variants = ['baseline', 'mask'];
const nativeOnly = process.argv.includes('--native-only');
const fixtures = 'examples/analysis/';
const read = path => readFile(path, 'utf8');
const json = path => read(path).then(JSON.parse);
const doc = async file => ({ file, source: await read(file) });
const statuses = 'content/packs/outerplane/statuses/';
const definitions = (await readdir(statuses)).filter(file => file.endsWith('.battle')).sort();
const ame = [
    { file: 'ame-statuses.battle', source: (await Promise.all(definitions.map(path => read(statuses + path)))).join('\n') },
    ...await Promise.all([
        'content/packs/outerplane/units/mystic-sage-ame.battle',
        'content/packs/outerplane/equipment/talisman-mages-charm.battle',
        'content/packs/outerplane/rules/class-ap-gv1.11.801.battle',
        'content/packs/synthetic/units/reserve.battle',
        'examples/recipes/d5-ame-class-ap.battle'
    ].map(doc))
];
const dense = (await read('benchmarks/fixtures/c10-storage.battle'))
    .replace('(unit tester', `
        (status barrier (category buff) (interceptor incoming 10 (shield)))
        (status keen (category buff) (basic_skill_only true))
        (status guard (category buff) (blocks_healing true))
        (status fading (category buff) (duration owner_turn_end 1))
        (status silent (category debuff) (blocks_reaction_skills true))
        (unit tester`)
    .replace('(skill move', '(skill move (slot 1)')
    .replace('(apply marker) (apply marker)', `(apply marker) (apply marker)
        (apply barrier 2) (apply keen) (apply guard) (apply fading) (damage 4) (heal 2)`)
    .replace('(effect next', `(effect silence (sequence
        (targets chosen (apply silent)) (targets chosen (attack_contact))
        (targets chosen (force_remove silent)) (targets chosen (attack_contact))))
        (effect next`)
    .replace('(fighter b responder red) (act a move b)', `
        (fighter b responder red) (fighter c responder red)
        (act a move b) (act a move b) (act a move b)`);
const documents = [{ file: 'c26-dense.battle', source: dense }];
const inverse = await json(fixtures + 'inverse-request.json');
const hpGoal = [{ name: 'damage on b', condition: { kind: 'compare', operator: 'lte', value: 80,
    metric: { kind: 'state', field: 'hp', actorId: 'b' } } }];
const exact = { op: 'analyze_conditions', mode: 'exact', documents, horizon: { maxDepth: 3 },
    budget: { maxNodes: 256, maxAttempts: 1024, maxSplits: 256 }, goals: hpGoal };
const repeat = { ...inverse, documents, mode: 'seed', seeds: ['19', '23', '33', '39', '40', '48', '51', '58'],
    horizon: { maxDepth: 3 }, budget: { maxNodes: 32, maxCombinations: 2 },
    policy: { kind: 'recorded' }, goals: hpGoal };
const actions = target => Array.from({ length: 3 }, () => ({ actorId: 'a', skillId: 'move', targets: [target] }));
const cases = [
    ['public-ame-batch', { op: 'batch', documents: ame }],
    ['dense-batch', { op: 'batch', documents }],
    ['dense-exact', exact],
    ['dense-exact-cutoff', { ...exact, budget: { ...exact.budget, maxSplits: 1 } }],
    ['dense-seed-repeat', repeat],
    ['dense-branch-replay', { op: 'batch_plans', documents, plans: ['b', 'c', 'b'].map(target => ({ actions: actions(target) })) }],
    ['party', await json(fixtures + 'party-request.json')],
    ['gear', await json(fixtures + 'gear-request.json')],
    ['stat', inverse]
];

function native(variant) {
    const assembly = resolve(trees, variant, 'src/BattleLab.Console/bin/Release/net11.0/BattleLab.Console.dll');
    const child = spawn('dotnet', [assembly, '--runtime-jsonl'], { stdio: ['pipe', 'pipe', 'inherit'] });
    const lines = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
    const failure = new Promise((_, reject) => child.once('error', reject));
    failure.catch(() => {});
    return {
        async run(request) {
            child.stdin.write(JSON.stringify(request) + '\n');
            const line = await Promise.race([lines.next(), failure]);
            assert(!line.done, variant + ' Native process exited');
            return JSON.parse(line.value);
        },
        close() { child.stdin.end(); }
    };
}

const server = createServer(async (request, response) => {
    const [, variant, ...segments] = new URL(request.url, 'http://localhost').pathname.split('/');
    if (!variants.includes(variant)) return response.writeHead(404).end();
    if (segments.length === 1 && segments[0] === '') return response.end('<!doctype html>');
    const root = resolve(trees, variant, 'src/BattleLab.Wasm/bin/Release/net11.0/publish/wwwroot');
    const path = resolve(root, ...segments);
    if (!path.startsWith(root + sep)) return response.writeHead(404).end();
    try {
        response.setHeader('Content-Type', path.endsWith('.wasm') ? 'application/wasm' :
            (/\.m?js$/.test(path) ? 'text/javascript' : 'application/octet-stream'));
        response.end(await readFile(path));
    } catch { response.writeHead(404).end(); }
});
const hosts = { native: Object.fromEntries(variants.map(variant => [variant, native(variant)])) };
let browser;
function result(sample, id) {
    assert(sample.response.ok, id + ': ' + JSON.stringify(sample.response.error));
    assert(Number(sample.allocatedBytes) > 0 && sample.ms >= 0);
    const { engine, ...stable } = sample.response.data;
    return stable;
}
function compare(expected, measured) {
    const measuredData = result(measured, 'measured');
    assert.deepEqual(measuredData, expected);
    return {
        allocatedBytes: Number(measured.allocatedBytes), ms: measured.ms,
        responseBytes: Buffer.byteLength(JSON.stringify(measured.response)),
        phases: measured.response.timings
    };
}
try {
    if (!nativeOnly) {
        const module = process.env.BATTLELAB_PLAYWRIGHT
            ? pathToFileURL(resolve(process.env.BATTLELAB_PLAYWRIGHT)).href
            : new URL('../web/node_modules/playwright/index.mjs', import.meta.url).href;
        const { chromium } = await import(module);
        server.listen(0, '127.0.0.1');
        await once(server, 'listening');
        browser = await chromium.launch();
        hosts.wasm = {};
        for (const variant of variants) {
            const page = await browser.newPage();
            await page.goto('http://127.0.0.1:' + server.address().port + '/' + variant + '/');
            await page.evaluate(async () => {
                const { dotnet } = await import('./_framework/dotnet.js');
                const runtime = await dotnet.create();
                const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
                globalThis.storageProbe = exports.BattleLab.Wasm.Exports.Handle;
            });
            hosts.wasm[variant] = { run: request => page.evaluate(input => JSON.parse(storageProbe(JSON.stringify(input))), request) };
        }
    }
    const measurements = [];
    for (const [id, request] of cases) {
        const expected = result(await hosts.native.baseline.run(request), id);
        if (id === 'dense-batch') {
            const events = new Set(expected.events.map(event => event.kind));
            for (const event of ['random_decision', 'shield_absorbed', 'status_removed', 'skill_used']) {
                assert(events.has(event), 'dense batch event ' + event);
            }
            for (const [statusId, reason] of [['silent', 'Forced'], ['fading', 'Expired'], ['barrier', 'Depleted']]) {
                assert(expected.events.some(event => event.kind === 'status_removed' &&
                    event.data.statusId === statusId && event.data.reason === reason), statusId + ': ' + reason);
            }
        }
        if (id === 'dense-exact-cutoff') assert.notEqual(expected.statistics.unexplored.numerator, '0');
        if (id === 'dense-branch-replay') {
            const [first, alternative, replay] = expected.results;
            assert(first.ok && alternative.ok && replay.ok);
            assert.deepEqual(first, replay);
            assert.notDeepEqual(first, alternative);
        }
        const samples = {};
        for (const [name, host] of Object.entries(hosts)) {
            samples[name] = Object.fromEntries(variants.map(variant => [variant, []]));
            for (const variant of variants) {
                for (let warmup = 0; warmup < 3; warmup++) compare(expected, await host[variant].run(request));
            }
            for (let index = 0; index < 7; index++) {
                for (const variant of index % 2 === 0 ? variants : [...variants].reverse()) {
                    samples[name][variant].push(compare(expected, await host[variant].run(request)));
                }
            }
        }
        const signature = createHash('sha256').update(JSON.stringify(expected)).digest('hex');
        measurements.push({ id, signature, samples });
        console.log('C26 matched product output', id);
    }
    await writeFile(output, JSON.stringify({
        source: 'main d6b27c4a3a1635ab4beed797b32bf7c39a4a06f6',
        environment: { platform: platform(), release: release(), cpu: cpus()[0]?.model, chromium: browser?.version() },
        warmups: 3, samples: 7, measurements
    }, null, 2) + '\n');
} finally {
    for (const host of Object.values(hosts.native)) host.close();
    await browser?.close();
    server.close();
}
