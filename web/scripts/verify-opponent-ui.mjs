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
        await page.goto(url);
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
        await panel.getByText('가설 탐색 한도',{exact:true}).click();
        await field('최대 확률 분기', panel).fill('0');
        await button('상대 가설 평가 실행', panel).click();
        await result.getByText(/평가 미완료/).first().waitFor();
        await result.getByText('미확인',{exact:true}).first().waitFor();
        await button('가설 1 시작 상태 열기', result).click();
        await page.getByRole('heading',{name:'전투 시뮬레이터'}).waitFor();
        if (http) {
            assert.equal(responses.length, 3);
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
