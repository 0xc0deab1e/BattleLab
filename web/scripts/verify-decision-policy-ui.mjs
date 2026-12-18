import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';
import { policySearchFixture } from './verify-policy-search.mjs';

export async function verifyDecisionPolicyUi(browser, url, location) {
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    const errors = [], operations = [];
    page.on('pageerror', error => errors.push(error.message));
    page.on('request', request => {
        if (request.method() === 'POST') operations.push(new URL(request.url()).pathname);
    });
    try {
        const button = (label, parent = page) => parent.getByRole('button', { name: label, exact: true });
        const region = page.getByRole('region', { name: '현재 행동 추천', exact: true });
        const result = region.getByRole('status', { name: '행동 추천 결과', exact: true });
        const kifu = () => page.evaluate(() => JSON.parse(sessionStorage.getItem('battlelab.kifu.v1')));
        await page.goto(url);
        if (location === 'server') {
            await button('설정').click();
            await page.getByLabel('실행 위치', { exact: true }).selectOption('server');
        }
        await button('전투 시뮬레이터').click();
        await button('고급 DSL 편집').click();
        await page.getByRole('textbox', { name: 'DSL 원문', exact: true }).fill(policySearchFixture(75));
        await button('전투 준비').click();
        await page.getByTestId('playback-position').getByText('전투 입장', { exact: true }).waitFor();
        assert.equal(await page.getByText('행동 추천', { exact: true }).count(), 0);
        await button('다음 단계').click();
        await page.getByTestId('playback-position').getByText('행동 직전', { exact: true }).waitFor();
        const initialRecord = await kifu();
        const initialRequests = operations.length;
        await page.getByText('행동 추천', { exact: true }).click();
        assert.equal(await result.count(), 0);
        assert.equal(operations.length, initialRequests);
        const skill = page.getByRole('group', { name: '스킬 선택', exact: true });
        await skill.getByRole('radio', { name: 'gamble', exact: true }).check();
        await button('현재 행동 추천 계산', region).click();
        await result.getByText('prepare', { exact: true }).waitFor();
        await result.getByText('추천 정책 독립 검증 · 모델 승리 75%', { exact: true }).waitFor();
        await result.getByText(/^기준 정책 평가 · 모델 승리 /).waitFor();
        await result.getByText('실패 25%', { exact: true }).waitFor();
        await result.getByText(/최적성|최적성 미증명/).waitFor();
        assert(await skill.getByRole('radio', { name: 'gamble', exact: true }).isChecked());
        assert.deepEqual(await kifu(), initialRecord, 'A recommendation must not modify the saved recording');
        const recommendationRequests = operations.slice(initialRequests);
        assert.equal(recommendationRequests.length, location === 'server' ? 1 : 0);
        if (location === 'server') {
            assert.match(recommendationRequests[0], /^\/api\/v1\/sessions\/[^/]+\/execute\/search_policy_from_decision$/);
        }

        await button('←').click();
        await page.getByText('행동 추천', { exact: true }).waitFor({ state: 'detached' });
        await button('→').click();
        await page.getByText('행동 추천', { exact: true }).click();
        assert.equal(await result.count(), 0, 'Navigating to another observation discards the old result');

        await skill.getByRole('radio', { name: 'prepare', exact: true }).check();
        await button('행동 제출').click();
        // Explicit submission follows the recorded path to its next decision.
        await page.getByTestId('playback-position').getByText('행동 직전', { exact: true }).waitFor();
        await page.getByText('행동 추천', { exact: true }).waitFor();
        assert.equal(Object.keys((await kifu()).nodes).length, 1);
        await page.getByText('행동 추천', { exact: true }).click();
        assert.equal(await result.count(), 0);
        await button('현재 행동 추천 계산', region).click();
        await result.getByText('blast → enemy', { exact: true }).waitFor();
        await result.getByText('추천 정책 독립 검증 · 모델 승리 75%', { exact: true }).waitFor();
        assert.equal(Object.keys((await kifu()).nodes).length, 1, 'Second recommendation must not submit blast');
        assert.deepEqual(errors, []);
        console.log(`Chromium (${location}): C25 current-decision recommendation, 75% independent verification, read-only handle, stale result cleared.`);
    } finally { await page.close(); }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
    const location = process.argv.includes('--wasm') ? 'wasm' : 'server';
    const host = await browserHost(fileURLToPath(new URL('../', import.meta.url)), location === 'server',
        process.env.BATTLELAB_CONFIGURATION ?? 'Debug');
    let browser;
    try {
        await host.listen();
        browser = await chromium.launch({ executablePath: process.env.BATTLELAB_CHROMIUM });
        await verifyDecisionPolicyUi(browser, host.resolvedUrls.local[0], location);
    } finally {
        try { await browser?.close(); }
        finally { await host.close(); }
    }
}
