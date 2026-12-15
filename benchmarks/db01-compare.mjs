import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { existsSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import { cpus, platform, release } from 'node:os';
import { join, resolve } from 'node:path';
import { createRequire } from 'node:module';
import { DatabaseSync } from 'node:sqlite';
import { performance } from 'node:perf_hooks';

const [directory, ...counts] = process.argv.slice(2);
if (!directory || counts.length === 0) throw new Error('Usage: node db01-compare.mjs DIRECTORY COUNT...');
const read = file => readFileSync(join(directory, file), 'utf8').trimEnd().split(/\r?\n/);
const lines = read('battles.jsonl');
const expected = read('expected.jsonl');
const encode = JSON.stringify;
const digest = value => createHash('sha256').update(encode(value)).digest('hex');

function timed(fn) {
    const start = performance.now();
    const value = fn();
    return { value, ms: performance.now() - start, rssBytes: process.memoryUsage.rss() };
}

function record(row) {
    const events = row.frames.flatMap(frame => frame.events);
    const death = events.findIndex(event => event.kind === 'died');
    const skills = events.filter(event => event.kind === 'skill_used').map(event => event.data.action);
    const unknown = events.filter(event => event.kind === 'unquantified_attack_hit').length;
    const modeled = events.reduce((sum, event) => sum + (event.kind === 'damage_resolved' ? event.data.hpLost : 0), 0);
    return {
        id: row.id, won: Number(row.won), modeled, unknown, total: unknown === 0 ? modeled : null,
        strike: skills.filter(action => action.skillId === 'strike').length,
        probe: skills.filter(action => action.skillId === 'probe').length,
        order: skills.map(action => action.actorId).join(','), firstDeath: death,
        path: death < 0 ? null : events.slice(0, death + 1).filter(event => event.kind === 'skill_used')
            .map(event => event.data.action.actorId).join(',')
    };
}

function aggregate(rows) {
    return {
        wins: rows.reduce((sum, row) => sum + row.won, 0),
        modeled: rows.reduce((sum, row) => sum + row.modeled, 0),
        missingBattles: rows.filter(row => row.total === null).length,
        probeBattles: rows.filter(row => row.probe > 0).length,
        winsWithProbe: rows.filter(row => row.probe > 0 && row.won).length,
        reachedDeath: rows.filter(row => row.firstDeath >= 0).length,
    };
}

function save(file, value) {
    writeFileSync(file, encode(value));
    return statSync(file).size;
}

function representations(rows, stem) {
    const checkpoints = rows.map(row => row.frames.map(frame => frame.state));
    const expectedHash = digest(checkpoints);
    const snapshots = timed(() => save(stem + '-snapshots.json', checkpoints));
    const deltas = timed(() => save(stem + '-deltas.json', checkpoints.map(states => states.map((state, index) => {
        if (index % 8 === 0) return [state, []];
        const previous = states[index - 1];
        // State arrays (including units) are atomic values in this delta model.
        return [Object.fromEntries(Object.entries(state).filter(([key, value]) => encode(previous[key]) !== encode(value))),
            Object.keys(previous).filter(key => !(key in state))];
    }))));
    const restore = (name, decode) => {
        const run = timed(() => decode(JSON.parse(readFileSync(stem + '-' + name + '.json', 'utf8'))));
        assert.equal(digest(run.value), expectedHash);
        return { ms: run.ms, rssBytes: run.rssBytes };
    };
    return {
        snapshots: { bytes: snapshots.value, loadMs: snapshots.ms, restore: restore('snapshots', states => states) },
        deltas: { bytes: deltas.value, loadMs: deltas.ms, restore: restore('deltas', battles => battles.map(frames => {
            let state = {};
            return frames.map(([set, removed], index) => {
                state = index % 8 === 0 ? set : { ...state, ...set };
                for (const key of removed) delete state[key];
                return state;
            });
        })) }
    };
}

const factsSql = `
    with deaths as (
        select battle, min(seq) as firstDeath from events where kind = 'died' group by battle
    ), facts as (
        select b.id, b.won,
            coalesce(sum(e.hpLost), 0) as modeled,
            sum(case when e.kind = 'unquantified_attack_hit' then 1 else 0 end) as unknown,
            sum(case when e.skill = 'strike' then 1 else 0 end) as strike,
            sum(case when e.skill = 'probe' then 1 else 0 end) as probe,
            coalesce(group_concat(e.actor, ',' order by e.seq), '') as "order",
            coalesce(d.firstDeath, -1) as firstDeath,
            case when d.firstDeath is not null then
                coalesce(group_concat(case when e.seq <= d.firstDeath then e.actor end, ',' order by e.seq), '')
            end as path
        from battles b left join events e on e.battle = b.id left join deaths d on d.battle = b.id
        group by b.id, b.won, d.firstDeath
    )
    select *, case when unknown = 0 then modeled end as total from facts order by id
`;

writeFileSync(join(directory, 'db01-facts.sql'), factsSql);

function sqlite(rows, stem, flat, reference) {
    const file = stem + (flat ? '-flat.sqlite' : '-normalized.sqlite');
    if (existsSync(file)) throw new Error('Use a new output directory for each comparison.');
    const db = new DatabaseSync(file);
    try {
        const loaded = timed(() => {
            db.exec(`
                pragma foreign_keys = on;
                create table battles(id integer primary key, won integer not null, payload text not null);
                create table frames(battle integer references battles, frame integer, payload text not null, primary key(battle, frame));
                create table events(battle integer references battles, seq integer, frame integer, kind text not null,
                    actor text, skill text, hpLost integer, payload text not null, ${flat ? 'won integer not null,' : ''}
                    primary key(battle, seq), foreign key(battle, frame) references frames);
                begin;
            `);
            const battle = db.prepare('insert into battles values(?,?,?)');
            const frame = db.prepare('insert into frames values(?,?,?)');
            const event = db.prepare('insert into events values(' + Array(flat ? 9 : 8).fill('?').join(',') + ')');
            for (const { frames, ...row } of rows) {
                battle.run(row.id, Number(row.won), encode(row));
                let seq = 0;
                for (const [index, { events, ...payload }] of frames.entries()) {
                    frame.run(row.id, index, encode(payload));
                    for (const entry of events) {
                        const skill = entry.kind === 'skill_used' ? entry.data.action : null;
                        event.run(row.id, seq++, index, entry.kind, skill?.actorId ?? null, skill?.skillId ?? null,
                            entry.kind === 'damage_resolved' ? entry.data.hpLost : null, encode(entry),
                            ...(flat ? [Number(row.won)] : []));
                    }
                }
            }
            db.exec('create index events_by_frame on events(battle, frame, seq); commit;');
        });
        const sql = flat ? factsSql.replace('from battles b', 'from (select battle as id, max(won) as won from events group by battle) b') : factsSql;
        const query = timed(() => db.prepare(sql).all().map(row => ({ ...row })));
        for (const [index, result] of query.value.entries()) assert.deepEqual(result, reference[index]);
        assert.equal(query.value.length, reference.length);
        const restoration = timed(() => {
            const battles = db.prepare('select id,payload from battles order by id').all();
            const frames = db.prepare('select payload,frame from frames where battle=? order by frame');
            const events = db.prepare('select payload from events where battle=? and frame=? order by seq');
            return battles.map(row => ({
                ...JSON.parse(row.payload),
                frames: frames.all(row.id).map(frame => ({
                    ...JSON.parse(frame.payload), events: events.all(row.id, frame.frame).map(event => JSON.parse(event.payload))
                }))
            }));
        });
        assert.deepEqual(restoration.value, rows);
        return { bytes: statSync(file).size, loadMs: loaded.ms, queryMs: query.ms, restoreMs: restoration.ms,
            rssBytes: { load: loaded.rssBytes, query: query.rssBytes, restore: restoration.rssBytes },
            plan: db.prepare('explain query plan ' + sql).all().map(row => row.detail) };
    } finally {
        db.close();
    }
}

function columns(rows, stem, reference) {
    // Split nullable query fields into independent columns plus a JSON replay column.
    const file = stem + '-columns.json';
    const load = timed(() => {
        const facts = rows.map(record);
        return save(file, {
            replay: rows,
            fields: Object.fromEntries(Object.keys(facts[0]).map(key => [key, facts.map(row => row[key])]))
        });
    });
    const loaded = timed(() => JSON.parse(readFileSync(file, 'utf8')));
    const query = timed(() => {
        const fields = Object.entries(loaded.value.fields);
        return reference.map((_, index) => Object.fromEntries(fields.map(([key, values]) => [key, values[index]])));
    });
    assert.deepEqual(query.value, reference);
    assert.deepEqual(loaded.value.replay, rows);
    return { bytes: load.value, loadMs: load.ms, readMs: loaded.ms, queryMs: query.ms, rssBytes: loaded.rssBytes };
}

async function duckdb(rows, stem, reference) {
    const driver = process.env.DB01_DUCKDB_DRIVER;
    if (!driver) return null;
    const require = createRequire(resolve(driver, 'package.json'));
    const { DuckDBInstance } = require('@duckdb/node-api');
    const quote = value => "'" + resolve(value).replaceAll('\\', '/').replaceAll("'", "''") + "'";
    const dbPath = stem + '.duckdb';
    if (existsSync(dbPath)) throw new Error('Use a new output directory for each comparison.');
    const instance = await DuckDBInstance.create(dbPath, { threads: '1' });
    const connection = await instance.connect();
    const fetch = async sql => (await connection.runAndReadAll(sql)).getRowObjectsJS();
    const start = performance.now();
    const battleLines = [];
    const frameLines = [];
    const eventLines = [];
    for (const { frames, ...row } of rows) {
        battleLines.push(encode({ id: row.id, won: Number(row.won), payload: encode(row) }));
        let seq = 0;
        for (const [frame, { events, ...payload }] of frames.entries()) {
            frameLines.push(encode({ battle: row.id, frame, payload: encode(payload) }));
            for (const entry of events) {
                const skill = entry.kind === 'skill_used' ? entry.data.action : null;
                eventLines.push(encode({
                    battle: row.id, seq: seq++, frame, kind: entry.kind, actor: skill?.actorId ?? null,
                    skill: skill?.skillId ?? null, hpLost: entry.kind === 'damage_resolved' ? entry.data.hpLost : null,
                    payload: encode(entry)
                }));
            }
        }
    }
    const staging = {
        battles: [battleLines, "{id:'INTEGER',won:'INTEGER',payload:'VARCHAR'}"],
        frames: [frameLines, "{battle:'INTEGER',frame:'INTEGER',payload:'VARCHAR'}"],
        events: [eventLines, "{battle:'INTEGER',seq:'INTEGER',frame:'INTEGER',kind:'VARCHAR',actor:'VARCHAR',skill:'VARCHAR',hpLost:'INTEGER',payload:'VARCHAR'}"]
    };
    try {
        for (const [name, [data, columns]] of Object.entries(staging)) {
            const file = stem + '-' + name + '.jsonl';
            writeFileSync(file, data.join('\n'));
            await connection.run(`create table ${name} as select * from read_ndjson(${quote(file)}, columns=${columns})`);
        }
        await connection.run('checkpoint');
        const loadMs = performance.now() - start;
        const rssLoad = process.memoryUsage.rss();
        const parquetStart = performance.now();
        let parquetBytes = 0;
        for (const name of Object.keys(staging)) {
            const file = stem + '-' + name + '.parquet';
            await connection.run(`copy ${name} to ${quote(file)} (format parquet, compression zstd)`);
            parquetBytes += statSync(file).size;
            await connection.run(`create view pq_${name} as select * from read_parquet(${quote(file)})`);
        }
        const parquetWriteMs = performance.now() - parquetStart;

        async function measure(prefix) {
            const before = performance.now();
            const result = await fetch(factsSql.replace(/\b(battles|events)\b/g, name => prefix + name));
            const queryMs = performance.now() - before;
            assert.deepEqual(result.map(row => Object.fromEntries(Object.entries(row)
                .map(([key, value]) => [key, typeof value === 'bigint' ? Number(value) : value]))), reference);
            const restoring = performance.now();
            const restored = (await fetch(`select payload from ${prefix}battles order by id`))
                .map(row => ({ ...JSON.parse(row.payload), frames: [] }));
            for (const row of await fetch(`select * from ${prefix}frames order by battle, frame`)) {
                restored[row.battle].frames.push({ ...JSON.parse(row.payload), events: [] });
            }
            for (const row of await fetch(`select battle, frame, payload from ${prefix}events order by battle, seq`)) {
                restored[row.battle].frames[row.frame].events.push(JSON.parse(row.payload));
            }
            const restoreMs = performance.now() - restoring;
            assert.deepEqual(restored, rows);
            return { queryMs, restoreMs, rssBytes: process.memoryUsage.rss() };
        }

        const version = (await fetch('select version() as version'))[0].version;
        return {
            version,
            duckdb: { bytes: statSync(dbPath).size, loadMs, rssLoad, ...await measure('') },
            parquet: { bytes: parquetBytes, writeFromDuckdbMs: parquetWriteMs, ...await measure('pq_') }
        };
    } finally {
        connection.closeSync();
        instance.closeSync();
    }
}

for (const count of counts.map(Number)) {
    if (!Number.isSafeInteger(count) || count < 1 || count > lines.length) throw new Error('Invalid count');
    const stem = join(directory, 'db01-' + count);
    const json = timed(() => lines.slice(0, count).map(JSON.parse));
    const rows = json.value;
    const reference = expected.slice(0, count).map(JSON.parse);
    const plain = timed(() => rows.map(record));
    assert.deepEqual(plain.value, reference);
    const result = {
        battles: count, events: rows.reduce((sum, row) => sum + row.frames.flatMap(frame => frame.events).length, 0),
        engine: rows[0].engine, content: rows[0].content, aggregate: aggregate(reference),
        sourceHash: digest(rows), queryHash: digest(reference),
        json: { bytes: Buffer.byteLength(lines.slice(0, count).join('\n') + '\n'), readMs: json.ms,
            queryMs: plain.ms, rssBytes: plain.rssBytes },
        stateOnly: representations(rows, stem),
        normalized: sqlite(rows, stem, false, reference),
        eventFlat: sqlite(rows, stem, true, reference),
        columns: columns(rows, stem, reference),
        duckdb: await duckdb(rows, stem, reference),
        environment: { node: process.version, cpu: cpus()[0].model, os: platform() + ' ' + release() }
    };
    console.log(encode(result));
}
