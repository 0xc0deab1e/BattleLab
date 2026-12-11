import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { createServer, preview } from 'vite';
import { fullActionChoices, tactical } from './kifu-fixture.mjs';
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
// Older hydrated frames can omit an empty projection field. Keep every
// populated value, action, event and branch checksum in the comparison.
const observed = value => JSON.parse(JSON.stringify(value, (key, entry) =>
    key === 'combatTags' && Array.isArray(entry) && entry.length === 0 ? undefined : entry));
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
const layout = at => at.evaluate(() => Object.fromEntries([
    '.teams', '.unit', '.action-panel .kifu-controls', '.action-panel .kifu-controls button',
    '.action-panel .kifu-controls select', '.skill-options', '.target-options', '.action-panel > button',
    '.chain-options', '.action-summary', '.kifu-panel .panel-head'
].map(selector => [selector, [...document.querySelectorAll(selector)].map(node => {
    const { x, y, width, height } = node.getBoundingClientRect();
    return [x + scrollX, y + scrollY, width, height].map(Math.round);
})])));
const decision = async (at = page) => {
    await button('즉시 진행', at).click();
    await at.locator('.skill-options input:enabled').first().waitFor();
};

async function checkLargeLibraryWorkspace() {
    const at = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
    try {
        const index = await (await at.request.get(new URL('library/index.json', url).href)).json();
        const { maxDocuments } = JSON.parse(await readFile(new URL('../../contracts/dsl-limits.json', import.meta.url), 'utf8'));
        const entries = new Map(index.packs.flatMap(pack => pack.entries.map(entry => [`${pack.id}/${entry.id}`, entry])));
        const roots = new Set();
        const add = ref => {
            if (roots.has(ref)) return;
            roots.add(ref);
            for (const dependency of entries.get(ref).dependencies) add(dependency);
        };
        add('outerplane/demiurge-astei');
        add('outerplane/demiurge-drakhan');
        // The global catalog is larger than a single execution document set.
        // Exercise the upper boundary, preserving the mandatory dependency closure.
        for (const [ref, entry] of entries) {
            if (roots.size >= maxDocuments - 2) break;
            if (!entry.dependencies.length) add(ref);
        }
        const selectedRoots = [...roots];
        assert.equal(selectedRoots.length, maxDocuments - 2);
        await at.addInitScript(({ roots }) => {
            const key = 'battlelab.builder.v1';
            if (sessionStorage.getItem(key)) return;
            sessionStorage.setItem('battlelab.workspace.v1', JSON.stringify({
                version: 1, fixture: '', documents: [{ file: 'scenario.battle', source: '' }],
                active: 0, theme: 'dark', last: null, branches: []
            }));
            const fighter = (id, team, definition) => ({ id, team, definition,
                stats: {}, element: '', levels: {}, equipment: [], immunity: [], restrictions: [] });
            sessionStorage.setItem(key, JSON.stringify({
                version: 1, seed: '42', limit: '250', teams: ['blue', 'red'], actions: [], libraryRoots: roots,
                participants: [fighter('astei', 'blue', 'demiurge-astei'), fighter('drakhan', 'red', 'demiurge-drakhan')]
            }));
        }, { roots: selectedRoots });
        await at.goto(url);
        await button('시나리오 빌더', at).click();
        await button('콘텐츠 검증', at).click();
        await button('편성 검증', at).click();
        await at.getByText(/검증 완료 · 2개 객체/).waitFor();
        await button('전투 시작', at).click();
        await at.getByTestId('unit-astei').waitFor();
        await decision(at);
        const saved = JSON.parse(await readDownload(at, '전체 기보 저장'));
        assert.equal(saved.documents.length, selectedRoots.length + 1);
        assert.equal(saved.library.entries.length, selectedRoots.length);
        const source = saved.documents.at(-1).source;
        assert.match(source, /\(fighter astei demiurge-astei blue\)/);
        assert.match(source, /\(fighter drakhan demiurge-drakhan red\)/);
        await button('Worker 종료', at).click();
        await upload(saved, at);
        await at.locator('#status').filter({ hasText: /^실행 가능$/ }).waitFor();
        await at.getByTestId('playback-position').filter({ hasText: /^행동 직전$/ }).waitFor();
        assert.equal(await at.getByTestId('runtime-error').count(), 0);
        await at.reload();
        await button('전투 시뮬레이터', at).click();
        await at.getByTestId('unit-drakhan').waitFor();
        assert.deepEqual((await record(at)).documents, saved.documents);

        await button('시나리오 빌더', at).click();
        await button('콘텐츠 검증', at).click();
        at.once('dialog', dialog => dialog.accept());
        await button('DSL 편집기로 열기', at).click();
        await at.getByRole('textbox', { name: 'DSL 원문' }).waitFor();
        const documentsInWorkspace = () => at.evaluate(() =>
            JSON.parse(sessionStorage.getItem('battlelab.workspace.v1')).documents.length);
        assert.equal(await documentsInWorkspace(), saved.documents.length);
        await at.reload();
        await button('전투 시뮬레이터', at).click();
        await button('고급 DSL 편집', at).click();
        assert.match(await at.getByRole('textbox', { name: 'DSL 원문' }).textContent(), /demiurge-drakhan/);
        assert.equal(await documentsInWorkspace(), saved.documents.length);
        console.log(`Chromium loaded ${selectedRoots.length} registered definitions and prepared a ${saved.documents.length}-document battle`);
    } finally { await at.close(); }
}

