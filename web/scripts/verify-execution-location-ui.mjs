import { openAdvancedGoals, openAnalysis } from './workbench-nav.mjs';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { santaDraft } from './verify-analysis-ui.mjs';

const file = path => readFile(new URL(`../../${path}`, import.meta.url), 'utf8');
const documentSelection = await Promise.all(['examples/scenarios/relay.battle', 'examples/content/relay.battle']
    .map(async path => ({ file: path, source: await file(path) })));
const gear = JSON.parse(await file('examples/analysis/gear-request.json'));
const payloadFile = (name, source) => ({ name, mimeType: 'application/json', buffer: Buffer.from(source) });

export async function verifyExecutionLocationUi(browser, url, setup = async () => {}) {
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    page.on('dialog', dialog => void dialog.accept());
    const button = (name, scope = page) => scope.getByRole('button', { name, exact: true });
    const location = page.getByLabel('실행 위치', { exact: true });
    const select = async (value, back = '전투 시뮬레이터') => {
        await button('설정').click();
        await location.selectOption(value);
        if (back) await button(back).click();
    };
    const opts = page.getByRole('region', { name: '실행 위치 설정' });
    const record = () => page.evaluate(() => JSON.parse(sessionStorage.getItem('battlelab.kifu.v1')));
    const problem = () => page.getByTestId('runtime-error');
    const playback = page.getByTestId('playback-position');
    const runtime = requests => async route => { requests.push(route.request()); await route.continue(); };
    async function restoreRecording(expectDifferentBuild = false) {
        const restore = button('기보 실행 상태 복원');
        const verify = button('다른 빌드에서 모든 분기 검증 후 복원');
        await restore.click();
        await Promise.race([restore.waitFor({ state: 'hidden' }), verify.waitFor()]);
        if (expectDifferentBuild) await verify.waitFor();
        if (await verify.isVisible()) await verify.click();
        await restore.waitFor({ state: 'hidden' });
    }
    const http = [], resourcePosts = [];
    const requestMatcher = /\/api\/v1\/(?:execute\/|sessions(?:\/|$))/;
    await page.route(requestMatcher, runtime(http));
    page.on('request', request => {
        if (request.method() === 'POST' && new URL(request.url()).pathname === '/api/v1/resources') resourcePosts.push(request);
    });
    await page.addInitScript(documents => sessionStorage.setItem('battlelab.workspace.v1', JSON.stringify({
        version: 1, active: 0, documents, fixture: '', theme: 'dark', last: null, branches: []
    })), documentSelection);
    await setup(page);
    try {
        await page.goto(url);
        assert.equal(await location.inputValue(), 'wasm');
        await button('전투 시뮬레이터').click();
        await button('고급 DSL 편집').click();
        await page.locator('#validate').click();
        await page.getByText(/검증 완료 · 8개 객체/).waitFor();
        assert.equal(http.length, 0, 'browser is the default, with no Native traffic');

        await select('server', null);
        await opts.locator('summary').click();
        await button('서버 연결 확인').click();
        await opts.getByTestId('execution-metrics').getByText('ping', { exact: true }).waitFor();
        await opts.getByTestId('execution-metrics').getByText('서버 Runtime 호출', { exact: true }).waitFor();
        await button('두 위치에서 일괄 실행 비교', opts).click();
        await opts.getByTestId('execution-comparison').getByText('Runtime 응답 일치', { exact: true }).waitFor();
        assert.equal(await opts.getByTestId('execution-comparison').getByText('성공', { exact: false }).count(), 2);
        await button('전투 시뮬레이터').click();
        // The same real Native output with a different build ID ensures this test exercises
        // strict rejection + the explicit full-branch verification on any build layout.
        const prepare = '**/api/v1/sessions/*/execute/prepare';
        await page.route(prepare, async route => {
            http.push(route.request());
            const response = await route.fetch();
            const envelope = await response.json();
            assert(envelope.ok && envelope.data.engine);
            envelope.data.engine += '.ui-other-build';
            await route.fulfill({ response, json: envelope });
        });
        await page.locator('#prepare').click();
        await page.getByTestId('unit-a').waitFor();
        await button('다음 단계').click();
        await page.getByRole('radio', { name: 'focus', exact: true }).waitFor();
        await page.getByRole('radio', { name: 'focus', exact: true }).check();
        await page.getByRole('checkbox', { name: 'c', exact: true }).check();
        await button('행동 제출').click();
        await page.getByRole('radio', { name: 'blitz', exact: true }).waitFor();
        await playback.getByText('행동 직전', { exact: true }).waitFor();
        const focusOnC = (await record()).live.parent;
        await button('초기 상태').click();
        await playback.getByText('행동 직전', { exact: true }).waitFor();
        await page.getByRole('radio', { name: 'focus', exact: true }).check();
        await page.getByRole('checkbox', { name: 'b', exact: true }).check();
        await button('행동 제출').click();
        await page.waitForFunction(() => Object.keys(JSON.parse(sessionStorage.getItem('battlelab.kifu.v1')).nodes).length === 2);
        await playback.getByText('행동 직전', { exact: true }).waitFor();
        await page.locator(`[data-node-id="${focusOnC}"] .kifu-action`).click();
        await playback.getByText('행동 직전', { exact: true }).waitFor();
        const first = await record();
        const oldSession = new URL(http.find(r => /\/sessions\/.+\/execute\/prepare$/.test(r.url())).url()).pathname.split('/')[4];

        // Hold a stateless request to exercise the shared pending lock without state changes.
        const slow = '**/api/v1/execute/validate';
        let unblock;
        const gate = new Promise(resolve => { unblock = resolve; });
        const queued = page.waitForRequest(slow);
        await page.route(slow, async route => { await gate; await route.continue(); });
        await page.locator('#validate').click();
        await queued;
        assert(await location.isDisabled(), 'switch locked until the request settles');
        assert(await button('서버 세션 종료').isDisabled());
        unblock();
        await page.waitForFunction(() =>
            [...document.querySelectorAll('select')].some(s => s.labels?.[0]?.textContent === '실행 위치' && !s.disabled));
        await page.unroute(slow);
        await page.unroute(prepare);
        const deleted = page.waitForResponse(r => r.request().method() === 'DELETE' && r.url().endsWith('/sessions/' + oldSession));
        await select('wasm');
        assert.equal((await deleted).status(), 204);
        assert.deepEqual(await record(), first, 'switch does not rewrite recorded actions or snapshots');
        await restoreRecording(true);
        assert.deepEqual((await record()).nodes, first.nodes, 'browser restored both confirmed Native branches');
        assert.notEqual((await record()).engine, first.engine, 'adopt new build only after all observations match');

        // All four pairings; saved location is unaffected by a host switch.
        await button('작업공간').click();
        const shelf = page.getByRole('region', { name: '저장 작업공간' });
        const place = shelf.getByLabel('저장 위치', { exact: true });
        const save = async (where, title) => {
            await place.selectOption(where);
            await shelf.getByLabel('저장할 자료').selectOption('lineup');
            await shelf.getByLabel('새 작업 이름').fill(title);
            await button('현재 작업 저장', shelf).click();
            await shelf.getByRole('heading', { name: title, exact: true }).waitFor();
        };
        await save('local', 'D33 WASM·로컬');
        await save('server', 'D33 WASM·서버');
        await select('server', '작업공간');
        assert.equal(await place.inputValue(), 'server');
        await save('server', 'D33 Native·서버');
        await save('local', 'D33 Native·로컬');
        assert.equal(resourcePosts.length, 2);

        await button('전투 시뮬레이터').click();
        await restoreRecording();
        const prepareRequests = () => http.filter(r => r.url().endsWith('/execute/prepare'));
        const expired = new URL(prepareRequests().at(-1).url()).pathname.split('/')[4];
        assert.notEqual(expired, oldSession);
        // Deterministically trigger the same 404 contract as the real idle expiry.
        const retired = await page.request.delete(new URL('/api/v1/sessions/' + expired, url).href);
        assert.equal(retired.status(), 204);
        await button('이번 행동만 자동 선택').click();
        await problem().getByText('서버 세션 만료 또는 종료', { exact: true }).waitFor();
        const checkpoint = await record();
        assert.deepEqual(checkpoint.nodes, first.nodes);
        assert.equal(await location.inputValue(), 'server', 'never silently fall back');
        await restoreRecording();
        await playback.getByText('행동 직전', { exact: true }).waitFor();
        // The server consumes the request, but the browser loses its response.
        const submit = '**/api/v1/sessions/*/execute/submit';
        let lost = 0;
        await page.route(submit, async route => {
            lost++;
            const reply = await route.fetch();
            assert.equal(reply.status(), 200);
            assert((await reply.json()).ok);
            await route.abort('connectionreset');
        });
        const before = await record();
        await button('이번 행동만 자동 선택').click();
        await problem().getByText('서버 네트워크 오류', { exact: true }).waitFor();
        await problem().getByText(/자동으로 재전송하지 않았습니다/).waitFor();
        assert.deepEqual((await record()).nodes, before.nodes);
        await select('wasm');
        assert.equal(lost, 1, 'never retry uncertain submit, including on switch');
        await page.unroute(submit);
        await page.locator('#validate').click();
        await page.getByText(/검증 완료 · 8개 객체/).waitFor();

        // Clear Relay's DSL definitions before another fixture supplies its own reserve definition.
        await button('새 문서 작업').click();
        await select('server');
        // UI routes D36 authored conditions and private data through S3.
        await button('시나리오 빌더').click();
        await page.getByLabel('초안 파일', { exact: true }).setInputFiles(payloadFile('d33-santa.json', JSON.stringify(santaDraft(true))));
        await button('콘텐츠 검증').click();
        await button('편성 검증').click();
        await openAnalysis(page);
        await openAdvancedGoals(page);
        const goals = page.getByRole('region', { name: '편성 목표 분석' });
        await goals.getByText('분석 조건 텍스트 (Analysis DSL)', { exact: true }).click();
        await goals.getByRole('textbox', { name: '분석 조건 텍스트', exact: true })
            .fill('GOAL "Native의 산타 궁극기" AT FINAL: COUNT SKILL "santa" USING "gifty-holiday" AS selected >= 2');
        await button('텍스트를 GUI에 적용', goals).click();
        await button('목표 분석 실행', goals).click();
        await goals.getByText('성공 1 경로', { exact: true }).waitFor();
        assert(http.some(r => r.url().endsWith('/execute/analyze_conditions')));
        await button('내 계정').click();
        await page.getByText('OUTERPLANE 계정 가져오기', { exact: true }).click();
        await page.locator('input[name=tables]').setInputFiles(gear.inventory.files.filter(row => !/^(user_|synchro)/.test(row.file))
            .map(row => payloadFile(row.file, row.source)));
        await page.locator('input[name=account]').setInputFiles(gear.inventory.files.filter(row => /^(user_|synchro)/.test(row.file))
            .map(row => payloadFile(row.file, row.source)));
        await button('스탯 조립').click();
        await problem().getByText('계정 전송 허용 필요', { exact: true }).waitFor();
        assert(!http.some(r => r.url().endsWith('/execute/import_outerplane')));
        const transfer = page.getByRole('dialog', { name: '내 계정' }).getByRole('checkbox', { name: '계정 원본 및 인벤토리를 실행 서버로 보내기 허용' });
        await transfer.check();
        await button('스탯 조립').click();
        await page.getByLabel('보유 캐릭터', { exact: true }).selectOption('1');
        assert(http.some(r => r.url().endsWith('/execute/import_outerplane')));
        await select('wasm');
        await select('server', '내 계정');
        assert.equal(await transfer.isChecked(), false);
        assert.deepEqual(errors, []);
    } finally { await page.close(); }
    console.log('Execution location UI: location lock, separate handles, parity, preserved kifu, network and session failure, four storage pairings and account opt-in.');
}
