import { openAdvancedGoals, openAnalysis } from './workbench-nav.mjs';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { santaDraft } from './verify-analysis-ui.mjs';

const gear = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
const json = (name, source) => ({ name, mimeType: 'application/json', buffer: Buffer.from(source) });
const draftKey = 'battlelab.builder.v1';

export async function verifyPartyUi(browser, url, native, setup = async () => {}) {
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    const button = (name, scope = page) => scope.getByRole('button', { name, exact: true });
    const panel = page.getByRole('region', { name: '파티 구성 최적화', exact: true });
    const results = panel.getByRole('region', { name: '파티 최적화 결과', exact: true });
    const slot = panel.getByRole('group', { name: 'delta 슬롯 후보', exact: true });
    const goals = page.getByRole('region', { name: '편성 목표 분석', exact: true });
    const execution = page.getByRole('region', { name: '실행 위치 설정', exact: true });
    const host = page.getByLabel('실행 위치', { exact: true });
    const readDraft = () => page.evaluate(key => JSON.parse(sessionStorage.getItem(key)), draftKey);
    const errors = [];
    const requests = [];
    page.on('pageerror', error => errors.push(error.message));
    page.on('request', request => {
        if (request.url().endsWith('/execute/optimize_party')) requests.push(request.postDataJSON());
    });
    await page.addInitScript(data => {
        sessionStorage.setItem('battlelab.workspace.v1', JSON.stringify({
            version: 1, fixture: '', documents: [{ file: 'empty.battle', source: '' }], active: 0, theme: 'dark', last: null, branches: []
        }));
        sessionStorage.setItem('battlelab.builder.v1', JSON.stringify(data));
    }, santaDraft(true));
    await setup(page);
    const download = async (label, scope = page) => {
        const pending = page.waitForEvent('download');
        await button(label, scope).click();
        return JSON.parse(await readFile(await (await pending).path(), 'utf8'));
    };
    const waitIdle = async () => page.locator('#status').getByText('실행 가능', { exact: true }).waitFor();
    try {
        await page.goto(url);
        await button('시나리오 빌더').click();
        await button('콘텐츠 검증').click();
        await button('편성 검증').click();
        await openAnalysis(page, '파티 최적화');
        await openAdvancedGoals(page);
        await goals.getByText('분석 조건 텍스트 (Analysis DSL)', { exact: true }).click();
        await goals.getByRole('textbox', { name: '분석 조건 텍스트', exact: true }).fill(
            'GOAL "산타 S3 두 번" AT FINAL: COUNT SKILL "santa" USING "gifty-holiday" AS selected >= 2');
        await button('텍스트를 GUI에 적용', goals).click();
        await page.getByText('파티 구성 최적화', { exact: true }).click();
        await panel.getByLabel(/슬롯 delta 교체/).check();
        await panel.getByLabel('파티 행동 정책', { exact: true }).selectOption('recorded');
        await panel.getByLabel('파티 목적함수', { exact: true }).selectOption('attack');
        await panel.getByLabel('목적함수 참가자', { exact: true }).selectOption('delta');

        // First candidate is the original Delta (explicitly included). Second is a
        // different stat configuration. The map positions remain santa/delta/foe.
        await button('시나리오 빌더').click();
        await page.locator('.participant-order button').filter({ has: page.locator('[title=delta]') }).click();
        await openAnalysis(page, '파티 최적화');
        await button('선택한 참가자 설정을 후보로 복사', panel).click();
        await slot.getByLabel(/후보 1 ·/).check();
        await panel.getByLabel('후보 정의', { exact: true }).selectOption('delta');
        await button('직접 후보 설정', panel).click();
        for (const [key, value] of Object.entries({ 속도: '200', '최대 HP': '1000', 공격력: '25', '초기 행동 게이지': '95', '치명 확률': '0%', '초월 단계': '6' }))
            await panel.getByLabel('후보 ' + key, { exact: true }).fill(value);
        await panel.getByLabel('후보 forbidden-technique 강화', { exact: true }).selectOption('5');
        await button('직접 후보 추가', panel).click();
        await slot.getByLabel(/후보 2 ·/).check();

        // Same real Santa definition as the fixed DPS: build candidate via Import,
        // then show that a different opaque instance doesn't defeat definition dedupe.
        await button('내 계정 자료 열기').click();
        await page.getByText('OUTERPLANE 계정 가져오기', { exact: true }).click();
        await page.locator('input[name=tables]').setInputFiles(gear.inventory.files.filter(row => !/^(user_|synchro)/.test(row.file))
            .map(row => json(row.file, row.source)));
        await page.locator('input[name=account]').setInputFiles(gear.inventory.files.filter(row => /^(user_|synchro)/.test(row.file))
            .map(row => json(row.file, row.source)));
        await button('스탯 조립').click();
        await page.getByLabel('보유 캐릭터', { exact: true }).waitFor();
        await button('가져오기 닫기').click();
        await panel.getByLabel('파티용 보유 캐릭터', { exact: true }).selectOption('1');
        await button('보유 후보 추가', panel).click();
        await slot.getByLabel(/후보 3 ·/).check();
        await panel.getByLabel('편성 평가 예산', { exact: true }).fill('1');
        await openAnalysis(page, '파티 최적화');
        await button('파티 최적화 실행', panel).click();
        await results.getByText(/전체 3 · 합법 2 · 평가 1 · 완료 1 · 미탐색 1/).waitFor();
        await results.getByText(/최적성 미증명/).waitFor();

        await panel.getByLabel('편성 평가 예산', { exact: true }).fill('4');
        await openAnalysis(page, '파티 최적화');
        await button('파티 최적화 실행', panel).click();
        await results.getByText(/전체 3 · 합법 2 · 평가 2 · 완료 2 · 미탐색 0/).waitFor();
        await results.getByText(/확인된 최선: 후보 편성 2 · 최적성 증명됨/).waitFor();
        const wasm = (await download('파티 요청과 결과 내보내기', panel)).result;
        const req = wasm.input;
        assert.equal(req.goals[0].name, '산타 S3 두 번');
        assert.equal(req.slots[0].actorId, 'delta');
        assert.deepEqual(wasm.candidates[1].assignment.map(row => row.actorId), ['santa','delta','foe']);
        assert.equal(wasm.candidates[1].objective.numerator, '25');
        assert.equal(wasm.baseline.objective.numerator, '15');
        assert.match(req.slots[0].candidates[2].fighter, /\(stat_source assembled\)/);
        assert(!('inventory' in req) && !('files' in req));
        assert.equal(requests.length, 0);

        const before = await readDraft();
        await button('선택한 파티 적용', panel).click();
        await panel.getByText(/평가한 후보를 편성에 적용/).waitFor();
        const after = await readDraft();
        assert.deepEqual(after.participants.map(p => p.id), before.participants.map(p => p.id));
        assert.deepEqual(after.participants[0], before.participants[0]);
        assert.deepEqual(after.participants[2], before.participants[2]);
        assert.equal(after.participants[1].stats.attack, '25');
        assert.equal(after.participants[1].levels['forbidden-technique'], '5');
        assert.deepEqual(after.actions, before.actions);
        await button('적용한 파티로 전투', panel).click();
        await page.getByTestId('unit-delta').waitFor();
        await page.getByText('전투 기여도', { exact: true }).waitFor();
        await openAnalysis(page, '파티 최적화');
        await button('파티 적용 원복', panel).click();
        assert.deepEqual(await readDraft(), before);

        await button('설정').click();
        await host.selectOption('server');
        assert.equal(await execution.getByRole('checkbox', { name: '계정 원본 및 인벤토리를 실행 서버로 보내기 허용' }).isChecked(), false);
        await openAnalysis(page, '파티 최적화');
        await button('파티 최적화 실행', panel).click();
        await waitIdle();
        assert.equal(requests.length, 1, 'server execution uses D33, with no raw-account transfer opt-in');
        const http = (await download('파티 요청과 결과 내보내기', panel)).result;
        const strip = ({ engine, ...data }) => data;
        assert.deepEqual(strip(http), strip(wasm));
        const cli = await native(req);
        assert(cli.ok, JSON.stringify(cli.error));
        assert.deepEqual(strip(cli.data), strip(wasm));

        // Saved output can be replayed without restoring the raw account or altering the active draft.
        await button('작업공간').click();
        const workspace = page.getByRole('region', {name:'저장 작업공간'});
        await workspace.getByLabel('저장할 자료').selectOption('party');
        await workspace.getByLabel('새 작업 이름').fill('파티 회귀 사례');
        await button('현재 작업 저장', workspace).click();
        await workspace.getByRole('heading', { name: '파티 회귀 사례', exact: true }).waitFor();
        await button('저장 입력으로 재실행', workspace).click();
        await workspace.getByLabel('재실행 결과').getByText(/평가 2개/).waitFor();
        await button('로컬 서버에 복사', workspace).click();
        await workspace.getByRole('status').getByText('로컬 서버에 복사했습니다.').waitFor();
        await workspace.getByLabel('저장 위치', { exact: true }).selectOption('server');
        await button('파티 회귀 사례', workspace).click();
        await workspace.getByRole('heading', { name: '파티 회귀 사례', exact: true }).waitFor();
        const saved = await download('작업 JSON 내보내기', workspace);
        assert.equal(saved.payload.kind, 'party');
        assert.equal(saved.payload.result.input.slots[0].actorId, 'delta');

        await openAnalysis(page, '파티 최적화');
        await panel.getByLabel('중복 정책', { exact: true }).selectOption('allow');
        await openAnalysis(page, '파티 최적화');
        await button('파티 최적화 실행', panel).click();
        await results.getByText(/전체 3 · 합법 3 · 평가 3/).waitFor();
        await results.getByRole('button', { name: /후보 편성 3 · 실행 오류/ }).click();
        await results.getByTestId('party-selected').getByText(/unknown_skill/).waitFor();
        await panel.getByLabel('중복 정책', { exact: true }).selectOption('definition');
        await panel.getByLabel('파티 평가 방식', { exact: true }).selectOption('exact');
        await goals.getByLabel('직접 행동 깊이', { exact: true }).fill('0');
        await goals.getByRole('textbox', { name: '분석 조건 텍스트', exact: true }).fill(
            'GOAL "관측 경계" AFTER 1 OF SKILL "santa" USING "gifty-holiday" AS selected: AP "santa" >= 0');
        await button('텍스트를 GUI에 적용', goals).click();
        await openAnalysis(page, '파티 최적화');
        await button('파티 최적화 실행', panel).click();
        await results.getByRole('button', { name: /후보 편성 1 · 미확정/ }).waitFor();
        const exact = (await download('파티 요청과 결과 내보내기', panel)).result;
        assert.equal(exact.input.mode, 'exact');
        assert.equal(exact.baseline.verdict, 'undetermined');
        assert.equal(exact.isProvenOptimal, false);

        // Applying an imported Santa keeps the assembled source and all of its equipment.
        const noPlan = { ...before, actions: [] };
        await button('시나리오 빌더').click();
        await page.getByLabel('초안 파일', { exact: true }).setInputFiles(json('party-no-plan.json', JSON.stringify(noPlan)));
        await button('콘텐츠 검증').click();
        await button('편성 검증').click();
        await openAnalysis(page, '파티 최적화');
        await panel.getByLabel(/슬롯 delta 교체/).uncheck();
        await panel.getByLabel(/슬롯 santa 교체/).check();
        await panel.getByRole('group', { name: 'santa 슬롯 후보', exact: true }).getByLabel(/후보 3 ·/).check();
        await panel.getByLabel('파티 행동 정책', { exact: true }).selectOption('first_legal');
        await goals.getByRole('textbox', { name: '분석 조건 텍스트', exact: true }).fill(
            'GOAL "조립 속도" AT FINAL: STAT "santa" speed >= 0');
        await button('텍스트를 GUI에 적용', goals).click();
        await openAnalysis(page, '파티 최적화');
        await button('파티 최적화 실행', panel).click();
        await results.getByText(/전체 1 · 합법 1 · 평가 1/).waitFor();
        await button('선택한 파티 적용', panel).click();
        await panel.getByText(/평가한 후보를 편성에 적용/).waitFor();
        const applied = (await readDraft()).participants[0];
        assert.equal(applied.imported.version.resource, gear.inventory.version.resource);
        assert.equal(applied.stats.speed, '230');
        assert.equal(applied.stats.attack, '141');
        assert(applied.equipment.includes('talisman-mages-charm'));
        await button('파티 적용 원복', panel).click();
        assert.deepEqual(await readDraft(), noPlan);
        // The preset preserves slots, excludes the fixed Santa, and assigns the Delta
        // and explicit current build in one operation without changing the draft.
        await panel.getByText('보유 파티 후보 자동 제안', { exact: true }).click();
        await panel.getByLabel(/\(delta\) 제안 슬롯/).check();
        await panel.getByText(/고정 슬롯과 정의 중복 제외 1명/).waitFor();
        const proposal = panel.getByRole('list', { name: '파티 제안 미리보기' });
        assert.match(await proposal.textContent(), /현재 설정/);
        await button('선택한 슬롯과 후보를 제안으로 교체', panel).click();
        await panel.getByText(/선택한 슬롯에 후보를 배정했습니다/).waitFor();
        assert.equal(await slot.locator('input:checked').count(), 2);
        assert.deepEqual(await readDraft(), noPlan);
        await button('파티 최적화 실행', panel).click();
        await results.getByText(/전체 2 · 합법 2 · 평가 2/).waitFor();

        await panel.getByLabel('파티 목적함수', { exact: true }).selectOption('damage');
        await panel.getByLabel('누적 피해 최적화 방향', { exact: true }).selectOption('minimize');
        await panel.getByLabel('피해 출처', { exact: true }).selectOption('t:blue');
        await panel.getByLabel('피해 대상', { exact: true }).selectOption('a:foe');
        await button('파티 최적화 실행', panel).click();
        await results.getByText(/실행한 목적함수:.*누적 HP 피해 기대값 최소화/).waitFor();
        const damage = await download('파티 요청과 결과 내보내기', panel);
        assert.deepEqual(damage.result.input.objective, { kind: 'damage', direction: 'minimize',
            metric: { kind: 'damage', source: { teamId: 'blue' }, target: { actorId: 'foe' } } });

        assert.deepEqual(errors, []);
    } finally { await page.close(); }
    console.log('D37 Santa/Delta: D36 goals, imported assembled candidates, fixed order, Seed parity, Exact Unknown, apply/undo and workspace replay verified.');
}
