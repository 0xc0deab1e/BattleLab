import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { chromium } from 'playwright';
import { createServer } from 'vite';
import { nativeRuntime } from './native-runtime.mjs';
import { startServer } from './http-runtime.mjs';

const pack = new URL('../../content/packs/outerplane/', import.meta.url);
const document = async file => ({ file, source: await readFile(new URL(file, pack), 'utf8') });
const goal = (actorId, field, value, statusId) => ({ name: field,
    condition: { kind: 'compare', operator: 'eq', value, metric: { kind: 'state', actorId, field, statusId } } });
const view = ({ engine, ...result }) => result;

export async function verifyStatusForm(native, peers = []) {
    const run = async request => {
        const unwrap = response => { assert(response.ok, JSON.stringify(response.error)); return response.data; };
        const result = unwrap(await native(request));
        for (const peer of peers) assert.deepEqual(view(unwrap(await peer(request))), view(result));
        return result;
    };
    const unit = (result, id) => result.state.units.find(row => row.id === id);
    const exact = (documents, goal) => run({ op: 'analyze_conditions', mode: 'exact',
        horizon: { maxDepth: 1 }, goals: [goal], documents });
    const illness = effect => `
      (status sample-poison (category debuff) (semantic_group ordinary-poison))
      (status family-only (category debuff) (periodic_damage poison owner_turn_start source_attack 755 dynamic once))
      (unit probe (stats (speed 100) (max_hp 1000) (attack 100))
        (skill attack (input_targets enemies 1)
          (effect hit (targets chosen (integer_damage 1000 normal)))
          (effect apply (each chosen (attempt sample-poison skip ignore check (apply sample-poison))))))
      (unit subject (innate_immunity (group ordinary-poison)) (stats (speed 1) (max_hp 1000))
        (passive (trigger condition entered_battle owner 1 (targets self (apply ${effect}))))
        (skill wait (input_targets none)))
      (scenario (seed 7) (max_turns 1)
        (fighter a probe blue (gauge 100) (equipment (outerplane-accessory-1645 (breakthrough 4))))
        (fighter e subject red)`;
    for (const [effect, hp] of [['sample-poison', 880], ['family-only', 900]]) {
        const documents = [{ file: 'status-group.battle', source: illness(effect) + '(act a attack e))' }];
        const result = await run({ op: 'batch', documents });
        assert.equal(unit(result, 'e').hp, hp);
        assert(result.events.some(event => event.kind === 'effect_application_checked' &&
            event.data.outcome === 'ImmuneApplication'));
        documents[0].source = illness(effect) + ')';
        assert.deepEqual((await exact(documents, goal('e', 'hp', hp))).statistics.success,
            { numerator: '1', denominator: '1' });
    }

    const { entries } = JSON.parse(await readFile(new URL('registrations/demiurge-saeran.json', pack), 'utf8'));
    const dependencyIds = new Set(entries[0].dependencies.map(id => id.slice('outerplane/'.length)));
    entries.find(row => row.id === 'demiurge-saeran-sin').dependencies.forEach(id =>
        dependencyIds.add(id.slice('outerplane/'.length)));
    const content = await Promise.all([entries[0].file, ...[...dependencyIds].map(id => `statuses/${id}.battle`)].map(document));
    const battle = (turns, actions) => `
      (unit striker (stats (speed 1000) (max_hp 100000))
        (skill lethal (input_targets enemies 1)
          (effect strike (each chosen (force_remove outerplane-immortality) (damage 100000)))))
      (scenario (seed 7) (max_turns ${turns})
        (fighter a demiurge-saeran blue (growth 4) (speed 1) (ap 70) (max_hp 1000) (hp 500))
        (fighter e striker red (gauge 100)) ${actions})`;
    const docs = (turns, actions = '') => [...content, { file: 'saeran-form.battle', source: battle(turns, actions) }];
    const transformed = await run({ op: 'batch', documents: docs(1, '(act e lethal a)') });
    assert.equal(unit(transformed, 'a').form, 'demon-god');
    assert.equal(unit(transformed, 'a').hp, 1000);
    assert.equal(unit(transformed, 'a').actionPoints, 120);
    assert.equal(transformed.events.filter(event => event.kind === 'form_changed').length, 1);
    assert(!transformed.events.some(event => event.kind === 'died' || event.kind === 'revived'));
    const dead = await run({ op: 'batch', documents: docs(2, '(act e lethal a) (act e lethal a)') });
    assert.equal(unit(dead, 'a').isDead, true);
    assert.equal(unit(dead, 'a').deathCount, '1');
    assert(!unit(dead, 'e').statuses.some(status => status.id === 'demiurge-saeran-permanent-punishment'));
    assert.deepEqual((await exact(docs(1), goal('e', 'status_count', 1, 'demiurge-saeran-permanent-punishment'))).statistics.success,
        { numerator: '1', denominator: '1' });
    console.log('Status groups and lethal form: Seed/Exact parity passed');
}

if (process.argv[1] && pathToFileURL(process.argv[1]).href === import.meta.url) {
    const native = nativeRuntime();
    let http, vite, browser;
    try {
        if (process.argv.includes('--native-only')) await verifyStatusForm(native.request);
        else {
            http = await startServer();
            vite = await createServer({ root: fileURLToPath(new URL('../', import.meta.url)),
                publicDir: process.env.BATTLELAB_WEB_PUBLIC,
                server: { host: '127.0.0.1', port: 0, hmr: false, watch: null } });
            await vite.listen();
            browser = await chromium.launch();
            const page = await browser.newPage();
            await page.goto(new URL('fixtures.json', vite.resolvedUrls.local[0]).href);
            const initialized = await page.evaluate(async () => {
                const { BattleLabClient } = await import('/src/wasm/client.ts');
                globalThis.statusFormClient = new BattleLabClient();
                return statusFormClient.initialize();
            });
            assert(initialized.response.ok, JSON.stringify(initialized.response.error));
            const wasm = request => page.evaluate(async input => (await statusFormClient.request(input)).response, request);
            await verifyStatusForm(native.request, [http.request, wasm]);
        }
    } finally {
        native.close();
        await browser?.close();
        await vite?.close();
        await http?.close();
    }
}
