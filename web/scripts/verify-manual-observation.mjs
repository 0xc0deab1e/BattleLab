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
    // Actual recorded branches under the selected host, not an injected projection.
    const recorded = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    recorded.on('pageerror', error => errors.push(error.message));
    await recorded.goto(host.resolvedUrls.local[0]);
    if (http) {
        await button('설정', recorded).click();
        await recorded.getByLabel('실행 위치', { exact: true }).selectOption('server');
    }
    await button('전투 시뮬레이터', recorded).click();
    await button('고급 DSL 편집', recorded).click();
    await recorded.getByRole('textbox', { name: 'DSL 원문' }).fill(`
(status mark (category debuff) (duration owner_turn_end 2))
(status transient (category debuff) (duration owner_turn_end 1))
(unit caster
  (skill strike (input_targets enemies 1)
    (effect contact (targets chosen (damage 24)))
    (effect target (each chosen (wg_damage 3) (gauge 10%p)
      (apply mark) (apply transient) (force_remove transient)))
    (effect resources (each self (ap 7) (cp 5))))
  (skill probe (input_targets enemies 1)
    (effect contact (each chosen (damage 10) (attack_contact)))))
(unit patient (skill wait))
(scenario (seed 71) (max_turns 1) (team_cp blue 3)
  (fighter a caster blue (speed 100) (gauge 100) (max_hp 100) (ap 20))
  (fighter b patient red (speed 80) (gauge 25) (max_hp 100) (weakness_gauge 10)))
`);
    await button('전투 준비', recorded).click();
    await button('다음 단계', recorded).click();
    const kifu = recorded.getByTestId('manual-observation');
    const position = recorded.getByTestId('playback-position');
    const replay = () => recorded.evaluate(() => JSON.parse(sessionStorage.getItem('battlelab.kifu.v1')));
    async function submit(skill) {
        await recorded.getByRole('radio', { name: skill, exact: true }).check();
        await recorded.locator('[data-target-id="b"]').check();
        await button('행동 제출', recorded).click();
        await position.filter({ hasText: /^안전 한도 도달$/ }).waitFor();
        const record = await replay();
        const node = Object.values(record.nodes).find(row => row.action.skill === skill);
        assert(node, skill);
        return node.id;
    }
    const strike = await submit('strike');
    await kifu.locator('summary').first().click();
    async function bind() {
        await button('현재 실행을 비교 대상으로 선택', kifu).click();
        const notice = await kifu.getByRole('status').innerText();
        assert.equal(notice, '비교 경로를 선택했습니다.');
        assert.equal(await kifu.getByText('선택된 경로 · Seed 71 · 행동 1건', { exact: true }).count(), 1);
    }
    await bind();
    await field('관측 출처', kifu).selectOption('synthetic');
    await field('기록 범위', kifu).selectOption('selected_prefix');
    await button('관측 행동 추가', kifu).click();
    await field('행동자', kifu).selectOption('1');
    await field('확인된 대상', kifu).selectOption('2');
    await field('스킬 참조', kifu).fill('strike');
    const row = kifu.getByRole('group', { name: '관측 행동 1', exact: true });
    const kifuResults = kifu.getByRole('region', { name: '수동 관측 비교 결과' });
    async function reading(slot, metric, phase, observed, expected, verdict = '일치', status) {
        await button('행동 수치 추가', row).click();
        await field('수치 대상', row).last().selectOption(String(slot));
        await field('측정 항목', row).last().selectOption(metric);
        if (phase !== 'action') await field('측정 시점', row).last().selectOption(phase);
        if (status) await field('상태 참조', row).last().fill(status);
        await field('수치 근거', row).last().selectOption('exact');
        await field('관측 수치', row).last().fill(String(observed));
        assert((await kifuResults.locator("ol > li > ul > li").last().innerText()).includes(`관측 ${observed} / 모델 ${expected} · ${verdict}`),
            `${metric}/${phase} on slot ${slot}`);
    }
    await reading(2, 'hp', 'before', 100, 100);
    await reading(2, 'hp', 'after', 76, 76);
    // Gauge changes are queued until turn settlement, not part of the action checkpoint.
    await reading(2, 'gauge', 'before', 25, 25);
    await reading(2, 'gauge', 'after', 25, 25);
    await reading(1, 'ap', 'before', 20, 20);
    await reading(1, 'ap', 'after', 27, 27);
    await reading(1, 'cp', 'before', 3, 3);
    await reading(1, 'cp', 'after', 8, 8);
    await reading(2, 'wg', 'before', 10, 10);
    await reading(2, 'wg', 'after', 7, 7);
    await reading(2, 'status', 'before', 0, 0, '일치', 'mark');
    await reading(2, 'status', 'after', 1, 1, '일치', 'mark');
    await reading(2, 'statusTurns', 'after', 2, 2, '일치', 'mark');
    await reading(2, 'statusApplied', 'action', 1, 1, '일치', 'mark');
    await reading(2, 'statusRemoved', 'action', 1, 1, '일치', 'transient');
    await reading(1, 'wg', 'after', 99, '미확인', '미확정');
    await reading(3, 'statusApplied', 'action', 0, '미확인', '미확정', 'mark');
    const strikeChecks = await kifuResults.innerText();
    const engine = (await replay()).engine;
    assert.match(engine, /^(?:[a-f0-9]{32}\.){3}[a-f0-9]{32}$/);

    // Branch explicitly from the same initiating decision. Binding the different
    // path must not use the prior path's hit, even with the same actor and target.
    await button('초기 상태', recorded).click();
    await position.filter({ hasText: /^행동 직전$/ }).waitFor();
    const probe = await submit('probe');
    const branched = await replay();
    assert.notEqual(probe, strike);
    assert.equal(branched.nodes[probe].parent, branched.nodes[strike].parent);
    recorded.once('dialog', dialog => dialog.accept());
    await bind();
    await kifuResults.getByText('최초로 확인된 불일치: 관측 행동 1', { exact: true }).waitFor();
    assert.match(await kifuResults.innerText(), /대응 불가/);
    await button('행동 삭제', row).click();
    await button('관측 행동 추가', kifu).click();
    await field('행동자', kifu).selectOption('1');
    await field('스킬 참조', kifu).fill('probe');
    await field('확인된 대상', kifu).selectOption('2');
    await reading(2, 'hp', 'before', 100, 100);
    await reading(2, 'hp', 'after', 90, '미확인', '미확정');
    await reading(2, 'damage', 'action', 10, '미확인', '미확정');

    // Switch back to the recorded strike using its actual kifu node, then save
    // the projected probe result separately and verify it survives refresh.
    await field('작업 이름', kifu).fill('선택 분기 합성 관측');
    await button('수동 관측 저장', kifu).click();
    await kifu.getByRole('status').filter({ hasText: '이 브라우저 작업공간에 저장했습니다.' }).waitFor();
    const probeChecks = await kifuResults.innerText();
    await recorded.locator(`[data-node-id="${strike}"] .kifu-action`).click();
    await position.and(recorded.locator(`[data-owner="${strike}"]`)).waitFor();
    recorded.once('dialog', dialog => dialog.accept());
    await bind();
    await kifuResults.getByText('최초로 확인된 불일치: 관측 행동 1', { exact: true }).waitFor();
    assert.notEqual(await kifuResults.innerText(), strikeChecks);
    await recorded.reload();
    await button('작업공간', recorded).click();
    await button('선택 분기 합성 관측', recorded).click();
    await button('원본 작업 열기', recorded).click();
    if (!(await kifu.evaluate(element => element.open))) await kifu.locator('summary').first().click();
    assert.equal(await field('스킬 참조', kifu).inputValue(), 'probe');
    assert.equal(await kifuResults.innerText(), probeChecks);
    await recorded.close();
    assert.deepEqual(errors, []);
    console.log(`Manual observation Chromium (${http ? 'HTTP Native' : 'WASM'}): damage, order, unknown, precision, recorded branch checkpoints, anonymous export, and workspace restore passed.`);
} finally {
    await browser?.close();
    await host.close();
}
