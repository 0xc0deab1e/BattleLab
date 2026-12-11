import assert from 'node:assert/strict';
import { mkdtemp, readFile, readdir, rm, rmdir } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { DatabaseSync } from 'node:sqlite';
import { startServer } from './http-runtime.mjs';

const temporary = await mkdtemp(path.join(tmpdir(), 'battlelab-sqlite-'));
const database = path.join(temporary, 'test.sqlite3');
const fixture = file => readFile(new URL(`../../${file}`, import.meta.url), 'utf8');
const documents = await Promise.all(['examples/content/relay.battle', 'examples/scenarios/relay.battle']
    .map(async file => ({ file, source: await fixture(file) })));
const request = { op: 'batch', documents };
const gear = JSON.parse(await fixture('examples/analysis/gear-request.json'));
const inverse = JSON.parse(await fixture('examples/analysis/inverse-request.json'));
const api = '/api/v1/resources';
const oldId = '00000000-0000-0000-0000-000000000001';
const old = new DatabaseSync(database);
old.exec(`
    CREATE TABLE artifact (
        workspace TEXT NOT NULL, id TEXT NOT NULL, kind TEXT NOT NULL, name TEXT NOT NULL, description TEXT NOT NULL,
        created_at TEXT NOT NULL, updated_at TEXT NOT NULL, version INTEGER NOT NULL,
        source_id TEXT, source_version INTEGER, body TEXT, request TEXT, result TEXT,
        PRIMARY KEY(workspace, id),
        FOREIGN KEY(workspace, source_id) REFERENCES artifact(workspace,id) ON DELETE RESTRICT
    ) STRICT;
    CREATE INDEX artifact_list ON artifact(workspace, created_at DESC, id DESC);
    CREATE INDEX artifact_source ON artifact(workspace, source_id);
    INSERT INTO artifact VALUES ('alpha','${oldId}','content','Legacy','',
        '2026-01-01T00:00:00Z','2026-01-01T00:00:00Z',1,NULL,NULL,'{}',NULL,NULL);
    PRAGMA user_version=1;
`);
old.close();

