import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';

// Synthetic arithmetic: examples/scenarios/basic-battle.battle has 20 ATK × 1.2 = 24 HP damage.
const http = !process.argv.includes('--wasm');
const host = await browserHost(fileURLToPath(new URL('../', import.meta.url)), http,
    process.env.BATTLELAB_CONFIGURATION ?? 'Debug');
let browser;
try {
    await host.listen();
    browser = await chromium.launch({ executablePath: process.env.BATTLELAB_CHROMIUM });
    const page = await browser.newPage({ acceptDownloads: true, viewport: { width: 1280, height: 900 } });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.goto(host.resolvedUrls.local[0]);
    const button = (name, owner = page) => owner.getByRole('button', { name, exact: true });
    if (http) {
        await button('설정').click();
        await page.getByLabel('실행 위치', { exact: true }).selectOption('server');
    }
    await button('전투 시뮬레이터').click();
    await button('고급 DSL 편집').click();
    await page.getByLabel('DSL 예제', { exact: true }).selectOption('basic-battle.battle');
    await button('일괄 실행').click();
    await page.getByText('안전 한도 도달', { exact: true }).first().waitFor();
    const panel = page.getByTestId('manual-observation');
    await panel.locator('summary').first().click();
    await button('현재 실행을 비교 대상으로 선택', panel).click();
    await panel.getByText('선택된 경로 · Seed 0 · 행동 1건', { exact: true }).waitFor();
    const field = (name, owner = panel) => owner.getByLabel(name, { exact: true });
    await field('관측 출처').selectOption('synthetic');
    await field('게임 버전').fill('GV1.11.802');
    await field('비고 (이 브라우저에만 저장)').fill('PRIVATE-ANNOTATION');
    await field('콘텐츠').fill('PRIVATE-CONTENT');
    await field('기록 범위').selectOption('selected_prefix');
    await button('관측 행동 추가', panel).click();
    await field('행동자').selectOption('1');
    await field('스킬 참조').fill('cast');
    await field('확인된 대상').selectOption('2');
    await button('행동 수치 추가', panel).click();
    await field('수치 대상').selectOption('2');
    await field('측정 항목').selectOption('damage');
    await field('수치 근거').selectOption('exact');
    await field('관측 수치').fill('24');
    const results = panel.getByRole('region', { name: '수동 관측 비교 결과' });
    await results.getByText(/관측 24 \/ 모델 24 · 일치/).waitFor();
    // Same skill and target, but a different reported amount.
    await field('관측 수치').fill('25');
    await results.getByText('최초로 확인된 불일치: 관측 행동 1', { exact: true }).waitFor();
    await results.getByText(/관측 25 \/ 모델 24 · 불일치/).waitFor();
    // Rounded display cannot assert a mismatch when the model is within its tolerance.
    await field('수치 근거').selectOption('rounded');
    await field('허용 오차 ±').fill('1');
    await results.getByText(/관측 25 ± 1 \/ 모델 24 · 미확정/).waitFor();
    // Full selected prefix can disagree on observed action order/identity.
    await field('행동자').selectOption('2');
    await results.getByText('최초로 확인된 불일치: 관측 행동 1', { exact: true }).waitFor();
    await field('행동자').selectOption('1');
    // Observed action exists but its state field was not supplied.
    await button('행동 수치 추가', panel).click();
    await results.getByText(/관측 미확인 \/ 모델 미확인 · 미확정/).waitFor();
    // Anonymous export avoids any free-form local annotation, content or skill identifier.
    const download = page.waitForEvent('download');
    await button('비식별 관측 내보내기', panel).click();
    const file = await download;
    const stream = await file.createReadStream();
    let raw = '';
    for await (const part of stream) raw += part;
    assert(!raw.includes('PRIVATE-ANNOTATION') && !raw.includes('PRIVATE-CONTENT') && !raw.includes('"cast"'));
    const data = JSON.parse(raw);
    assert.equal(data.observation.source, 'synthetic');
    assert.equal(data.observation.gameVersion, 'GV1.11.802');
    assert.equal(data.observation.rows[0].skill, data.observation.model.actions[0].skill);
    // An existing IndexedDB workspace item restores after page reload.
    await field('작업 이름').fill('합성 수동 관측 검증');
    await button('수동 관측 저장', panel).click();
    await panel.getByRole('status').filter({ hasText: '이 브라우저 작업공간에 저장했습니다.' }).waitFor();
    await page.reload();
    await button('작업공간').click();
    await button('합성 수동 관측 검증').click();
    await button('원본 작업 열기').click();
    if (!(await panel.evaluate(node => node.open))) await panel.locator('summary').first().click();
    await results.getByText(/관측 25 ± 1 \/ 모델 24 · 미확정/).waitFor();
    assert.equal(await field('비고 (이 브라우저에만 저장)').inputValue(), 'PRIVATE-ANNOTATION');
    const sparse = await page.evaluate(async () => {
        const { compareObservation, newObservation, exportObservation } = await import('/src/manual-observation/model.ts');
        const first = { actor: 1, skill: 'test-first', selected: true, targets: [2], values: [] };
        const reaction = { actor: 2, skill: 'test-reaction', selected: false, targets: [], values: [] };
        const end = { actor: 2, skill: 'test-second', selected: true, targets: [1], values: [] };
        const input = { ...newObservation(), model: { seed: '0', slotCount: 2, entry: [], actions: [first, reaction, end] },
            rows: [{ actor: 2, skill: 'test-second', facts: [] }, { actor: 1, skill: 'test-first', facts: [] }] };
        const reversed = compareObservation(input);
        const strict = compareObservation({ ...input, scope: 'selected_prefix' });
        const ambiguous = compareObservation({ ...input, model: { ...input.model, actions: [first, reaction, first, end] } });
        const unmatched = compareObservation({ ...input, rows: [{ actor: 1, skill: 'no-such-action', facts: [] }] });
        const sharedRoundtrip = compareObservation(exportObservation(input).observation);
        return { reverse: reversed.rows.map(x => x.verdict), strict: strict.first, ambiguous: ambiguous.rows[1].verdict,
            unmatched: unmatched.rows[0].verdict, shared: sharedRoundtrip.first };
    });
    assert.deepEqual(sparse, { reverse: ['match', 'mismatch'], strict: 1, ambiguous: 'unknown', unmatched: 'unmapped', shared: 2 });
    // Kifu supplies exact action checkpoints that the batch result does not contain.
    const recorded = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    recorded.on('pageerror', error => errors.push(error.message));
    await recorded.goto(host.resolvedUrls.local[0]);
    if (http) {
        await button('설정', recorded).click();
        await recorded.getByLabel('실행 위치', { exact: true }).selectOption('server');
    }
    await button('전투 시뮬레이터', recorded).click();
    await button('고급 DSL 편집', recorded).click();
    await recorded.getByLabel('DSL 예제', { exact: true }).selectOption('basic-battle.battle');
    await button('전투 준비', recorded).click();
    await button('다음 단계', recorded).click();
    await button('이번 행동만 자동 선택', recorded).click();
    await recorded.getByTestId('playback-position').filter({ hasText: /행동 완료|턴 정산|안전 한도 도달/ }).waitFor();
    const kifu = recorded.getByTestId('manual-observation');
    await kifu.locator('summary').first().click();
    await button('현재 실행을 비교 대상으로 선택', kifu).click();
    await kifu.getByText('선택된 경로 · Seed 0 · 행동 1건', { exact: true }).waitFor();
    await button('관측 행동 추가', kifu).click();
    await field('행동자', kifu).selectOption('1');
    await field('스킬 참조', kifu).fill('cast');
    await button('행동 수치 추가', kifu).click();
    await field('수치 대상', kifu).selectOption('2');
    await field('측정 시점', kifu).selectOption('after');
    await field('수치 근거', kifu).selectOption('exact');
    await field('관측 수치', kifu).fill('76');
    const kifuResults = kifu.getByRole('region', { name: '수동 관측 비교 결과' });
    await kifuResults.getByText(/관측 76 \/ 모델 76 · 일치/).waitFor();
    await field('측정 시점', kifu).selectOption('before');
    await field('관측 수치', kifu).fill('100');
    await kifuResults.getByText(/관측 100 \/ 모델 100 · 일치/).waitFor();
    await recorded.close();
    assert.deepEqual(errors, []);
    console.log(`Manual observation Chromium (${http ? 'HTTP Native' : 'WASM'}): damage, order, unknown, precision, anonymous export, and workspace restore passed.`);
} finally {
    await browser?.close();
    await host.close();
}
