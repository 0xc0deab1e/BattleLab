import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync, renameSync } from 'node:fs';
import { arch, cpus, release, tmpdir } from 'node:os';
import { performance } from 'node:perf_hooks';

import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { DatabaseSync } from 'node:sqlite';
import { nativeRuntime } from '../web/scripts/native-runtime.mjs';
import { jointExample } from '../web/scripts/verify-joint.mjs';
import { opponentExample } from '../web/scripts/verify-opponents.mjs';

const repo = fileURLToPath(new URL('../', import.meta.url));
const sha = value => createHash('sha256').update(value).digest('hex');
const fixture = relative => readFileSync(join(repo, relative), 'utf8');
const json = JSON.stringify;
const milliseconds = () => performance.now();

// Conservative identity: preserve request member/array order and embedded source bytes.
// Do not normalize DSL, IDs, numerals, or "equivalent" policies.
const identify = (context, request) => {
    const key = json([context, request]);
    return { key, digest: sha(key) };
};
const packageResult = (key, data) => {
    const body = json(data);
    return json({ key, body, signature: sha(body) });
};
const unpack = (key, raw) => {
    if (raw == null) return undefined;
    try {
        const entry = JSON.parse(raw);
        if (entry.key !== key || typeof entry.body !== 'string' || entry.signature !== sha(entry.body)) return undefined;
        return JSON.parse(entry.body);
    } catch {
        return undefined;
    }
};

function backend(kind, folder) {
    if (kind === 'memory') {
        const records = new Map();
        return { read: id => records.get(id), write: (id, record) => records.set(id, record),
            size: () => [...records.values()].reduce((n, row) => n + Buffer.byteLength(row), 0),
            close() {} };
    }
    if (kind === 'file') {
        const path = id => join(folder, id);
        return {
            read(id) {
                try { return readFileSync(path(id), 'utf8'); }
                catch (e) { if (e.code !== 'ENOENT') throw e; return undefined; }
            },
            write(id, record) {
                writeFileSync(path(id) + '.tmp', record);
                renameSync(path(id) + '.tmp', path(id));
            },
            size: () => readdirSync(folder).filter(name => /^[a-f0-9]{64}$/.test(name))
                .reduce((n, name) => n + statSync(path(name)).size, 0),
            close() {},
        };
    }
    const path = join(folder, 'results.sqlite');
    const db = new DatabaseSync(path);
    db.exec('CREATE TABLE IF NOT EXISTS results(id TEXT PRIMARY KEY, record TEXT NOT NULL)');
    const get = db.prepare('SELECT record FROM results WHERE id=?');
    const put = db.prepare('INSERT OR REPLACE INTO results VALUES (?,?)');
    return { read: id => get.get(id)?.record, write: (id, record) => put.run(id, record),
        size: () => statSync(path).size, close: () => db.close() };
}

// Advisory classification, tested for the explicit counterexamples below. Store the
// exact request's complete response, not an inference that every branch was resolved.
function coverage(data) {
    const flags = new Set();
    const visit = value => {
        if (value == null || typeof value !== 'object') return;
        if (value.complete === false || value.budgetExhausted === true || value.untested?.length > 0)
            flags.add('partial');
        if (typeof value.unexplored === 'object' && value.unexplored?.numerator &&
            value.unexplored.numerator !== '0') flags.add('partial');
        if (['indeterminate', 'unknown', 'unconfirmed', 'unevaluable'].includes(value.kind) ||
            ['indeterminate', 'unknown', 'unconfirmed', 'unevaluable'].includes(value.verdict) ||
            value.determinate === false || value.loadoutStatus === 'unconfirmed' ||
            value.kind === 'unquantified_attack_hit' || value.status === 'indeterminate' ||
            Number(value.indeterminate?.numerator) > 0) flags.add('uncertain');
        if (value.kind === 'error' || value.status === 'error' || Number(value.error?.numerator) > 0 || value.ok === false || value.verdict === 'error') flags.add('error');
        for (const child of Object.values(value)) visit(child);
    };
    visit(data);
    return [...flags].sort();
}

