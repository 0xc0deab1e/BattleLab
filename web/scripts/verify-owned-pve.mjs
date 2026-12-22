import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';
import { nativeRuntime } from './native-runtime.mjs';

const fixture = {
    version: 1, seed: '44', limit: '3', teams: ['my-team', 'other'],
    libraryRoots: ['outerplane/eternal', 'outerplane/aer'], actions: [],
    participants: [
        { id: 'mage', definition: 'eternal', team: 'my-team', stats: {
            growth: '3', speed: '191', max_hp: '10000', attack: '400', defense: '200',
            effectiveness: '0', resilience: '0', critical_rate: '0%', critical_damage: '150%',
            penetration: '0%', damage_increase: '0%', damage_reduction: '0%', critical_damage_reduction: '0%'
        }, element: '', levels: { 'feast-of-the-dead': '2' }, equipment: ['eternal-ee'],
        equipmentRanks: { 'eternal-ee': { enhancement: 10 } }, immunity: [], restrictions: [],
        imported: { version: { schema: 2, resource: 'synthetic-test', hash: 'test' }, evidence: 'FormulaDerived',
            progress: { earnedLevel: 100, effectiveLevel: 100, maximumLevel: 100, transcendence: 3, displayStars: 3, plusSteps: 0 },
            definitionId: 1, effectiveDefinitionId: 1, gear: [], complete: true, diagnostics: [], assumptions: [], unsupported: [] } },
        { id: 'attacker', definition: 'aer', team: 'my-team', stats: { growth: '3', speed: '240', max_hp: '10000' },
            element: '', levels: {}, equipment: [], immunity: [], restrictions: [] }
    ]
};
const models = [
    ['gustav-very-hard-wg-opening', 'gustav'], ['chimera-13-turn-order', 'chimera'],
    ['glicys-13-boss-first', 'glicys']
];
export async function verifyOwnedPveUi(browser, url, native, location) {
    const page = await browser.newPage({ acceptDownloads: true });
    try {
        page.setDefaultTimeout(30000);
        await page.goto(url);
        const button = (name, root = page) => root.getByRole('button', { name, exact: true });
        const field = (name, root = page) => root.getByLabel(name, { exact: true });
        if (location === 'server') {
            await button('설정').click();
            await field('실행 위치').selectOption('server');
        }
        await button('시나리오 빌더').click();
        async function load(draft) {
            await field('초안 파일').setInputFiles({ name: 'pve-draft.json', mimeType: 'application/json',
                buffer: Buffer.from(JSON.stringify(draft)) });
            await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
            await button('콘텐츠 검증').click();
        }
        await load(fixture);
        const parent = page.locator('details').filter({ has: page.locator('summary').getByText('PvE 공개 모델 재현', { exact: true }) });
        await parent.locator(':scope > summary').click();
        const panel = page.getByRole('group', { name: '보유 편성 PvE 비교' });
        await field('PvE 전투 모델', parent).selectOption('shichifuja-very-hard-left-mage');
        await field('PvE 행동 조건', panel).selectOption('boss');
        await field('PvE 후보 이름', panel).fill('마법형 왼쪽');
        await button('현재 PvE 아군 담기', panel).click();
        await panel.getByText(/eternal \(보유 조립\)/).waitFor();
        const swapped = { ...fixture, participants: [...fixture.participants].reverse() };
        await load(swapped);
        await field('PvE 후보 이름', panel).fill('비마법형 왼쪽');
        await button('현재 PvE 아군 담기', panel).click();
        const readDraft = () => page.evaluate(() => JSON.parse(sessionStorage.getItem('battlelab.builder.v1')));
        const original = await readDraft();
        await button('보유 편성 PvE 비교 실행', panel).click();
        const result = page.getByRole('region', { name: '보유 편성 PvE 결과' });
        await result.getByText('보스 WG 60/60', { exact: true }).nth(1).waitFor();
        assert.equal(await result.getByText('보스 WG 60/60', { exact: true }).count(), 2);
        assert.deepEqual(await readDraft(), original);
        await button('첫 PvE 후보와 기보 A/B', result).click();

        const compare = page.getByRole('region', { name: '전투 실행 비교' });
        async function exported() {
            const saving = page.waitForEvent('download');
            await button('실행 비교 JSON 내보내기', compare).click();
            return JSON.parse(await readFile(await (await saving).path(), 'utf8'));
        }
        const doc = await exported();
        const { runs } = doc;
        for (const [i, [expectWg, openingId, participantOrder]] of [
            [60, 'shichifuja-very-hard-left-mage', ['mage', 'attacker']],
            [60, 'shichifuja-very-hard-left-non-mage', ['attacker', 'mage']]
        ].entries()) {
            const run = runs[i];
            const dsl = run.documents.find(row => row.source.includes('(scenario')).source;
            assert.match(dsl, /\(stat_source assembled\).*\(equipment \(eternal-ee \(enhancement 10\)\)\)/);
            assert(!dsl.includes('synthetic-test'));
            assert.deepEqual([...dsl.matchAll(/\(fighter (mage|attacker) [^ ]+ blue/g)].map(m => m[1]), participantOrder);
            const reply = await native({ op: 'batch', documents: run.documents });
            assert(reply.ok, JSON.stringify(reply.error));
            assert.deepEqual(run.events, reply.data.events);
            assert.deepEqual(run.checkpoints.at(-1).state, reply.data.state);
            assert.equal(reply.data.state.units.find(unit => unit.id === 'shichifuja').weaknessGauge.current, expectWg);
            const opening = await page.evaluate(async id => (await import('/src/content-library/library.ts')).resolveScenario('outerplane', id), openingId);
            const baseline = await native({ op: 'batch', documents: opening.documents });
            assert(baseline.ok, JSON.stringify(baseline.error));
            assert.equal(baseline.data.state.units.find(unit => unit.id === 'shichifuja').weaknessGauge.current, expectWg);
            // The actual registered case stays WG55. As a separate causal control,
            // WG48 leaves enough room for both +6 and the non-Mage S1 full restore.
            const control = { op: 'batch', documents: run.documents.map(doc => ({
                ...doc, source: doc.source.replace('(weakness_gauge 60 55)', '(weakness_gauge 60 48)')
            })) };
            const expected = await native(control);
            assert(expected.ok, JSON.stringify(expected.error));
            assert.equal(expected.data.state.units.find(unit => unit.id === 'shichifuja').weaknessGauge.current, i === 0 ? 54 : 60);
            const parity = await page.evaluate(async ({ control, location, expected }) => {
                const { WasmExecutionClient, ServerExecutionClient, comparableResponse } = await import('/src/execution/client.ts');
                const client = new (location === 'wasm' ? WasmExecutionClient : ServerExecutionClient)();
                const actual = comparableResponse((await client.request(control)).response);
                return { actual, native: comparableResponse(expected) };
            }, { control, location, expected });
            assert.deepEqual(parity.actual, parity.native);
        }
        await button('작업공간').click();
        const workspace = page.getByRole('region', { name: '저장 작업공간' });
        await field('저장할 자료', workspace).selectOption('comparison');
        await field('새 작업 이름', workspace).fill('PvE 편성 비교');
        await button('현재 작업 저장', workspace).click();
        await button('PvE 편성 비교', workspace).waitFor();
        await page.reload();
        await button('작업공간').click();
        await button('PvE 편성 비교', workspace).click();
        await button('원본 작업 열기', workspace).click();
        const reopen = (await exported()).runs;
        const persisted = values => values.map(({ documents, events, checkpoints, outcome }) => ({ documents, events, outcome,
            checkpoints: checkpoints.map(point => ({ ...point, state: { ...point.state,
                units: point.state.units.map(({ combatTags, ...unit }) => unit) } })) }));
        assert.deepEqual(persisted(reopen), persisted(runs));
        assert.deepEqual(await readDraft(), original);

        // Other model documents may include inline unit definitions or two enemies.
        // Test their actual transformed requests through the same browser/Native hosts.
        const other = await page.evaluate(async models => {
            const { resolveScenario } = await import('/src/content-library/library.ts');
            const { publicPveTeam } = await import('/src/scenario-builder/scenarioMatrixModel.ts');
            const { WasmExecutionClient, ServerExecutionClient, comparableResponse } = await import('/src/execution/client.ts');
            const base = { name: 'test', team: 'blue', draft: { participants: [{ id: 'old-enemy', team: 'red' }],
                actions: [{ actor: 'probe', skill: 'hit', burst: '0', targets: 'old-enemy' }] },
                definitions: [{ file: 'probe.battle', source: '(unit pve-probe (stats (speed 200) (max_hp 10000)) (skill hit (input_targets enemies 1) (effect hit (targets chosen (attack_contact)))))' }],
                fighters: [{ id: 'probe', source: '(fighter probe pve-probe blue (gauge 101))' }] };
            const client = new (models.location === 'wasm' ? WasmExecutionClient : ServerExecutionClient)();
            return await Promise.all(models.rows.map(async ([id, expectedBoss]) => {
                const model = await resolveScenario('outerplane', id);
                const { documents, boss } = publicPveTeam(model.documents, base, '1', 'draft');
                const request = { op: 'analyze_conditions', mode: 'seed', documents, horizon: { maxDepth: 1 },
                    goals: [{ name: 'Break', condition: { kind: 'occurs', event: { kind: 'break_entered', actorId: expectedBoss } } }] };
                return { request, boss, expectedBoss, response: comparableResponse((await client.request(request)).response) };
            }));
        }, { rows: models, location });
        for (const { request, boss, expectedBoss, response } of other) {
            assert.equal(boss, expectedBoss);
            assert(request.documents.some(doc => doc.source.includes('(act probe hit ' + boss + ')')));
            const reply = await native(request);
            assert(reply.ok, JSON.stringify(reply.error));
            const normalized = await page.evaluate(async x => (await import('/src/execution/client.ts')).comparableResponse(x), reply);
            assert.deepEqual(response, normalized);
        }
        console.log('Owned PvE', location, 'Shichifuja WG 60/60 in both lineups; four models match Native; workspace reopens and source draft stays intact.');
    } finally { await page.close(); }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const location = process.argv.includes('--http') ? 'server' : 'wasm';
    const configuration = process.env.BATTLELAB_CONFIGURATION ?? 'Debug';
    const host = await browserHost(fileURLToPath(new URL('../', import.meta.url)), location === 'server', configuration);
    const native = nativeRuntime(configuration);
    let browser;
    try {
        await host.listen();
        browser = await chromium.launch({ executablePath: process.env.BATTLELAB_CHROMIUM });
        await verifyOwnedPveUi(browser, host.resolvedUrls.local[0], native.request, location);
    } finally { await browser?.close(); native.close(); await host.close(); }
}
