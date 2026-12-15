import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { createServer } from 'node:http';
import { spawnSync } from 'node:child_process';
import { createReadStream } from 'node:fs';
import { readFile, stat, writeFile } from 'node:fs/promises';
import { cpus, platform, release } from 'node:os';
import { resolve, sep } from 'node:path';
import { parseArgs } from 'node:util';
import { chromium } from '../web/node_modules/playwright/index.mjs';
import { nativeRuntime } from '../web/scripts/native-runtime.mjs';

const { values, positionals } = parseArgs({ allowPositionals: true, options: {
    wasm: { type: 'boolean' }, check: { type: 'boolean' }, output: { type: 'string' }, product: { type: 'string' }
} });
const [profiles] = positionals;
assert(profiles, 'Pass the JSON exported by benchmark-analysis.mjs --profiling --export');
const warmup = 2, samples = 7;
const versions = { node: process.version, os: platform() + ' ' + release(), cpu: cpus()[0].model.trim() };
const digest = value => createHash('sha256').update(JSON.stringify(value)).digest('hex');
const imported = new Map(JSON.parse(await readFile(profiles, 'utf8')).map(row => [row.id, row.request.documents]));
const modes = ['Replay', 'Continuation', 'Frame'];
const doc = (file, source) => [{ file: file + '.battle', source }];
const make = (name, documents, settings = {}) => ({ name, input: { op: 'research_c05', documents, ...settings } });

function scaledCase(prefix, rolls) {
    const operations = Array.from({ length: prefix }, (_, i) =>
        i % 2 ? '(targets self (ap 1))' : '(targets self (cp 1))').join('\n');
    const chance = '(each self (chance 50% (ap 1) (ap 0)))';
    return doc('scale', `
      (unit lead (stats (speed 100) (max_hp 100))
        (skill cast (input_targets none) (effect work (sequence
           ${operations} ${Array(rolls).fill(chance).join('\n')}))))
      (unit dummy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
      (scenario (seed 42) (max_turns 1) (team_cp blue 0)
        (fighter a lead blue (gauge 100)) (fighter b dummy red) (act a cast))
    `);
}

const mixed = doc('mixed', `
(status mark (category debuff) (duration owner_turn_end 1))
(unit lead (stats (speed 100) (max_hp 100) (attack 20) (critical_rate 50%))
 (skill hit (input_targets enemies 1)
  (effect prefix (sequence (targets self (ap 2)) (targets self (cp 1))
     (targets chosen (wg_damage 1))))
  (effect roll (each chosen (chance 50%
     (attempt mark 50% ignore check (apply mark))
     (ap 0))))
  (effect damage (targets chosen (scaled_damage (stat actor attack) 1)))
  (effect area (targets enemies (damage 2)))
  (effect payoff (each self (chance 50% (ap 4) (ap 1)))))
 (skill wait (input_targets none)))
(unit dummy (stats (speed 120) (max_hp 26) (resilience 34)) (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 2) (team_cp blue 0)
  (fighter a lead blue (gauge 101))
  (fighter b dummy red (gauge 100) (weakness_gauge 5))
  (fighter c dummy red (weakness_gauge 5))
  (act a hit b) (act b wait) (act c wait))
`);
const reactions = doc('reaction-fallback', `
(unit lead (stats (speed 100) (max_hp 100) (attack 20) (critical_rate 50%))
 (skill hit (input_targets enemies 1)
  (effect luck (each self (chance 50% (ap 1) (ap 0))))
  (effect damage (targets chosen (scaled_damage (stat actor attack) 1)))
  (effect follow (targets self (follow_up extra chosen))))
 (skill extra (selectable false) (input_targets enemies 1)
  (effect coin (each self (chance 50% (ap 1) (ap 0)))) )
 (passive (trigger after-hit attack_hit owner unlimited (when (event_critical)) (probability 50%)
  (each (role event_target) (attempt ap_reduction skip (bonus (/ 2 3)) check (ap -1))))))
(unit dummy (stats (speed 1) (max_hp 100) (resilience 34)) (skill wait (input_targets none)))
(scenario (seed 17) (max_turns 1) (fighter a lead blue (gauge 100)) (fighter b dummy red (ap 1))
  (act a hit b))
`);
const edge = (kind, effects) => doc(kind, `
(unit lead (stats (speed 100) (max_hp 100) (attack 2) (critical_rate 50%))
 (skill hit (input_targets enemies 1) ${effects})
 (skill extra (selectable false) (input_targets enemies 1) (effect hit (targets chosen (damage 1)))))
(unit dummy (stats (speed 1) (max_hp 25)) (skill wait (input_targets none)))
(scenario (seed 17) (max_turns 1) (fighter a lead blue (gauge 100)) (fighter b dummy red)
  (act a hit b))
`);
const cancellation = edge('cancellation', `
  (effect first (targets self (invoke extra (life enemies dead))))
  (effect damage (each chosen (chance 50% (damage 30) (damage 1))))`);