async function setup(runtime) {
    const ping = await runtime.request({ op: 'ping' });
    assert(ping.ok);
    const bin = join(repo, 'src/BattleLab.Console/bin/Release/net11.0');
    const files = readdirSync(bin).filter(n => n.endsWith('.dll') || n.endsWith('.json')).sort();
    const dotnet = process.env.BATTLELAB_DOTNET ?? 'dotnet';
    const context = { schema: 'db05-experiment-v1', tenant: 'synthetic-a',
        engine: ping.data.engine, sdk: execFileSync(dotnet, ['--version'], { encoding: 'utf8' }).trim(),
        binaries: sha(json(files.map(name => [name, sha(readFileSync(join(bin, name)))]))) };
    const coin = fixture('examples/analysis/seed-coin.battle').replace(/\(seed \d+\)/, '(seed 0)');
    assert(coin.includes('(seed 0)'));
    const batch = seed => ({ op: 'batch', documents: [{ file: 'seed-coin.battle',
        source: coin.replace('(seed 0)', `(seed ${seed})`).trimEnd().replace(/\)$/, ' (act a toss))') }] });
    const gear = JSON.parse(fixture('examples/analysis/gear-request.json'));
    const party = JSON.parse(fixture('examples/analysis/party-request.json'));
    const joint = await jointExample();
    const opponent = structuredClone(opponentExample);
    const heavy = structuredClone(opponent);
    heavy.mode = 'seed';
    heavy.seeds = Array.from({ length: 48 }, (_, i) => String(i));
    const changedGear = structuredClone(gear);
    changedGear.slots[0].candidates.pop();
    const partialJoint = { ...joint, budget: { ...joint.budget, maxCombinations: 1 } };
    const alternate = structuredClone(opponent);
    alternate.policies[0].actors[0].choices[0].skillId = 'safe';
    const changedSource = structuredClone(opponent);
    changedSource.documents[0].source = changedSource.documents[0].source.replace('(damage 70)', '(damage 71)');
    const unquantified = { op: 'batch', documents: [{ file: 'unquantified.battle', source: `
        (unit a (stats (speed 100) (max_hp 100)) (skill hit (input_targets enemies 1)
          (effect touch (targets chosen (attack_contact)))))
        (unit b (stats (speed 10) (max_hp 100)) (skill wait (input_targets none)))
        (scenario (seed 0) (max_turns 1) (fighter a a blue (gauge 100)) (fighter b b red)
          (act a hit b))` }] };
    return { context, requests: { batch: batch(0), gear, party, joint, opponent, heavy, changedGear,
        partialJoint, alternate, changedSource, unquantified, ...Object.fromEntries(Array.from({ length: 9 },
            (_, i) => [`seed${i + 1}`, batch(i + 1)])) } };
}

async function call(runtime, request) {
    const reply = await runtime.request(request);
    assert(reply.ok, json(reply.error));
    return reply.data; // Timings belong to THIS invocation, not a reusable result.
}
function sqliteVersion() {
    const db = new DatabaseSync(':memory:');
    try { return db.prepare('SELECT sqlite_version() AS version').get().version; }
    finally { db.close(); }
}

const fields = ['keyMs', 'readMs', 'decodeMs', 'runtimeMs', 'encodeMs', 'writeMs', 'totalMs'];

async function run(runtime, store, context, schedule, requests, expected) {
    const samples = [];
    for (const name of schedule) {
        const start = milliseconds(), t = {};
        let elapsed = start;
        const lap = label => { const now = milliseconds(); t[label] = now - elapsed; elapsed = now; };
        let data, hit = false;
        if (store) {
            const { key, digest } = identify(context, requests[name]);
            lap('keyMs');
            const raw = store.read(digest);
            lap('readMs');
            data = unpack(key, raw);
            lap('decodeMs');
            hit = data !== undefined;
            if (!hit) {
                data = await call(runtime, requests[name]);
                lap('runtimeMs');
                const record = packageResult(key, data);
                lap('encodeMs');
                store.write(digest, record);
                lap('writeMs');
            }
        } else {
            data = await call(runtime, requests[name]);
            lap('runtimeMs');
        }
        t.totalMs = milliseconds() - start;
        // Compare entire semantic result unconditionally, outside the timed path.
        assert.deepEqual(data, expected[name], `Mismatched result for ${name}`);
        samples.push({ name, hit, ...Object.fromEntries(fields.map(field => [field, t[field] ?? 0])) });
    }
    return samples;
}

