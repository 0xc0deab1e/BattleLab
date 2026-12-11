import { openAnalysis } from './workbench-nav.mjs';
import assert from 'node:assert/strict';
import { chromium } from 'playwright';
import { fileURLToPath } from 'node:url';
import { browserHost } from './execution-hosts.mjs';
import { santaDraft } from './verify-analysis-ui.mjs';

const root = fileURLToPath(new URL('../', import.meta.url));
const server = await browserHost(root, true, process.env.BATTLELAB_CONFIGURATION ?? 'Debug');
const browser = await chromium.launch({ executablePath: process.env.BATTLELAB_CHROMIUM || undefined, args: ['--no-sandbox'] });
try {
    await server.listen();
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    page.setDefaultTimeout(15000);
    await page.goto(server.resolvedUrls.local[0]);
    const button = name => page.getByRole('button', { name, exact: true });
    await button('설정').click();
    await page.getByLabel('실행 위치', { exact: true }).selectOption('server');
    await button('시나리오 빌더').click();
    await page.getByLabel('초안 파일').setInputFiles({
        name: 'synthetic.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(santaDraft(true)))
    });
    await page.getByText('초안을 열었습니다.', { exact: false }).waitFor();
    assert.match(await page.locator('.participant-order').first().innerText(), /산타 걸프렌드 루나/);
    await button('정의 불러오기').click();
    await page.getByRole('dialog', {name:'콘텐츠 도감'}).waitFor();
    await page.keyboard.press('Escape');
    await button('콘텐츠 검증').click();
    await page.getByText('면역 및 적용 제한', { exact: true }).click();
    await page.getByRole('searchbox', { name: '상태 검색' }).fill('gift');
    const immunity = page.getByRole('checkbox', { name: /gift.*면역/ }).first();
    await immunity.check();
    await page.getByRole('button', { name: /gift.*면역 해제/ }).click();
    assert.equal(await immunity.isChecked(), false);
    await openAnalysis(page, '장비 최적화');
    await page.getByText('장비 배정 최적화', { exact: true }).click();
    await button('장비 가져오기').click();
    await page.getByRole('dialog', {name:'내 계정'}).waitFor();
    await page.keyboard.press('Escape');
    assert.equal(await button('장비 가져오기').evaluate(element => document.activeElement === element), true);
    await button('시나리오 빌더').click();
    await button('전투 시작').click();
    await page.locator('.workspace-head h1').getByText('전투 시뮬레이터', { exact: true }).waitFor();
    console.log('D39: 초안 피드백, 이름, 정의/인벤토리 다음 조작, 상태 검색 및 Native 전투 준비 확인');
} finally { await browser.close(); await server.close(); }
