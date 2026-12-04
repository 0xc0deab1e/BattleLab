import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { createServer, preview } from 'vite';
import { tactical } from './kifu-fixture.mjs';
import { nativeRuntime } from './native-runtime.mjs';

const web = fileURLToPath(new URL('../', import.meta.url));
const browser = await chromium.launch();
const production = await preview({ root: web, preview: { host: '127.0.0.1', port: 0 } });
const dev = await createServer({ root: web, server: { host: '127.0.0.1', port: 0 } });
await dev.listen();
const native = nativeRuntime();
const url = production.resolvedUrls.local[0];
const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
const pageErrors = [];
page.on('pageerror', error => pageErrors.push(error.message));
const button = (name, at = page) => at.getByRole('button', { name, exact: true });
const record = (at = page) => at.evaluate(() => JSON.parse(sessionStorage.getItem('battlelab.kifu.v1')));
const readDownload = async (at, name) => {
    const download = at.waitForEvent('download');
    await button(name, at).click();
    const file = await download;
    return readFile(await file.path(), 'utf8');
};
const upload = async (data, at = page) => at.getByLabel('기보 파일', { exact: true }).setInputFiles({
    name: 'record.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(data))
});
const position = page.getByTestId('playback-position');
const rows = page.locator('.kifu-row');
const row = skill => rows.filter({ has: page.getByRole('button', { name: new RegExp(`\\b${skill}\\b`) }) });
const selected = skill => page.getByRole('radio', { name: skill, exact: true });
const decision = async (at = page) => {
    await button('즉시 진행', at).click();
    await at.locator('.skill-options input:enabled').first().waitFor();
};
const action = async (skill, target) => {
    await selected(skill).check();
    if (target) await page.getByRole('checkbox', { name: target, exact: true }).check();
    await button('행동 제출').click();
    await page.getByRole('button', { name: '행동 제출', exact: true }).waitFor({ state: 'hidden' });
};

