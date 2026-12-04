import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { createServer, preview } from 'vite';
import { tactical } from './kifu-fixture.mjs';
import { verifyObservations } from './verify-observations.mjs';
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
    await button('초기 상태').click();
    assert.equal(await selected('opening').isVisible(), true, 'The starting node must expose the first decision');
    assert.deepEqual(await page.getByRole('radio').all().then(radios => Promise.all(radios.map(radio => radio.getAttribute('aria-label')))),
        ['jab', 'jab · 버스트 1 · AP 10', 'heal', 'opening']);

    const boundary = async (owner, label = '행동 직전') => {
        await page.waitForFunction(({ owner, label }) => {
            const point = document.querySelector('[data-testid="playback-position"]');
            return point?.dataset.owner === owner && Number(point.dataset.index) >= 0 && point.textContent === label;
        }, { owner, label });
    };
    const node = async (skill, burst = 0) => Object.values((await record()).nodes)
        .find(node => node.action.skill === skill && node.action.burstLevel === burst);
    const submit = async (skill, target, nextActor) => {
        const previous = await position.getAttribute('data-owner');
        await selected(skill).check();
        if (target) await page.getByRole('checkbox', { name: target, exact: true }).check();
        await button('행동 제출').click();
        await page.waitForFunction(previous => document.querySelector('[data-testid="playback-position"]')?.dataset.owner !== previous, previous);
        if (nextActor) await page.locator('.action-panel h3').filter({ hasText: new RegExp('^' + nextActor + ' ?') }).waitFor();
    };
    await boundary('root');
    const originalSettings = (await record()).settings;
    await button('이번 행동만 자동 선택').click();
    await page.locator('.kifu-action').first().waitFor();
    const opening = await node('opening');
    await boundary(opening.id);
    assert.deepEqual((await record()).settings, originalSettings);
    assert.equal(opening.action.selectedBy, 'auto');
    assert.equal(await selected('opening').isDisabled(), true);
    await submit('jab', 'b', 'b');
    const jab = await node('jab');
    await boundary(jab.id);
    const expandedTimeline = page.locator('[data-timeline-owner] button[aria-expanded="true"]');
    const timelineNode = id => page.locator(`[data-timeline-owner="${id}"]`);
    assert.equal(await expandedTimeline.count(), 1);
    assert.equal(await timelineNode(jab.id).locator('button[aria-expanded="true"]').count(), 1);
    const opened = await record();
    const jabEvents = [...opened.nodes[jab.id].frames, ...opened.transitions[jab.id].frames].flatMap(frame => frame.events);
    assert.equal(await timelineNode(jab.id).locator('.event-row').count(), jabEvents.length);
    for (const label of ['턴 정산', /counter/, /echo/, /jab/]) {
        await page.keyboard.press('ArrowLeft');
        assert.match(await position.textContent(), typeof label === 'string' ? new RegExp(label) : label);
        assert.equal(await row('jab').getAttribute('data-highlight'), 'true');
        assert(await timelineNode(jab.id).locator('[data-future="true"]').count() > 0);
        assert(await timelineNode(jab.id).locator('[data-current-observation="true"]').count() > 0);
    }
    await page.keyboard.press('ArrowLeft');
    await boundary(opening.id);
    await timelineNode(jab.id).locator('.timeline-node-toggle').click();
    await boundary(jab.id);
    const fromTimeline = await position.getAttribute('data-index');
    await row('jab').locator('.kifu-action').click();
    assert.equal(await position.getAttribute('data-index'), fromTimeline);
    await timelineNode(opening.id).locator('.timeline-node-toggle').click();
    await boundary(opening.id);
    await selected('jab').waitFor();
    await page.keyboard.press('ArrowRight');
    assert.match(await position.textContent(), /jab/);
    await page.keyboard.press('ArrowLeft');
    await boundary(opening.id);
    await submit('jab', 'b', 'b');
    await boundary(jab.id);
    assert.equal(Object.keys((await record()).nodes).length, 2);
    await submit('finish', 'a');
    await page.getByText('red 승리', { exact: true }).waitFor();
    const main = await record();
    const mainEnd = main.live.parent;
    await button('초기 상태').click();
    await boundary('root');
    await submit('heal', 'a', 'b');
    const heal = await node('heal');
    await boundary(heal.id);
    assert.equal(await timelineNode(jab.id).count(), 0);
    await submit('wait', undefined, 'a');
    const wait = await node('wait');
    await boundary(wait.id);
    await submit('opening', undefined, 'a');
    await submit('jab · 버스트 1 · AP 10', 'b', 'b');
    await submit('finish', 'a');
    await page.getByText('red 승리', { exact: true }).waitFor();
    const finished = JSON.parse(await readDownload(page, '전체 기보 저장'));
    assert.equal(finished.termination, 'victory');
    assert.deepEqual(finished.nodes[mainEnd], main.nodes[mainEnd]);
    assert.notEqual(finished.live.parent, mainEnd);
    await page.locator(`[data-node-id="${jab.id}"] .kifu-action`).click();
    await boundary(jab.id);
    await row('heal').locator('.kifu-action').click();
    await boundary(heal.id);
    await row('heal').getByRole('button', { name: '메인라인 승격' }).click();
    assert.equal(await row('heal').getAttribute('data-main'), 'true');
    const plan = await readDownload(page, '선택 경로 DSL');
    const exportedBattle = await native.request({ op: 'batch', documents: [{ file: 'export.battle', source: plan }] });
    assert.equal(exportedBattle.ok, true, JSON.stringify(exportedBattle));
    assert.equal(exportedBattle.data.outcome.team, 'red');
    const beforePlayback = await record();
    await button('초기 상태').click();
    await boundary('root');
    await button('즉시 진행').click();
    await page.getByText('red 승리', { exact: true }).waitFor();
    assert.deepEqual(await record(), beforePlayback);
    await button('Worker 종료').click();
    await page.reload();
    await page.locator(`[data-node-id="${opening.id}"] .kifu-action`).click();
    await boundary(opening.id);
    await submit('jab', 'c', 'b');
    const unfinished = JSON.parse(await readDownload(page, '전체 기보 저장'));
    assert.equal(unfinished.termination, undefined);
    await button('Worker 종료').click();
    await upload(unfinished);
    await boundary(unfinished.live.parent);
    await button('접두부 고정 탐색').click();
    await page.getByText(/접두부 2개 · 다음 행동자/).waitFor();
    const wrongEngine = { ...unfinished, engine: 'different-build' };
    await upload(wrongEngine);
    await page.getByTestId('runtime-error').getByText(/현재 실행 환경과 다릅니다/).waitFor();
    await verifyObservations(browser, dev.resolvedUrls.local[0], finished);
    await page.locator(`[data-node-id="${opening.id}"] .kifu-action`).click();
    await boundary(opening.id);
    await page.getByLabel('a 행동 선택', { exact: true }).selectOption('manual');
    await button('이 팀 자동 선택').click();
    await page.waitForFunction(owner => document.querySelector('[data-testid="playback-position"]')?.dataset.owner !== owner, opening.id);
    assert.equal((await record()).settings.teams.blue, 'auto');
    assert.equal((await record()).settings.actors.a, 'manual');
    await page.getByLabel('a 행동 선택', { exact: true }).selectOption('');
    assert.match(await page.getByLabel('a 행동 선택', { exact: true }).locator('option:checked').textContent(), /상속 · 자동/);
    await page.getByLabel('팀 blue 행동 선택', { exact: true }).selectOption('manual');
    await page.getByLabel('a 행동 선택', { exact: true }).selectOption('auto');
    await page.getByLabel('a 행동 선택', { exact: true }).selectOption('');
    assert.match(await page.getByLabel('a 행동 선택', { exact: true }).locator('option:checked').textContent(), /상속 · 수동/);
    await page.getByLabel('팀 blue 행동 선택', { exact: true }).selectOption('');
    assert.equal((await record()).settings.teams.blue, undefined);
    await page.locator(`[data-node-id="${opening.id}"] .kifu-action`).click();
    await boundary(opening.id);
    await button('이 캐릭터 자동 선택').click();
    await page.waitForFunction(owner => document.querySelector('[data-testid="playback-position"]')?.dataset.owner !== owner, opening.id);
    assert.equal((await record()).settings.actors.a, 'auto');
    const afterQuick = await record();
    await page.waitForTimeout(400);
    assert.deepEqual((await record()).live, afterQuick.live);
    const quickBranch = await position.getAttribute('data-owner');
    page.once('dialog', dialog => dialog.accept());
    await page.locator(`[data-node-id="${quickBranch}"]`).getByRole('button', { name: '분기 삭제' }).click();
    await boundary(opening.id);
    assert.equal(await timelineNode(quickBranch).count(), 0);
    assert.equal(await expandedTimeline.count(), 1);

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
    await builder.getByLabel('팀 blue 행동 선택', { exact: true }).selectOption('auto');
    await builder.getByLabel('fighter-1 행동 선택', { exact: true }).selectOption('manual');
    await decision(builder);
    assert.match(await builder.locator('.action-panel h3').textContent(), /fighter-1.*수동/);
    await builder.getByLabel('fighter-1 행동 선택', { exact: true }).selectOption('');
    await builder.getByLabel('재생 속도').selectOption('4');
    await button('연속 재생', builder).click();
    await builder.waitForFunction(() => Object.keys(JSON.parse(sessionStorage.getItem('battlelab.kifu.v1')).nodes).length >= 1);
    await button('일시정지', builder).click();
    await builder.locator('.kifu-action').first().click();
    await builder.waitForFunction(() => {
        const position = document.querySelector('[data-testid="playback-position"]');
        return position?.textContent === '행동 직전' && Number(position.dataset.index) >= 0;
    });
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
        const openingOption = first.decision.presentation.find(row => row.skillId === 'opening');
        const jabBurst = first.decision.presentation.find(row => row.skillId === 'jab' && row.burstLevel === 1);
        const jabOption = first.decision.presentation.find(row => row.skillId === 'jab' && row.burstLevel === 0);
        const rank = rows => chooseAutomatic({ ...first.decision, presentation: rows }, first.state)?.skillId;
        const bothExtra = rank([openingOption, { ...jabBurst, extraTurn: true }]);
        const healingExtra = rank([{ ...openingOption, pureHeal: true }, jabBurst]);
        const invalid = rank([{ ...openingOption, recommendedTargets: ['b'] }, jabBurst]);
        const slot = rank([jabOption, { ...openingOption, extraTurn: false }]);
        const tied = rank([jabOption, { ...openingOption, slot: 1, extraTurn: false }]);
        client.terminate();
        return { one, two, third, injured, bothExtra, healingExtra, invalid, slot, tied, draws: before.state.drawCount };
    }, tactical);
    assert.equal(policy.one.skillId, 'opening');
    assert.deepEqual(policy.two, { skillId: 'jab', burstLevel: 1, targets: ['b'] });
    assert.deepEqual(policy.third, { skillId: 'jab', burstLevel: 0, targets: ['b'] });
    assert.deepEqual(policy.injured, { skillId: 'heal', burstLevel: 0, targets: ['a'] });
    assert.equal(policy.draws, '0');
    assert.deepEqual([policy.bothExtra, policy.healingExtra, policy.invalid], ['jab', 'jab', 'jab']);
    assert.deepEqual([policy.slot, policy.tied], ['opening', 'opening']);
    assert.deepEqual(pageErrors, []);
    console.log('Chromium 기보 검증 통과 · 4대4, 수동과 자동, 원자적 상태, 분기 복원, 저장, DSL, 접두부 탐색');
} finally {
    native.close();
    await browser.close();
    await production.close();
    await dev.close();
}