let alpha, beta;
const output = async (reply, code) => {
    assert.equal(reply.status, code, await reply.clone().text());
    return code === 204 ? null : reply.json();
};
const write = (server, suffix, method, body, etag) => server.fetch(api + suffix, {
    method,
    headers: { 'Content-Type': 'application/json', ...(etag ? { 'If-Match': etag } : {}) },
    body: body === undefined ? undefined : JSON.stringify(body)
});
const save = (server, body) => write(server, '', 'POST', body).then(reply => output(reply, 201));
const rerun = (server, id) => write(server, `/${id}/rerun`, 'POST').then(reply => output(reply, 201));
const get = (server, id) => server.fetch(`${api}/${id}`);
try {
    [alpha, beta] = await Promise.all([
        startServer({ DatabasePath: database, Workspace: 'alpha' }),
        startServer({ DatabasePath: database, Workspace: 'beta' })
    ]);
    assert.equal((await output(await get(alpha, oldId), 200)).metadata.name, 'Legacy');
    assert.equal((await get(beta, oldId)).status, 404);
    assert.equal((await output(await beta.fetch(api), 200)).items.length, 0);
    const scenario = await save(alpha, { kind: 'scenario', name: 'Relay', request });
    const id = scenario.metadata.id;
    const etag = (await get(alpha, id)).headers.get('etag');
    assert.equal(etag, '"1"');
    const [editA, editB] = await Promise.all(['Alpha', 'Beta'].map(name =>
        write(alpha, `/${id}`, 'PUT', { kind: 'scenario', name, request }, etag)));
    assert.deepEqual([editA.status, editB.status].sort(), [200, 412]);
    assert.equal((await write(alpha, `/${id}`, 'PUT', { kind: 'scenario', name: 'no tag', request })).status, 428);
    const result = await rerun(alpha, id);
    assert.equal(result.artifact.metadata.sourceVersion, 2);
    assert(result.artifact.result.ok && result.artifact.metadata.engine);
    assert.equal(result.artifact.metadata.contentHash, scenario.metadata.contentHash);
    const batch = await alpha.request(request);
    assert.deepEqual(result.artifact.result.data, batch.data);

    const kifu = await save(alpha, { kind: 'kifu', name: 'Recorded Relay', body: {
        format: 'battlelab-kifu', version: 1, engine: 'archived-build', documents,
        seed: '42', nodes: {}, transitions: {}, main: {}, initial: [], initialCheck: '',
        live: { parent: 'root', advances: 0 }, settings: { battle: 'manual', teams: {}, actors: {} }
    }, request });
    const kifuRun = await rerun(alpha, kifu.metadata.id);
    assert(kifuRun.engineChanged);
    assert.deepEqual(kifuRun.artifact.result.data, batch.data);
    const changedDocs = documents.map((doc, index) => index ? doc : { ...doc, source: doc.source + '\n; edited' });
    assert.equal((await write(alpha, `/${id}`, 'PUT', { kind: 'scenario', name: 'Updated', request: {
        ...request, documents: changedDocs
    } }, '"2"')).status, 200);
    assert.equal((await rerun(alpha, result.artifact.metadata.id)).contentChanged, true);

    const inverseResource = await save(alpha, { kind: 'inverse-search', name: 'AP threshold', request: inverse });
    assert.deepEqual((await rerun(alpha, inverseResource.metadata.id)).artifact.result.data.minimumObserved, ['1']);
    const storageImport = structuredClone(gear.inventory);
    const accountFile = storageImport.files.find(file => file.file === 'user_character.json');
    const original = JSON.parse(accountFile.source);
    original.SessionToken = 'synthetic-credential-should-not-be-stored';
    original.CharList[0].Nickname = 'synthetic-account-name-should-not-be-stored';
    accountFile.source = JSON.stringify(original);
    const snapshot = await save(alpha, { kind: 'account-snapshot', name: 'Synthetic inventory',
        request: { ...storageImport, op: 'import_outerplane' } });
    const saved = JSON.stringify(snapshot);
    assert(!saved.includes('should-not-be-stored'));
    assert(snapshot.result.data.inventory.items.length > 0);
    assert.equal((await get(beta, snapshot.metadata.id)).status, 404);
    const optimized = await save(alpha, { kind: 'gear-optimization', name: 'D24 gear', request: { ...gear, inventory: storageImport } });
    const gearRun = await rerun(alpha, optimized.metadata.id);
    assert(gearRun.artifact.result.ok);
    assert.deepEqual(gearRun.artifact.result.data.bestIndex, (await alpha.request(gear)).data.bestIndex);
    assert(!JSON.stringify(gearRun).includes('should-not-be-stored'));
    const rejected = await write(alpha, '', 'POST', { kind: 'content', name: 'Synthetic credential', body: { password: 'test' } });
    assert.equal(rejected.status, 400);
    const firstPage = await output(await alpha.fetch(`${api}?limit=1`), 200);
    assert.equal(firstPage.items.length, 1);
    assert.equal(firstPage.items[0].body, undefined);
    assert.equal(firstPage.nextOffset, 1);
    assert.equal((await write(alpha, `/${id}`, 'DELETE', undefined, '"3"')).status, 409);
    assert.equal((await get(alpha, id)).status, 200);
    const disposable = await save(alpha, { kind: 'content', name: 'Disposable', body: { source: '; sample' } });
    assert.equal((await write(alpha, `/${disposable.metadata.id}`, 'DELETE', undefined, '"1"')).status, 204);
    assert.equal((await get(alpha, disposable.metadata.id)).status, 404);
    const spec = await output(await alpha.fetch('/openapi/v1.json'), 200);
    assert(spec.paths[api].post.responses['201'] && spec.paths[`${api}/{id}`].put.responses['412']);
    assert(spec.paths[`${api}/{id}`].put.parameters.some(parameter => parameter.in === 'header' && parameter.name === 'If-Match'));
    await alpha.close();
    alpha = await startServer({ DatabasePath: database, Workspace: 'alpha' });
    assert.equal((await output(await get(alpha, id), 200)).metadata.version, 3);
    assert.equal((await get(alpha, snapshot.metadata.id)).status, 200);
    assert.deepEqual((await rerun(alpha, kifu.metadata.id)).artifact.result.data, batch.data);
    console.log('SQLite migration, restart, replay, optimistic writes, rollback and workspace isolation passed.');
} finally {
    await Promise.all([alpha?.close(), beta?.close()]);
    for (const file of await readdir(temporary)) await rm(path.join(temporary, file), { force: true });
    await rmdir(temporary);
}
