import { openAnalysis } from './workbench-nav.mjs';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { santaDraft } from './verify-analysis-ui.mjs';

const fixture = { file: 'workspace-synthetic.battle', source: '(unit reserve (stats (speed 100) (max_hp 10000)) (skill rest (input_targets none)))' };
const file = (name, data) => ({ name, mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(data)) });
export async function verifyWorkspace(browser, url, native, setup = async () => {}) {
    const context = await browser.newContext({ viewport: {width: 1280, height: 900} });
    const page = await context.newPage();
    const webErrors = [];
    page.on('pageerror', error => webErrors.push(error.message));
    page.on('dialog', dialog => void dialog.accept());
    await page.addInitScript(doc => {
        if (!sessionStorage.getItem('d31-init')) {
            sessionStorage.setItem('battlelab.workspace.v1', JSON.stringify({ version: 1, fixture: '', documents: [doc],
                active: 0, theme: 'dark', last: null, branches: [] }));
            sessionStorage.setItem('d31-init', '1');
        }
    }, { file: fixture.file, source: '; initial workspace source' });
    await setup(page);
    const button = (name, root = page) => root.getByRole('button', { name, exact: true });
    const workspace = page.getByRole('region', { name: '저장 작업공간' });
    const goal = page.getByRole('region', { name: '편성 목표 분석' });
    async function building(success) {
        await button('시나리오 빌더').click();
        await page.getByLabel('초안 파일', {exact: true}).setInputFiles(file('d18.json', santaDraft(success)));
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        await button('편성 검증').click();
        await page.getByText(/검증 완료 · 3개 객체/).waitFor();
    }
    async function save(type, title) {
        await button('작업공간').click();
        await workspace.getByLabel('저장할 자료').selectOption(type);
        await workspace.getByLabel('새 작업 이름').fill(title);
        await button('현재 작업 저장', workspace).click();
        await button(title, workspace).waitFor();
        const info = await button(title, workspace).evaluate(el => el.closest('li').querySelector('time').dateTime);
        assert(info);
    }
    async function saved(title) {
        await button(title, workspace).click();
        await workspace.getByRole('heading', { name: title, exact: true }).waitFor();
    }
    async function exported() {
        const event = page.waitForEvent('download');
        await button('작업 JSON 내보내기', workspace).click();
        return JSON.parse(await readFile(await (await event).path(), 'utf8'));
    }
    try {
        await page.goto(url);
        await building(true);
        await save('lineup', '산타 200');
        await button('복제', workspace).click();
        await workspace.getByRole('heading', { name: '산타 200 복제', exact: true }).waitFor();
        // Reopen the already-selected record to exercise the async read/edit boundary.
        await saved('산타 200 복제');
        await workspace.locator('input[aria-label="저장 이름"]:enabled').waitFor();
        await workspace.getByLabel('저장 이름').fill('복제된 원본');
        await workspace.getByLabel('저장 설명').fill('다른 이름으로 별도 저장');
        await button('이름·설명 저장', workspace).click();
        await workspace.getByRole('heading', { name: '복제된 원본', exact: true }).waitFor();
        await button('복제된 원본', workspace).waitFor();
        await saved('산타 200');
        const base = await exported();
        assert.equal(base.version, 1);
        assert.equal(base.payload.draft.participants[0].stats.ap, '150');

        await building(false);
        await save('lineup', '산타 199');
        const contrast = await exported();
        assert.equal(contrast.payload.draft.participants[0].stats.ap, '149');
        assert.notEqual(base.info.id, contrast.info.id);

        // Restore the saved authored lineup, then verify an actual content outcome.
        await saved('산타 200');
        await button('원본 작업 열기', workspace).click();
        await button('콘텐츠 검증').click();
        await button('편성 검증').click();
        await page.getByText(/검증 완료 · 3개 객체/).waitFor();
        await openAnalysis(page);
        await goal.getByLabel('목표 참가자', {exact: true}).selectOption('santa');
        await goal.getByLabel('목표 스킬', {exact: true}).selectOption('gifty-holiday');
        await goal.getByLabel('기준값', {exact: true}).fill('2');
        await button('목표 분석 실행', goal).click();
        await goal.getByText('성공 1 경로', {exact: true}).waitFor();
        await save('analysis', '궁극기 두 번');
        const analysis = await exported();
        const replay = await native(analysis.payload.result.input);
        assert(replay.ok, JSON.stringify(replay.error));
        assert.equal(replay.data.statistics.successPaths, 1);
        assert.equal(analysis.payload.result.statistics.successPaths, 1);
        await button('저장 입력으로 재실행', workspace).click();
        await workspace.getByLabel('재실행 결과').waitFor();
        await workspace.getByText('목표·제약을 편집한 파생 작업 만들기', {exact:true}).click();
        const goalEditor = workspace.getByLabel('목표·제약 JSON');
        const edited = JSON.parse(await goalEditor.inputValue());
        edited.goals[0].name = '새 창의 목표';
        await goalEditor.fill(JSON.stringify(edited));
        await button('편집한 목표를 별도 저장', workspace).click();
        await saved('궁극기 두 번 목표 변형');
        const derived = await exported();
        assert.equal(derived.payload.request.goals[0].name, '새 창의 목표');
        assert.deepEqual(derived.payload.request.documents, analysis.payload.result.input.documents);
        await button('시나리오 빌더').click();
        await button('계획 일괄 실행').click();
        await page.getByTestId('unit-santa').waitFor();
        await save('batch', '성공 실행');

        await building(false);
        await button('계획 일괄 실행').click();
        await page.getByTestId('unit-santa').waitFor();
        await save('batch', '실패 실행');

        // Use the normal step engine and its existing kifu restore after reload.
        await button('전투 시뮬레이터').click();
        await button('고급 DSL 편집').click();
        await page.locator('.cm-content').fill(`
(unit actor (stats (speed 110) (max_hp 100))
  (skill tap (input_targets none) (effect hit (targets enemies (damage 5))))
  (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 2)
  (fighter a actor blue (gauge 100))
  (fighter b actor red (gauge 95))
  (act a tap) (act b wait))
`);
        await page.locator('#prepare').click();
        await button('다음 단계').click();
        await button('이번 행동만 자동 선택').click();
        await page.locator('#status').getByText('실행 가능', {exact: true}).waitFor();
        await save('kifu', '저장 기보');

        const gear = JSON.parse(await readFile(new URL('../../examples/analysis/gear-result.json', import.meta.url), 'utf8'));
        await workspace.getByLabel('작업 JSON 가져오기').setInputFiles(file('장비-요약.json', {
            format: 'battlelab-gear-optimization', version: 1, redacted: false,
            request: { ...gear.input, inventory: { files: [{ file: 'secret.json', source: 'PRIVATE_RAW_INVENTORY' }] } },
            result: { ...gear, input: { ...gear.input, inventory: { files: ['PRIVATE_NESTED_INVENTORY'] } } }
        }));
        await saved('장비-요약.json');
        const privacy = await exported();
        assert.equal(privacy.payload.kind, 'gear');
        assert.equal(privacy.payload.result.candidates.length, gear.candidates.length);
        assert.equal(privacy.payload.result.baseline.assignment[0].characterId, '1');
        assert.equal(privacy.payload.result.baseline.assignment[0].itemId, '1');
        assert(!JSON.stringify(privacy).includes('PRIVATE_'));
        assert(!Object.hasOwn(privacy.payload.result.input, 'inventory'));

        await workspace.getByLabel('작업 JSON 가져오기').setInputFiles(file('future.json', { ...base, version: 99 }));
        await workspace.getByRole('alert').getByText(/지원하지 않는 저장 형식 버전/).waitFor();
        await workspace.getByLabel('작업 JSON 가져오기').setInputFiles(file('reopened.json', base));
        await workspace.getByRole('heading', { name:'산타 200', exact: true }).waitFor();
        assert.equal(await button('산타 200', workspace).count(), 2);

        await page.evaluate(() => sessionStorage.clear());
        await page.reload();
        await button('작업공간').click();
        await saved('저장 기보');
        await button('원본 작업 열기', workspace).click();
        await page.getByTestId('unit-a').waitFor();
        assert.equal(await page.getByTestId('runtime-error').count(), 0);
        await button('작업공간').click();
        await workspace.getByLabel('자료 분류').selectOption('batch');
        const a = await workspace.getByLabel('저장 실행 A').locator('option', { hasText:'성공 실행' }).getAttribute('value');
        const b = await workspace.getByLabel('저장 실행 B').locator('option', { hasText:'실패 실행' }).getAttribute('value');
        await workspace.getByLabel('저장 실행 A').selectOption(a);
        await workspace.getByLabel('저장 실행 B').selectOption(b);
        await button('저장된 두 실행 비교', workspace).click();
        const comparison = page.getByRole('region', { name:'전투 실행 비교' });
        await comparison.getByText(/최초 행동 내용 차이: 있음/).waitFor();
        await save('comparison', 'AP 경계 비교');
        await page.evaluate(() => sessionStorage.clear());
        await page.reload();
        await button('작업공간').click();
        await saved('AP 경계 비교');
        await button('원본 작업 열기', workspace).click();
        await comparison.getByText(/최초 행동 내용 차이: 있음/).waitFor();
        assert.deepEqual(webErrors, []);
    } finally { await context.close(); }
}