async function checkFullActionChoices() {
    const at = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
    try {
        await at.goto(url);
        await button('전투 시뮬레이터', at).click();
        await button('고급 DSL 편집', at).click();
        await at.getByRole('textbox', { name: 'DSL 원문' }).fill(fullActionChoices);
        await button('전투 준비', at).click();
        await at.getByTestId('unit-actor').waitFor();
        await decision(at);
        const rows = at.locator('.skill-options > .skill-grid > .skill-grid-row');
        assert.deepEqual(await rows.locator('.skill-slot').allTextContents(), ['S1', 'S2', 'S3']);
        assert.deepEqual(await rows.evaluateAll(list => list.map(row => [...row.querySelectorAll('strong')].slice(1).map(cell => cell.textContent))),
            Array.from({ length: 3 }, () => ['B1', 'B2', 'B3']));
        assert.equal(await rows.getByRole('radio').count(), 12);
        assert(await button('체인 공격', at).isDisabled());
        await at.getByRole('group', { name: '체인 공격' }).getByText('미구현').waitFor();
        const cost = at.getByRole('radio', { name: /Lengthy.*버스트 2/ });
        const locked = at.getByRole('radio', { name: /Lengthy.*버스트 3/ });
        assert(await cost.isDisabled());
        assert.match(await cost.getAttribute('aria-description'), /AP 80.*AP 부족/);
        assert(await locked.isDisabled());
        assert.match(await locked.getAttribute('aria-description'), /AP 100.*초월 조건 미충족/);
        const noInternalScroll = async selector => {
            assert(await at.locator(selector).evaluate(panel => {
                const box = panel.getBoundingClientRect();
                return panel.scrollHeight <= panel.clientHeight + 1 && panel.scrollWidth <= panel.clientWidth + 1 &&
                    [...panel.querySelectorAll('input')].every(input => {
                        const rect = input.getBoundingClientRect();
                        return rect.top >= box.top && rect.bottom <= box.bottom && rect.left >= box.left && rect.right <= box.right;
                    });
            }), selector + ' must show every option without internal scrolling');
        };
        for (const width of [1440, 430]) {
            await at.setViewportSize({ width, height: 1000 });
            const wide = at.getByRole('radio', { name: /Lengthy.*버스트 1/ });
            await wide.check();
            const before = await layout(at);
            await noInternalScroll('.skill-options > .skill-grid');
            await noInternalScroll('.target-grid');
            const targets = at.locator('.target-grid').getByRole('checkbox');
            assert.equal(await targets.count(), 8);
            for (const target of await targets.all()) await target.check();
            assert.equal(await at.locator('.target-grid input:checked').count(), 8);
            assert.deepEqual(await layout(at), before);
            await at.getByRole('radio', { name: 'aimed', exact: true }).check();
            assert.equal(await targets.count(), 4);
            assert.deepEqual(await layout(at), before);
            await at.getByRole('radio', { name: 'rest', exact: true }).check();
            assert.equal(await targets.count(), 0);
            assert.deepEqual(await layout(at), before);
        }
        const beforeSubmit = await layout(at);
        await button('행동 제출', at).click();
        await at.locator('.kifu-action').getByText('rest', { exact: false }).waitFor();
        await at.locator('.decision-heading').filter({ hasText: /^ally-1/ }).waitFor();
        assert(await cost.isEnabled());
        assert(await locked.isEnabled());
        assert.deepEqual(await layout(at), beforeSubmit, 'AP and unlock changes must keep the controls in place');
    } finally { await at.close(); }
}

