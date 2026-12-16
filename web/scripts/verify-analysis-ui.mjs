import { openAdvancedGoals, openAnalysis } from './workbench-nav.mjs';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

// D18 Santa/normal Delta: the real registered definitions, synthetic stats,
// and the 200/199 in-combat AP contrast. No per-user data.
const fighter = (id, team, definition, stats, levels = {}) =>
    ({ id, team, definition, stats, element: '', levels, equipment: [], immunity: [], restrictions: [] });
const actors = [
    fighter('santa', 'blue', 'santa-sweetheart-luna',
        { speed: '230', max_hp: '1000', hp: '400', attack: '100', critical_rate: '0%', gauge: '100', ap: '150', growth: '5' },
        { 'santa-cannon': '5', 'gifty-holiday': '5' }),
    fighter('delta', 'blue', 'delta', { speed: '200', max_hp: '1000', attack: '15', critical_rate: '0%', gauge: '95', growth: '6' },
        { 'forbidden-technique': '5' }),
    fighter('foe', 'red', 'reserve', { speed: '120', max_hp: '20000', gauge: '20' })
];
export function santaDraft(success) {
    return {
        version: 1, seed: '77', limit: '4', teams: ['blue', 'red'],
        libraryRoots: ['outerplane/santa-sweetheart-luna', 'outerplane/delta', 'synthetic/reserve'],
        participants: actors.map(template => {
            const actor = structuredClone(template);
            if (!success && actor.id === 'santa') actor.stats.ap = '149';
            return actor;
        }),
        actions: [
            ['santa', 'gifty-holiday', '0'], ['delta', 'forbidden-technique', '0'],
            ['santa', 'santa-cannon', success ? '3' : '0'], success ? ['santa', 'gifty-holiday', '0'] : ['delta', 'delta-burst', '0']
        ].map(([actor, skill, burst]) => ({ actor, skill, burst, targets: 'foe' }))
    };
}

export async function verifyStatusSearch(page) {
    await page.getByText('면역 및 적용 제한', { exact: true }).click();
    const status = page.getByRole('searchbox', { name: '상태 검색' });
    const category = page.getByRole('combobox', { name: '상태 종류' });
    await status.fill('기프트 박스');
    const immunity = page.getByRole('checkbox', { name: 'santa-luna-gift-boxes 면역', exact: true });
    await immunity.waitFor();
    await category.selectOption('Debuff');
    await page.getByText('일치하는 상태가 없습니다.', { exact: true }).waitFor();
    await category.selectOption('Unique');
    await immunity.check();
    await page.getByRole('button', { name: '기프트 박스 면역 해제' }).click();
    assert.equal(await immunity.isChecked(), false);
    await category.selectOption('');
    await status.fill('OUTERPLANE-STUN');
    await page.getByRole('checkbox', { name: 'outerplane-stun 면역', exact: true }).waitFor();
    await page.getByText('outerplane-stun · 약화 효과', { exact: true }).waitFor();
}

