import { openAnalysis } from './workbench-nav.mjs';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { santaDraft } from './verify-analysis-ui.mjs';

export async function verifyInverseUi(browser, url, native, init, location = "wasm") {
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
        await button('시나리오 빌더').click();
        await field('초안 파일', page).setInputFiles({
            name: 'd26-synthetic.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(draft))
        });
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        await button('편성 검증').click();
        await page.getByText(/검증 완료 · 3개 객체/).waitFor();
        await openAnalysis(page, '스탯 역탐색');
        const summary = goal.locator('summary').getByText('스탯 역탐색', { exact: true });
        if (!await summary.evaluate(el => el.parentElement.open)) await summary.click();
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
        if (location === "server") {
            await button('설정').click();
            await page.getByLabel('실행 위치', { exact: true }).selectOption('server');
        }
        await button('시나리오 빌더').click();
        const draft = santaDraft(true);
        draft.participants[0].stats.ap = '149';
        await load(draft);
        await select('목표 참가자', 'santa', goal);
        await select('목표 스킬', 'gifty-holiday', goal);
        await select('비교 조건', 'eq', goal);
        await fill('기준값', '2', goal);
        await select('변수 1 스탯', 'initial_ap');
        await inverse.getByText('변수 1 현재 입력: 149', { exact: true }).waitFor();
        assert.equal(await field('변수 1 후보').inputValue(), '144, 149, 154');
        await button('변수 추가', inverse).click();
        assert.equal(await field('변수 2 스탯').inputValue(), 'speed');
        assert(await field('변수 2 스탯').locator('option[value=initial_ap]').evaluate(option => option.disabled));
        await fill('조합 한도', '6');
        const preflight = inverse.getByRole('region', { name: '탐색 사전 확인' });
        await preflight.getByText(/후보 3 × 3 = 9개.*평가 예산 6개.*미탐색 최소 3개/).waitFor();
        await fill('변수 1 후보', '144, 144, 149, 154');
        await preflight.getByText(/후보 3 × 3 = 9개/).waitFor();
        await select('변수 2 입력 방식', 'range');
        await fill('변수 2 최소', '100.1');
        await fill('변수 2 최대', '100.3');
        await fill('변수 2 간격', '0.1');
        await preflight.getByText(/후보 3 × 3 = 9개/).waitFor();
        await fill('변수 1 후보', Array.from({ length: 64 }, (_, i) => i + 1).join(', '));
        await fill('변수 2 최대', '100.5');
        await preflight.getByText(/후보 64 × 5 = 320개/).waitFor();
        assert(await button('역탐색 실행', inverse).isDisabled());
        await preflight.getByRole('alert').filter({ hasText: '전체 후보는 최대 256개입니다' }).waitFor();
        await button('변수 2 현재값 기준으로 채우기', inverse).click();
        assert(await button('역탐색 실행', inverse).isEnabled());
        await button('변수 2 제거', inverse).click();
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
        await result.getByText('실행한 목표와 제약', { exact: true }).click();
        await result.getByRole('list', { name: '실행한 분석 조건' }).getByText(/산타 걸프렌드 루나.*기프티 홀리데이/).waitFor();
        const ap = await checkExport();
        assert.equal(ap.request.goals[0].condition.metric.event.actorId, 'santa');
        assert.equal(ap.request.goals[0].condition.metric.event.skillId, 'gifty-holiday');
        assert.deepEqual(ap.result.minimumObserved, ['150']);
        assert.equal(ap.result.boundaries.length, 1);
        await field('누적 정산 피해로도 순위 매기기').check();
        await select('피해 출처', 'a:santa');
        await select('피해 대상', 't:red');
        await search();
        await result.getByText(/피해 최선 후보: 150/).waitFor();
        const ranked = await checkExport();
        assert.deepEqual(ranked.request.objective, { kind: 'damage', direction: 'maximize',
            metric: { kind: 'damage', source: { actorId: 'santa' }, target: { teamId: 'red' } } });
        assert(Number(ranked.result.candidates[ranked.result.bestIndex].objective.numerator) > 0);
        await button('150 · 성공', result).click();
        await result.getByText('산타 걸프렌드 루나 · 초기 AP: 149 → 150', { exact: true }).waitFor();
        await fill('직접 행동 깊이', '3', goal);
        assert(await button('선택 후보를 편성에 적용', result).isDisabled(), 'A changed goal horizon invalidates application');
        await result.getByText(/입력과 다릅니다/).waitFor();
        await fill('직접 행동 깊이', '4', goal);
        await button('선택 후보를 편성에 적용', result).click();
        assert.match(await page.getByTestId('generated-dsl').textContent(), /\(ap 150\)/);
        await button('적용 편성으로 계획 재실행', inverse).click();
        await page.getByTestId('unit-santa').waitFor();
        await button('시나리오 빌더').click();
        await openAnalysis(page, '스탯 역탐색');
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
        assert.equal(exact.request.goals[0].condition.metric.statusId, 'santa-luna-gift-boxes');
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
    await verifyBoundaryUi(browser, url, native, init, location);
}

