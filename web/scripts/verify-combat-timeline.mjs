import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { preview } from 'vite';

const web = fileURLToPath(new URL('../', import.meta.url));
const server = await preview({ root: web, preview: { host: '127.0.0.1', port: 0 } });
const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH });
const url = server.resolvedUrls.local[0];
const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
const errors = [];
page.on('pageerror', error => errors.push(error.message));
const button = name => page.getByRole('button', { name, exact: true });

function fixture(enemyFirst, limit) {
    const foes = '(fighter fighter-2 training-dummy red)';
    const allies = '(fighter fighter-3 training-dummy blue) (fighter fighter-4 training-dummy blue)';
    return `(unit training-dummy (stats (speed 100) (max_hp 10000)) (skill wait (slot 1) (input_targets none)))
      (scenario (seed 42) (max_turns ${limit}) ${enemyFirst ? foes + ' ' + allies : allies + ' ' + foes})`;
}
async function prepare(enemyFirst, limit) {
    await page.getByRole('textbox', { name: 'DSL 원문' }).fill(fixture(enemyFirst, limit));
    await button('전투 준비').click();
    await page.getByTestId('unit-fighter-2').waitFor();
}
async function checkSides() {
    const teams = page.locator('.team-group');
    assert.deepEqual(await teams.evaluateAll(nodes => nodes.map(node => node.dataset.team)), ['blue', 'red']);
    const allies = teams.nth(0), enemies = teams.nth(1);
    assert.match(await allies.locator('.team-heading').textContent(), /^아군/);
    assert.match(await enemies.locator('.team-heading').textContent(), /^적군/);
    assert(await allies.evaluate(node => node.getBoundingClientRect().left) <
        await enemies.evaluate(node => node.getBoundingClientRect().left));
    assert.equal(await allies.getAttribute('data-side'), '0');
    assert.equal(await enemies.getAttribute('data-side'), '1');
    const mainNames = await page.locator('.teams .unit-top strong').allTextContents();
    assert.deepEqual(mainNames, ['training-dummy · 아군 1','training-dummy · 아군 2','training-dummy · 적군']);
}
try {
    await page.goto(url);
    await button('전투 시뮬레이터').click();
    await button('고급 DSL 편집').click();
    await prepare(false, 2);
    await checkSides();
    await prepare(true, 161);
    await checkSides();
    await page.locator('.action-panel details summary').click();
    await page.locator('.action-panel details select').first().selectOption('auto');
    await button('즉시 진행').click();
    await page.getByTestId('playback-position').getByText(/^안전 한도 도달$/).waitFor({ timeout: 90_000 });
    await checkSides();
    const list = page.locator('.timeline-turns');
    assert(await list.locator('.timeline-node').count() <= 36);
    const actual = await list.evaluate(n => ({ width:n.clientWidth, height:n.clientHeight, total:n.scrollHeight,
        panel:n.closest('.timeline-panel').getBoundingClientRect().height }));
    assert(actual.width > 0 && actual.height < actual.total && actual.panel <= 900, JSON.stringify(actual));
    await page.getByLabel('이동할 턴', { exact:true }).fill('10');
    await button('이동').click();
    await list.locator('[aria-current=true]').filter({ hasText: /^10턴/ }).waitFor();
    assert.match(await page.getByTestId('timeline-follow').textContent(), /지난 기록/);
    await button('현재 진행 위치').click();
    assert.match(await page.getByTestId('timeline-follow').textContent(), /현재 진행 추적/);
    await page.getByTestId('playback-position').getByText(/^안전 한도 도달$/).waitFor();
    await checkSides();
    const stored = await page.evaluate(() => JSON.parse(sessionStorage.getItem('battlelab.kifu.v1')));
    assert(Object.keys(stored.nodes).length >= 160);
    await page.reload();
    await button('전투 시뮬레이터').click();
    await page.getByTestId('unit-fighter-2').waitFor();
    await checkSides();
    assert.deepEqual(errors, []);
    console.log('Chromium: enemy-first/ally-first/restore side order, names and colours; 161-turn timeline follow/jump. ' + JSON.stringify(actual));
} finally {
    await browser.close();
    await new Promise(resolve => server.httpServer.close(resolve));
}