async function manualLibraryFixture(id, firstAction) {
    const index = await (await fetch(new URL('library/index.json', url))).json();
    const pack = index.packs.find(row => row.id === 'outerplane');
    const scenario = pack.scenarios.find(row => row.id === id);
    const entries = new Map(index.packs.flatMap(pack => pack.entries.map(entry => [`${pack.id}/${entry.id}`, { pack, entry }])));
    const sources = new Set();
    const add = ref => {
        const { pack, entry } = entries.get(ref);
        const path = `${pack.id}/${entry.file}`;
        if (sources.has(path)) return;
        sources.add(path);
        for (const dependency of entry.dependencies) add(dependency);
    };
    scenario.definitions.forEach(add);
    const read = path => readFile(new URL(`../../content/packs/${path}`, import.meta.url), 'utf8');
    const fixture = await read(`${pack.id}/${scenario.file}`);
    const boundary = fixture.indexOf(firstAction);
    assert(boundary >= 0, 'Manual recording fixture must retain its scenario before the first planned action');
    return [...await Promise.all([...sources].map(read)), fixture.slice(0, boundary) + ')'].join('\n');
}

async function checkAsteiRecording() {
    const at = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
    try {
        const source = await manualLibraryFixture('astei-martyrdom', ' (act enemy');
        await at.goto(url);
        await button('전투 시뮬레이터', at).click();
        await button('고급 DSL 편집', at).click();
        await at.getByRole('textbox', { name: 'DSL 원문' }).fill(source);
        await button('전투 준비', at).click();
        await at.getByTestId('unit-astei').waitFor();
        await decision(at);
        await at.getByRole('radio', { name: 'strike', exact: true }).check();
        await at.getByRole('checkbox', { name: 'astei', exact: true }).check();
        await button('행동 제출', at).click();
        await at.locator('.decision-heading').filter({ hasText: /^astei/ }).waitFor();
        assert.equal(await at.getByRole('radio', { name: '땅에는 인간이', exact: true }).count(), 0);
        const parent = (await record(at)).live.parent;
        const parentFrame = (await record(at)).transitions[parent].frames.at(-1);
        assert.equal(parentFrame.state.units.find(unit => unit.id === 'astei').deathCount, '1');
        assert(parentFrame.state.units.find(unit => unit.id === 'astei').statuses.some(status => status.id === 'demiurge-astei-martyrdom'));

        await at.getByRole('radio', { name: '만물에게 안식을', exact: true }).check();
        await button('행동 제출', at).click();
        await at.getByText('red 승리', { exact: true }).waitFor();
        const failed = await record(at);
        const failedNode = failed.nodes[failed.live.parent];
        const failedFrames = [...failedNode.frames, ...(failed.transitions[failedNode.id]?.frames ?? [])];
        assert.equal(failedFrames.at(-1).state.units.find(unit => unit.id === 'astei').deathCount, '2');
        assert(failedFrames.flatMap(frame => frame.events).some(event => event.kind === 'defeated' && event.data.cause === 'martyrdom-expired'));

        await at.locator(`[data-node-id="${parent}"] .kifu-action`).click();
        await at.getByRole('radio', { name: '하늘에는 신이', exact: true }).check();
        await at.getByRole('checkbox', { name: 'enemy', exact: true }).check();
        await button('행동 제출', at).click();
        await at.getByText('blue 승리', { exact: true }).waitFor();
        const complete = JSON.parse(await readDownload(at, '전체 기보 저장'));
        assert.deepEqual(complete.nodes[failedNode.id], failedNode);
        await button('Worker 종료', at).click();
        await upload(complete, at);
        await at.getByText('blue 승리', { exact: true }).waitFor();
        await button('Worker 종료', at).click();
        await upload({ ...complete, live: failed.live, termination: failed.termination }, at);
        await at.waitForFunction(parent => {
            const saved = JSON.parse(sessionStorage.getItem('battlelab.kifu.v1'));
            return saved?.live.parent === parent;
        }, failedNode.id);
        await at.locator(`[data-node-id="${failedNode.id}"] .kifu-action`).click();
        await at.getByText('red 승리', { exact: true }).waitFor();
        const restored = await record(at);
        assert.deepEqual(observed(restored.nodes), observed(complete.nodes));
        const observedTransitions = tree => Object.entries(tree.transitions).filter(([, transition]) => transition.advances > 0);
        assert.deepEqual(observed(observedTransitions(restored)), observed(observedTransitions(complete)));
    } finally { await at.close(); }
}