const contact = edge('unquantified', `
  (effect first (each self (chance 50% (ap 1) (ap 0))))
  (effect contact (targets chosen (attack_contact roll_critical)))`);
const error = edge('error', `
  (effect gamble (each self (chance 50% (ap 1) (chance (stat actor attack) (ap 1) (ap 0)))))`);
const randomTargets = doc('random-targets', `
(unit lead (stats (speed 100) (max_hp 100))
 (skill cast (input_targets none) (effect prefix (targets self (ap 2)))
  (effect choose (targets (random enemies 2) (ap 1)))))
(unit dummy (stats (speed 1) (max_hp 25)) (skill wait (input_targets none)))
(scenario (seed 5) (max_turns 1) (fighter a lead blue (gauge 100))
  (fighter b dummy red) (fighter c dummy red) (fighter d dummy red) (act a cast))
`);
const assist = doc('assist-counter', `
(unit lead (stats (speed 150) (max_hp 100))
 (skill hit (slot 1) (input_targets enemies 1)
  (effect coin (each self (chance 50% (ap 2) (ap 0))))
  (effect contact (targets chosen (attack_contact)))
  (effect assist (targets other_allies (assist)))
  (effect extra (targets self (extra_turn))))
 (skill wait (input_targets none)))
(unit helper (stats (speed 50) (max_hp 100))
 (skill help (slot 1) (input_targets enemies 1)
  (effect hit (targets chosen (damage 2)))
  (effect gauge (targets chosen (wg_damage 2)))))
(unit target (stats (speed 80) (max_hp 100))
 (skill basic (slot 1) (input_targets enemies 1) (effect drain (targets chosen (ap -1))))
 (passive (trigger counter attack_contact enemy 1 (target owner) (counter_basic))))
(scenario (seed 7) (max_turns 2) (fighter a lead blue (gauge 100) (ap 2))
 (fighter h helper blue) (fighter b target red (weakness_gauge 12))
 (act a hit b) (act a wait))
`);
const clips = doc('multi-clip', `
(unit lead (stats (speed 150) (max_hp 100) (attack 30) (critical_rate 50%))
 (skill hit (input_targets none) (damage_policy area allow_revival)
  (effect prefix (each self (chance 50% (ap 2) (ap 0))))
  (effect clips (targets enemies (integer_damage 1000 roll (hit 500 2 reuse))))))
(unit target (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 1) (fighter a lead blue (gauge 100))
 (fighter b target red) (fighter c target red) (act a hit))
`);
const main = [
    make('no-split', scaledCase(4, 0)), make('one-split', scaledCase(4, 1)),
    make('six-splits-short-prefix', scaledCase(4, 6)), make('six-splits-long-prefix', scaledCase(48, 6)),
    make('mixed-pipeline', mixed, { goalAp: 4, depth: 2 }),
    make('multi-clip', clips), make('reaction-fallback', reactions), make('assist-counter', assist), make('kill-cancel', cancellation),
    make('unquantified', contact), make('random-targets', randomTargets),
    make('execution-error', error),
    make('event-cut', mixed, { stopAt: 'damage', depth: 2, goalAp: 4 }),
    make('split-cap', mixed, { maxSplits: 2, depth: 2 }),
    make('attempt-cap', mixed, { maxAttempts: 7, depth: 2 }),
    make('goal-only', mixed, { stopAt: 'proof', depth: 2, goalAp: 2 }),
    make('public-lisha', imported.get('exact-lisha'), { actor: 'l', depth: 2 }),
    make('public-luna-polar', imported.get('battle-7'), { actor: 'luna', depth: 7, maxAttempts: 256, maxSplits: 32 }),
    make('public-aisla-counter', imported.get('battle-counter'), { depth: 2, maxAttempts: 120, maxSplits: 16 }),
    make('public-notia-response', imported.get('battle-reaction'), { depth: 2, maxAttempts: 120, maxSplits: 16 })
];
const timed = new Set(['no-split', 'one-split', 'six-splits-short-prefix', 'six-splits-long-prefix',
    'mixed-pipeline', 'reaction-fallback', 'public-lisha', 'public-luna-polar']);