try {
    await page.goto(url);
    assert.equal(await page.getByRole('textbox', { name: 'DSL 원문' }).count(), 0);
    await button('고급 DSL 편집').click();
    const editor = page.getByRole('textbox', { name: 'DSL 원문' });
    await editor.fill('(scenario');
    await button('DSL 검증').click();
    await page.getByTestId('runtime-error').waitFor();
    await button('오류 위치 열기').click();
    assert(await editor.evaluate(node => node === document.activeElement));
    await editor.fill(tactical);
    await button('전투 준비').click();
    await page.getByTestId('unit-a').waitFor();
    await button('다음 단계').click();
    await selected('opening').waitFor();
    assert.deepEqual(await page.getByRole('radio').all().then(radios => Promise.all(radios.map(radio => radio.getAttribute('aria-label')))),
        ['jab', 'jab · 버스트 1 · AP 10', 'heal', 'opening']);
    await action('opening');
    await decision();
    assert.equal(await selected('opening').isDisabled(), true);
    await action('jab', 'b');
    await row('jab').locator('.kifu-action').click();
    assert.equal(await position.textContent(), '턴 정산');
    await page.keyboard.press('ArrowLeft');
    assert.match(await position.textContent(), /counter/);
    assert.equal(await row('jab').getAttribute('data-highlight'), 'true');
    await page.keyboard.press('ArrowLeft');
    assert.match(await position.textContent(), /echo/);
    await page.keyboard.press('ArrowLeft');
    assert.match(await position.textContent(), /jab/);
    await page.keyboard.press('ArrowLeft');
    await button('이 결정에서 행동 선택').click();
    await selected('jab').waitFor();
    const beforeReplay = await record();
    await action('jab', 'b');
    assert.equal(Object.keys((await record()).nodes).length, 2);
    assert.equal((await record()).live.parent, Object.values(beforeReplay.nodes).find(node => node.action.skill === 'jab').id);
    await row('opening').locator('.kifu-action').click();
    await page.keyboard.press('ArrowRight');
    assert.match(await position.textContent(), /jab/);
    await page.keyboard.press('ArrowLeft');
    await button('이 결정에서 행동 선택').click();
    await action('jab · 버스트 1 · AP 10', 'b');
    await page.locator('.kifu-row[data-alternate="true"]').first().waitFor();
    await decision();
    await action('wait');
    await row('wait').locator('.kifu-action').click();
    await page.keyboard.press('ArrowLeft');
    await page.keyboard.press('ArrowLeft');
    await button('이 결정에서 행동 선택').click();
    await action('finish', 'a');
    await page.getByText('red 승리', { exact: true }).waitFor();
    const finished = JSON.parse(await readDownload(page, '전체 기보 저장'));
    assert.equal(finished.termination, 'victory');
    assert.equal(Object.values(finished.nodes).filter(node => node.parent === finished.nodes[finished.live.parent].parent).length, 2);
    const promoted = row('finish');
    await promoted.getByRole('button', { name: '메인라인 승격' }).click();
    assert.equal(await promoted.getAttribute('data-main'), 'true');
    page.on('dialog', dialog => dialog.accept());
    await row('wait').getByRole('button', { name: '분기 삭제' }).click();
    await row('wait').waitFor({ state: 'hidden' });
    const plan = await readDownload(page, '선택 경로 DSL');
    assert.match(plan, /\(act a jab \(burst 1\) b\)/);
    assert.match(plan, /\(act b finish a\)/);
    const exportedBattle = await native.request({ op: 'batch', documents: [{ file: 'export.battle', source: plan }] });
    assert.equal(exportedBattle.ok, true, JSON.stringify(exportedBattle));
    assert.equal(exportedBattle.data.outcome.team, 'red');
    await upload(finished);
    await page.getByText('red 승리', { exact: true }).waitFor();
    await button('Worker 종료').click();
    await page.reload();
    await button('실행 상태 복원').click();
    await button('실행 상태 복원').waitFor({ state: 'hidden' });
    await page.getByText('red 승리', { exact: true }).waitFor();
    await row('opening').locator('.kifu-action').click();
    await page.keyboard.press('ArrowLeft');
    await page.keyboard.press('ArrowLeft');
    await button('이 결정에서 행동 선택').click();
    await action('jab', 'c');
    const unfinished = JSON.parse(await readDownload(page, '전체 기보 저장'));
    assert.equal(unfinished.termination, undefined);
    await button('Worker 종료').click();
    await upload(unfinished);
    await position.waitFor();
    assert.deepEqual((await record()).live, unfinished.live);
    await button('접두부 고정 탐색').click();
    await page.getByText(/접두부 1개 · 다음 행동자/).waitFor();
    await button('행동 계획 편집').click();
    await page.getByLabel('행동 1 주체', { exact: true }).fill('b');
    await button('행동 계획 재실행').click();
    await page.getByTestId('runtime-error').getByText(/실제 행동 주체는 a/).waitFor();
    await page.getByLabel('행동 1 주체', { exact: true }).fill('a');
    await page.getByRole('region', { name: '전투 기보' }).getByLabel('Seed', { exact: true }).fill('43');
    await button('행동 계획 재실행').click();
    await page.waitForFunction(() => JSON.parse(sessionStorage.getItem('battlelab.kifu.v1')).seed === '43');
    const revised = await record();
    assert.notEqual(revised.live.parent, unfinished.live.parent);
    const compact = { ...revised, initial: [],
        nodes: Object.fromEntries(Object.entries(revised.nodes).map(([id, node]) => [id, { ...node, frames: [] }])),
        transitions: Object.fromEntries(Object.entries(revised.transitions).map(([id, entry]) => [id, { ...entry, frames: [] }])) };
    await button('Worker 종료').click();
    await upload(compact);
    await button('실행 상태 복원').waitFor({ state: 'hidden' });
    assert.equal((await record()).nodes[revised.live.parent].check, revised.nodes[revised.live.parent].check);
    const wrongEngine = { ...compact, engine: 'different-build' };
    await upload(wrongEngine);
    await page.getByTestId('runtime-error').getByText(/현재 실행 환경과 다릅니다/).waitFor();

    const builder = await browser.newPage({ viewport: { width: 1440, height: 1100 } });
    await builder.goto(url);
    await button('시나리오 빌더', builder).click();
    await builder.getByText('콘텐츠 라이브러리', { exact: true }).click();
    const search = builder.getByLabel('캐릭터 검색');
    await search.fill('mystic-sage-ame');
    const add = count => builder.waitForFunction(count => JSON.parse(sessionStorage.getItem('battlelab.builder.v1')).participants.length === count, count);
    await button('라이브러리 참가 추가', builder).click(); await add(1);
    await builder.getByLabel('속도', { exact: false }).first().fill('210');
    await builder.getByLabel('초월 단계', { exact: false }).first().fill('5');
    await builder.getByLabel('초기 AP', { exact: false }).first().fill('160');
    for (const count of [2, 3, 4]) { await button('객체 복제', builder).click(); await add(count); }
    assert(await button('객체 복제', builder).isDisabled());
    await builder.getByLabel('추가할 진영').selectOption('1');
    await search.fill('demiurge-luna');
    await button('라이브러리 참가 추가', builder).click(); await add(5);
    for (const count of [6, 7, 8]) { await button('객체 복제', builder).click(); await add(count); }
    const lastSpeed = builder.getByLabel('속도', { exact: false }).first();
    await lastSpeed.fill('0');
    await builder.getByText(/fighter-8의 속도에 양수/).waitFor();
    assert(await button('전투 시작', builder).isDisabled());
    await lastSpeed.fill('');
    await button('편성 검증', builder).click();
    await builder.getByText(/검증 완료 · 8개 객체/).waitFor();
    await button('전투 시작', builder).click();
    await builder.getByTestId('unit-fighter-8').waitFor();
    assert.deepEqual(await builder.locator('.team-group').evaluateAll(groups => groups.map(group => group.querySelectorAll('.unit').length)), [4, 4]);
    await builder.getByText('행동 선택 설정', { exact: true }).click();
    await builder.getByLabel('팀 blue 행동 선택').selectOption('auto');
    await builder.getByLabel('fighter-1 행동 선택').selectOption('manual');
    await decision(builder);
    assert.match(await builder.locator('.action-panel h3').textContent(), /fighter-1.*수동/);
    await builder.getByLabel('fighter-1 행동 선택').selectOption('');
    await builder.getByLabel('재생 속도').selectOption('4');
    await button('연속 재생', builder).click();
    await builder.waitForFunction(() => Object.keys(JSON.parse(sessionStorage.getItem('battlelab.kifu.v1')).nodes).length >= 1);
    await button('일시정지', builder).click();
    await builder.locator('.kifu-action').first().click();
    const paused = await record(builder);
    assert.equal(paused.nodes[paused.live.parent].action.skill, 'sacred-paw');
    assert.equal(paused.nodes[paused.live.parent].action.selectedBy, 'auto');
    await builder.waitForTimeout(400);
    assert.deepEqual((await record(builder)).live, paused.live);
    await builder.close();

    const invalidDraft = await browser.newPage();
    await invalidDraft.goto(url);
    await button('시나리오 빌더', invalidDraft).click();
    const imported = {
        version: 1, seed: '42', limit: '250', teams: ['blue', 'red', 'third'], actions: [],
        participants: [{ id: 'missing-fighter', definition: 'no-such-unit', team: 'third',
            stats: {}, element: '', levels: {}, equipment: [], immunity: [], restrictions: [] }]
    };
    await invalidDraft.getByLabel('초안 파일').setInputFiles({
        name: 'legacy.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(imported))
    });
    await button('콘텐츠 검증', invalidDraft).click();
    await invalidDraft.getByText(/missing-fighter의 캐릭터 정의 no-such-unit이 없습니다/).waitFor();
    await invalidDraft.getByText(/원래 팀과 참가자는 보존됩니다/).waitFor();
    assert.deepEqual(await invalidDraft.evaluate(() => JSON.parse(sessionStorage.getItem('battlelab.builder.v1'))), imported);
    await invalidDraft.close();

    const pageForPolicy = await browser.newPage();
    await pageForPolicy.goto(dev.resolvedUrls.local[0]);
    const policy = await pageForPolicy.evaluate(async source => {
        const { chooseAutomatic } = await import('/src/simulator/automatic.ts');
        const { BattleLabClient } = await import('/src/wasm/client.ts');
        const client = new BattleLabClient();
        const run = async request => {
            const reply = await client.request(request);
            if (!reply.response.ok) throw new Error(JSON.stringify(reply.response));
            return reply.response.data;
        };
        const documents = [{ file: 'tactics.battle', source }];
        const start = await run({ op: 'prepare', documents, observe: true });
        const first = await run({ op: 'advance', simulationId: start.simulationId, observe: true });
        const one = chooseAutomatic(first.decision, first.state);
        const settled = await run({ op: 'submit', decisionId: first.decisionId, ...one, observe: true });
        const second = await run({ op: 'advance', simulationId: settled.simulationId, observe: true });
        const two = chooseAutomatic(second.decision, second.state);
        const withoutBurst = await run({ op: 'prepare', documents: [{ file: 'heal.battle', source: source.replace('(ap 10)', '(ap 0)') }], observe: true });
        const opening = await run({ op: 'advance', simulationId: withoutBurst.simulationId, observe: true });
        const opened = await run({ op: 'submit', decisionId: opening.decisionId, ...one, observe: true });
        const full = await run({ op: 'advance', simulationId: opened.simulationId, observe: true });
        const third = chooseAutomatic(full.decision, full.state);
        const injured = chooseAutomatic(full.decision, { ...full.state, units: full.state.units.map(unit =>
            unit.id === 'a' ? { ...unit, hp: 60 } : unit) });
        const before = await run({ op: 'inspect', id: second.decisionId });
        client.terminate();
        return { one, two, third, injured, draws: before.state.drawCount };
    }, tactical);
    assert.equal(policy.one.skillId, 'opening');
    assert.deepEqual(policy.two, { skillId: 'jab', burstLevel: 1, targets: ['b'] });
    assert.deepEqual(policy.third, { skillId: 'jab', burstLevel: 0, targets: ['b'] });
    assert.deepEqual(policy.injured, { skillId: 'heal', burstLevel: 0, targets: ['a'] });
    assert.equal(policy.draws, '0');
    assert.deepEqual(pageErrors, []);
    console.log('Chromium 기보 검증 통과 · 4대4, 수동과 자동, 원자적 상태, 분기 복원, 저장, DSL, 접두부 탐색');
} finally {
    native.close();
    await browser.close();
    await production.close();
    await dev.close();
}