async function checkDrakhanRecording() {
    const at = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
    try {
        const source = await manualLibraryFixture('drakhan-extinction', ' (act attacker');
        await at.goto(url);
        await button('전투 시뮬레이터', at).click();
        await button('고급 DSL 편집', at).click();
        await at.getByRole('textbox', { name: 'DSL 원문' }).fill(source);
        await button('전투 준비', at).click();
        await at.getByTestId('unit-drakhan').waitFor();
        await decision(at);
        await at.getByRole('radio', { name: 'barrage', exact: true }).check();
        await button('행동 제출', at).click();
        await at.locator('.decision-heading').filter({ hasText: /^drakhan/ }).waitFor();
        const first = await record(at);
        const parent = first.live.parent;
        const afterArea = first.transitions[parent].frames.at(-1).state;
        assert.equal(afterArea.units.find(unit => unit.id === 'ward').hp, 954);
        assert.equal(afterArea.units.find(unit => unit.id === 'drakhan').hp, 9312);
        assert.equal(afterArea.units.find(unit => unit.id === 'drakhan').statuses.find(status =>
            status.id === 'demiurge-drakhan-growth-penetration').stacks, 1);
        assert(first.nodes[parent].frames.flatMap(frame => frame.events).some(event => event.kind === 'damage_shared' && event.data.shared === 24));
        const submitBurst = async (tier, cost) => {
            await at.getByRole('radio', { name: `정복자의 송곳니 · 버스트 ${tier} · AP ${cost}`, exact: true }).check();
            await at.getByRole('checkbox', { name: 'astei', exact: true }).check();
            await button('행동 제출', at).click();
            await at.getByTestId('playback-position').filter({ hasText: /^안전 한도 도달$/ }).waitFor();
            return record(at);
        };
        const blocked = await submitBurst(2, 120);
        const extinct = blocked.nodes[blocked.live.parent];
        assert(extinct.frames.flatMap(frame => frame.events).some(event => event.kind === 'revival_attempt_blocked'));
        assert.equal(extinct.frames.at(-1).state.units.find(unit => unit.id === 'astei').revivalProhibited, true);
        await at.locator(`[data-node-id="${parent}"] .kifu-action`).click();
        const revived = await submitBurst(1, 80);
        assert(revived.nodes[revived.live.parent].frames.flatMap(frame => frame.events).some(event => event.kind === 'revived'));
        assert.equal(revived.nodes[revived.live.parent].frames.at(-1).state.units.find(unit => unit.id === 'astei').hp, 200);
        const saved = JSON.parse(await readDownload(at, '전체 기보 저장'));
        for (const cursor of [blocked.live, revived.live]) {
            await button('Worker 종료', at).click();
            await upload({ ...saved, live: cursor }, at);
            await at.waitForFunction(owner => {
                const session = JSON.parse(sessionStorage.getItem('battlelab.kifu.v1'));
                const output = document.querySelector('[data-testid="playback-position"]');
                return session?.live.parent === owner && output?.dataset.owner === owner && Number(output.dataset.index) >= 0;
            }, cursor.parent);
            assert.equal(await at.getByTestId('runtime-error').count(), 0);
            const restored = await record(at);
            assert.deepEqual(observed(restored.nodes), observed(saved.nodes));
            assert.deepEqual(observed(restored.transitions[parent]), observed(saved.transitions[parent]));
        }
    } finally { await at.close(); }
}