function checkResult(name, result) {
    const summary = result.summary;
    assert.deepEqual(summary.total, { numerator: '1', denominator: '1' }, name);
    const events = result.leaves.flatMap(leaf => leaf.history?.checkpoints.flatMap(point => point.events) ?? []);
    const kinds = new Set(events.map(event => event.kind));
    const count = (mode, field) => Number(result.work.find(row => row.mode === mode)[field]);
    if (name === 'mixed-pipeline') {
        for (const kind of ['action_points_changed', 'chain_points_changed', 'weakness_gauge_changed', 'hp_changed',
            'status_applied', 'status_removed', 'effect_application_checked', 'damage_resolved']) assert(kinds.has(kind), kind);
    }
    if (name === 'reaction-fallback') assert(count('Frame', 'fallbacks') > 0, 'reaction must use fallback');
    if (name === 'six-splits-long-prefix') assert(count('Replay', 'operations') > count('Frame', 'operations'));
    if (name === 'multi-clip') {
        assert(result.leaves.every(leaf => leaf.history?.checkpoints.flatMap(point => point.events)
            .filter(event => event.kind === 'damage_resolved').length === 2));
        assert(result.leaves.some(leaf => leaf.route.some(step => step.includes('clip'))));
    }
    if (name === 'random-targets') assert(result.leaves.some(leaf => leaf.route.some(step => step.includes('ChooseTarget'))));
    if (name === 'kill-cancel') assert(kinds.has('died') && kinds.has('action_cancelled'));
    if (name === 'unquantified') assert.notEqual(summary.unquantified.numerator, '0');
    if (name === 'execution-error') assert.deepEqual(summary.error, { numerator: '1', denominator: '2' });
    if (name === 'event-cut') assert(result.leaves.some(leaf => leaf.history?.end === 'EventBoundary'));
    if (name === 'split-cap' || name === 'attempt-cap') assert.notEqual(summary.unexplored.numerator, '0');
    if (name === 'goal-only') assert.notEqual(summary.stopped.numerator, '0');
    const actions = new Set(events.filter(event => event.kind === 'skill_used').map(event => event.data.action.actionKind));
    if (name === 'assist-counter') assert(actions.has('Assist') && actions.has('Counter'));
    return { kinds: [...kinds].sort(), actions: [...actions].sort() };
}

function safeData(reply) {
    assert(reply.ok, JSON.stringify(reply.error));
    return reply.data;
}

async function verify(host) {
    const cases = [];
    for (const { name, input } of main) {
        const checked = safeData(await host(input));
        assert(checked.verified);
        const coverage = checkResult(name, checked);
        const facts = { name, input: digest(input), summary: checked.summary, leafHash: digest(checked.leaves), ...coverage,
            work: checked.work.map(({ ms, allocatedBytes, ...rest }) => rest) };
        cases.push(facts);
    }
    return cases;
}

async function measure(host) {
    const timings = [];
    for (const { name, input } of main.filter(row => timed.has(row.name))) {
        const rows = Object.fromEntries(modes.map(mode => [mode, []]));
        for (let i = -warmup; i < samples; i++) {
            for (let j = 0; j < modes.length; j++) {
                const mode = modes[(j + i + warmup) % modes.length];
                const result = safeData(await host({ ...input, mode }));
                if (i >= 0) rows[mode].push(result.measurement);
            }
        }
        timings.push({ name, rows });
    }
    return timings;
}

async function browserHost() {
    const root = resolve('src/BattleLab.Wasm/bin/Release/net11.0/publish/wwwroot');
    const server = createServer(async (request, response) => {
        if (request.url === '/') {
            response.setHeader('Content-Type', 'text/html');
            response.end('<!doctype html><title>C05</title>');
            return;
        }
        const pathname = new URL(request.url, 'http://localhost').pathname;
        const file = resolve(root, '.' + pathname);
        try {
            if (!file.startsWith(root + sep) || !(await stat(file)).isFile()) throw new Error('Not a fixture asset.');
            response.setHeader('Content-Type', file.endsWith('.wasm') ? 'application/wasm'
                : /\.m?js$/.test(file) ? 'text/javascript' : 'application/octet-stream');
            createReadStream(file).on('error', () => response.destroy()).pipe(response);
        } catch {
            response.writeHead(404).end();
        }
    });
    await new Promise((ready, reject) => {
        server.once('error', reject);
        server.listen(0, '127.0.0.1', ready);
    });
    let browser;
    try {
        browser = await chromium.launch();
        versions.chromium = browser.version();
        const page = await browser.newPage();
        await page.goto('http://127.0.0.1:' + server.address().port);
        await page.evaluate(async () => {
            const { dotnet } = await import('/_framework/dotnet.js');
            const runtime = await dotnet.create();
            const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
            globalThis.researchHandle = exports.BattleLab.Wasm.Exports.Handle;
        });
        return {
            request: input => page.evaluate(input => JSON.parse(researchHandle(JSON.stringify(input))), input),
            close: async () => { await browser.close(); server.close(); }
        };
    } catch (error) {
        await browser?.close();
        server.close();
        throw error;
    }
}

