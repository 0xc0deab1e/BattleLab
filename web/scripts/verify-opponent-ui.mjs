import assert from 'node:assert/strict';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';
import { nativeRuntime } from './native-runtime.mjs';
import { opponentExample, verifyOpponents } from './verify-opponents.mjs';

const root = fileURLToPath(new URL('../', import.meta.url));
const file = (name, source) => ({ name, mimeType: 'text/plain', buffer: Buffer.from(source) });
const fighter = (id, definition, team, gauge) => ({
    id, definition, team, stats: { gauge }, element: '', levels: {}, equipment: [], immunity: [], restrictions: []
});
const action = (actor, skill, targets = '') => ({ actor, skill, burst: '0', targets });
const draft = { version: 1, seed: '0', limit: '2', teams: ['blue', 'red'],
    participants: [fighter('a', 'ally', 'blue', '101'), fighter('b', 'weak', 'red', '100')],
    actions: [action('a', 'risky', 'b'), action('b', 'wait')] };
export async function verifyOpponentUi(browser, url, native, init, location = 'wasm') {
    const http = location === 'server';
    const page = await browser.newPage();
    try {
        if (init) await init(page);
        page.setDefaultTimeout(10000);
        page.on('dialog', dialog => dialog.accept());
        page.on('pageerror', error => console.error(error));
        const button = (name, parent = page) => parent.getByRole('button', { name, exact: true });
        const field = (name, parent = page) => parent.getByLabel(name, { exact: true });
        const responses = [];
        page.on('response', response => {
            const request = response.request();
            if (request.method() === 'POST' && new URL(request.url()).pathname === '/api/v1/execute/evaluate_opponents')
                responses.push(response);
        });
        await page.goto(url, { timeout: 30000 });
        if (http) {
            await button('설정').click();
            await field('실행 위치').selectOption('server');
        }
        await button('전투 시뮬레이터').click();
        await button('고급 DSL 편집').click();
        await button('새 문서 작업').click();
        await page.locator('label[aria-label="DSL 파일 가져오기"] input').setInputFiles(
            file('opponent-units.battle', opponentExample.documents[0].source.split('(scenario')[0]));
        await page.getByRole('button',{name:'opponent-units.battle'}).waitFor();
        async function load(value) {
            await button('시나리오 빌더').click();
            await field('초안 파일').setInputFiles(file('opponents-draft.json', JSON.stringify(value)));
            await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
            await button('콘텐츠 검증').click();
            await button('현재 편성 분석').click();
        }
        const panel = page.locator('details[aria-label="복수 상대 가설 평가"]');
        const profileCheck = await page.evaluate(async () => {
            const { buildPublicSpec, emptyPublicSpec } = await import('/src/scenario-builder/publicOpponentSpecModel.ts');
            const before = { id: 'b', team: 'red', definition: 'weak', stats: { gauge: '100' }, element: '',
                equipment: [], levels: {}, immunity: [], restrictions: [] };
            const catalog = { units: [{ id: 'weak', defaults: { speed: '100', attack: 1, maxHp: 120 }, growthRange: [3, 6] }],
                equipment: [{ id: 'test-effect' }] };
            const card = { format: 'battlelab-outerplane-assembled-card', version: 1, source: 'stat-assembly', units: 'battlelab-dsl-v1',
                dataVersion: { schema: 2, resource: 'fixture', hash: 'fixture' },
                content: { pack: 'outerplane', version: 'fixture', definition: 'weak' },
                identity: { definitionId: 1, effectiveDefinitionId: 1, fusionDefinitionId: null },
                progress: { earnedLevel: 100, effectiveLevel: 100, maximumLevel: 100, transcendence: 2, displayStars: 5, plusSteps: 0 },
                stats: { speed: '110', attack: '100', max_hp: '200', defense: '10', effectiveness: '0', resilience: '0',
                    critical_rate: '0', critical_damage: '1.5', penetration: '0', damage_increase: '0', damage_reduction: '0',
                    critical_damage_reduction: '0' },
                skillLevels: [null, null, null], levels: {}, effects: [{ id: 'test-effect', shared: true, rank: { enhancement: 10 } }],
                complete: false, diagnosticCount: 1 };
            const input = { ...emptyPublicSpec('weak'), level: '100', stars: '5', equipment: 'test-effect', equipmentEnhancement: '10',
                cards: [card, card, { ...card, progress: { ...card.progress, displayStars: 4 } },
                    { ...card, effects: [{ ...card.effects[0], rank: { enhancement: 9 } }] }] };
            const result = buildPublicSpec(before, catalog, input, 'fixture');
            return { types: result.candidates.map(row => row.type), identity: result.candidates.map(row => row.actor.id),
                attack: result.candidates.map(row => row.values.attack), unknown: result.candidates[0]?.unknown.length,
                duplicate: result.duplicate, rejected: result.rejected.length };
        });
        assert.deepEqual(profileCheck, { types: ['assembled'], identity: ['b'], attack: [100], unknown: 2, duplicate: 1, rejected: 2 });
        await load(draft);
        await panel.locator('summary').first().click();
        await button('아군 정책 추가', panel).click();
        await button('현재 상대를 가설에 담기', panel).click();
        await load({ ...draft, participants: [draft.participants[0], fighter('b', 'strong', 'red', '100')],
            actions: [action('a', 'safe', 'b'), action('b','counter','a')] });
        await button('아군 정책 추가', panel).click();
        await button('현재 상대를 가설에 담기', panel).click();
        await page.getByText('고급: 경로 제외 제약 및 분석 텍스트', { exact: true }).click();
        await page.getByText('분석 조건 텍스트 (Analysis DSL)', { exact: true }).click();
        await field('분석 조건 텍스트').fill('GOAL "enemy defeated" AT FINAL: HP "b" = 0');
        await button('텍스트를 GUI에 적용').click();
        await field('직접 행동 깊이').fill('2');
        const result = panel.getByRole('region',{name:'상대 가설 평가 결과'});
        await button('상대 가설 평가 실행', panel).click();
        await result.getByText('평균 37.5% · 최악 0% · 가중치 없음', {exact:true}).waitFor();
        await result.getByText('평균 50% · 최악 50% · 가중치 없음', {exact:true}).waitFor();
        assert.equal(await result.locator('tbody tr').count(), 4);
        await field('상대 가설에 명시적으로 가중치 부여', panel).check();
        await panel.getByText('가설 1 · weak',{exact:true}).click();
        await panel.getByText('가설 2 · strong',{exact:true}).click();
        await field('상대 가설 가중치 (정수)', panel).nth(0).fill('3');
        await field('상대 가설 가중치 (정수)', panel).nth(1).fill('1');
        await button('상대 가설 평가 실행', panel).click();
        await result.getByText('평균 37.5% · 최악 0% · 가중 56.25%',{exact:true}).waitFor();
        await result.getByText('평균 62.5% · 최악 50% · 가중 68.75%',{exact:true}).waitFor();
        const controls = field('상대 행동 정책', panel);
        assert.equal(await controls.count(), 2);
        for (const control of await controls.all()) await control.selectOption('legal');
        await field('버스트', panel).last().selectOption('highest_available');
        await field('대상 우선순위', panel).last().selectOption('lowest_hp');
        await button('상대 가설 평가 실행', panel).click();
        await result.getByText('평균 37.5% · 최악 0% · 가중 56.25%',{exact:true}).waitFor();
        await panel.getByText('가설 탐색 한도',{exact:true}).click();
        await field('최대 확률 분기', panel).fill('0');
        await button('상대 가설 평가 실행', panel).click();
        await result.getByText(/평가 미완료/).first().waitFor();
        await result.getByText('미확인',{exact:true}).first().waitFor();
        await field('상대 가설에 명시적으로 가중치 부여', panel).uncheck();
        await field('최대 확률 분기', panel).fill('64');
        const spec = panel.locator('details[aria-label="공개 상대 스펙 후보"]');
        await spec.locator('summary').first().click();
        await field('공개 정보 출처', spec).selectOption('game-screen');
        await field('공개 유효 레벨', spec).fill('100');
        await spec.getByText('가상 스탯 조합 직접 입력', { exact: true }).click();
        await button('속도 중심 조합 추가', spec).click();
        await button('내구 중심 조합 추가', spec).click();
        for (const [i, row] of [{ speed: '220', attack: '10', hp: '60' }, { speed: '100', attack: '20', hp: '120' }].entries()) {
            await field('속도', spec).nth(i).fill(row.speed);
            await field('공격력', spec).nth(i).fill(row.attack);
            await field('최대 HP', spec).nth(i).fill(row.hp);
        }
        await field('후보 생성 한도', spec).fill('1');
        await button('공개 조건으로 후보 확인', spec).click();
        await spec.getByText(/비교 후보 1 · 한도 밖 1/).waitFor();
        await field('후보 생성 한도', spec).fill('2');
        await button('공개 조건으로 후보 확인', spec).click();
        await spec.getByText(/속도 100–220 · 공격력 10–20 · HP 60–120/).waitFor();
        await spec.getByText(/입력한 공개 레벨의 조립값은 적용하지 않았습니다/).first().waitFor();
        await spec.getByText('공개 조건 저장·복원', { exact: true }).click();
        const download = page.waitForEvent('download');
        await button('공개 상대 조건 JSON 내보내기', spec).click();
        const exported = await (await download).path();
        assert(exported);
        await field('공개 유효 레벨', spec).fill('1');
        await field('공개 상대 조건 JSON 열기', spec).setInputFiles({
            name: 'public-opponent-spec.json', mimeType: 'application/json',
            buffer: await (await import('node:fs/promises')).readFile(exported)
        });
        await page.waitForFunction(() => [...document.querySelectorAll('label')].some(label =>
            label.textContent === '공개 유효 레벨' && label.querySelector('input')?.value === '100'));
        await button('공개 조건으로 후보 확인', spec).click();
        await button('선택된 후보를 평가 가설로 추가', spec).click();
        await button('상대 가설 평가 실행', panel).click();
        await result.getByRole('button',{ name: '가설 4 시작 상태 열기' }).waitFor();
        const publicWorlds = result.locator('tbody').first().locator('tr');
        assert.equal(await publicWorlds.nth(2).locator('td').first().textContent(), '75%');
        assert.equal(await publicWorlds.nth(3).locator('td').first().textContent(), '0%');
        await load({ ...draft, participants: [draft.participants[0], fighter('b', 'weak', 'red', '100')] });
        const safeStrong = result.locator('tbody').nth(1).locator('tr').nth(1);
        await button('대표 승패 기보 찾기', safeStrong).click();
        await button('패배 기보 열기', safeStrong).click();
        const timeline = page.getByRole('complementary', { name: '사건 이력' });
        await timeline.getByText(/counter/).first().waitFor();
        await button('분석').click();
        await button('승리 기보 열기', safeStrong).click();
        await timeline.getByText(/safe/).first().waitFor();
        assert.equal(await timeline.getByText(/counter/).count(), 0);
        await button('분석').click();
        await button('가설 1 시작 상태 열기', result).click();
        await page.getByRole('heading',{name:'전투 시뮬레이터'}).waitFor();
        if (http) {
            assert.equal(responses.length, 6);
            const { witness, ...input } = responses.at(-1).request().postDataJSON();
            assert.deepEqual(witness, { policyId: '정책 2', hypothesisId: '가설 2' });
            assert.deepEqual(input, responses.at(-2).request().postDataJSON(), 'A later draft change cannot alter witness input');
            const withoutEngine = ({engine,...rest}) => rest;
            for (const response of responses) {
                assert.equal(response.status(), 200);
                const result = await response.json();
                const expected = await native(response.request().postDataJSON());
                assert(result.ok && expected.ok);
                assert.deepEqual(withoutEngine(result.data), withoutEngine(expected.data));
            }
        } else {
            await page.evaluate(async () => {
                const { BattleLabClient } = await import('/src/wasm/client.ts');
                globalThis.opponentParityClient = new BattleLabClient();
            });
            await verifyOpponents(native, async request => (await page.evaluate(request => opponentParityClient.request(request), request)).response);
            await page.evaluate(() => opponentParityClient.terminate());
        }
        console.log(JSON.stringify({ host: http ? 'chromium-http-native' : 'chromium-wasm', weighted: '56.25%', worst: '50%', completeInformation: '68.75%', incomplete: true }));
    } finally { await page.close(); }
}
if (process.argv[1] && pathToFileURL(process.argv[1]).href === import.meta.url) {
    const http = process.argv.includes('--http');
    const host = await browserHost(root, http, 'Release');
    const native = nativeRuntime('Release');
    let browser;
    try {
        await host.listen();
        browser = await chromium.launch({ executablePath: process.env.BATTLELAB_CHROMIUM });
        await verifyOpponentUi(browser, host.resolvedUrls.local[0], native.request, undefined, http ? 'server' : 'wasm');
    } finally {
        native.close();
        await browser?.close();
        await host.close();
    }
}