export async function verifyBoundaryUi(browser, url, native, init, location = 'wasm') {
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    if (init) await init(page);
    const errors = [];
    const responses = [];
    page.on('response', response => {
        if (response.request().method() === 'POST'
            && new URL(response.url()).pathname === '/api/v1/execute/find_battle_boundaries')
            responses.push(response);
    });
    page.on('pageerror', error => errors.push(error.message));
    const button = (name, at = page) => at.getByRole('button', { name, exact: true });
    const control = (name, at = page) => at.getByLabel(name, { exact: true });
    const goal = page.getByRole('region', { name: '편성 목표 분석' });
    const inverse = page.getByRole('region', { name: '스탯 역탐색', exact: true });
    const result = inverse.getByRole('region', { name: '변곡점 탐색 결과' });
    try {
        await page.goto(url);
        if (location === 'server') {
            await button('설정').click();
            await control('실행 위치').selectOption('server');
        }
        await button('시나리오 빌더').click();
        const draft = santaDraft(true);
        draft.participants[0].stats.ap = '149';
        await control('초안 파일').setInputFiles({ name: 'd22-boundary.json', mimeType: 'application/json',
            buffer: Buffer.from(JSON.stringify(draft)) });
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        await button('편성 검증').click();
        await page.getByText(/검증 완료 · 3개 객체/).waitFor();
        await openAnalysis(page, '스탯 역탐색');
        await goal.locator('summary').getByText('스탯 역탐색', { exact: true }).click();
        await control('목표 참가자', goal).selectOption('santa');
        await control('목표 스킬', goal).selectOption('gifty-holiday');
        await control('비교 조건', goal).selectOption('eq');
        await control('기준값', goal).fill('2');
        await control('분석 목적', inverse).selectOption('boundary');
        assert(!(await control('역탐색 방식', inverse).isVisible()));
        await control('경계 입력 축', inverse).selectOption('initial_ap');
        await control('경계 후보', inverse).fill('147,148,149,150,151');
        await control('행동 정책', inverse).selectOption('priorities');
        await button('기존 행동 계획 복사', inverse).click();
        await button('우선 행동 추가', inverse).click();
        await control('우선순위 5 스킬', inverse).selectOption('santa-cannon');
        await control('우선순위 5 대상', inverse).selectOption(['foe']);
        await button('우선 행동 추가', inverse).click();
        await control('우선순위 6 참가자', inverse).selectOption('delta');
        await control('우선순위 6 스킬', inverse).selectOption('delta-burst');
        await control('우선순위 6 대상', inverse).selectOption(['foe']);
        await control('조합 한도', inverse).fill('3');
        await button('변곡점 탐색 실행', inverse).click();
        await result.getByText(/평가 3\/5점/).waitFor();
        await result.getByText('격자점 성공률 범위와 미탐색', { exact: true }).click();
        await result.getByText('148: 미탐색', { exact: true }).waitFor();
        await control('조합 한도', inverse).fill('5');
        await control('경계 탐색 방식', inverse).selectOption('adaptive');
        await button('변곡점 탐색 실행', inverse).click();
        await result.getByText(/평가 5\/5점/).waitFor();
        await button('149 ↔ 150', result).click();
        await result.getByText('경계 전후 A/B 사건 비교', { exact: true }).click();
        await result.getByText('목표: A 불충족 / B 충족', { exact: true }).waitFor();
        await result.getByText(/Runtime 최초 사건 차이 \(관측\): #/).waitFor();
        const pending = page.waitForEvent('download');
        await button('변곡점 요청과 결과 내보내기', result).click();
        const exported = JSON.parse(await readFile(await (await pending).path(), 'utf8'));
        const replay = await native(exported.request);
        assert(replay.ok, JSON.stringify(replay.error));
        const withoutEngine = ({ engine, ...data }) => data;
        assert.deepEqual(withoutEngine(exported.result), withoutEngine(replay.data));
        assert.deepEqual(exported.request.variable.values, [147,148,149,150,151]);
        await control('경계 후보', inverse).fill('149,150');
        await control('경계 Seed', inverse).fill('77,78');
        await control('Seed 실행 한도', inverse).fill('1');
        await button('변곡점 탐색 실행', inverse).click();
        await result.getByText(/평가 2\/2점.*평가 미완료/).waitFor();
        await result.getByText('격자점 성공률 범위와 미탐색', { exact: true }).click();
        await result.getByText('149: 0 ~ 1/2 · 일부 미확정', { exact: true }).waitFor();
        await result.getByText('150: 1/2 ~ 1 · 일부 미확정', { exact: true }).waitFor();
        await result.getByRole('cell', { name: '추가 검사 필요' }).waitFor();

        if (location === 'server') {
            assert.equal(responses.length, 3);
            for (const response of responses) {
                assert.equal(response.status(), 200);
                const observed = await response.json();
                const expected = await native(response.request().postDataJSON());
                assert(observed.ok && expected.ok);
                assert.deepEqual(withoutEngine(observed.data), withoutEngine(expected.data));
            }
        }
        assert.deepEqual(errors, []);
        await button('시나리오 빌더').click();
        assert.match(await page.getByTestId('generated-dsl').textContent(), /\(ap 149\)/);
    } finally { await page.close(); }
}