const native = nativeRuntime('Release');
const result = { versions, warmup, samples };
let browser;
try {
    result.native = { verification: await verify(native.request) };
    if (values.wasm) {
        browser = await browserHost();
        result.wasm = { verification: await verify(browser.request) };
        assert.deepEqual(result.wasm.verification, result.native.verification, 'Native/WASM Exact projections and work');
    }
    const seeded = [];
    for (const { name, input } of main.filter(row =>
        ['one-split', 'reaction-fallback', 'public-luna-polar', 'public-notia-response'].includes(row.name))) {
        for (const seed of [7, 17, 42]) {
            const documents = input.documents.map(row => ({ ...row, source: row.source.replace(/\(seed \d+\)/, '(seed ' + seed + ')') }));
            seeded.push({ name, seed, request: { op: 'batch', documents } });
        }
    }
    const documents = imported.get('battle-7');
    const plan = [...documents.at(-1).source.matchAll(/\(act ([^\s)]+) ([^\s)]+)([^)]*)\)/g)]
        .map(([, actorId, skillId, text]) => ({ actorId, skillId, burstLevel: 0, targets: text.trim().split(/\s+/).filter(Boolean) }));
    assert.equal(plan.length, 7);
    const alternate = plan.map(row => row.targets[0] === 'foe' ? { ...row, targets: ['foe2'] } : row);
    const alternateDocuments = documents.map(row => ({ ...row, source: row.source.replace('(act ame repent foe)', '(act ame repent foe2)') }));
    const planRequest = { op: 'batch_plans', documents, plans: [{ actions: plan }, { actions: alternate }] };
    const controls = [...seeded.map(row => row.request), planRequest,
        { op: 'batch', documents }, { op: 'batch', documents: alternateDocuments }];
    const controlResults = [];
    for (const input of controls) {
        const reply = safeData(await native.request(input));
        controlResults.push(reply);
        if (browser) assert.deepEqual(safeData(await browser.request(input)), reply);
    }
    const [plans, basePlan, alternatePlan] = controlResults.slice(seeded.length);
    assert.deepEqual(plans.results.map(safeData), [basePlan, alternatePlan]);
    assert(Number(plans.statistics.reusedSubmissions) > 0 && Number(plans.statistics.reusedAdvances) > 0);
    result.seeds = seeded.map(({ name, seed }, index) => {
        const data = controlResults[index];
        assert.equal(data.state.seed, String(seed));
        return { name, seed, drawCount: data.state.drawCount, hash: digest(data) };
    });
    result.batchPlans = plans.statistics;
    if (values.product) {
        const requests = [...controls, main[0].input];
        const product = spawnSync(process.env.BATTLELAB_DOTNET ?? 'dotnet', [values.product, '--runtime-jsonl'], {
            input: requests.map(row => JSON.stringify(row)).join('\n') + '\n', encoding: 'utf8', maxBuffer: 32 * 1024 * 1024
        });
        assert.equal(product.status, 0, product.stderr ?? product.error);
        const replies = product.stdout.trim().split(/\r?\n/).map(JSON.parse);
        assert.equal(replies.length, requests.length);
        assert.deepEqual(replies.slice(0, -1).map(safeData), controlResults);
        assert.equal(replies.at(-1).error.code, 'unknown_operation');
        result.productControl = { compared: controlResults.length, researchOperation: replies.at(-1).error.code };
    }
    if (!values.check) {
        result.native.timing = await measure(native.request);
        if (browser) result.wasm.timing = await measure(browser.request);
    }
    if (values.output) await writeFile(values.output, JSON.stringify(result, null, 2) + '\n');
    console.log(JSON.stringify({ native: result.native.verification.length, wasm: result.wasm?.verification.length,
        seeds: result.seeds?.length, samples: values.check ? 0 : samples }));
} finally {
    await browser?.close();
    native.close();
}
