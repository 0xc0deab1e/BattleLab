import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';

const host = await browserHost(fileURLToPath(new URL('../', import.meta.url)), true, process.env.BATTLELAB_CONFIGURATION ?? 'Debug');
let browser;
try {
    await host.listen();
    browser = await chromium.launch({ executablePath: process.env.BATTLELAB_CHROMIUM });
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.goto(host.resolvedUrls.local[0]);
    const button = name => page.getByRole('button', { name, exact: true });
    await button('설정').click();
    await page.getByLabel('실행 위치', { exact: true }).selectOption('server');
    async function open() {
        await button('시나리오 빌더').click();
        const pane = page.locator('details').filter({ has: page.locator('summary').getByText('PvE 공개 모델 재현', { exact: true }) });
        const summary = pane.locator('summary');
        if (!(await pane.evaluate(element => element.open))) await summary.click();
        return pane;
    }
    for (const [id, success, failure] of [
        ['chimera-13-turn-order', 0, 1],
        ['chimera-13-slower-boss-gauge', 1, 0],
        ['chimera-13-break-opening', 1, 0],
        ['glicys-13-turn-start-elements', 1, 0],
        ['shichifuja-very-hard-poison-guard', 1, 0]
    ]) {
        const pane = await open();
        await pane.getByLabel('PvE 전투 모델').selectOption(id);
        await pane.getByRole('button', { name: '목표 분석', exact: true }).click();
        await pane.getByRole('status').filter({ hasText: `목표 충족 ${success} · 실패 ${failure} · 미확정 0` }).waitFor();
    }
    for (const [id, wg] of [['shichifuja-very-hard-wg', 53], ['shichifuja-very-hard-non-mage', 60]]) {
        const pane = await open();
        await pane.getByLabel('PvE 전투 모델').selectOption(id);
        const reply = page.waitForResponse(response => {
            const request = response.request();
            return request.method() === 'POST' && request.postData()?.includes('"op":"batch"');
        });
        await pane.getByRole('button', { name: '오프닝 재현' }).click();
        const payload = await (await reply).json();
        const result = payload.response ?? payload;
        assert(result.ok, JSON.stringify(result.error));
        const state = result.data.state;
        assert.equal(state.units.find(unit => unit.id === 'shichifuja').weaknessGauge.current, wg);
        assert(result.data.events.some(event => event.kind === 'unquantified_attack_hit' && event.data.sourceId === 'shichifuja'));
    }
    // A public model is also a normal Red-team participant, not just a replay.
    await button('시나리오 빌더').click();
    const field = name => page.getByLabel(name, { exact: true });
    await field('초안 파일').setInputFiles({ name: 'boss-draft.json', mimeType: 'application/json',
        buffer: Buffer.from(JSON.stringify({
            version: 1, seed: '12', limit: '1', teams: ['blue', 'red'], mode: 'pve-observed',
            libraryRoots: ['outerplane/aer'], actions: [],
            participants: [{ id: 'ally', definition: 'aer', team: 'blue', stats: { growth: '3' },
                element: '', levels: {}, equipment: [], immunity: [], restrictions: [] }]
        })) });
    await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
    await button('적군 캐릭터 추가').click();
    await field('이름 검색').fill('시치후샤');
    const addBoss = button('시치후샤 적군에 추가');
    await addBoss.click();
    await page.getByRole('heading', { name: '적군 · 1/4' }).waitFor({ state: 'attached' });
    await button('가져오기 닫기').click();
    assert.equal(await field('최대 WG').inputValue(), '60');
    assert.equal(await field('초기 WG').inputValue(), '');
    await field('초기 WG').fill('61');
    await page.getByText('초기 WG는 최대 WG를 넘을 수 없습니다.', { exact: true }).first().waitFor();
    await field('초기 WG').fill('55');
    const dsl = page.getByTestId('generated-dsl');
    if (!(await dsl.isVisible())) await page.getByText('생성 DSL 보기', { exact: true }).click();
    assert.match(await dsl.textContent(), /\(fighter fighter-1 shichifuja-very-hard red \(weakness_gauge 60 55\)\)/);
    assert.deepEqual(errors, []);
    console.log('PvE Builder: two Chimera order outcomes, a Break goal and Mage/non-Mage WG and Red-team default/max/starting WG verified.');
} finally {
    try { await browser?.close(); }
    finally { await host.close(); }
}
