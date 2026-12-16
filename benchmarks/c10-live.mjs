import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { createHash } from 'node:crypto';
import { once } from 'node:events';
import { readFile, readdir, writeFile } from 'node:fs/promises';
import { createServer } from 'node:http';
import { createInterface } from 'node:readline';
import { cpus, platform, release } from 'node:os';
import { resolve, sep } from 'node:path';
import { pathToFileURL } from 'node:url';

const playwright = process.env.BATTLELAB_PLAYWRIGHT
    ? pathToFileURL(resolve(process.env.BATTLELAB_PLAYWRIGHT))
    : new URL('../web/node_modules/playwright/index.mjs', import.meta.url);
const { chromium } = await import(playwright.href);
const tree = resolve(process.argv[2] ?? '.local/c10-live');
const destination = process.argv[3] ?? 'benchmarks/results/c10-live.json';
const wasmRoot = resolve(tree, 'src/BattleLab.Wasm/bin/Release/net11.0/publish/wwwroot');
const assembly = resolve(tree, 'src/BattleLab.Console/bin/Release/net11.0/BattleLab.Console.dll');
function host(dll) {
    const child = spawn('dotnet', [dll, '--runtime-jsonl'], { stdio: ['pipe', 'pipe', 'inherit'] });
    const answers = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
    const error = new Promise((_, reject) => child.once('error', reject));
    error.catch(() => {});
    return {
        async run(request) {
            child.stdin.write(JSON.stringify(request) + '\n');
            const line = await Promise.race([answers.next(), error]);
            assert(!line.done, 'Native host terminated.');
            return JSON.parse(line.value);
        },
        close() { child.stdin.end(); }
    };
}
const native = host(assembly);

const source = await readFile('benchmarks/fixtures/c10-storage.battle', 'utf8');
const level = [...Array(6).keys()].map(i => '(fighter reserve-' + i + ' responder red)').join(' ');
const extraStatuses = [
    ['barrier', ' (interceptor incoming 10 (shield))'],
    ['keen', ' (basic_skill_only true)'],
    ['cover', ''],
    ['guard', ' (blocks_healing true)']
];
const large = source
    .replace('(max_turns 3)', '(max_turns 4)')
    .replace('(unit tester', extraStatuses.map(([id, policy]) => '(status ' + id + ' (category buff)' + policy + ')')
        .join('\n') + '\n(status silent (category debuff) (blocks_reaction_skills true))\n(unit tester')
    .replace('(skill move', '(skill move (slot 1)')
    .replace('(each self (apply marker) (apply marker))', '(each self (damage 4) (heal 2) (apply marker) (apply marker) ' +
        extraStatuses.map(([id]) => id === 'barrier' ? '(apply barrier 1)' : '(apply ' + id + ')').join(' ') + ' (heal 2))')
    .replace('(effect next', '(effect contacts (targets enemies (attack_contact)))\n    (effect next')
    .replace('(effect dynamic', '(effect silence (targets chosen (apply silent)))\n    (effect dynamic')
    .replace('(follow_up follow chosen) (extra_turn)', '(follow_up follow chosen) (follow_up follow chosen) (extra_turn)')
    .replace('(fighter b responder red)', '(fighter b responder red) ' + level);

const doc = async file => ({ file, source: await readFile(file, 'utf8') });
const statusRoot = 'content/packs/outerplane/statuses/';
const statusNames = (await readdir(statusRoot)).filter(name => name.endsWith('.battle')).sort();
const statusDefinitions = await Promise.all(statusNames.map(name => readFile(statusRoot + name, 'utf8')));
const ame = await Promise.all([
    'content/packs/outerplane/units/mystic-sage-ame.battle',
    'content/packs/outerplane/equipment/talisman-mages-charm.battle',
    'content/packs/outerplane/rules/class-ap-gv1.11.801.battle',
    'content/packs/synthetic/units/reserve.battle',
    'examples/recipes/d5-ame-class-ap.battle'
].map(doc));
ame.unshift({ file: 'ame-statuses.battle', source: statusDefinitions.join('\n') });
const cases = [
    ['original', 32, [{ file: 'c10-storage.battle', source }]],
    ['wide-status-queue', 32, [{ file: 'c10-storage-wide.battle', source: large }]],
    ['wide-cutoff', 1, [{ file: 'c10-storage-wide.battle', source: large }]],
    ['public-ame-recipe', 16, ame]
];