async function audit(runtime, context, requests, expected) {
    const base = identify(context, requests.opponent);
    const serialized = packageResult(base.key, expected.opponent);
    const assertMiss = (other, raw = serialized) => assert.equal(unpack(other.key, raw), undefined);
    for (const key of ['alternate', 'changedSource', 'heavy']) {
        assertMiss(identify(context, requests[key]));
        assert.notDeepEqual(expected[key], expected.opponent);
    }
    assertMiss(identify({ ...context, engine: 'different-build' }, requests.opponent));
    assertMiss(identify({ ...context, tenant: 'synthetic-b' }, requests.opponent));
    assertMiss(identify({ ...context, schema: 'different-result-contract' }, requests.opponent));
    const partial = identify(context, requests.partialJoint), full = identify(context, requests.joint);
    assertMiss(full, packageResult(partial.key, expected.partialJoint));
    assert(expected.partialJoint.untested.length > 0);
    assertMiss(identify(context, requests.changedGear), packageResult(
        identify(context, requests.gear).key, expected.gear));
    assert(expected.gear.candidates.length > expected.changedGear.candidates.length);
    const gearRows = new Map(expected.gear.candidates.map(row => [json(row.assignment), row]));
    const sharedGearRows = expected.changedGear.candidates.filter(row => gearRows.has(json(row.assignment)));
    assert(sharedGearRows.length > 0);
    for (const row of sharedGearRows) assert.deepEqual(row, gearRows.get(json(row.assignment)));
    const jointRows = new Map(expected.joint.candidates.map(row => [row.index, row]));
    for (const row of expected.partialJoint.candidates) assert.deepEqual(row, jointRows.get(row.index));
    assert(coverage(expected.partialJoint).includes('partial'));
    assert.equal(expected.joint.untested.length, 0);
    assert.deepEqual(coverage(expected.party), []);
    assert(coverage(expected.joint).includes('uncertain'));
    assert.deepEqual(coverage(expected.unquantified), ['uncertain']);
    assert.equal(expected.unquantified.damageCoverage.totalHpLost, null);
    assert.deepEqual(expected.batch.outcome, expected.unquantified.outcome);
    assert.notDeepEqual(expected.batch.events, expected.unquantified.events);
    assertMiss(identify(context, requests.batch), packageResult(
        identify(context, requests.unquantified).key, expected.unquantified));
    const damaged = JSON.parse(serialized);
    damaged.body += ' ';
    assertMiss(base, json(damaged));
    assertMiss(base, serialized.slice(0, -2));
    // Forced collision at the index: a matching digest alone cannot authorize reuse.
    assertMiss({ ...identify(context, requests.alternate), digest: base.digest });
    const reversed = Object.fromEntries(Object.entries(requests.opponent).reverse());
    const reversedKey = identify(context, reversed);
    assertMiss(reversedKey); // Deliberate safe false miss, not unsafe normalization.
    assert.deepEqual(expected.opponent, await call(runtime, reversed));
    const invalidReply = await runtime.request({ ...requests.opponent, policies: [] });
    assert(!invalidReply.ok);
    return { cases: ['changed policy/source/mode+seeds', 'engine/tenant/schema changes', 'partial vs fuller budget',
        'unknown/unquantified and same-outcome counterexamples', 'altered/truncated payload', 'forced digest collision',
        'request order safe false miss', 'runtime error excluded', 'shared candidate evidence is not a whole response'],
        sharedGearRows: sharedGearRows.length, sharedJointRows: expected.partialJoint.candidates.length };
}

const schedule = {
    short_repeat: Array(12).fill('batch'),
    heavy_repeat: Array(12).fill('heavy'),
    mixed: ['batch', 'gear', 'party', 'joint', 'opponent', 'partialJoint', 'gear', 'changedGear',
        'alternate', 'changedSource', 'batch', 'party', 'joint', 'opponent', 'unquantified', 'unquantified'],
    low_hit: ['batch', 'seed1', 'seed2', 'seed3', 'seed4', 'seed5', 'seed6', 'seed7', 'seed8', 'seed9', 'batch'],
};

function restartCheck(kind, folder, id) {
    // The child opens the persisted backend without access to the parent Map or Runtime.
    const output = execFileSync(process.execPath, [fileURLToPath(import.meta.url), '--restore', kind, folder, id.digest],
        { encoding: 'utf8', maxBuffer: 16 * 1024 * 1024 });
    return unpack(id.key, output);
}

