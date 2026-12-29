import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';
import { nativeRuntime } from './native-runtime.mjs';

const fixture = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
const inventory = fixture.inventory.files.map(doc => {
    if (!['characters.json', 'equipment.json', 'enhance.json', 'user_item.json', 'options.json', 'stat-keys.json'].includes(doc.file)) return doc;
    const data = JSON.parse(doc.source);
    // Synthetic data, not a copy of an actual game account or static table.
    if (doc.file === 'characters.json') data['2000125'].ingredients.s2ByLevel['3'] = { atk: 17 };
    if (doc.file === 'equipment.json') Object.assign(data['201'], { grade: 'unique', star: 6 });
    if (doc.file === 'enhance.json') {
        data.expCurves['weapon|unique|6'] = Array.from({ length: 11 }, (_, level) => 100 * level);
        data.reforge = { countByStar: { 6: 6 }, ascendedBonus: 3, maxTicksPerSub: 6 };
    }
    const extraAxes = [[19, 'ST_HP', 'hp'], [20, 'ST_DEF', 'def'], [21, 'ST_RES', 'resRate']];
    if (doc.file === 'options.json') for (const [id, st] of extraAxes) data[id] = { st, ap: 'add', v: 1 };
    if (doc.file === 'stat-keys.json') for (const [, st, key] of extraAxes) data[st] = { add: { key, percent: key === 'resRate' } };
    if (doc.file === 'user_item.json') {
        const weapon = data.ItemList.find(x => x.ItemUID === 301);
        weapon.SmeltingCount = 3;
        const [hp, defense, resistance] = extraAxes.map(([id]) => ({ OptionID: id, Level: 0, BaseLevel: 0 }));
        weapon.SubOptionList = [hp, weapon.SubOptionList.find(x => x.OptionID === 12), defense, resistance];
    }
    return { ...doc, source: JSON.stringify(data) };
});
const req = { ...fixture.inventory, files: inventory, op: 'import_outerplane', includeInventory: true };
const payload = docs => docs.map(doc => ({ name: doc.file, mimeType: 'application/json', buffer: Buffer.from(doc.source) }));

async function verifyReforgeLimits(page, native, position) {
    const reforgeOnly = { enhancement: false, breakthrough: false, reforge: true, activate: false };
    const read = async input => {
        const reply = await native(input);
        assert(reply.ok, JSON.stringify(reply.error));
        return reply.data.inventory.items.filter(item => ['301', '303'].includes(item.itemId) && item.growthLimits);
    };
    const candidates = (items, switches = reforgeOnly, budget = 32, target) =>
        page.evaluate(async ({ items, switches, budget, target }) => {
            const { boundedGrowthCandidates } = await import('/src/scenario-builder/gearGrowthCandidates.ts');
            return boundedGrowthCandidates(items, switches, budget, target);
        }, { items, switches, budget, target });
    const variant = (changes, multi = false) => ({ ...req, files: inventory.map(doc => {
        if (doc.file === 'user_item.json') {
            const data = JSON.parse(doc.source);
            const weapon = data.ItemList.find(item => item.ItemUID === 301);
            Object.assign(weapon, changes);
            if (multi) Object.assign(data.ItemList.find(item => item.ItemUID === 303), {
                SmeltingCount: 5, SubOptionList: weapon.SubOptionList
            });
            return { ...doc, source: JSON.stringify(data) };
        }
        if (multi && ['equipment.json', 'enhance.json'].includes(doc.file)) {
            const data = JSON.parse(doc.source);
            if (doc.file === 'equipment.json') Object.assign(data['202'], { grade: 'unique', star: 6 });
            else data.expCurves['helmet|unique|6'] = data.expCurves['weapon|unique|6'];
            return { ...doc, source: JSON.stringify(data) };
        }
        return doc;
    }) });
    const evaluate = async (input, growthCandidates) => {
        const reply = await native({ ...input, includeInventory: false, specPreview: { position, growthCandidates } });
        assert(reply.ok, JSON.stringify(reply.error));
        return reply.data.specPreview.growthCandidates;
    };
    const [weapon] = await read(req);
    assert.equal(weapon.growthLimits.remainingReforges, 3);
    assert.deepEqual(weapon.growthLimits.reforgeRows.map(row => row.increments), [3, 1, 3, 3]);
    const speed = { axis: 'speed', min: 3, max: 3 };
    const legacy = await candidates([weapon], reforgeOnly, 1);
    const focused = await candidates([weapon], reforgeOnly, 1, speed);
    assert.equal(legacy.candidates[0][0].growth.reforge[0].row, 1);
    assert.equal(focused.candidates[0][0].growth.reforge[0].row, 2);
    const compared = await evaluate(req, [...legacy.candidates, ...focused.candidates]);
    assert.deepEqual(compared.map(row => row.stats.speed), ['230', '233']);
    assert.equal(Number(compared[0].stats.max_hp) - Number(compared[1].stats.max_hp), 1);
    const [hp, fast, ...others] = JSON.parse(inventory.find(doc => doc.file === 'user_item.json').source)
        .ItemList.find(item => item.ItemUID === 301).SubOptionList;
    const original = variant({ SubOptionList: [fast, hp, ...others] });
    const first = await candidates(await read(original), reforgeOnly, 1, speed);
    assert.equal(first.candidates[0][0].growth.reforge[0].row, 1);
    assert.equal((await evaluate(original, first.candidates))[0].stats.speed, '233');

    const full = await candidates([weapon]);
    assert.equal(full.total, 29n);
    assert.equal(full.candidates.length, 29);
    assert.equal(new Set(full.candidates.map(edits => JSON.stringify(edits))).size, 29);
    assert((await evaluate(req, full.candidates)).every(row => row.status === 'ConformsToCheckedRules'));
    const exhausted = variant({ SmeltingCount: 6, Exp: 1000 });
    const exhaustedItems = await read(exhausted);
    assert.equal(exhaustedItems[0].growthLimits.remainingReforges, 0);
    assert.deepEqual(await candidates(exhaustedItems), { total: 0n, candidates: [], unresolved: [] });
    const activated = variant({ SmeltingCount: 6, Exp: 1000, SingularityStep: 1 });
    const activatedItems = await read(activated);
    assert.equal(activatedItems[0].growthLimits.remainingReforges, 3);
    const after = await candidates(activatedItems, { ...reforgeOnly, activate: true }, 4);
    assert.equal(after.total, 29n);
    assert(after.candidates.every(edits => !edits[0].growth.activate));
    assert((await evaluate(activated, after.candidates)).every(row => row.status === 'ConformsToCheckedRules'));

    const before = await candidates([weapon], { ...reforgeOnly, enhancement: true, activate: true }, 5);
    const activation = before.candidates[0][0].growth;
    assert.equal(activation.enhancement, 10);
    assert.equal(activation.activate, true);
    assert.equal(activation.reforge.reduce((sum, row) => sum + row.increments, 0), 3);
    assert((await evaluate(req, before.candidates)).every(row => row.status === 'ConformsToCheckedRules'));
    const missing = await candidates(await read(variant({ SmeltingCount: undefined })));
    assert.deepEqual(missing, { total: 0n, candidates: [], unresolved: ['gear-growth-reforge-counter-or-table-missing'] });

    const multiple = variant({}, true);
    const joint = await candidates(await read(multiple), reforgeOnly, 8);
    assert.equal(joint.total, 149n);
    assert.equal(joint.candidates.length, 8);
    assert.equal(joint.candidates[0].length, 2);
    for (const edits of joint.candidates) for (const { itemId, growth } of edits)
        assert(growth.reforge.reduce((sum, row) => sum + row.increments, 0) <= (itemId === '301' ? 3 : 1));
    assert((await evaluate(multiple, joint.candidates)).every(row => row.status === 'ConformsToCheckedRules'));
}

