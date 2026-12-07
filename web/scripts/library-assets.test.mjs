import assert from 'node:assert/strict';
import { mkdtemp, mkdir, rm, symlink, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { test } from 'node:test';
import { loadLibrary, withManifest } from './library-assets.mjs';

const header = { schemaVersion: 1, id: 'test-pack', name: 'Test pack', version: '1.2.3' };
const entry = (id, dependencies = []) => ({
    id, kind: 'unit', name: id, file: 'units/' + id + '.battle', dependencies,
    implementation: 'Draft', verification: 'Untested', sources: ['fixture'],
    baseline: 'fixture', scope: 'fixture', evidence: [], limitations: [], omissions: []
});
const unitA = entry('alpha');
const unitZ = entry('zeta', ['test-pack/alpha']);
const scenario = { id: 'test-run', file: 'scenarios/run.battle', description: 'Fixture', definitions: ['test-pack/zeta'] };

async function fixture(t, action) {
    const source = await mkdtemp(path.join(tmpdir(), 'battlelab-registration-'));
    t.after(() => rm(source, { recursive: true, force: true }));
    const root = path.join(source, header.id);
    const write = async (file, value) => {
        const destination = path.join(root, file);
        await mkdir(path.dirname(destination), { recursive: true });
        await writeFile(destination, typeof value === 'string' ? value : JSON.stringify(value));
    };
    for (const file of [unitA.file, unitZ.file, scenario.file]) await write(file, 'dsl:' + file);
    await withManifest(schema => action({ root, write, load: () => loadLibrary(schema, source) }));
}

test('independent registrations produce the same manifest, closure and hashed assets as a legacy manifest', t =>
    fixture(t, async ({ root, write, load }) => {
        await write('manifest.json', { ...header, entries: [unitA, unitZ], scenarios: [scenario] });
        const legacy = await load();
        await rm(path.join(root, 'manifest.json'));
        await write('pack.json', header);
        // Write in reverse order and put the scenario in its own file.
        await write('registrations/zeta.json', { entries: [unitZ] });
        await write('registrations/test-run.json', { scenarios: [scenario] });
        await write('registrations/alpha.json', { entries: [unitA] });
        const split = await load();
        assert.deepEqual(split.packs, legacy.packs);
        assert.deepEqual(split.hashes, legacy.hashes);
        assert.deepEqual(split.files, legacy.files);
        assert.deepEqual(split.resolver.resolve(scenario.definitions).map(row => row.ref),
            ['test-pack/alpha', 'test-pack/zeta']);
        assert(Object.keys(split.hashes).every(asset => asset.startsWith('test-pack/1.2.3/')));
        assert.deepEqual((await load()).packs, split.packs);
    }));

test('rejects duplicate definitions, duplicate scenarios and missing cross-file dependencies', t =>
    fixture(t, async ({ write, load }) => {
        await write('pack.json', header);
        await write('registrations/alpha.json', { entries: [unitA], scenarios: [scenario] });
        await write('registrations/zeta.json', { entries: [unitA] });
        await assert.rejects(load(), /중복 정의 ID/);
        await write('registrations/zeta.json', { entries: [unitZ], scenarios: [scenario] });
        await assert.rejects(load(), /중복 검증 시나리오/);
        await write('registrations/zeta.json', { entries: [entry('zeta', ['test-pack/missing'])] });
        await assert.rejects(load(), /누락된 의존성/);
    }));

test('rejects mixed formats, unsupported header fields, empty fragments and unsafe layouts', t =>
    fixture(t, async ({ root, write, load }) => {
        await write('pack.json', header);
        await assert.rejects(load(), /Use either/);
        await mkdir(path.join(root, 'registrations'));
        await assert.rejects(load(), /No registration fragments/);
        await write('registrations/alpha.json', {});
        await assert.rejects(load(), /Invalid registration: registrations\/alpha.json/);
        await write('registrations/alpha.json', { entries: [unitA], version: '1.2.4' });
        await assert.rejects(load(), /Invalid registration: registrations\/alpha.json/);
        await write('registrations/alpha.json', { entries: [unitA] });
        await write('manifest.json', { ...header, entries: [], scenarios: [] });
        await assert.rejects(load(), /Use either/);
        await rm(path.join(root, 'manifest.json'));
        await write('pack.json', { ...header, entries: [] });
        await assert.rejects(load(), /entries/);
        await write('pack.json', header);
        await write('registrations/Beta.json', { entries: [unitZ] });
        await assert.rejects(load(), /Invalid registration filename: Beta.json/);
        await rm(path.join(root, 'registrations/Beta.json'));
        const link = path.join(root, 'registrations/link.json');
        if (process.platform === 'win32') {
            const target = path.join(root, 'link-target');
            await mkdir(target);
            await symlink(target, link, 'junction');
        } else {
            await symlink(path.join(root, 'pack.json'), link);
        }
        await assert.rejects(load(), /Invalid registration filename: link.json/);
    }));