try {
    await checkLargeLibraryWorkspace();
    await checkDrakhanRecording();
    await checkAsteiRecording();
    await checkFullActionChoices();
    await page.goto(url);
    await button('전투 시뮬레이터').click();
    assert.equal(await page.getByRole('textbox', { name: 'DSL 원문' }).count(), 0);
    await button('고급 DSL 편집').click();
    const editor = page.getByRole('textbox', { name: 'DSL 원문' });
    await editor.fill('(scenario');
    await button('DSL 검증').click();
    await page.getByTestId('runtime-error').waitFor();
    await page.getByTestId('failure-toast').filter({ hasText: /DSL 구문 오류/ }).waitFor();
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
    const baselineLayout = await layout(page);
    await selected('jab').check();
    assert.deepEqual(await layout(page), baselineLayout, 'Choosing a targeted skill must keep the same layout');
    await button('추가 스킬 1').click();
    await selected('survey').check();
    await page.getByRole('checkbox', { name: 'b', exact: true }).check();
    await page.getByRole('checkbox', { name: 'c', exact: true }).check();
    assert.deepEqual(await layout(page), baselineLayout, 'Selecting ordered multiple targets must keep the same layout');
    await selected('opening').check();
    const originalSettings = (await record()).settings;
    await button('이번 행동만 자동 선택').click();
    await page.locator('.kifu-action').first().waitFor();
    const opening = await node('opening');
    await boundary(opening.id);
    assert.deepEqual(await layout(page), baselineLayout, 'The status and added turn must keep the same layout');
    assert((await record()).nodes[opening.id].frames.flatMap(frame => frame.events).some(event => event.kind === 'status_applied'));
    assert.deepEqual((await record()).settings, originalSettings);
    assert.equal(opening.action.selectedBy, 'auto');
    assert.equal(await selected('opening').isDisabled(), true);
    await submit('jab', 'b', 'b');
    const jab = await node('jab');
    await boundary(jab.id);
    assert.deepEqual(await layout(page), baselineLayout, 'Actor, skills and summaries can change without moving controls');
    await page.setViewportSize({ width: 430, height: 850 });
    const narrowLayout = await layout(page);
    await button('←').click();
    assert.deepEqual(await layout(page), narrowLayout, 'Intermediate observations keep a stable narrow layout');
    await button('→').click();
    await boundary(jab.id);
    await page.setViewportSize({ width: 1440, height: 1000 });
    const expandedTimeline = page.locator('[data-timeline-owner] button[aria-expanded="true"]');
    const timelineNode = id => page.locator(`[data-timeline-owner="${id}"]`);
    assert.equal(await expandedTimeline.count(), 1);
    assert.equal(await timelineNode(jab.id).locator('button[aria-expanded="true"]').count(), 1);
    const opened = await record();
    const jabEvents = [...opened.nodes[jab.id].frames, ...opened.transitions[jab.id].frames].flatMap(frame => frame.events);
    assert.equal(await timelineNode(jab.id).locator('.event-row').count(), jabEvents.length);
    const jabHeader = timelineNode(jab.id).locator('.timeline-node-toggle');
    const jabBoundary = await position.getAttribute('data-index');
    await jabHeader.click();
    assert.equal(await expandedTimeline.count(), 0);
    assert.equal(await position.getAttribute('data-index'), jabBoundary);
    await page.keyboard.press('ArrowLeft');
    assert.equal(await expandedTimeline.count(), 0);
    assert.deepEqual(await layout(page), baselineLayout, 'Intermediate observations keep the controls in place');
    await page.keyboard.press('ArrowRight');
    assert.equal(await position.getAttribute('data-index'), jabBoundary);
    await jabHeader.click();
    assert.equal(await expandedTimeline.count(), 1);
    const positionsBeforeFilter = await record();
    await page.getByLabel('타임라인 높이').selectOption('auto');
    assert.equal(await timelineNode(jab.id).getByTestId('timeline').evaluate(node => getComputedStyle(node).overflowY), 'visible');
    const allEventIds = await timelineNode(jab.id).locator('.event-row code').allTextContents();
    await page.getByLabel('상세 진단 사건').uncheck();
    const filteredIds = await timelineNode(jab.id).locator('.event-row code').allTextContents();
    assert(filteredIds.length < allEventIds.length);
    assert.deepEqual(filteredIds, allEventIds.filter(id => filteredIds.includes(id)));
    assert.deepEqual(await record(), positionsBeforeFilter);
    assert.equal(await position.getAttribute('data-index'), jabBoundary);
    await page.getByLabel('상세 진단 사건').check();
    await jabHeader.focus();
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
    assert.deepEqual(await layout(page), baselineLayout, 'Victory must retain the battle layout');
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
    assert.deepEqual(await layout(page), baselineLayout, 'Replaying a completed path must keep the layout');
    assert.deepEqual(await record(), beforePlayback);
    await button('Worker 종료').click();
    await page.getByLabel('상세 진단 사건').uncheck();
    await page.reload();
    await button('전투 시뮬레이터').click();
    assert.equal(await page.getByLabel('타임라인 높이').inputValue(), 'auto');
    assert.equal(await page.getByLabel('상세 진단 사건').isChecked(), false);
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
    await page.getByTestId('failure-toast').filter({ hasText: /기보 엔진 버전 불일치/ }).waitFor();
    await button('현재 엔진에서 기록 재실행').waitFor();
    await button('초기 편성으로 새 전투').waitFor();
    assert.deepEqual(JSON.parse(await readDownload(page, '이전 기보 저장')), wrongEngine);
    assert.equal((await record()).engine, unfinished.engine);
    const incompatibilityToast = page.getByTestId('failure-toast').filter({ hasText: /기보 엔진 버전 불일치/ });
    await incompatibilityToast.getByRole('button', { name: '알림 닫기' }).click();
    assert.equal(await incompatibilityToast.count(), 0);
    await page.getByText(/엔진 버전이 달라 이전 기보를 정확히 복원할 수 없습니다/).waitFor();
    const importPage = await browser.newPage();
    try {
        await importPage.goto(url);
        await button('전투 시뮬레이터', importPage).click();
        await upload(wrongEngine, importPage);
        await button('현재 엔진에서 기록 재실행', importPage).click();
        await importPage.waitForFunction(() => {
            const stored = JSON.parse(sessionStorage.getItem('battlelab.kifu.v1'));
            return stored?.engine && stored.engine !== 'different-build' && Object.keys(stored.nodes).length === 2;
        });
        assert.deepEqual(JSON.parse(await readDownload(importPage, '이전 기보 저장')), wrongEngine);
    } finally { await importPage.close(); }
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
    await button('도감에서 추가', builder).click();
    await builder.getByText('콘텐츠 라이브러리', { exact: true }).click();
    const search = builder.getByLabel('캐릭터 검색');
    await search.fill('mystic-sage-ame');
    const ameEntry = builder.locator('.library-entry').filter({ hasText: 'mystic-sage-ame' });
    await ameEntry.getByText('Partial', { exact: true }).waitFor();
    assert.equal(await ameEntry.locator('details').filter({ hasText: '출처 및 구현 범위' }).getAttribute('open'), null);
    const add = count => builder.waitForFunction(count => JSON.parse(sessionStorage.getItem('battlelab.builder.v1')).participants.length === count, count);
    await button('라이브러리 참가 추가', builder).click(); await add(1);
    await builder.getByLabel('속도', { exact: false }).first().fill('210');
    const growth = builder.getByLabel('초월 단계', { exact: true }).first();
    assert.equal(await growth.inputValue(), '3');
    await growth.selectOption('5');
    await builder.getByLabel('초기 AP', { exact: false }).first().fill('160');
    for (const count of [2, 3, 4]) { await button('객체 복제', builder).click(); await add(count); }
    assert(await button('객체 복제', builder).isDisabled());
    await button('도감에서 추가', builder).click();
    await builder.getByRole('dialog', { name: '콘텐츠 도감' }).getByLabel('추가할 진영').selectOption('1');
    await search.fill('demiurge-luna');
    await button('라이브러리 참가 추가', builder).click(); await add(5);
    for (const count of [6, 7, 8]) { await button('객체 복제', builder).click(); await add(count); }
    await builder.getByText('일괄 실행용 행동 계획 0개', { exact: true }).click();
    const regular = ['편성 검증', '전투 시작', 'DSL 내보내기'].map(name => button(name, builder));
    assert.deepEqual(await Promise.all(regular.map(control => control.isEnabled())), [true, true, true]);
    await button('행동 추가', builder).click();
    const whileIncomplete = await Promise.all(regular.map(control => control.isEnabled()));
    await builder.getByRole('button', { name: '행동 1 제거' }).click();
    assert.deepEqual(await Promise.all(regular.map(control => control.isEnabled())), [true, true, true]);
    assert.deepEqual(whileIncomplete, [true, true, true], 'An incomplete batch action must not disable lineup controls');
    const lastSpeed = builder.getByLabel('속도', { exact: false }).first();
    await lastSpeed.fill('0');
    await builder.getByText(/fighter-8의 속도에 양수/).waitFor();
    assert(await button('전투 시작', builder).isDisabled());
    await lastSpeed.fill('');
    await button('편성 검증', builder).click();
    await builder.getByText(/검증 완료 · 8개 객체/).waitFor();
    await button('행동 추가', builder).click();
    await builder.getByText(/검증 완료 · 8개 객체/).waitFor();
    assert(await button('계획 일괄 실행', builder).isDisabled());
    await builder.getByRole('button', { name: '행동 1 제거' }).click();
    assert(await button('전투 시작', builder).isEnabled());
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
    await invalidDraft.getByText(/초안을 열었습니다. 참가자/).waitFor();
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