async function main() {
    assert.equal(process.argv.length, 3, 'Usage: node benchmarks/db05-result-reuse.mjs OUTPUT.json');
    const runtime = nativeRuntime('Release');
    try {
        const { context, requests } = await setup(runtime);
        const expected = {};
        for (const [name, request] of Object.entries(requests)) expected[name] = await call(runtime, request);
        const checks = await audit(runtime, context, requests, expected);
        const runs = {}, restarts = {}, retention = {};
        for (const [caseName, names] of Object.entries(schedule)) {
            const trials = [];
            for (let repeat = 0; repeat < 5; repeat++) {
                const methods = ['direct', 'memory', 'file', 'sqlite'];
                for (const kind of methods.slice(repeat % methods.length).concat(methods.slice(0, repeat % methods.length))) {
                    const folder = mkdtempSync(join(tmpdir(), 'battlelab-db05-'));
                    const store = kind === 'direct' ? null : backend(kind, folder);
                    try {
                        const samples = await run(runtime, store, context, names, requests, expected);
                        trials.push({ repeat, kind, bytes: store?.size() ?? 0, samples });
                    } finally { store?.close(); rmSync(folder, { recursive: true, force: true }); }
                }
            }
            runs[caseName] = trials;
        }
        for (const kind of ['file', 'sqlite']) {
            const folder = mkdtempSync(join(tmpdir(), 'battlelab-db05-'));
            try {
                const store = backend(kind, folder);
                try {
                    for (const name of ['batch', 'heavy', 'partialJoint']) {
                        const id = identify(context, requests[name]);
                        store.write(id.digest, packageResult(id.key, expected[name]));
                    }
                    retention[kind] = { retainAll: store.size() };
                } finally { store.close(); }
                for (const name of ['batch', 'heavy', 'partialJoint']) {
                    const id = identify(context, requests[name]);
                    assert.deepEqual(restartCheck(kind, folder, id), expected[name]);
                }
                restarts[kind] = 3;
                // Measure competing retention footprints in a second store (ideal compacted
                // footprint, not a claim that SQLite DELETE immediately shrinks the file).
                const cappedFolder = mkdtempSync(join(tmpdir(), 'battlelab-db05-'));
                try {
                    const capped = backend(kind, cappedFolder);
                    try {
                        const id = identify(context, requests.heavy);
                        const start = milliseconds();
                        capped.write(id.digest, packageResult(id.key, expected.heavy));
                        retention[kind].retainHeavyOnly = capped.size();
                        retention[kind].rebuildHeavyOnlyMs = milliseconds() - start;
                    } finally { capped.close(); }
                } finally { rmSync(cappedFolder, { recursive: true, force: true }); }
            } finally { rmSync(folder, { recursive: true, force: true }); }
        }
        const evidence = Object.fromEntries(Object.entries(expected).map(([name, data]) =>
            [name, { sha256: sha(json(data)), bytes: Buffer.byteLength(json(data)), flags: coverage(data) }]));
        writeFileSync(process.argv[2], json({
            environment: { node: process.version, cpu: cpus()[0].model, platform: process.platform,
                kernel: release(), arch: arch(), sqlite: sqliteVersion(), revision: execFileSync('git', ['rev-parse', 'HEAD'],
                    { cwd: repo, encoding: 'utf8' }).trim(), ...context },
            checks, evidence, restarts, retention, sampleColumns: ['request', 'hit', ...fields],
            runs: Object.fromEntries(Object.entries(runs).map(([name, trials]) => [name,
                trials.map(row => ({ ...row, samples: row.samples.map(sample =>
                    [sample.name, sample.hit, ...fields.map(field => Number(sample[field].toFixed(6)))]) }))])),
        }) + '\n');
    } finally { runtime.close(); }
}

if (process.argv[2] === '--restore') {
    const [, , , kind, folder, digest] = process.argv;
    assert(['file', 'sqlite'].includes(kind) && /^[a-f0-9]{64}$/.test(digest));
    const store = backend(kind, folder);
    try { process.stdout.write(store.read(digest) ?? ''); }
    finally { store.close(); }
} else {
    await main();
}
