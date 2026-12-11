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
        participants: actors.map(a => a.id !== 'santa' || success ? a : { ...a, stats: { ...a.stats, ap: '149' } }),
        actions: [
            ['santa', 'gifty-holiday', '0'], ['delta', 'forbidden-technique', '0'],
            ['santa', 'santa-cannon', success ? '3' : '0'], success ? ['santa', 'gifty-holiday', '0'] : ['delta', 'delta-burst', '0']
        ].map(([actor, skill, burst]) => ({ actor, skill, burst, targets: 'foe' }))
    };
}

export async function verifyAnalysisUi(browser, url, native) {
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    const button = (name, root = page) => root.getByRole('button', {name, exact: true});
    const panel = page.getByRole('region', {name: '편성 목표 분석'});
    const result = () => panel.getByRole('region', {name: '목표 분석 결과'});
    async function load(input) {
        await page.getByLabel('초안 파일', {exact: true}).setInputFiles({
            name: 'd18-fixture.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(input))
        });
        await button('콘텐츠 검증').click();
        await button('편성 검증').click();
        await page.getByText(/검증 완료 · 3개 객체/).waitFor();
    }
    async function exportResult() {
        const download = page.waitForEvent('download');
        await button('분석 요청과 결과 내보내기', panel).click();
        return JSON.parse(await readFile(await (await download).path(), 'utf8'));
    }
    try {
        await page.goto(url);
        await button('시나리오 빌더').click();
        await load(santaDraft(true));
        await panel.getByLabel('목표 참가자', {exact: true}).selectOption('santa');
        await panel.getByLabel('목표 스킬', {exact: true}).selectOption('gifty-holiday');
        await panel.getByLabel('기준값', {exact: true}).fill('2');
        await button('목표 분석 실행', panel).click();
        await result().getByText('성공 1 경로', {exact: true}).waitFor();

        await load(santaDraft(false));
        await result().getByText(/변경 전 편성/).waitFor();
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
        await panel.getByLabel('상태', {exact: true}).selectOption('santa-luna-gift-boxes');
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
        assert.deepEqual(errors, []);
    } finally {
        await page.close();
    }
}