const server = createServer(async (request, response) => {
    if (request.url === '/') return response.end('<!doctype html><title>BattleLab C10</title>');
    const path = resolve(wasmRoot, '.' + new URL(request.url, 'http://localhost').pathname);
    if (!path.startsWith(wasmRoot + sep)) return response.writeHead(404).end();
    try {
        response.setHeader('Content-Type', path.endsWith('.wasm') ? 'application/wasm' :
            /\.m?js$/.test(path) ? 'text/javascript' : 'application/octet-stream');
        response.end(await readFile(path));
    } catch { response.writeHead(404).end(); }
});
let browser;
try {
    server.listen(0, '127.0.0.1');
    await once(server, 'listening');
    browser = await chromium.launch();
    const page = await browser.newPage();
    await page.goto('http://127.0.0.1:' + server.address().port + '/');
    await page.evaluate(async () => {
        const { dotnet } = await import('/_framework/dotnet.js');
        const runtime = await dotnet.create();
        const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
        globalThis.runC10 = exports.BattleLab.Wasm.Exports.Handle;
    });
    const observations = [];
    const stock = host(resolve(process.env.BATTLELAB_C10_STOCK ?? 'src/BattleLab.Console/bin/Release/net11.0/BattleLab.Console.dll'));
    try {
        const documents = [{ file: 'c10-single-turn.battle', source: source.replace('(max_turns 3)', '(max_turns 1)') }];
        const original = await stock.run({ op: 'batch', documents });
        const experiment = await native.run({ op: 'research_c10', documents, splits: 8 });
        assert(original.ok, JSON.stringify(original.error));
        assert(experiment.ok, JSON.stringify(experiment.error));
        const projected = experiment.data.observation;
        assert.deepEqual(original.data.state, projected.state);
        assert.deepEqual(original.data.outcome, projected.ending);
        assert.deepEqual(original.data.events, projected.points.flatMap(point => point.events));
    } finally { stock.close(); }
    for (const [id, splits, documents] of cases) {
        const request = { op: 'research_c10', documents, splits };
        const a = await native.run(request);
        assert(a.ok, id + ': ' + JSON.stringify(a.error));
        const b = await page.evaluate(input => JSON.parse(runC10(JSON.stringify(input))), request);
        assert(b.ok, id + ': ' + JSON.stringify(b.error));
        assert.deepEqual(a.data.observation, b.data.observation, id);
        const { samples: left, ...metadata } = a.data.metadata;
        const { samples: right, ...other } = b.data.metadata;
        assert.deepEqual(metadata, other, id + ': metadata');
        assert.deepEqual(left.map(x => x.exactOperations), right.map(x => x.exactOperations), id + ': operation counts');
        const counters = a.data.observation.points.flatMap(point => point.events);
        if (id === 'wide-status-queue') {
            assert(counters.some(event => event.kind === 'shield_absorbed'));
            assert(counters.some(event => event.kind === 'healed'));
            assert(metadata.stableEvents > 100);
            assert(left.find(sample => sample.variant === 'queue').exactOperations[9] >= 100);
        }
        if (id === 'wide-cutoff') assert.notEqual(metadata.unexplored, '0/1');
        if (id === 'original') assert.notEqual(metadata.indeterminate, '0/1');
        if (id === 'public-ame-recipe') assert.equal(metadata.maxBurst, 2);
        observations.push({ id, ...metadata, signature: createHash('sha256')
            .update(JSON.stringify(a.data.observation)).digest('hex'), native: left, wasm: right });
        console.log('C10: ' + id + ' matched all live variants and hosts');
    }
    await writeFile(destination, JSON.stringify({ referenceMain: 'fd895761a561cf6999809663cab58a8521669391',
        environment: { chromium: browser.version(), node: process.version, os: platform() + ' ' + release(), cpu: cpus()[0].model },
        operationOrder: ['unit lookup', 'unit write', 'unit slots copied', 'status lookup', 'status write',
            'status slots handled', 'status eligibility', 'queue push', 'queue removal', 'queue slots copied'],
        stockBaselineSingleTurn: true, exactIterations: 2, seededIterations: 5, conversionIterations: 5,
        repeats: 5, warmup: 1, observations }, null, 2));
} finally {
    native.close();
    await browser?.close();
    server.close();
}