export async function verifyEquipmentGrowthUi(browser, url, native, location = 'server', verifyParity = true) {
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    const button = (name, root = page) => root.getByRole('button', { name, exact: true });
    const field = (name, root = page) => root.getByLabel(name, { exact: true });
    const account = await native(req);
    assert(account.ok, JSON.stringify(account.error));
    const row = account.data.characters.find(value => value.contentId === 'santa-sweetheart-luna');
    assert(row?.complete, JSON.stringify(row?.diagnostics));
    assert.equal(account.data.inventory.items.find(x => x.itemId === '301').enhancement, 0);
    try {
        await page.goto(url);
        if (location === 'server') {
            await button('설정').click();
            await field('실행 위치').selectOption('server');
            assert.equal(await page.getByRole('checkbox', { name: '계정 원본 및 인벤토리를 실행 서버로 보내기 허용', exact: true }).isChecked(), false);
            await page.getByRole('checkbox', { name: '계정 원본 및 인벤토리를 실행 서버로 보내기 허용', exact: true }).check();
        }
        await button('시나리오 빌더').click();
        const actor = await page.evaluate(async ({ row, version }) => (await import('/src/scenario-builder/draft.ts'))
            .ownedParticipant(row, version, 'blue', false), { row, version: account.data.version });
        const draft = { version: 1, seed: '77', limit: '1', teams: ['blue', 'red'],
            libraryRoots: ['outerplane/santa-sweetheart-luna', 'synthetic/reserve', 'outerplane/talisman-mages-charm'],
            participants: [
                { ...actor, id: 'santa', stats: { ...actor.stats, gauge: '90', ap: '120' } },
                { id: 'foe', definition: 'reserve', team: 'red', stats: { speed: '1', max_hp: '20000' },
                    levels: {}, element: '', equipment: [], immunity: [], restrictions: [] }
            ],
            actions: [{ actor: 'santa', skill: 'santas-spree', burst: '0', targets: '' }] };
        await field('초안 파일').setInputFiles({ name: 'equipment-growth.json', mimeType: 'application/json',
            buffer: Buffer.from(JSON.stringify(draft)) });
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        await button('편성 검증').click();
        await page.getByText(/검증 완료 · 2개 객체/).waitFor();
        await button('보유에서 추가').click();
        await page.getByText('OUTERPLANE 계정 가져오기', { exact: true }).click();
        await field('정적 테이블').setInputFiles(payload(inventory.filter(doc => !/^(user_|synchro)/.test(doc.file))));
        await field('계정 JSON').setInputFiles(payload(inventory.filter(doc => /^(user_|synchro)/.test(doc.file))));
        await field('이 탭에서 장비 인벤토리도 불러오기 (자동 저장하지 않음)').check();
        await button('스탯 조립').click();
        await field('보유 캐릭터').waitFor();
        await button('가져오기 닫기').click();
        await page.locator('.participant-order button').filter({ has: page.locator('[title="santa"]') }).click();
        const comparison = page.locator('details[aria-label="성장 전투 비교"]');
        await comparison.getByText('성장·장비의 전투 결과 비교', { exact: true }).click();
        await button('현재 편성을 기준으로 고정', comparison).click();
        const spec = page.locator('details[aria-label="유효 스펙 비교"]');
        await spec.getByText('유효 스펙 비교 (계정 기준)', { exact: true }).click();
        const dsl = () => page.getByTestId('generated-dsl').textContent();
        const initialDsl = await dsl();
        assert.match(initialDsl, /talisman-mages-charm/);
        const item = field('스펙 비교 교체할 보유 장비', spec);
        const originalOption = await item.locator('option[value="301"]').innerText();
        assert.match(originalOption, /\+0/);
        await item.selectOption('301');
        await field('선택 장비 성장 후보', spec).check();
        await field('장비 성장 목표 강화', spec).fill('10');
        const sent = location === 'server' ? page.waitForRequest(request => {
            if (request.method() !== 'POST' || new URL(request.url()).pathname !== '/api/v1/execute/import_outerplane') return false;
            try { return Boolean(JSON.parse(request.postData()).specPreview?.equipmentGrowth); } catch { return false; }
        }) : null;
        sent?.catch(() => {});
        await button('계정과 가상 스펙 비교', spec).click();
        const preview = spec.getByRole('region', { name: '유효 스펙 비교 결과' });
        const candidate = preview.locator('li').filter({ has: page.getByText(/^선택 장비 가상 성장 ·/) }).first();
        await candidate.getByText(/공격력 \d+ → \d+/).waitFor();
        const stats = /공격력 (\d+) → (\d+)/.exec(await candidate.innerText()).slice(1).map(Number);
        // Fixture supplies raw +40 attack and +0.4/raw per enhancement step, so
        // ten steps add exactly 160 attack with all other inputs unchanged.
        assert.equal(stats[0], Number(row.stats.attack));
        assert.equal(stats[1] - stats[0], 160);
        assert.equal(await dsl(), initialDsl);
        assert.equal(await item.locator('option[value="301"]').innerText(), originalOption);
        if (sent) {
            const input = JSON.parse((await sent).postData());
            assert.equal(input.op, 'import_outerplane');
            assert.equal(input.includeInventory, false);
            const expected = await native(input);
            assert(expected.ok, JSON.stringify(expected.error));
            const equipmentGrowth = expected.data.specPreview.rows.find(x => x.kind === 'equipment_growth');
            assert.equal(equipmentGrowth.status, 'ConformsToCheckedRules');
            assert.equal(equipmentGrowth.growth.battleReady, true);
            assert.equal(equipmentGrowth.stats.attack, String(stats[1]));
            assert.equal(equipmentGrowth.gear.find(x => x.definitionId === 201).enhancement, 10);
            const reforgeInput = { ...input, specPreview: { ...input.specPreview,
                equipmentGrowth: { reforge: [{ row: 2, increments: 1 }] } } };
            const ref = await native(reforgeInput);
            assert(ref.ok, JSON.stringify(ref.error));
            const faster = ref.data.specPreview.rows.find(x => x.kind === 'equipment_growth');
            assert.equal(faster.growth.battleReady, true);
            assert.equal(faster.stats.attack, row.stats.attack);
            const baseSpeed = Number(row.stats.speed), fastSpeed = Number(faster.stats.speed);
            assert(fastSpeed > baseSpeed + 1);
            // Keep AP, gauge, Seed and policy fixed. Set the enemy's speed between the two
            // discrete speeds so pure attack growth loses the first-action goal.
            const firstAction = async stats => {
                const source = `(scenario (seed 77) (max_turns 1)
                    (fighter santa santa-sweetheart-luna blue (gauge 90) (ap 120)
                     (stat_source assembled) (growth 5) ${Object.entries(stats).map(([field, value]) => `(${field} ${value})`).join(" ")})
                    (fighter foe reserve red (max_hp 20000) (gauge 90) (speed ${baseSpeed + 1})))`;
                const response = await native({ op: 'analyze_conditions', mode: 'seed', seeds: ['77'],
                    documents: [...fixture.documents.slice(0, -1), { file: 'growth-speed.battle', source }],
                    goals: [fixture.goals[0]], horizon: { maxDepth: 1 }, policy: fixture.policy });
                assert(response.ok, JSON.stringify(response.error));
                return response.data.statistics;
            };
            const [baseGoal, highAttackGoal, fastGoal] = [await firstAction(row.stats), await firstAction(equipmentGrowth.stats),
                await firstAction(faster.stats)];
            assert([baseGoal, highAttackGoal, fastGoal].every(goal => goal.complete));
            assert.deepEqual([baseGoal.successPaths, highAttackGoal.successPaths, fastGoal.successPaths], [0, 0, 1]);
            console.log(JSON.stringify({ speed: [baseSpeed, fastSpeed], foeSpeed: baseSpeed + 1,
                successfulPaths: [baseGoal.successPaths, highAttackGoal.successPaths, fastGoal.successPaths] }));
            const breakthroughInput = { ...input, specPreview: { ...input.specPreview, equipmentGrowth: { breakthrough: 4 } } };
            const breakthrough = await native(breakthroughInput);
            assert(breakthrough.ok, JSON.stringify(breakthrough.error));
            const tier = breakthrough.data.specPreview.rows.find(x => x.kind === 'equipment_growth');
            assert.equal(tier.status, 'Undetermined');
            assert.equal(tier.growth.battleReady, true);
            assert.equal(tier.stats.attack, '152');
            if (verifyParity) {
                const parity = await page.evaluate(async input => {
                    const { WasmExecutionClient, ServerExecutionClient, compareExecution, comparableResponse } =
                        await import('/src/execution/client.ts');
                    const wasm = new WasmExecutionClient(), server = new ServerExecutionClient();
                    try {
                        const result = await compareExecution(input, [wasm, server]);
                        return { equal: result.equal, results: result.outcomes.map(x => x.reply ? comparableResponse(x.reply.response) : x.transportError),
                            labels: result.outcomes.map(x => x.location) };
                    } finally { await server.close(); await wasm.close(); }
                }, breakthroughInput);
                assert.equal(parity.equal, true, JSON.stringify(parity));
                const comparable = await page.evaluate(async response =>
                    (await import('/src/execution/client.ts')).comparableResponse(response), breakthrough);
                assert.deepEqual(parity.results, [comparable, comparable]);
            }
        }
        await button('전투 비교로 보내기', candidate).click();
        assert.equal(await dsl(), initialDsl);
        await button('장비 성장 후보 대안에 담기', comparison).click();
        await field('장비 성장 목표 강화', spec).fill('');
        await field('장비 성장 목표 돌파', spec).fill('4');
        await button('계정과 가상 스펙 비교', spec).click();
        await candidate.getByText(/공격력 141 → 152/).waitFor();
        await candidate.getByText('돌파 도달 경로 미확인', { exact: true }).waitFor();
        await button('전투 비교로 보내기', candidate).click();
        await button('장비 성장 후보 대안에 담기', comparison).click();
        assert.equal(await dsl(), initialDsl);
        assert.equal(await item.locator('option[value="301"]').innerText(), originalOption);
        await button('같은 조건으로 전투 비교', comparison).click();
        const results = comparison.getByRole('region', { name: '성장 전투 비교 결과' });
        const before = results.locator('tbody tr').nth(0), after = results.locator('tbody tr').nth(1);
        await after.getByText(/장비 성장 후보/).waitFor();
        const hpLost = async row => Number((await row.locator('td').nth(1).innerText()).split(' (기준 대비')[0].replaceAll(',', ''));
        const initialDamage = await hpLost(before), grownDamage = await hpLost(after);
        // Settled HP loss from the same recorded S2 and Seed, not an inferred damage gain.
        const breakthroughRow = results.locator('tbody tr').nth(2);
        const breakthroughDamage = await hpLost(breakthroughRow);
        assert.deepEqual([initialDamage, grownDamage, breakthroughDamage], [282, 602, 304]);
        for (const row of [before,after,breakthroughRow]) {
            const coverage=row.getByLabel('평가 당시 모델 적용 범위');
            await coverage.getByText(/아군 확인된 미지원 효과/).waitFor();
            await coverage.getByText('평가 당시 아군 모델 적용 근거',{exact:true}).click();
            await coverage.getByText(/아군 1번 자리 · Import 근거/).waitFor();
        }
        const search = spec.getByLabel('장비 성장 대안 찾기', { exact: true });
        await search.locator('summary').first().click();
        await field('무기 +0', search).check();
        await field('목표 스탯', search).selectOption('attack');
        // Fixture main option: 40 × (1 + .4×10) × (1 + .05×4),
        // plus flat tier passive +3. Compared to the original main +40,
        // the combined change is +203, not the sum of isolated changes.
        await field('최소 증가량', search).fill('203');
        await field('최대 증가량', search).fill('203');
        await field('평가할 후보 수', search).fill('1');
        await search.getByText(/생성 범위 54개 · 평가 1개 · 미탐색 53개/).waitFor();
        const sentAuto = location === 'server' ? page.waitForRequest(request => {
            if (request.method() !== 'POST' || new URL(request.url()).pathname !== '/api/v1/execute/import_outerplane') return false;
            try { return Boolean(JSON.parse(request.postData()).specPreview?.growthCandidates); } catch { return false; }
        }) : null;
        sentAuto?.catch(() => {});
        await button('성장 대안 찾기', search).click();
        const found = search.getByRole('region', { name: '장비 성장 탐색 결과' });
        await found.getByText(/목표 범위 1개/).waitFor();
        const combined = found.getByRole('row').filter({ hasText: /무기 \+10 돌파 4/ });
        assert.match(await combined.innerText(), /141 → 344.*목표 충족 · 돌파 도달 미확인/s);
        if (sentAuto && verifyParity) {
            const input = JSON.parse((await sentAuto).postData());
            const expected = await native(input);
            assert(expected.ok, JSON.stringify(expected.error));
            const parity = await page.evaluate(async request => {
                const { WasmExecutionClient, ServerExecutionClient, compareExecution, comparableResponse } =
                    await import('/src/execution/client.ts');
                const wasm = new WasmExecutionClient(), server = new ServerExecutionClient();
                try {
                    const comparison = await compareExecution(request, [wasm, server]);
                    return { equal: comparison.equal, results: comparison.outcomes.map(x =>
                        x.reply ? comparableResponse(x.reply.response) : x.transportError) };
                } finally { await server.close(); await wasm.close(); }
            }, input);
            assert.equal(parity.equal, true, JSON.stringify(parity));
            const comparable = await page.evaluate(async response =>
                (await import('/src/execution/client.ts')).comparableResponse(response), expected);
            assert.deepEqual(parity.results, [comparable, comparable]);
        }
        await button('전투 비교로 보내기', combined).click();
        await button('무기 +10 돌파 4 대안에 담기', comparison).click();
        await button('같은 조건으로 전투 비교', comparison).click();
        const automated = results.locator('tbody tr').nth(3);
        await automated.getByText(/무기 \+10 돌파 4/).waitFor();
        assert.equal(await hpLost(automated), 688);
        assert.equal(await dsl(), initialDsl);
        assert.equal(await item.locator('option[value="301"]').innerText(), originalOption);
        await field('강화', search).uncheck();
        await field('돌파', search).uncheck();
        await field('기존 부옵션 재련', search).check();
        await field('목표 스탯', search).selectOption('speed');
        await field('최소 증가량', search).fill('3');
        await field('최대 증가량', search).fill('3');
        await search.getByText(/생성 범위 29개 · 평가 1개 · 미탐색 28개/).waitFor();
        const sentReforge = location === 'server' ? page.waitForRequest(request => {
            if (request.method() !== 'POST' || new URL(request.url()).pathname !== '/api/v1/execute/import_outerplane') return false;
            return Boolean(request.postDataJSON()?.specPreview?.growthCandidates);
        }) : null;
        sentReforge?.catch(() => {});
        await button('성장 대안 찾기', search).click();
        await found.getByText(/목표 범위 1개 · 제약 위반 0개/).waitFor();
        await found.getByRole('row').filter({ hasText: '무기 2번 재련 +1' }).getByText('230 → 233 (+3)').waitFor();
        await found.getByText(/전체 최적성이나 획득 가능성을 증명하지 않습니다/).waitFor();
        if (sentReforge) {
            const sent = await sentReforge;
            const input = sent.postDataJSON();
            assert.deepEqual(input.specPreview.growthCandidates, [[{ itemId: '301', growth: { reforge: [{ row: 2, increments: 1 }] } }]]);
            const response = await native(input);
            assert(response.ok, JSON.stringify(response.error));
            assert.equal(response.data.specPreview.growthCandidates[0].stats.speed, '233');
            const http = await (await sent.response()).json();
            assert.deepEqual(http.data.specPreview, response.data.specPreview);
            if (verifyParity) {
                const parity = await page.evaluate(async ({ input, response, inventory, account }) => {
                    const { WasmExecutionClient, comparableResponse } = await import('/src/execution/client.ts');
                    const wasm = new WasmExecutionClient();
                    try {
                        const actual = [];
                        for (const request of [input, inventory])
                            actual.push(comparableResponse((await wasm.request(request)).response));
                        return { actual, expected: [response, account].map(comparableResponse) };
                    } finally { await wasm.close(); }
                }, { input, response, inventory: req, account });
                assert.deepEqual(parity.actual, parity.expected);
            }
            await verifyReforgeLimits(page, native, row.position);
        }
        await button('전투 비교로 보내기', found).click();
        await button('무기 2번 재련 +1 대안에 담기', comparison).waitFor();
        for (const [axis, line] of [['max_hp', 1], ['defense', 3]]) {
            await field('목표 스탯', search).selectOption(axis);
            await field('최소 증가량', search).fill('1');
            await field('최대 증가량', search).fill('1');
            await button('성장 대안 찾기', search).click();
            await found.getByRole('row').filter({ hasText: `무기 ${line}번 재련 +1` }).getByText('목표 충족').waitFor();
        }
        await field('목표 스탯', search).selectOption('speed');
        await field('최대 증가량', search).fill('3');
        await field('최소 증가량', search).fill('3');
        await field('평가할 후보 수', search).fill('5');
        await button('성장 대안 찾기', search).click();
        await found.getByText(/제약 위반 0개/).waitFor();
        assert.equal(await found.locator('tbody tr').count(), 5);
        assert.equal(await dsl(), initialDsl);
        assert.equal(await item.locator('option[value="301"]').innerText(), originalOption);
        console.log(JSON.stringify({ reforge: { speed: [230, 233], budgets: [1, 5] } }));
        // Unlike a manual skill edit, the projected levels must update both the
        // imported static passive and the real character DSL's skill execution.
        const beforeGrowth = await dsl();
        await item.selectOption('');
        await field('스펙 비교 가상 S2 강화', spec).selectOption('3');
        const skillRequest = location === 'server' ? page.waitForRequest(request => {
            if (request.method() !== 'POST' || new URL(request.url()).pathname !== '/api/v1/execute/import_outerplane') return false;
            try { return JSON.parse(request.postData()).specPreview?.projectedSkills?.second === 3; } catch { return false; }
        }) : null;
        skillRequest?.catch(() => {});
        await button('계정과 가상 스펙 비교', spec).click();
        const skillCandidate = preview.locator('li').filter({ has: page.getByText(/^가상 캐릭터 성장 ·/) }).first();
        await skillCandidate.getByText(/공격력 141 → 158/).waitFor();
        await skillCandidate.getByText(/S2 Lv.1 → 3/).waitFor();
        if (skillRequest) {
            const input = JSON.parse((await skillRequest).postData());
            const expected = await native(input);
            assert(expected.ok, JSON.stringify(expected.error));
            const row = expected.data.specPreview.rows.find(x => x.kind === 'growth');
            assert.equal(row.stats.attack, '158');
            assert.equal(row.characterGrowth.levels['santas-spree'], 3);
            if (verifyParity) {
                const parity = await page.evaluate(async ({ request, cli }) => {
                    const { WasmExecutionClient } = await import('/src/execution/client.ts');
                    const { specPreviewResult } = await import('/src/contracts/specPreview.ts');
                    const wasm = new WasmExecutionClient();
                    try {
                        const reply = (await wasm.request(request)).response;
                        if (!reply.ok) throw new Error(JSON.stringify(reply.error));
                        return { wasm: specPreviewResult.parse(reply.data.specPreview), cli: specPreviewResult.parse(cli) };
                    } finally { await wasm.close(); }
                }, { request: input, cli: expected.data.specPreview });
                assert.deepEqual(parity.wasm, parity.cli);
            }
        }
        await button('전투 비교로 보내기', skillCandidate).click();
        await comparison.getByRole('button', { name: /스킬 강화 변경 대안에 담기/ }).click();
        await button('같은 조건으로 전투 비교', comparison).click();
        const projected = results.locator('tbody tr').nth(4);
        await projected.getByText(/스킬 성장 재조립 · 정적 스탯 포함/).waitFor();
        await comparison.getByText('스킬 강화 투자 대안 만들기', { exact: true }).click();
        await comparison.getByText(/여기서 만든 후보는 조립 스탯을 고정합니다/).waitFor();
        const manual = count => ({ item:{ id:'101', name:{ kr:'합성 교본' } }, count });
        const table = { xpCurve:[], affinityCurve:[], limitBreak:{ 1:[], 2:[], 3:[] },
            skillUpgrade:{ 1:[], 2:[], 3:[{level:2, gold:100, manuals:[manual(2)]}, {level:3, gold:200, manuals:[manual(4)]}] },
            specialEquip:{ ee:[], talisman:[] }, fusion:[] };
        await field('스킬 성장 표 JSON', comparison).setInputFiles({ name:'synthetic-growth.json',
            mimeType:'application/json', buffer:Buffer.from(JSON.stringify(table)) });
        await field('확인한 성장 표 버전', comparison).fill('합성 테스트');
        await field('스킬 비용 표 등급', comparison).selectOption('3');
        await field('합성 교본 보유량', comparison).fill('1');
        await projected.getByText(/합성 교본 6 필요 · 부족량 5/).waitFor();
        await projected.getByText(/골드 300 필요/).waitFor();
        const skillDamage = await hpLost(projected);
        assert(skillDamage > 158 * 2, 'must include authored coefficient above the Lv1 damage');
        for (const row of [before, projected]) await row.getByText('스킬 순서', { exact: true }).click();
        const cooldown = async row => Number((await row.getByText(/산타스 프리 남은 쿨타임/).innerText()).match(/(\d+)턴/)[1]);
        const cooldowns = [await cooldown(before), await cooldown(projected)];
        assert.equal(cooldowns[1], cooldowns[0] - 1);
        assert.equal(await dsl(), beforeGrowth);
        await field('스펙 비교 가상 S2 강화', spec).selectOption('');
        await field('탈리스만 성장 목표 강화', spec).fill('10');
        await button('계정과 가상 스펙 비교', spec).click();
        await skillCandidate.getByText(/talisman-mages-charm · 6성 \+10/).waitFor();
        await button('전투 비교로 보내기', skillCandidate).click();
        await comparison.getByRole('button', { name: /^Lv.*대안에 담기/ }).click();
        await button('같은 조건으로 전투 비교', comparison).click();
        const talisman = results.locator('tbody tr').nth(5);
        await talisman.getByText(/Lv\./).waitFor();
        await talisman.getByText(/탈리스만 강화 \+0 → \+10 · 동일 장착품 재조립/).waitFor();
        await talisman.getByText('전체 비용 미확인', { exact: true }).waitFor();
        const finalAp = async row => Number((await row.locator('td').nth(2).innerText()).match(/(\d+) AP/)[1]);
        assert.equal(await finalAp(talisman) - await finalAp(before), 9, 'existing six-star +10 AoE grant must execute');
        assert.equal(await hpLost(talisman), initialDamage, 'special rank does not invent a static attack change');
        assert.equal(await dsl(), initialDsl);
        const talismanInput = { ...req, specPreview: { position: row.position, projectedTalismanEnhancement: 10 } };
        const talismanPreview = await native(talismanInput);
        assert(talismanPreview.ok, JSON.stringify(talismanPreview.error));
        const rowWitness = talismanPreview.data.specPreview.rows.find(x => x.kind === 'growth');
        assert.equal(rowWitness.characterGrowth.battleReady, true);
        assert.deepEqual(rowWitness.characterGrowth.equipmentRanks['talisman-mages-charm'], { stars: 6, enhancement: 10 });
        if (verifyParity) {
            const parity = await page.evaluate(async request => {
                const { WasmExecutionClient, comparableResponse } = await import('/src/execution/client.ts');
                const wasm = new WasmExecutionClient();
                try { return comparableResponse((await wasm.request(request)).response); }
                finally { await wasm.close(); }
            }, talismanInput);
            const comparable = await page.evaluate(async response =>
                (await import('/src/execution/client.ts')).comparableResponse(response), talismanPreview);
            assert.deepEqual(parity, comparable);
        }
        console.log(JSON.stringify({ talismanRank: [0, 10], settledHpLoss: [initialDamage, await hpLost(talisman)],
            finalAp: [await finalAp(before), await finalAp(talisman)] }));
        await button('기준과 A/B 비교', breakthroughRow).click();
        await page.getByText('최초 행동 순서 차이:', { exact: false }).waitFor();
        console.log(JSON.stringify({ location, attack: stats, settledHpLoss: [initialDamage, grownDamage, breakthroughDamage], skillGrowth: { attack: [141, 158], hpLoss: skillDamage, cooldowns }, requestParity: Boolean(sent && verifyParity) }));
    } finally { await page.close(); }
    await verifySpecialInvestmentUi(browser, url, native, location);
}

