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

async function runAutomatically() {
    const settings = page.locator('.action-panel details').first();
    if (await settings.getAttribute('open') === null) await settings.locator('summary').click();
    await settings.locator('select').first().selectOption('auto');
    await button('즉시 진행').click();
    await page.getByTestId('playback-position').getByText(/^안전 한도 도달$/).waitFor({ timeout: 90_000 });
}

async function checkClipFormula() {
    await page.getByRole('textbox', { name: 'DSL 원문' }).fill(`
      (status shelter (modifier final_damage_reduction flat 3/4 always dynamic))
      (unit probe (stats (speed 100) (attack 1002) (max_hp 2000))
        (skill strike (slot 1) (input_targets none)
          (effect hit (targets enemies (scaled_damage 1000 roll (hit 333 3 reuse)
            (ignore_defense (highest enemies max_hp)))))))
      (unit guard (stats (speed 1) (max_hp 2000) (defense 1000))
        (skill wait (slot 1) (input_targets none))
        (passive (trigger ready entered_battle owner 1 (targets self (apply shelter)))))
      (scenario (seed 17) (max_turns 1)
        (fighter probe probe blue (gauge 100)) (fighter guard guard red)
        (act probe strike))`);
    await button('전투 준비').click();
    await page.getByTestId('unit-guard').waitFor();
    await runAutomatically();
    await page.getByLabel('사건 분류').selectOption('상세 진단');
    await page.getByTestId('timeline').locator('[data-kind="damage_calculated"]').getByText('피해 공식', { exact: true }).click();
    const detail = page.locator('.event-details');
    const fields = Object.fromEntries(await detail.locator('.damage-grid div').evaluateAll(rows =>
        rows.map(row => [row.querySelector('dt').textContent, row.querySelector('dd').textContent])));
    assert.equal(fields['공식'], 'stat-damage-v2');
    assert.equal(fields['적용 방어력'], '0');
    assert.equal(fields['최종 피해 감소 (‰)'], '750');
    assert.equal(fields['총 타격 계수 (‰)'], '999');
    assert.equal(fields['적중 타격 수'], '3');
    assert.equal(fields['총 계수 기준 피해'], '250');
    assert.equal(fields['마지막 타격 보정'], '1');
    assert.equal(fields['요청 피해'], '250');
    await detail.getByText('타격 그룹', { exact: true }).click();
    assert.equal(await detail.getByText('타격당 83 피해 × 3회', { exact: true }).isVisible(), true);
    const dto = async () => JSON.parse(await detail.locator('pre').textContent()).data;
    const formula = await dto();
    await detail.getByText(/^연결 기록/).click();
    await detail.getByRole('button', { name: /난수 판정/ }).first().click();
    const roll = await dto();
    assert.equal(roll.targetId, formula.targetId);
    assert.deepEqual(roll.result.relatedId.damageId, formula.damageId);
    await page.getByLabel('사건 분류').selectOption('피해·회복');
    await page.getByTestId('timeline').locator('[data-kind="damage_resolved"]').click();
    const resolved = await dto();
    assert.equal(resolved.context.targetId, formula.targetId);
    assert.deepEqual(resolved.context.damageId, formula.damageId);
    assert.equal(resolved.hpLost, 250);
}

try {
    await page.goto(url);
    await button('전투 시뮬레이터').click();
    await button('고급 DSL 편집').click();
    await checkClipFormula();
    await prepare(false, 2);
    await checkSides();
    await prepare(true, 161);
    await checkSides();
    await runAutomatically();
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
    console.log('Chromium: v2 clip formula, linked roll and settlement; sides and 161-turn timeline follow/jump. ' + JSON.stringify(actual));
} finally {
    await browser.close();
    await new Promise(resolve => server.httpServer.close(resolve));
}
