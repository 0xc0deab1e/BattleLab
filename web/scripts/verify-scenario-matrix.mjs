import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';

const participant = (id, definition, team, stats, levels = {}) =>
    ({ id, definition, team, stats, levels, element: '', equipment: [], immunity: [], restrictions: [] });
const draft = { version: 1, seed: '12', limit: '2', teams: ['blue', 'red'],
    libraryRoots: ['outerplane/aer', 'outerplane/eternal', 'synthetic/reserve'],
    participants: [
        participant('aer', 'aer', 'blue', { growth: '3', speed: '200', gauge: '100' }, { whatever: '2' }),
        participant('eternal', 'eternal', 'blue', { growth: '3', speed: '190', gauge: '96' }),
        participant('foe', 'reserve', 'red', { speed: '1', max_hp: '50000' }),
    ],
    actions: [
        { actor: 'aer', skill: 'whatever', burst: '0', targets: 'foe' },
        { actor: 'eternal', skill: 'feast-of-the-dead', burst: '0', targets: 'foe' },
    ] };
const wasm = process.argv.includes('--wasm');
const host = await browserHost(fileURLToPath(new URL('../', import.meta.url)), !wasm, process.env.BATTLELAB_CONFIGURATION ?? 'Release');
let browser;
try {
    await host.listen();
    browser = await chromium.launch({ executablePath: process.env.BATTLELAB_CHROMIUM });
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.addInitScript(() => sessionStorage.setItem('battlelab.workspace.v1', JSON.stringify({
        version: 1, fixture: '', documents: [{ file: 'empty.battle', source: '' }], active: 0, theme: 'dark', last: null, branches: []
    })));
    await page.goto(host.resolvedUrls.local[0]);
    const button = (name, root = page) => root.getByRole('button', { name, exact: true });
    const field = (name, root = page) => root.getByLabel(name, { exact: true });
    if (!wasm) {
        await button('설정').click();
        await field('실행 위치').selectOption('server');
        await button('시나리오 빌더').click();
    }
    await field('초안 파일').setInputFiles({ name: 'matrix.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(draft)) });
    await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
    await button('콘텐츠 검증').click();
    await button('현재 편성 분석').click();
    const analysis = page.getByRole('region', {name:'편성 목표 분석'});
    await analysis.getByText('고급: 경로 제외 제약 및 분석 텍스트', { exact: true }).click();
    await analysis.getByText('분석 조건 텍스트 (Analysis DSL)', { exact: true }).click();
    await field('분석 조건 텍스트', analysis).fill('GOAL "공격 확인" AT FINAL: HAPPENS SKILL "aer" USING "whatever"');
    await button('텍스트를 GUI에 적용', analysis).click();
    await analysis.getByRole('status').filter({hasText: /목표 1개와 제약 0개를 GUI에 반영/}).waitFor();
    await button('시나리오 빌더').click();
    const panel = page.locator('details[aria-label="복수 시나리오 비교"]');
    await panel.locator('summary').first().click();
    await field('편성 후보 이름', panel).fill('기본 아군');
    await button('현재 아군 담기', panel).click();
    await field('전투 조건 이름', panel).fill('합성 PvP');
    await button('현재 전투 조건 담기', panel).click();
    for (const id of ['chimera-13-turn-order', 'chimera-13-slower-boss-gauge']) {
        await field('공개 PvE 조건', panel).selectOption(id);
        await button('공개 전투 조건 담기', panel).click();
    }
    await field('Seed 설정', panel).selectOption('shared');
    // Second candidate differs only in growth-related attack, not the opponent or plan.
    await page.getByLabel(/^공격력선택 /).fill('4000');
    await field('편성 후보 이름', panel).fill('공격력 조정');
    await button('현재 아군 담기', panel).click();
    await panel.getByLabel('기록된 아군 행동도 고정').check();
    await field('편성 후보 이름', panel).fill('대상 고정 정책');
    await button('현재 아군 담기', panel).click();
    const exactCase = panel.getByText('미확인 키메라 13 · 시작 게이지 82 · 2목표 · 0제약', { exact: true });
    await exactCase.click();
    await field('미확인 키메라 13 · 시작 게이지 82 목표 평가', panel).selectOption('exact');
    const mismatched = { ...draft, participants: draft.participants.map(row => row.id === 'aer' ? { ...row, id: 'aer-other' } : row),
        actions: draft.actions.map(row => row.actor === 'aer' ? { ...row, actor: 'aer-other' } : row) };
    await field('초안 파일').setInputFiles({ name: 'different-slots.json', mimeType: 'application/json',
        buffer: Buffer.from(JSON.stringify(mismatched)) });
    await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
    await button('콘텐츠 검증').click();
    await field('전투 조건 이름', panel).fill('자리 불일치');
    await button('현재 전투 조건 담기', panel).click();
    await button('전투 조건 비교 실행', panel).click();
    const result = panel.getByRole('region', { name: '복수 시나리오 결과' });
    await result.waitFor();
    const rows = await result.locator('tbody tr').all();
    assert.equal(rows.length, 4);
    const outputs = await Promise.all(rows.map(row => row.locator('td').first().innerText()));
    assert.match(outputs[0], /기록 행동 일괄 실행/);
    assert.match(outputs[0], /별도 목표 평가 · Seed 경로 탐색/);
    assert.match(outputs[0], /충족 1 · 실패 0/);
    assert.match(await rows[0].locator('td').nth(2).innerText(), /충족 1 · 실패 0/);
    assert.match(await rows[1].locator('td').nth(2).innerText(), /일괄 실행 실패/);
    assert.match(await rows[2].locator('td').nth(1).innerText(), /정산 HP 피해/);
    assert.match(outputs[1], /정산 HP 피해 1,049/);
    assert.match(outputs[1], /충족 0 · 실패 1/);
    assert.match(outputs[2], /정산 HP 피해 1,153/);
    assert.match(outputs[2], /별도 목표 평가 · Exact 첫 유효 행동/);
    assert.match(outputs[2], /성공 1~1/);
    assert.match(outputs[3], /일괄 실행 실패 · 아군 진영 및 참가자 ID가 전투 조건과 다릅니다/);
    assert.match(await result.innerText(), /기본 아군 · 2\/4 전투에서 목표 충족 확인/);
    await button('첫 후보와 기보 A/B', result).first().click();
    await page.getByText('최초 행동 순서 차이:', { exact: false }).waitFor();
    await button('시나리오 빌더').click();
    await result.waitFor();
    await button('초안 복원', panel).first().click();
    assert.equal(await page.getByLabel(/^공격력선택 /).inputValue(), '');
    assert.deepEqual(errors, []);
    console.log(JSON.stringify(outputs));
} finally { await browser?.close(); await host.close(); }
