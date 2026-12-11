import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { santaDraft } from './verify-analysis-ui.mjs';

export async function verifyInverseUi(browser, url, native, init) {
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    if (init) await init(page);
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    const button = (name, root = page) => root.getByRole('button', { name, exact: true });
    const goal = page.getByRole('region', { name: '편성 목표 분석' });
    const inverse = page.getByRole('region', { name: '스탯 역탐색', exact: true });
    const result = inverse.getByRole('region', { name: '역탐색 결과' });
    const field = (name, root = inverse) => root.getByLabel(name, { exact: true });
    const select = (name, value, root) => field(name, root).selectOption(value);
    const fill = (name, value, root) => field(name, root).fill(value);
    const search = () => button('역탐색 실행', inverse).click();
    async function load(draft) {
        await field('초안 파일', page).setInputFiles({
            name: 'd26-synthetic.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(draft))
        });
        await button('콘텐츠 검증').click();
        await button('편성 검증').click();
        await page.getByText(/검증 완료 · 3개 객체/).waitFor();
    }
    async function checkExport() {
        const pending = page.waitForEvent('download');
        await button('역탐색 요청과 결과 내보내기', result).click();
        const exported = JSON.parse(await readFile(await (await pending).path(), 'utf8'));
        const replay = await native(exported.request);
        assert(replay.ok, JSON.stringify(replay.error));
        const { engine: browserEngine, ...browserResult } = exported.result;
        const { engine: nativeEngine, ...nativeResult } = replay.data;
        assert(browserEngine && nativeEngine);
        assert.deepEqual(browserResult, nativeResult);
        return exported;
    }
    try {
        await page.goto(url);
        await button('시나리오 빌더').click();
        const draft = santaDraft(true);
        draft.participants[0].stats.ap = '149';
        await load(draft);
        await page.getByText('스탯 역탐색', { exact: true }).click();
        await select('목표 참가자', 'santa', goal);
        await select('목표 스킬', 'gifty-holiday', goal);
        await select('비교 조건', 'eq', goal);
        await fill('기준값', '2', goal);
        await select('변수 1 스탯', 'initial_ap');
        await fill('변수 1 후보', '150,149');
        await select('행동 정책', 'priorities');
        await button('기존 행동 계획 복사', inverse).click();
        // Permit the cheaper S1 when B3 is illegal and the eventual Delta fallback.
        await button('우선 행동 추가', inverse).click();
        await select('우선순위 5 스킬', 'santa-cannon');
        await select('우선순위 5 대상', ['foe']);
        await button('우선 행동 추가', inverse).click();
        await select('우선순위 6 참가자', 'delta');
        await select('우선순위 6 스킬', 'delta-burst');
        await select('우선순위 6 대상', ['foe']);
        await fill('조합 한도', '1');
        await search();
        await button('149 · 미탐색', result).waitFor();
        await result.getByText(/요청 격자 내 최소성 미증명/).waitFor();
        await fill('조합 한도', '2');
        await search();
        await button('149 · 실패', result).waitFor();
        await result.getByText(/요청 격자 내 최소성 증명/).waitFor();
        const ap = await checkExport();
        assert.deepEqual(ap.result.minimumObserved, ['150']);
        assert.equal(ap.result.boundaries.length, 1);
        await button('150 · 성공', result).click();
        await result.getByText('santa · 초기 AP: 149 → 150', { exact: true }).waitFor();
        await fill('직접 행동 깊이', '3', goal);
        assert(await button('선택 후보를 편성에 적용', result).isDisabled(), 'A changed goal horizon invalidates application');
        await result.getByText(/입력과 다릅니다/).waitFor();
        await fill('직접 행동 깊이', '4', goal);
        await button('선택 후보를 편성에 적용', result).click();
        assert.match(await page.getByTestId('generated-dsl').textContent(), /\(ap 150\)/);
        await button('적용 편성으로 계획 재실행', inverse).click();
        await page.getByTestId('unit-santa').waitFor();
        await button('시나리오 빌더').click();
        await button('기존 편성으로 복귀', inverse).click();
        assert.match(await page.getByTestId('generated-dsl').textContent(), /\(ap 149\)/);

        const gift = santaDraft(true);
        gift.actions = [{ actor: 'santa', skill: 'santa-cannon', burst: '0', targets: 'foe' }];
        await load(gift);
        await select('분석 목표', 'status', goal);
        await select('상태', 'santa-luna-gift-boxes', goal);
        await select('상태 집계 방식', 'status_stacks', goal);
        await fill('직접 행동 깊이', '1', goal);
        await fill('기준값', '3', goal);
        await select('역탐색 방식', 'exact');
        await select('행동 정책', 'recorded');
        await select('변수 1 스탯', 'skill_level');
        await select('변수 1 스킬', 'santa-cannon');
        await select('변수 1 입력 방식', 'range');
        await fill('변수 1 최소', '1');
        await fill('변수 1 최대', '5');
        await fill('변수 1 간격', '2');
        await button('변수 추가', inverse).click();
        await fill('변수 2 후보', '230');
        await fill('성공 기준 (%)', '75');
        await fill('조합 한도', '3');
        await fill('확률 분기 한도', '0');
        await search();
        await button('1 / 230 · 미확정', result.getByRole('table', { name: '역탐색 후보' })).waitFor();
        await result.getByText(/확인된 최소 후보: 5 \/ 230/).waitFor();
        await result.getByText(/요청 격자 내 최소성 미증명/).waitFor();
        await fill('확률 분기 한도', '32');
        await search();
        await result.getByText(/확인된 최소 후보: 3 \/ 230/).waitFor();
        await result.getByText(/정확 평가 · 성공 확률 3\/5 ~ 3\/5/).waitFor();
        await result.getByText('두 변수 후보 격자', { exact: true }).click();
        await button('1 / 230 · 실패', result.getByRole('table', { name: '두 변수 후보 격자' })).waitFor();
        const exact = await checkExport();
        assert.deepEqual(exact.result.minimumObserved, ['3', '230']);
        assert.deepEqual(exact.request.variables[0].range, { start: 1, end: 5, step: 2 });
        await fill('성공 기준 (%)', '80.000001');
        await search();
        await result.getByText(/확인된 최소 후보: 5 \/ 230/).waitFor();
        const narrow = await checkExport();
        assert.deepEqual(narrow.request.minSuccess, { numerator: '80000001', denominator: '100000000' });
        await fill('기준값', '4', goal);
        await button('현재 목표를 제약으로 복사', inverse).click();
        await fill('기준값', '3', goal);
        await search();
        await button('1 / 230 · 제약 제외', result.getByRole('table', { name: '역탐색 후보' })).waitFor();
        const excluded = await checkExport();
        assert.equal(excluded.request.constraints[0].condition.value, 4);
        assert.equal(excluded.request.goals[0].condition.value, 3);
        assert.deepEqual(errors, []);
    } finally {
        await page.close();
    }
}