export async function verifyAnalysisUi(browser, url, native, init, location = "wasm") {
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    if (init) await init(page);
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    const button = (name, root = page) => root.getByRole('button', {name, exact: true});
    const panel = page.getByRole('region', {name: '편성 목표 분석'});
    const result = () => panel.getByRole('region', {name: '목표 분석 결과'});
    async function load(input, statusSearch = false) {
        await button('시나리오 빌더').click();
        await page.getByLabel('초안 파일', {exact: true}).setInputFiles({
            name: 'd18-fixture.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(input))
        });
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        if (statusSearch) await verifyStatusSearch(page);
        await button('편성 검증').click();
        await page.getByText(/검증 완료 · 3개 객체/).waitFor();
        await openAnalysis(page);
    }
    async function exportResult() {
        const download = page.waitForEvent('download');
        await button('분석 요청과 결과 내보내기', panel).click();
        return JSON.parse(await readFile(await (await download).path(), 'utf8'));
    }
    await page.addInitScript(() => sessionStorage.setItem('battlelab.workspace.v1', JSON.stringify({
        version: 1, fixture: '', documents: [{ file: 'empty.battle', source: '' }], active: 0, theme: 'dark', last: null, branches: []
    })));
    try {
        await page.goto(url);
        if (location === "server") {
            await button('설정').click();
            await page.getByLabel('실행 위치', { exact: true }).selectOption('server');
        }
        await button('시나리오 빌더').click();
        await load(santaDraft(true), true);
        await panel.getByLabel('목표 참가자', {exact: true}).selectOption('santa');
        await panel.getByLabel('목표 스킬', {exact: true}).selectOption('gifty-holiday');
        await panel.getByLabel('기준값', {exact: true}).fill('2');
        assert.match(await panel.getByLabel('현재 조건 미리 보기').textContent(), /산타 걸프렌드 루나.*기프티 홀리데이/);
        await button('목표 분석 실행', panel).click();
        await result().getByText('성공 1 경로', {exact: true}).waitFor();

        await panel.getByLabel('분석 목표', {exact: true}).selectOption('damage');
        await panel.getByLabel('피해 출처', {exact: true}).selectOption('a:santa');
        await panel.getByLabel('피해 대상', {exact: true}).selectOption('a:foe');
        await panel.getByLabel('피해 집계 구간', {exact: true}).selectOption('between');
        for (const role of ['시작', '끝']) {
            await panel.getByLabel(`피해 ${role} 경계 참가자`, {exact: true}).selectOption('santa');
            await panel.getByLabel(`피해 ${role} 경계 스킬`, {exact: true}).selectOption('gifty-holiday');
        }
        await panel.getByLabel('비교 조건', {exact: true}).selectOption('eq');
        await panel.getByLabel('기준값', {exact: true}).fill('1434');
        await button('목표 분석 실행', panel).click();
        await result().getByText('성공 1 경로', {exact: true}).waitFor();
        const damage = (await exportResult()).request.goals[0].condition;
        const s3 = { kind: 'skill_used', actorId: 'santa', skillId: 'gifty-holiday', actionKind: 'selected' };
        assert.deepEqual(damage, { kind: 'compare', operator: 'eq', value: 1434,
            metric: { kind: 'damage', source: { actorId: 'santa' }, target: { actorId: 'foe' },
                range: { kind: 'between', first: { event: s3, number: 1 }, last: { event: s3, number: 2 } } } });
        await load(santaDraft(false));
        await result().getByText(/변경 전 편성/).waitFor();
        await button('목표 분석 실행', panel).click();
        await result().getByText('미확정 1 경로', {exact: true}).waitFor();
        await panel.getByLabel('분석 목표', {exact: true}).selectOption('count');
        await panel.getByLabel('비교 조건', {exact: true}).selectOption('gte');
        await panel.getByLabel('기준값', {exact: true}).fill('2');
        await button('목표 분석 실행', panel).click();
        await result().getByText('실패 1 경로', {exact: true}).waitFor();
        await result().getByText('재현 Seed 77', {exact: true}).waitFor();
        const exported = await exportResult();
        assert(exported.request.documents.length > 3, 'Export must include the dependency closure');
        const replayed = await native(exported.request);
        assert(replayed.ok, JSON.stringify(replayed.error));
        const {engine: nativeEngine, ...nativeResult} = replayed.data;
        const {engine: browserEngine, ...browserResult} = exported.result;
        assert(nativeEngine && browserEngine);
        assert.deepEqual(browserResult, nativeResult);

        await panel.getByLabel('분석 목표', {exact: true}).selectOption('checkpoint');
        await panel.getByLabel('비교 참가자', {exact: true}).selectOption('santa');
        await panel.getByLabel('비교 조건', {exact: true}).selectOption('eq');
        await panel.getByLabel('기준값', {exact: true}).fill('199');
        await button('목표 분석 실행', panel).click();
        await result().getByText('성공 1 경로', {exact: true}).waitFor();

        await panel.getByLabel('분석 목표', {exact: true}).selectOption('before-opponent');
        await panel.getByLabel('비교할 상대 참가자', {exact: true}).selectOption('foe');
        await button('목표 분석 실행', panel).click();
        await result().getByText('미확정 1 경로', {exact: true}).waitFor();
        await result().getByText(/미확정 \(Unknown\)/).waitFor();

        await panel.getByLabel('분석 목표', {exact: true}).selectOption('until-goal');
        await button('목표 분석 실행', panel).click();
        await result().getByText('성공 1 경로', {exact: true}).waitFor();

        await panel.getByLabel('분석 목표', {exact: true}).selectOption('count');
        await panel.getByLabel('분석 방식', {exact: true}).selectOption('exact');
        await panel.getByLabel('기준값', {exact: true}).fill('2');
        await panel.getByLabel('직접 행동 깊이', {exact: true}).fill('0');
        await button('목표 분석 실행', panel).click();
        await result().getByText('성공 확률 범위 0 ~ 0', {exact: true}).waitFor();
        // At entry the original Santa status has one instance with two internal stacks.
        await panel.getByLabel('분석 목표', {exact: true}).selectOption('status');
        await panel.getByLabel('목표 상태 검색', {exact: true}).fill('기프트 박스');
        await panel.getByLabel('상태', {exact: true}).selectOption('santa-luna-gift-boxes');
        assert.match(await panel.getByLabel('현재 조건 미리 보기').textContent(), /산타 걸프렌드 루나.*기프트 박스/);
        await panel.getByLabel('목표 상태 검색', {exact: true}).fill('');
        await panel.getByLabel('기준값', {exact: true}).fill('2');
        await button('목표 분석 실행', panel).click();
        await result().getByText('성공 확률 범위 0 ~ 0', {exact: true}).waitFor();
        await panel.getByLabel('기준값', {exact: true}).fill('1');
        await button('목표 분석 실행', panel).click();
        await result().getByText('성공 확률 범위 1 ~ 1', {exact: true}).waitFor();

        await panel.getByLabel('상태 집계 방식', {exact: true}).selectOption('status_stacks');
        await panel.getByLabel('기준값', {exact: true}).fill('2');
        await button('목표 분석 실행', panel).click();
        await result().getByText('성공 확률 범위 1 ~ 1', {exact: true}).waitFor();
        const stacks = await exportResult();
        assert.equal(stacks.request.goals[0].condition.metric.field, 'status_stacks');

        // One unboosted Lv1 S1: the authored 60% effect raises 2 stacks to 3.
        const gift = santaDraft(true);
        delete gift.participants[0].levels['santa-cannon'];
        gift.actions = [{ actor: 'santa', skill: 'santa-cannon', burst: '0', targets: 'foe' }];
        await load(gift);
        await panel.getByLabel('직접 행동 깊이', {exact: true}).fill('1');
        await panel.getByLabel('기준값', {exact: true}).fill('3');
        await button('목표 분석 실행', panel).click();
        await result().getByText('성공 확률 범위 3/5 ~ 3/5', {exact: true}).waitFor();
        const chance = await exportResult();
        const { engine: _, ...out } = chance.result;
        const nativeChance = await native(chance.request);
        assert(nativeChance.ok, JSON.stringify(nativeChance.error));
        const { engine: __, ...nativeOut } = nativeChance.data;
        assert.deepEqual(out, nativeOut);

        // Compare (three boxes OR 99 boxes) and (three boxes AND NOT(99 boxes)).
        // The known Lv1 +1 effect is 60%.
        const goals = panel.getByLabel('추가된 목표');
        const constraints = panel.getByLabel('추가된 제약');
        const evidence = () => result().getByLabel('조건별 확인된 판정');
        await panel.getByLabel('비교 조건', {exact:true}).selectOption('gte');
        await button('현재 양식을 목표로 추가', goals).click();
        await panel.getByLabel('기준값', {exact:true}).fill('99');
        await panel.getByLabel('비교 조건', {exact:true}).selectOption('eq');
        await button('현재 양식과 묶기 (AND/OR)', goals).click();
        await goals.getByLabel('그룹 연산').selectOption('or');
        await button('목표 분석 실행', panel).click();
        await result().getByText('성공 확률 범위 3/5 ~ 3/5', {exact: true}).waitFor();
        const disjunction = await exportResult();
        assert.equal(disjunction.request.goals[0].condition.kind,'or');
        await button('반전 (NOT)', goals.getByRole('listitem').last()).click();
        await goals.getByLabel('그룹 연산').selectOption('and');

        await panel.getByLabel('분석 목표', {exact: true}).selectOption('count');
        await panel.getByLabel('목표 스킬', {exact: true}).selectOption('santa-cannon');
        await panel.getByLabel('기준값', {exact: true}).fill('1');
        await openAdvancedGoals(page);
        await button('현재 양식을 제약으로 추가', constraints).click();
        await button('목표 분석 실행', panel).click();
        await result().getByText('성공 확률 범위 3/5 ~ 3/5', {exact: true}).waitFor();
        await evidence().getByText('충족 (성공 경로)', {exact: false}).first().waitFor();
        const compound = await exportResult();
        assert.equal(compound.request.goals[0].condition.kind,'and');
        assert.equal(compound.request.goals[0].condition.items[1].kind,'not');
        assert.equal(compound.request.constraints[0].condition.metric.event.skillId,'santa-cannon');
        const {engine: compoundEngine, ...compoundResult} = compound.result;
        const compoundReplay = await native(compound.request);
        assert(compoundReplay.ok, JSON.stringify(compoundReplay.error));
        const {engine: compoundNativeEngine, ...compoundNative} = compoundReplay.data;
        assert(compoundEngine && compoundNativeEngine);
        assert.deepEqual(compoundResult, compoundNative);
        await goals.getByLabel('목표 1 이름').fill(compound.request.constraints[0].name);
        await panel.getByText('목표와 제약의 이름을 비워 두거나 중복할 수 없습니다.').waitFor();

        // Send the same authored compound AST to D28. Two observed Seed 77 paths
        // differ at the existing D18 AP 199/200 boundary, not by forcing Exact.
        await goals.getByLabel('목표 1 이름').fill(compound.request.goals[0].name);
        await button('목표 1 제거', goals).click();
        await button('제약 1 제거', constraints).click();
        await load(santaDraft(true));
        await panel.getByLabel('분석 방식', {exact: true}).selectOption('seed');
        await panel.getByLabel('직접 행동 깊이', {exact: true}).fill('4');
        await panel.getByLabel('목표 스킬', {exact: true}).selectOption('gifty-holiday');
        await panel.getByLabel('기준값', {exact: true}).fill('2');
        await button('현재 양식을 목표로 추가', goals).click();
        await panel.getByLabel('분석 목표', {exact: true}).selectOption('until-goal');
        // Use the first S3 as an anchored witness that the opponent did not act.
        await button('현재 양식을 목표로 추가', goals).click();
        await button('목표 분석 실행', panel).click();
        await result().getByText('성공 1 경로',{exact:true}).waitFor();
        const multi = await exportResult();
        assert.equal(multi.request.goals.length,2);

        await button('시나리오 빌더').click();
        await button('계획 일괄 실행').click();
        await page.getByTestId('unit-santa').waitFor();
        const comparison = page.getByRole('region', {name:'전투 실행 비교'});
        await button('전투 실행 비교', comparison).click();
        await button('현재 실행을 A에 담기', comparison).click();
        await button('상세 기보 A 열기', comparison).waitFor();
        await button('시나리오 빌더').click();
        await load(santaDraft(false));
        await button('시나리오 빌더').click();
        await button('계획 일괄 실행').click();
        await page.getByTestId('unit-santa').waitFor();
        // If the tab was recreated, re-open its panel. The comparison slots are
        // held at the simulator boundary and survive a change in scenario input.
        if (!await button('현재 실행을 B에 담기', comparison).isVisible())
            await button('전투 실행 비교', comparison).click();
        await button('현재 실행을 B에 담기', comparison).click();
        await comparison.getByLabel('목표 분석 JSON').setInputFiles({name:'compound.json', mimeType:'application/json',
            buffer:Buffer.from(JSON.stringify(multi))});
        await button('두 실행의 목표 다시 평가', comparison).click();
        await comparison.getByText('목표 재평가: A 충족 / B 불충족', {exact:true}).waitFor();
        // D36: edit normalized text, bounce back into the original GUI and run real content.
        await button('시나리오 빌더').click();
        await load(santaDraft(true));
        await panel.getByLabel('분석 방식', {exact: true}).selectOption('seed');
        await panel.getByLabel('직접 행동 깊이', {exact: true}).fill('4');
        await openAdvancedGoals(page);
        await panel.getByText('분석 조건 텍스트 (Analysis DSL)', {exact: true}).click();
        const text = panel.getByLabel('분석 조건 텍스트', {exact: true});
        assert.match(await text.inputValue(), /^GOAL /);
        if (await goals.getByLabel('목표 1 이름').count() === 0)
            await button('현재 양식을 목표로 추가', goals).click();
        const original = await goals.getByLabel('목표 1 이름').inputValue();
        const applyText = button('텍스트를 GUI에 적용', panel);
        await text.fill('GOAL "오타" AT FINAL: HAPPENS SKILL "delta" USING "gifty-holiday"');
        await applyText.click();
        await panel.getByRole('alert').filter({hasText: /1행 [0-9]+열:.*스킬 목록에 없는/}).waitFor();
        assert.equal(await goals.getByLabel('목표 1 이름').inputValue(), original);
        await goals.getByLabel('목표 1 이름').fill('GUI에서만 수정');
        await panel.getByRole('alert').filter({hasText: /GUI 조건이 바뀌었습니다/}).waitFor();
        assert(await applyText.isDisabled(), 'Stale text must not clobber a GUI edit');
        await button('현재 GUI 조건 다시 불러오기', panel).click();
        assert.match(await text.inputValue(), /GUI에서만 수정/);
        const authored = [
            'GOAL "선행 행동과 재사용" AT FINAL: ALL OF (',
            'COUNT SKILL "santa" USING "gifty-holiday" AS selected >= 2;',
            '1 OF SKILL "delta" USING "forbidden-technique" PRECEDES 2 OF SKILL "santa" USING "gifty-holiday";',
            'ANY OF (COUNT SKILL "foe" AS selected BEFORE 1 OF SKILL "santa" USING "gifty-holiday" = 0; NOT (HAPPENS SKILL "foe" AS selected)))',
            'REQUIRE "첫 궁극기 정산 AP" AFTER 1 OF SKILL "santa" USING "gifty-holiday" AS selected: AP "santa" = 200'
        ].join('\n');
        await text.fill(authored);
        await applyText.click();
        await panel.getByRole('status').filter({hasText: /목표 1개와 제약 1개를 GUI에 반영/}).waitFor();
        assert.equal(await goals.getByLabel('그룹 연산').first().inputValue(), 'and');
        await goals.getByLabel('목표 1 이름').fill('GUI에서 수정한 재사용 조건');
        assert.match(await text.inputValue(), /GOAL "GUI에서 수정한 재사용 조건"/);
        await button('목표 분석 실행', panel).click();
        await result().getByText('성공 1 경로', {exact: true}).waitFor();
        const d36 = await exportResult();
        assert.equal(d36.request.goals[0].name, 'GUI에서 수정한 재사용 조건');
        assert.equal(d36.request.goals[0].condition.items[1].kind, 'precedes');
        assert.equal(d36.request.constraints[0].checkpointAfter.event.skillId, 'gifty-holiday');
        const d36Replay = await native(d36.request);
        assert(d36Replay.ok, JSON.stringify(d36Replay.error));
        const { engine: d36BrowserEngine, ...d36BrowserResult } = d36.result;
        const { engine: d36NativeEngine, ...d36NativeResult } = d36Replay.data;
        assert(d36BrowserEngine && d36NativeEngine);
        assert.deepEqual(d36BrowserResult, d36NativeResult);
        const duplicates = santaDraft(true);
        duplicates.participants[2].definition = 'santa-sweetheart-luna';
        await load(duplicates);
        const participants = panel.getByLabel('목표 참가자', {exact: true});
        assert.equal(await participants.locator('option[value=santa]').textContent(), '산타 걸프렌드 루나 (아군 1번)');
        assert.equal(await participants.locator('option[value=foe]').textContent(), '산타 걸프렌드 루나 (적군 1번)');
        assert.deepEqual(errors, []);
    } finally {
        await page.close();
    }
}