export async function verifySpecialInvestmentUi(browser, url, native, location = 'server') {
    const specialFiles = inventory.map(doc => {
        const data = JSON.parse(doc.source);
        if (doc.file === 'equipment.json') data['2000125'] = { slot:'exclusive', grade:'test', star:6 };
        else if (doc.file === 'enhance.json') data.expCurves['exclusive|test|6'] = Array.from({length:11}, (_, n) => n * 100);
        else if (doc.file === 'user_item.json') data.ItemList.push({
            ...data.ItemList.find(x => x.ItemUID === 306), ItemUID:307, ItemID:2000125
        });
        else return doc;
        return {...doc,source:JSON.stringify(data)};
    });
    const request = {...req, files:specialFiles};
    const response = await native(request);
    const actor = response.data?.characters.find(x => x.contentId === 'santa-sweetheart-luna');
    assert(actor?.complete, JSON.stringify(response.error ?? actor?.diagnostics));
    const page = await browser.newPage();
    try {
        const button = (name, root = page) => root.getByRole('button', {name,exact:true});
        const field = (name, root = page) => root.getByLabel(name, {exact:true});
        const name = label => page.locator('details[aria-label="' + label + '"]');
        await page.goto(url);
        if (location === 'server') {
            await button('설정').click();
            await field('실행 위치').selectOption('server');
            await page.getByRole('checkbox',{name:'계정 원본 및 인벤토리를 실행 서버로 보내기 허용',exact:true}).check();
        }
        await button('시나리오 빌더').click();
        const fighter = await page.evaluate(async ({actor,version}) =>
            (await import('/src/scenario-builder/draft.ts')).ownedParticipant(actor,version,'blue',false),
        {actor,version:response.data.version});
        const draft = {version:1,seed:'77',limit:'1',teams:['blue','red'],
            libraryRoots:['outerplane/santa-sweetheart-luna','synthetic/reserve','outerplane/talisman-mages-charm'],
            participants:[{...fighter,id:'santa',stats:{...fighter.stats,gauge:'100',ap:'120'}},
                {id:'foe',definition:'reserve',team:'red',stats:{speed:'1',max_hp:'20000'},levels:{},element:'water',
                    equipment:[],immunity:[],restrictions:[]}],
            actions:[{actor:'santa',skill:'santas-spree',burst:'0',targets:''}]};
        await field('초안 파일').setInputFiles({name:'special-investment.json',mimeType:'application/json',buffer:Buffer.from(JSON.stringify(draft))});
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        await button('편성 검증').click();
        await page.getByText(/검증 완료 · 2개 객체/).waitFor();
        await button('보유에서 추가').click();
        await page.getByText('OUTERPLANE 계정 가져오기',{exact:true}).click();
        await field('정적 테이블').setInputFiles(payload(specialFiles.filter(doc => !/^(user_|synchro)/.test(doc.file))));
        await field('계정 JSON').setInputFiles(payload(specialFiles.filter(doc => /^(user_|synchro)/.test(doc.file))));
        await field('이 탭에서 장비 인벤토리도 불러오기 (자동 저장하지 않음)').check();
        await button('스탯 조립').click();
        await field('보유 캐릭터').waitFor();
        await button('가져오기 닫기').click();
        await page.locator('.participant-order button').filter({has:page.locator('[title="santa"]')}).click();

        await button('분석').click();
        await button('목표 분석',page.getByRole('navigation',{name:'분석 도구'})).click();
        const goal = page.getByRole('region',{name:'편성 목표 분석'});
        await field('분석 목표',goal).selectOption('count');
        await field('목표 참가자',goal).selectOption('santa');
        await field('목표 스킬',goal).selectOption('santas-spree');
        await field('비교 조건',goal).selectOption('gte');
        await field('기준값',goal).fill('1');
        await button('현재 양식을 목표로 추가',goal).click();
        await button('시나리오 빌더').click();
        const initial = await page.getByTestId('generated-dsl').textContent();
        const comparison = name('성장 전투 비교'), spec = name('유효 스펙 비교');
        await comparison.getByText('성장·장비의 전투 결과 비교',{exact:true}).click();
        await button('현재 편성을 기준으로 고정',comparison).click();
        await spec.getByText('유효 스펙 비교 (계정 기준)',{exact:true}).click();
        for (const [label,key] of [['전용장비','santa-sweetheart-luna-ee'],['탈리스만','talisman-mages-charm']]) {
            await field(label+' 성장 목표 강화',spec).fill('10');
            await button('계정과 가상 스펙 비교',spec).click();
            const growth = spec.getByRole('region',{name:'유효 스펙 비교 결과'}).locator('li')
                .filter({has:page.getByText(/^가상 캐릭터 성장 ·/)}).first();
            await growth.getByText(new RegExp(key+' · 6성 \\+10')).waitFor();
            await button('전투 비교로 보내기',growth).click();
            await comparison.getByRole('button',{name:/^Lv.*대안에 담기/}).click();
            await field(label+' 성장 목표 강화',spec).fill('');
        }
        // All four pure combinations must run one real reassembled candidate.
        for (const [skill, exclusive, talisman] of [[true,true,false], [true,false,true], [false,true,true], [true,true,true]]) {
            await field('스펙 비교 가상 S2 강화',spec).selectOption(skill ? '3' : '');
            await field('전용장비 성장 목표 강화',spec).fill(exclusive ? '10' : '');
            await field('탈리스만 성장 목표 강화',spec).fill(talisman ? '10' : '');
            await button('계정과 가상 스펙 비교',spec).click();
            const combined = spec.getByRole('region',{name:'유효 스펙 비교 결과'}).locator('li')
                .filter({has:page.getByText(/^가상 캐릭터 성장 ·/)}).first();
            if (skill) await combined.getByText(/S2 Lv.1 → 3/).waitFor();
            await button('전투 비교로 보내기',combined).click();
            await comparison.getByRole('button',{name:/^Lv.*대안에 담기/}).click();
        }
        const material = (id,name,count) => ({item:{id,name:{kr:name}},count});
        const table = {xpCurve:[], affinityCurve:[], limitBreak:{1:[],2:[],3:[]},
            skillUpgrade:{1:[],2:[],3:[{level:2,gold:100,manuals:[material('501','합성 강화석',2)]},
                {level:3,gold:200,manuals:[material('501','합성 강화석',4)]}]},
            specialEquip:{ee:Array.from({length:10},(_,i)=>({level:i+1,gold:100,materials:[material('501','합성 강화석',2)]})),
                talisman:Array.from({length:10},(_,i)=>({level:i+1,gold:50,materials:[material('502','합성 탈리스만 원석',3)]})).filter(x=>x.level!==2)},
            fusion:[]};
        await field('성장 비용 표 JSON',comparison).setInputFiles({name:'special-costs.json',mimeType:'application/json',
            buffer:Buffer.from(JSON.stringify(table))});
        await field('확인한 성장 표 버전',comparison).fill('합성 비용표 privacy marker');
        await field('스킬 비용 표 등급',comparison).selectOption('3');
        const sent = [];
        page.on('request', request => {
            if (request.method() === 'POST' && request.postData()) sent.push(request.postData());
        });
        await field('저장된 분석 목표도 정확 평가',comparison).check();
        await button('같은 조건으로 전투 비교',comparison).click();
        const results = comparison.getByRole('region',{name:'성장 전투 비교 결과'});
        const [base, ee, talisman, skillEe, skillTal, eeTal, triple] = Array.from({length:7},(_,i)=>results.locator('tbody tr').nth(i));
        await ee.getByText(/전용장비 강화 \+0 → \+10 · 동일 장착품 재조립/).waitFor();
        await talisman.getByText(/탈리스만 강화 \+0 → \+10 · 동일 장착품 재조립/).waitFor();
        await skillEe.getByText(/스킬 강화 \+ 전용장비 강화/).waitFor();
        await skillTal.getByText(/스킬 강화 \+ 탈리스만 강화/).waitFor();
        await eeTal.getByText(/전용장비 강화 .*탈리스만 강화/).waitFor();
        await triple.getByText(/스킬 강화 .*전용장비 강화 .*탈리스만 강화/).waitFor();
        await ee.getByText(/골드 1,000 필요 · 부족량 미확인/).waitFor();
        const requestCountBeforeHoldings = sent.length;
        await field('골드 보유량',comparison).fill('1250');
        await ee.getByText(/골드 1,000 필요 · 부족량 0/).waitFor();
        await skillEe.getByText(/골드 1,300 필요 · 부족량 50/).waitFor();
        await skillTal.getByText(/골드 750 확인된 소계 · 부족량 최소 0/).waitFor();
        await eeTal.getByText(/골드 1,450 확인된 소계 · 부족량 최소 200/).waitFor();
        await triple.getByText(/골드 1,750 확인된 소계 · 부족량 최소 500/).waitFor();
        await field('합성 강화석 보유량',comparison).fill('25');
        await ee.getByText(/합성 강화석 20 필요 · 부족량 0/).waitFor();
        await skillEe.getByText(/합성 강화석 26 필요 · 부족량 1/).waitFor();
        await field('합성 탈리스만 원석 보유량',comparison).fill('2');
        await talisman.getByText(/합성 탈리스만 원석 27 확인된 소계 · 부족량 최소 25/).waitFor();
        await triple.getByText(/합성 강화석 26 확인된 소계 · 부족량 최소 1/).waitFor();
        await triple.getByText('전체 비용 미확인',{exact:true}).waitFor();
        assert.equal(sent.length, requestCountBeforeHoldings, 'holding edits must not submit host requests');
        await results.getByRole('columnheader',{name:'목표 성공 확률 범위'}).waitFor();
        if (location === 'server') {
            const goalRequests = sent.map(body=>JSON.parse(body)).filter(body=>body.op==='analyze_conditions');
            assert.equal(goalRequests.length,7);
            for (const request of goalRequests) {
                assert.deepEqual(request.goals,goalRequests[0].goals);
                assert.deepEqual(request.constraints,goalRequests[0].constraints);
                assert.deepEqual(request.horizon,goalRequests[0].horizon);
            }
            assert(goalRequests.every(request=>request.documents.some(doc=>doc.source.includes('(seed 77)'))));
        }
        assert(sent.every(body => !body.includes('privacy marker') && !body.includes('합성 강화석') && !body.includes('합성 탈리스만 원석')));
        const hp = async row => Number((await row.locator('td').nth(1).innerText()).split(' (기준 대비')[0].replaceAll(',',''));
        const ap = async row => Number((await row.locator('td').nth(2).innerText()).match(/(\d+) AP/)[1]);
        assert(await hp(ee) > await hp(base));
        assert.equal(await ap(talisman)-await ap(base),9);
        assert(await hp(skillEe) > await hp(ee));
        assert.equal(await ap(eeTal)-await ap(ee),9);
        assert.equal(await hp(eeTal),await hp(ee));
        assert.equal(await hp(triple),await hp(skillEe));
        assert.equal(await page.getByTestId('generated-dsl').textContent(), initial);
        console.log('Special equipment investment', JSON.stringify({location, eeDamage:[await hp(base),await hp(ee)],
            talismanAp:[await ap(base),await ap(talisman)], combinedDamage:await hp(triple), combinedAp:await ap(triple), originalUnchanged:true}));
    } finally {await page.close();}
}

const invoked = process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1];
if (invoked) {
    const root = fileURLToPath(new URL('../', import.meta.url));
    const configuration = process.env.BATTLELAB_CONFIGURATION ?? 'Debug';
    const location = process.env.BATTLELAB_GROWTH_TEST_LOCATION ?? 'server';
    const host = await browserHost(root, location === 'server', configuration);
    const native = nativeRuntime(configuration);
    let browser;
    try {
        await host.listen();
        browser = await chromium.launch({ executablePath: process.env.BATTLELAB_CHROMIUM });
        if (process.argv.includes('--special-only')) await verifySpecialInvestmentUi(browser, host.resolvedUrls.local[0], native.request, location);
        else await verifyEquipmentGrowthUi(browser, host.resolvedUrls.local[0], native.request, location,
            process.env.BATTLELAB_GROWTH_PARITY !== 'native-only');
    } finally {
        native.close();
        await browser?.close();
        await host.close();
    }
}