export async function verifyFallbackUi(browser, url, native, location = 'wasm') {
    const page = await browser.newPage();
    const button = name => page.getByRole('button', {name, exact: true});
    const panel = page.getByRole('region', {name:'편성 목표 분석'});
    const field = name => panel.getByLabel(name, {exact:true});
    async function load(fatal, limit = '2') {
        const draft = santaDraft(true);
        draft.limit = limit;
        draft.actions = draft.actions.slice(0, fatal || limit === '1' ? 1 : 2);
        if (fatal) draft.participants[2].stats.max_hp = '1';
        await button('시나리오 빌더').click();
        await page.getByLabel('초안 파일', {exact:true}).setInputFiles({
            name:'fallback-fixture.json', mimeType:'application/json', buffer:Buffer.from(JSON.stringify(draft))
        });
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        await button('편성 검증').click();
        await page.getByText(/검증 완료 · 3개 객체/).waitFor();
        await openAnalysis(page);
    }
    async function assertResult(state, kind, range, fallback) {
        await button('목표 분석 실행').click();
        await panel.getByRole('region', {name:'목표 분석 결과'}).getByText(state + ' 1 경로', {exact:true}).waitFor();
        const download = page.waitForEvent('download');
        await button('분석 요청과 결과 내보내기').click();
        const { request, result } = JSON.parse(await readFile(await (await download).path(), 'utf8'));
        const metric = request.goals[0].condition.metric;
        assert.equal(metric.kind, kind);
        assert.equal(metric.range.kind, range);
        assert.equal(metric.range.fallback, fallback ? 'battle_end' : undefined);
        const replay = await native(request);
        assert(replay.ok, JSON.stringify(replay.error));
        assert.deepEqual(result.statistics, replay.data.statistics);
    }
    async function saveAndRestoreFallback(fallback) {
        const title = fallback ? '정상 종료 조건' : '기존 종료 조건';
        await button('작업공간').click();
        const workspace = page.getByRole('region', {name:'저장 작업공간'});
        const control = name => workspace.getByRole('button', {name, exact:true});
        await workspace.getByLabel('저장할 자료').selectOption('analysis');
        await workspace.getByLabel('새 작업 이름').fill(title);
        await control('현재 작업 저장').click();
        await control(title).click();
        await workspace.getByRole('heading', {name:title, exact:true}).waitFor();
        const event = page.waitForEvent('download');
        await control('작업 JSON 내보내기').click();
        const saved = JSON.parse(await readFile(await (await event).path(), 'utf8'));
        assert.equal(saved.payload.result.input.goals[0].condition.metric.range.fallback, fallback ? 'battle_end' : undefined);
        await control('저장 입력으로 재실행').click();
        await workspace.getByLabel('재실행 결과').waitFor();
        await openAnalysis(page);
    }
    async function before(kind, actor, skill, fallback) {
        await field('분석 목표').selectOption(kind);
        if (kind === 'count') {
            await field('목표 참가자').selectOption('santa');
            await field('목표 스킬').selectOption('gifty-holiday');
            await field('사건 집계 구간').selectOption('before');
            await field('경계 참가자').selectOption(actor);
            await field('경계 스킬').selectOption(skill);
        } else {
            await field('피해 출처').selectOption('a:santa');
            await field('피해 대상').selectOption('a:foe');
            await field('피해 집계 구간').selectOption('before');
            await field('피해 경계 참가자').selectOption(actor);
            await field('피해 경계 스킬').selectOption(skill);
        }
        await field('비교 조건').selectOption('gte');
        await field('기준값').fill('1');
        await field('종료 사건이 없을 때').selectOption(fallback ? 'battle_end' : 'strict');
    }
    try {
        await page.goto(url);
        if (location === 'server') {
            await button('설정').click();
            await page.getByLabel('실행 위치', {exact:true}).selectOption('server');
        }
        for (const kind of ['count', 'damage']) {
            await load(true);
            await before(kind, 'delta', 'forbidden-technique', false);
            await assertResult('미확정', kind, 'before', false);
            if (kind === 'count') await saveAndRestoreFallback(false);
            await field('종료 사건이 없을 때').selectOption('battle_end');
            await assertResult('성공', kind, 'before', true);
            if (kind === 'count') await saveAndRestoreFallback(true);

            // Ending normally cannot compensate for an unobserved start anchor.
            if (kind === 'count') {
                await field('사건 집계 구간').selectOption('between');
                await field('시작 경계 참가자').selectOption('delta');
                await field('시작 경계 스킬').selectOption('forbidden-technique');
            } else {
                await field('피해 집계 구간').selectOption('between');
                await field('피해 시작 경계 참가자').selectOption('delta');
                await field('피해 시작 경계 스킬').selectOption('forbidden-technique');
                await field('피해 끝 경계 순번').fill('2');
            }
            await assertResult('미확정', kind, 'between', true);
            if (kind === 'count') {
                await field('시작 경계 참가자').selectOption('santa');
                await field('시작 경계 스킬').selectOption('gifty-holiday');
                await field('비교 조건').selectOption('eq');
                await field('기준값').fill('0'); // The start event itself is excluded from Count.
            } else {
                await field('피해 시작 경계 참가자').selectOption('santa');
                await field('피해 시작 경계 스킬').selectOption('gifty-holiday');
            }
            await assertResult('성공', kind, 'between', true);

            await load(true);
            await before(kind, 'santa', 'gifty-holiday', true);
            await assertResult('실패', kind, 'before', true); // The observed end precedes the damage and excludes itself.
            await load(false, '1');
            await before(kind, 'delta', 'forbidden-technique', true);
            await assertResult('미확정', kind, 'before', true);
        }
    } finally {
        await page.close();
    }
}
