import assert from 'node:assert/strict';
import { readFile, readdir } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { createServer, preview } from 'vite';

const root = fileURLToPath(new URL('../', import.meta.url));
let browser;
let dev;
let production;
try {
    browser = await chromium.launch();
    production = await preview({ root, preview: { host: '127.0.0.1', port: 0 } });
    const page = await browser.newPage({ viewport: { width: 1440, height: 1100 } });
    const pageErrors = [];
    page.on('pageerror', error => pageErrors.push(error.message));
    let wasmRequests = 0;
    page.on('request', request => {
        if (request.url().includes('/wasm/_framework/')) wasmRequests++;
    });
    const url = production.resolvedUrls.local[0];
    await page.goto(url);
    const fixtures = page.getByLabel('DSL 예제');
    await fixtures.locator('option').last().waitFor({ state: 'attached' });
    await page.waitForFunction(() => document.querySelector('#fixture').options.length === 8
        && document.querySelector('#fixture').value === 'basic-battle.battle');
    assert.equal(wasmRequests, 0);

    const editor = page.getByRole('textbox', { name: 'DSL 원문' });
    const button = name => page.getByRole('button', { name, exact: true });
    const selectSkill = name => page.getByRole('radio', { name, exact: true }).check();
    const decision = async () => {
        await button('다음 결정').click();
        await page.locator('fieldset.skill-options input').first().waitFor();
    };
    const action = async (skill, target) => {
        await selectSkill(skill);
        if (target) await page.getByRole('checkbox', { name: target, exact: true }).check();
        await button('행동 제출').click();
    };

    await fixtures.selectOption('relay.battle');
    await page.getByRole('button', { name: 'content/relay.battle', exact: true }).click();
    const cases = await (await page.request.get(new URL('fixtures.json', url).href)).json();
    const content = cases['relay.battle'].find(doc => doc.file === 'content/relay.battle').source;
    await editor.fill('(status');
    await button('DSL 검증').click();
    const diagnostic = page.getByTestId('runtime-error');
    await diagnostic.waitFor();
    assert.match(await diagnostic.textContent(), /content\/relay\.battle:\d+:\d+/);
    await button('오류 위치 열기').click();
    assert.equal(await editor.evaluate(element => document.activeElement === element), true);
    await editor.fill(content);
    await button('DSL 검증').click();
    await page.getByText(/검증 완료 · 8개 객체/).waitFor();

    const batchStart = Date.now();
    await button('일괄 실행').click();
    await page.getByText('턴 한도 도달', { exact: true }).waitFor();
    const renderedBatchMs = Date.now() - batchStart;
    assert(wasmRequests > 0);
    assert.equal(await page.getByRole('complementary', { name: '사건 이력' }).locator('.panel-head').textContent(), '전투 타임라인141건');
    await page.getByLabel('사건 분류').selectOption('피해·회복');
    await page.locator('.event-row[data-kind="damage_resolved"]').first().click();
    await page.getByText('실제 HP 감소', { exact: true }).waitFor();

    await button('전투 준비').click();
    await button('다음 결정').waitFor();
    await page.getByRole('button', { name: 'scenarios/relay.battle', exact: true }).click();
    await editor.fill('(invalid edited after preparation)');
    await page.getByText('현재 전투는 시작 시점의 DSL을 사용합니다.').waitFor();
    await decision();
    await selectSkill('focus');
    assert.equal(await button('행동 제출').isDisabled(), true);
    await action('focus', 'c');
    await decision();
    await action('blitz', 'z');
    await decision();
    await button('결정 고정').click();
    await selectSkill('reset');
    await button('분기 실행').click();
    await page.getByTestId('branch-1-unit-c').waitFor();
    await selectSkill('hold');
    await button('분기 실행').click();
    await page.getByTestId('branch-2-unit-c').waitFor();
    assert.doesNotMatch(await page.getByTestId('branch-1-unit-c').textContent(), /blitz 1턴/);
    assert.match(await page.getByTestId('branch-2-unit-c').textContent(), /blitz 1턴/);
    if (process.env.BATTLELAB_UI_SCREENSHOT) await page.screenshot({ path: process.env.BATTLELAB_UI_SCREENSHOT, fullPage: true });

    await button('분기 1 이름 변경').click();
    await page.getByLabel('분기 이름').fill('쿨타임 초기화');
    await page.getByRole('button', { name: '저장', exact: true }).click();
    const table = page.getByRole('table');
    await table.getByText('쿨타임 초기화', { exact: true }).waitFor();
    await table.getByRole('button', { name: '이 분기에서 계속' }).first().click();
    await decision();
    await action('barrage');
    await decision();
    await action('mend', 'd');
    await button('다음 결정').click();
    await page.getByText('턴 한도 도달', { exact: true }).waitFor();
    assert.match(await page.getByRole('complementary', { name: '사건 이력' }).locator('.panel-head').textContent(), /141건/);
    await page.getByLabel('사건 분류').selectOption('턴·행동');
    const indices = await page.locator('.event-row > code').allTextContents();
    assert(indices.every((id, i) => i === 0 || Number(id) > Number(indices[i - 1])));

    await button('라이트 테마').click();
    await page.reload();
    await page.getByText('조회용 결과', { exact: true }).waitFor();
    assert.equal(await page.locator('html').evaluate(node => node.classList.contains('dark')), false);
    assert.match(await editor.textContent(), /invalid edited/);
    assert.equal(await table.getByRole('button', { name: '이 분기에서 계속' }).first().isDisabled(), true);
    assert.equal(await button('다음 결정').isDisabled(), true);
    const saved = await page.evaluate(() => JSON.parse(sessionStorage.getItem('battlelab.workspace.v1')));
    assert.equal(saved.branches[0].simulation, undefined);
    assert.equal(saved.last.events.length, 120);
    assert.equal(saved.last.provenance.mode, 'step');
    assert.deepEqual(saved.last.provenance.actions.map(action => action.skill), ['focus','blitz','reset','barrage','mend']);
    assert.equal(saved.last.provenance.documents[0].file, 'scenarios/relay.battle');
    assert.equal(saved.branches[0].origin.group, saved.branches[1].origin.group);
    assert.equal(saved.branches[0].origin.start, saved.branches[1].origin.start);
    assert.equal(saved.branches[0].snapshot.provenance.actions.at(-1).skill, 'reset');
    assert.equal(saved.branches[1].snapshot.provenance.actions.at(-1).skill, 'hold');
    await table.getByText(/공통 결정 3턴/).first().waitFor();
    for (const branch of saved.branches) {
        const from = 1 + Math.max(branch.origin.start, branch.snapshot.eventOffset);
        const to = branch.snapshot.eventOffset + branch.snapshot.events.length;
        if (from <= to) assert(await table.getByText('조회 범위 #' + from + '~#' + to + ' · ' + (to - from + 1) + '건', { exact: true }).count());
    }
    assert.equal(saved.last.eventOffset, 21);
    await page.setViewportSize({ width: 390, height: 850 });
    await button('DSL 문서').click();
    await editor.waitFor();
    assert(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth));
    await page.evaluate(() => sessionStorage.setItem('battlelab.workspace.v1', '{bad'));
    await page.reload();
    await page.getByText(/저장된 작업을 읽을 수 없어/).waitFor();
    await button('DSL 문서').click();
    await button('새 문서').click();
    await button('문서 이름 변경').click();
    await page.getByLabel('새 문서 이름').fill('scratch.battle');
    await button('저장').click();
    await button('scratch.battle').waitFor();
    await button('현재 문서 제거').click();
    assert.equal(await button('scratch.battle').count(), 0);
    await page.locator('.editor-panel input[type=file]').setInputFiles({ name: 'imported.battle', mimeType: 'text/plain', buffer: Buffer.from('; imported') });
    await button('imported.battle').waitFor();
    assert.match(await editor.textContent(), /; imported/);
    const exported = page.waitForEvent('download');
    await button('현재 문서 내보내기').click();
    assert.equal((await exported).suggestedFilename(), 'imported.battle');

    const builderPage = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
    builderPage.setDefaultTimeout(15000);
    await builderPage.goto(url);
    await builderPage.waitForFunction(() => document.querySelector('#fixture').options.length === 8);
    await builderPage.getByLabel('DSL 예제').selectOption('relay.battle');
    const findButton = name => builderPage.getByRole('button', { name, exact: true });
    await findButton('시나리오 빌더').click();
    await builderPage.getByLabel('콘텐츠 파일').setInputFiles({ name: 'builder-status.battle',
        mimeType: 'text/plain', buffer: Buffer.from('(status ui_mark (duration until holder_died))') });
    // Import reads the file asynchronously and updates the shared workspace.
    await builderPage.getByText('builder-status.battle', { exact: true }).waitFor({ state: 'attached' });
    await findButton('콘텐츠 검증').click();
    await builderPage.getByLabel('객체 정의').selectOption('striker');
    await findButton('원본 정의 열기').click();
    assert.equal(await builderPage.getByRole('textbox', { name: 'DSL 원문' }).evaluate(node => document.activeElement === node), true);
    await findButton('시나리오 빌더').click();
    await findButton('참가 객체 추가').click();
    const fill = (label, value) => builderPage.getByLabel(label, { exact: true }).fill(value);
    await fill('속도', '110.00000000000000001');
    await fill('최대 HP', '100');
    await fill('초기 행동 게이지', '123.5');
    await fill('성장 단계', '1');
    await builderPage.getByLabel('blitz 강화', { exact: true }).selectOption('2');
    await builderPage.getByLabel('relay 장비 조건', { exact: true }).check();
    await findButton('객체 복제').click();
    await builderPage.getByLabel('참가 팀').selectOption('red');
    const previewText = await builderPage.getByTestId('generated-dsl').textContent();
    assert.match(previewText, /fighter fighter-1 striker blue/);
    assert.match(previewText, /fighter fighter-2 striker red/);
    assert.match(previewText, /\(levels \(blitz 2\)\).*\(equipment relay\)/);
    assert.match(previewText, /110\.00000000000000001/);
    await findButton('생성 DSL 검증').click();
    await builderPage.getByText(/검증 완료 · 2개 객체/).waitFor();
    await findButton('빌더 전투 준비').click();
    await findButton('다음 결정').click();
    await builderPage.getByRole('radio', { name: 'blitz', exact: true }).check();
    await builderPage.getByRole('checkbox', { name: 'fighter-2', exact: true }).check();
    await findButton('행동 제출').click();
    await builderPage.locator('summary').filter({ hasText: '실행 원본 · 단계별' }).first().waitFor();
    await findButton('다음 결정').waitFor();
    await builderPage.reload();
    await builderPage.getByText('조회용 결과', { exact: true }).waitFor();
    const builderSaved = await builderPage.evaluate(() => ({
        saved: JSON.parse(sessionStorage.getItem('battlelab.workspace.v1')),
        draft: JSON.parse(sessionStorage.getItem('battlelab.builder.v1'))
    }));
    assert.equal(builderSaved.draft.participants.length, 2);
    assert.equal(builderSaved.saved.last.provenance.actions[0].skill, 'blitz');
    assert.match(builderSaved.saved.last.provenance.documents.at(-1).source, /123\.5/);
    await findButton('행동 순서 분석').click();
    await findButton('구성 A 분석').click();
    await builderPage.getByRole('heading', { name: '행동 순서 비교' }).waitFor();
    await findButton('B로 복제').click();
    await fill('B 1 속도', '205');
    await findButton('구성 B 분석').click();
    await builderPage.locator('.analysis-tables tbody tr[data-changed=true]').first().waitFor();
    const firstRow = builderPage.locator('.analysis-tables tbody tr').first();
    assert.match(await firstRow.locator('td').first().textContent(), /^a/);
    assert.match(await firstRow.locator('td').nth(1).textContent(), /^b/);
    await builderPage.close();

    const libraryPage = await browser.newPage({ viewport: { width: 1440, height: 1050 } });
    const fetched = [];
    libraryPage.on('request', request => fetched.push(new URL(request.url()).pathname));
    await libraryPage.goto(url);
    await libraryPage.waitForFunction(() => document.querySelector('#fixture').options.length === 8);
    const libraryButton = name => libraryPage.getByRole('button', { name, exact: true });
    await libraryButton('시나리오 빌더').click();
    assert(!fetched.some(file => file.includes('/library/') || file.endsWith('/dotnet.js')));
    await libraryPage.locator('.library-picker > summary').click();
    const packageSelect = libraryPage.getByLabel('콘텐츠 패키지');
    await packageSelect.selectOption('outerplane');
    await libraryPage.locator('.library-entry').getByText('삼장법사 아메', { exact: true }).waitFor();
    await packageSelect.selectOption('synthetic');
    assert(fetched.some(file => file.endsWith('/library/index.json')));
    assert(!fetched.some(file => file.includes('/library/') && file.endsWith('.battle')));
    const search = libraryPage.getByLabel('캐릭터 검색');
    await search.fill('훈련 마법사');
    const card = libraryPage.locator('.library-entry').filter({ hasText: 'training-caster' });
    await card.getByRole('button', { name: '라이브러리 참가 추가' }).click();
    await libraryPage.getByLabel('cast 강화', { exact: true }).selectOption('2');
    assert(fetched.some(file => file.endsWith('/units/training-caster.battle')));
    assert(!fetched.some(file => file.endsWith('/units/striker.battle')));
    const setInput = (name, value) => libraryPage.getByLabel(name, { exact: true }).fill(value);
    await setInput('초기 HP', '60');
    await setInput('초기 행동 게이지', '100');
    await setInput('성장 단계', '2');
    await libraryPage.getByLabel('charm 장비 조건', { exact: true }).check();
    await libraryButton('원본 정의 열기').click();
    await libraryPage.getByRole('region', { name: '실행 원본 문서' }).getByText(/training-caster\.battle/).first().waitFor();
    await libraryButton('닫기').click();
    await search.fill('reserve');
    const reserve = libraryPage.locator('.library-entry').filter({ hasText: 'reserve' });
    await reserve.getByText('Partial', { exact: true }).waitFor();
    await reserve.getByRole('button', { name: '라이브러리 참가 추가' }).click();
    await libraryPage.getByTestId('generated-dsl').filter({ hasText: 'fighter fighter-2 reserve' }).waitFor();
    await libraryPage.getByLabel('참가 팀').selectOption('red');
    await libraryPage.getByText(/시나리오에는 구현 제약/).waitFor();
    const generated = await libraryPage.getByTestId('generated-dsl').textContent();
    assert.match(generated, /fighter-1 training-caster blue/);
    assert.match(generated, /fighter-2 reserve red/);
    assert.match(generated, /\(levels \(cast 2\)\).*\(equipment charm\)/);
    await libraryButton('빌더 전투 준비').click();
    await libraryButton('다음 결정').click();
    await libraryPage.getByRole('radio', { name: 'cast', exact: true }).check();
    await libraryPage.getByRole('checkbox', { name: 'fighter-2', exact: true }).check();
    await libraryButton('행동 제출').click();
    await libraryPage.getByTestId('unit-fighter-1').getByText('75 / 100', { exact: true }).waitFor();
    await libraryPage.getByTestId('unit-fighter-2').getByText('80 / 100', { exact: true }).waitFor();
    await libraryPage.getByText('콘텐츠 구현 제약 · Reserve', { exact: true }).waitFor();
    await libraryPage.reload();
    await libraryPage.getByText('조회용 결과', { exact: true }).waitFor();
    const provenance = await libraryPage.evaluate(() => JSON.parse(sessionStorage.getItem('battlelab.workspace.v1')).last.provenance);
    assert.deepEqual(provenance.library.entries.map(row => row.id), ['reserve', 'training-caster']);
    assert(provenance.library.entries.every(row => row.pack === 'synthetic' && row.version === '0.1.0'));
    assert.match(provenance.library.engineDigest, /^[a-f0-9]{64}$/);
    assert.equal(provenance.actions[0].skill, 'cast');
    assert(provenance.documents.some(doc => doc.file === 'content/packs/synthetic/units/training-caster.battle'));
    await libraryPage.getByText('콘텐츠 구현 제약 · Reserve', { exact: true }).waitFor();
    await libraryButton('시나리오 빌더').click();
    await libraryPage.getByLabel('콘텐츠 파일').setInputFiles({ name: 'user-reserve.battle', mimeType: 'text/plain',
        buffer: Buffer.from('(unit reserve (skill idle))') });
    await libraryPage.getByText('user-reserve.battle', { exact: true }).waitFor({ state: 'attached' });
    await libraryButton('콘텐츠 검증').click();
    const collision = libraryPage.getByTestId('runtime-error');
    await collision.waitFor();
    assert.match(await collision.textContent(), /Duplicate unit/);
    await libraryButton('실행 입력 오류 위치 열기').click();
    await libraryPage.getByRole('region', { name: '실행 원본 문서' }).waitFor();
    await libraryPage.close();
    console.log('Static library lazy loading, build, execution, provenance and collision UI passed');

    const amePage = await browser.newPage({ viewport: { width: 1440, height: 1050 } });
    await amePage.goto(url);
    await amePage.waitForFunction(() => document.querySelector('#fixture').options.length === 8);
    const ameButton = name => amePage.getByRole('button', { name, exact: true });
    await ameButton('시나리오 빌더').click();
    await amePage.locator('.library-picker > summary').click();
    await amePage.getByLabel('콘텐츠 패키지').selectOption('outerplane');
    await amePage.getByLabel('캐릭터 검색').fill('Mystic Sage Ame');
    const ameCard = amePage.locator('.library-entry').filter({ hasText: 'mystic-sage-ame' });
    await ameCard.getByText('Partial', { exact: true }).waitFor();
    await ameCard.getByRole('button', {name:'라이브러리 참가 추가'}).click();
    await amePage.getByTestId('generated-dsl').filter({ hasText: 'fighter fighter-1 mystic-sage-ame' }).waitFor();
    for (const [field, value] of [['속도','100'], ['최대 HP','100'], ['초기 행동 게이지','100'], ['성장 단계','4']]) {
        await amePage.getByLabel(field, { exact: true }).fill(value);
    }
    await amePage.getByLabel('time-of-enlightenment 강화', { exact: true }).selectOption('5');
    await amePage.getByLabel('repent 강화', { exact: true }).selectOption('4');
    await amePage.getByLabel('mystic-sage-ame-ee-plus10 장비 조건', { exact: true }).check();
    await amePage.getByLabel('콘텐츠 패키지').selectOption('synthetic');
    await amePage.getByLabel('캐릭터 검색').fill('reserve');
    const reserveCard = amePage.locator('.library-entry').filter({ hasText: 'synthetic@0.1.0' });
    const addReserve = () => reserveCard.getByRole('button', {name:'라이브러리 참가 추가'}).click();
    await addReserve();
    await amePage.getByTestId('generated-dsl').filter({ hasText: 'fighter fighter-2 reserve' }).waitFor();
    await amePage.getByLabel('초기 행동 게이지', { exact: true }).fill('75');
    await addReserve();
    await amePage.getByTestId('generated-dsl').filter({ hasText: 'fighter fighter-3 reserve' }).waitFor();
    await amePage.getByLabel('참가 팀').selectOption('red');
    await ameButton('빌더 전투 준비').click();
    await ameButton('다음 결정').click();
    await amePage.getByRole('radio', { name: 'time-of-enlightenment', exact: true }).check();
    await ameButton('행동 제출').click();
    await amePage.getByRole('progressbar', { name: 'fighter-2 행동 게이지' }).and(amePage.locator('[aria-valuetext="100"]')).waitFor();
    await ameButton('다음 결정').click();
    await amePage.getByRole('radio', { name: 'hold', exact: true }).check();
    await ameButton('행동 제출').click();
    await amePage.getByTestId('unit-fighter-3').getByText('97 / 100', { exact: true }).waitFor();
    await amePage.getByRole('progressbar', { name: 'fighter-1 행동 게이지' }).and(amePage.locator('[aria-valuetext="65"]')).waitFor();
    const ameProvenance = await amePage.evaluate(() => JSON.parse(sessionStorage.getItem('battlelab.workspace.v1')).last.provenance);
    const ameEntry = ameProvenance.library.entries.find(row => row.id === 'mystic-sage-ame');
    assert.equal(ameEntry.implementation, 'Partial');
    assert.equal(ameEntry.pack, 'outerplane');
    assert(ameEntry.omissions.some(item => item.subject.includes('버스트')));
    assert.deepEqual(ameProvenance.actions.map(action => action.skill), ['time-of-enlightenment','hold']);
    await amePage.close();

    const lunaPage = await browser.newPage({ viewport: { width: 1440, height: 1050 } });
    await lunaPage.goto(url);
    await lunaPage.waitForFunction(() => document.querySelector('#fixture').options.length === 8);
    await lunaPage.getByRole('button', { name: '시나리오 빌더', exact: true }).click();
    await lunaPage.locator('.library-picker > summary').click();
    await lunaPage.getByLabel('콘텐츠 패키지').selectOption('outerplane');
    await lunaPage.getByLabel('캐릭터 검색').fill('데미우르고스 루나');
    const lunaCard = lunaPage.locator('.library-entry').filter({ hasText: 'demiurge-luna' });
    await lunaCard.getByRole('button', { name: '라이브러리 참가 추가', exact: true }).click();
    await lunaPage.getByTestId('generated-dsl').filter({ hasText: 'fighter fighter-1 demiurge-luna' }).waitFor();
    await lunaPage.getByLabel('초기 AP', { exact: true }).fill('175');
    await lunaPage.getByLabel('초기 행동 게이지', { exact: true }).fill('100');
    await lunaPage.getByLabel('성장 단계', { exact: true }).fill('5');
    await lunaPage.getByLabel('콘텐츠 패키지').selectOption('synthetic');
    await lunaPage.getByLabel('캐릭터 검색').fill('reserve');
    const lunaReserve = lunaPage.locator('.library-entry').filter({ hasText: 'synthetic@0.1.0' });
    await lunaReserve.getByRole('button', { name: '라이브러리 참가 추가', exact: true }).click();
    await lunaPage.getByTestId('generated-dsl').filter({ hasText: 'fighter fighter-2 reserve' }).waitFor();
    await lunaPage.getByLabel('참가 팀').selectOption('red');
    await lunaPage.getByRole('button', { name: '빌더 전투 준비', exact: true }).click();
    const luna = lunaPage.getByTestId('unit-fighter-1');
    await luna.getByRole('button', { name: 'fighter-1 상세 스탯' }).click();
    await luna.getByText('demiurge-luna-white-night ×1', { exact: true }).waitFor();
    await luna.locator('.unit-foot').getByText('AP 200', { exact: true }).waitFor();
    const nextLuna = () => lunaPage.getByRole('button', { name: '다음 결정', exact: true }).click();
    const castLuna = () => lunaPage.getByRole('button', { name: '행동 제출', exact: true }).click();
    const lunaSkill = name => lunaPage.getByRole('radio', { name, exact: true });
    await nextLuna();
    await lunaSkill('moonlight-heralding-dawn').check();
    await lunaPage.locator('fieldset.target-options').getByRole('checkbox', { name: 'fighter-2' }).waitFor();
    await lunaSkill('abraxas').check();
    await castLuna();
    await luna.getByText('demiurge-luna-polar-night ×1', { exact: true }).waitFor();
    assert.equal(await luna.getByText('demiurge-luna-white-night ×1', { exact: true }).count(), 0);
    await nextLuna();
    await lunaSkill('moonlight-heralding-dawn').check();
    await lunaPage.locator('fieldset.target-options').getByText('입력 없음').waitFor();
    await lunaSkill('heavens-fall · 버스트 3 · AP 200').check();
    await lunaPage.locator('fieldset.target-options').getByText('입력 없음').waitFor();
    await castLuna();
    await luna.getByText('outerplane-immortality ×1', { exact: true }).waitFor();
    await luna.locator('.unit-foot').getByText('AP 0', { exact: true }).waitFor();
    const lunaSaved = await lunaPage.evaluate(() => JSON.parse(sessionStorage.getItem('battlelab.workspace.v1')).last);
    assert.deepEqual(lunaSaved.provenance.actions.map(action => [action.skill, action.burstLevel, action.targets]),
        [['abraxas',0,[]],['heavens-fall',3,[]]]);
    assert.equal(lunaSaved.provenance.library.entries.find(row => row.id === 'demiurge-luna').implementation, 'Partial');
    await lunaPage.close();
    console.log('Luna in Chromium: initial form, dynamic targets, form shift and AP/burst submission passed');
    console.log('Ame in Chromium: S2, auto S1, 65 AG and partial provenance');

    dev = await createServer({ root, server: { host: '127.0.0.1', port: 0, hmr: false, watch: null } });
    await dev.listen();
    const storePage = await browser.newPage();
    await storePage.goto(dev.resolvedUrls.local[0]);
    const lifetime = await storePage.evaluate(async () => {
        const { makeStore } = await import('/src/simulator/store.ts');
        const { BattleLabClient } = await import('/src/wasm/client.ts');
        const { isResponse } = await import('/src/contracts/protocol.ts');
        const expect = (actual, wanted, label) => {
            if (actual !== wanted) throw new Error(label + ': ' + JSON.stringify(actual) + ' !== ' + JSON.stringify(wanted));
        };
        expect(isResponse({ version: 1, timings: {}, runtimeMs: 0, ok: true, data: { kind: 'prepared' } }), false, 'schema');
        const client = new BattleLabClient();
        let peak = 0, created = 0;
        const handles = new Set();
        const runtime = {
            get status() { return client.status; },
            initialize: () => client.initialize(),
            terminate() { client.terminate(); handles.clear(); },
            async request(request) {
                const reply = await client.request(request);
                if (reply.response.ok) {
                    const data = reply.response.data;
                    const id = data.simulationId ?? data.decisionId;
                    if (id) { handles.add(id); created++; peak = Math.max(peak, handles.size); }
                    if (request.op === 'release') handles.delete(request.id);
                }
                return reply;
            }
        };
        const store = makeStore(runtime);
        store.editSource(0, '(unit dummy (skill wait)) (scenario (seed 0) (max_turns 250) (fighter a dummy red (speed 100) (gauge 100) (max_hp 100)) (fighter b dummy blue (speed 99) (max_hp 100)))');
        await store.start('prepare');
        expect(store.getState().error, null, 'prepare');
        await store.advance();
        store.pinDecision();
        const pin = store.getState().pin.input.id;
        await store.submit(true);
        await store.submit(true);
        const branch = store.getState().branches[0];
        await store.continueBranch(branch.id);
        await store.removeBranch(branch.id);
        expect(handles.has(branch.simulation), true, 'active branch reference');
        await store.selectPinned();
        await store.removeBranch(store.getState().branches[0].id);
        expect(handles.size, 1, 'only pin remains');
        expect(handles.has(pin), true, 'original decision retained');
        await store.discardPin();
        await Promise.all([store.submit(), store.submit()]);
        expect(store.getState().live.snapshot.state.turnsConsumed, '1', 'duplicate submission suppressed');

        const start = performance.now();
        for (let i = 1; i < 250; i++) {
            await store.advance();
            await store.submit();
            expect(store.getState().error, null, 'long step');
        }
        await store.advance();
        expect(store.getState().live.snapshot.kind, 'turn_limit', 'turn limit');
        expect(handles.size, 0, 'terminal handles released');
        store.terminate();

        let resolve;
        const slow = new Promise(done => { resolve = done; });
        let count = 0;
        const late = makeStore({
            status: 'ready', initialize: () => client.initialize(), terminate() {},
            request: () => { count++; return slow; }
        });
        const abandoned = late.start('validate');
        await late.start('batch');
        await late.loadWorkspace('');
        expect(count, 1, 'single pending operation');
        late.editSource(0, 'new draft while running');
        late.terminate();
        resolve({ response: { ok: true, data: { kind: 'validated', unitCount: 2, seed: '0' } } });
        await abandoned;
        expect(late.getState().documents[0].source, 'new draft while running', 'edited draft');
        expect(late.getState().validation, '', 'late response ignored');
        expect(late.getState().pending, null, 'cancel clears pending');
        return { created, peak, turns: 250, stepRunMs: Math.round(performance.now() - start) };
    });
    assert(lifetime.created > 500);
    assert(lifetime.peak < 6);
    assert.deepEqual(pageErrors, []);

    const packRoot = new URL('../../content/packs/outerplane/', import.meta.url);
    const readPack = file => readFile(new URL(file, packRoot), 'utf8');
    const [deltaSource, lunaSource, ameSource, etherSource, stunSource, deltaStatuses, lunaStatuses, ameStatuses, reserveSource, combinedSource] = await Promise.all([
        readPack('units/demiurge-delta.battle'), readPack('units/demiurge-luna.battle'), readPack('units/mystic-sage-ame.battle'),
        readPack('statuses/outerplane-ether-boost.battle'), readPack('statuses/outerplane-stun.battle'),
        readdir(new URL('statuses/', packRoot)).then(async names => Promise.all(names
            .filter(name => name.startsWith('demiurge-delta-') && name.endsWith('.battle')).sort().map(name => readPack('statuses/' + name)))),
        readdir(new URL('statuses/', packRoot)).then(async names => Promise.all(names
            .filter(name => name.startsWith('demiurge-luna-') && name.endsWith('.battle')).sort().map(name => readPack('statuses/' + name)))),
        readdir(new URL('statuses/', packRoot)).then(async names => Promise.all(names
            .filter(name => name.startsWith('mystic-sage-ame-') && name.endsWith('.battle')).sort().map(name => readPack('statuses/' + name)))),
        readFile(new URL('../../content/packs/synthetic/units/reserve.battle', import.meta.url), 'utf8'),
        readPack('scenarios/delta-ame-luna-ether-burst.battle')
    ]);
    const interactive = combinedSource.split(/\r?\n/).filter(line => !line.trimStart().startsWith('(act ')).join('\n').replace(/\s*$/, '\n)')
        .replace('(max_turns 5)', '(max_turns 8)');
    const sharedStatuses = await Promise.all(['immortality', 'invincibility', 'attack-up', 'critical-up', 'revival', 'effect-resistance', 'defense-down'].map(id => readPack('statuses/outerplane-' + id + '.battle')));
    const battleSource = [...sharedStatuses, deltaSource, lunaSource, ameSource, etherSource, stunSource, ...deltaStatuses, ...lunaStatuses, ...ameStatuses, reserveSource, interactive].join('\n');
    const etherPage = await browser.newPage({ viewport: { width: 1440, height: 1100 } });
    etherPage.setDefaultTimeout(15000);
    await etherPage.goto(url);
    await etherPage.waitForFunction(() => document.querySelector('#fixture').options.length === 8);
    const etherEditor = etherPage.getByRole('textbox', { name: 'DSL 원문' });
    const etherButton = name => etherPage.getByRole('button', { name, exact: true });
    const nextEtherDecision = async () => {
        const runtimeError = etherPage.getByTestId('runtime-error');
        if (await runtimeError.count()) throw new Error('Ether Boost scenario preparation failed: ' + await runtimeError.textContent());
        await etherPage.waitForFunction(() => [...document.querySelectorAll('button')]
            .some(button => button.textContent.trim() === '\uB2E4\uC74C \uACB0\uC815' && !button.disabled));
        await etherButton('다음 결정').click();
        await etherPage.locator('fieldset.skill-options input').first().waitFor();
    };
    const etherAction = async (skill, target) => {
        await etherPage.getByRole('radio', { name: skill, exact: true }).check();
        if (target) await etherPage.getByRole('checkbox', { name: target, exact: true }).check();
        await etherButton('행동 제출').click();
    };
    const reachLunaEtherDecision = async () => {
        await etherEditor.fill(battleSource);
        await etherButton('Worker 시작').click();
        await etherPage.waitForFunction(() => [...document.querySelectorAll('button')]
            .some(button => button.textContent.includes('\u0057orker \uC2DC\uC791') && button.disabled));
        await etherButton('전투 준비').click();
        await nextEtherDecision();
        await etherAction('drain-ap', 'luna');
        await nextEtherDecision();
        await etherAction('code-reverse');
        await nextEtherDecision();
        await etherAction('code-purifier', 'enemy');
        await nextEtherDecision();
        await etherAction('time-of-enlightenment');
        await nextEtherDecision();
        await etherPage.getByTestId('unit-luna').getByText('AP 0', { exact: false }).waitFor();
        await etherPage.getByTestId('unit-luna').getByRole('button', { name: 'luna 상세 스탯' }).click();
        await etherPage.getByTestId('unit-luna').getByText('outerplane-ether-boost', { exact: false }).waitFor();
        await etherPage.getByRole('radio', { name: 'heavens-fall · 버스트 3 · AP 0', exact: true }).waitFor();
        assert.equal(await etherPage.getByRole('radio', { name: 'heavens-fall · 버스트 3 · AP 0', exact: true }).isEnabled(), true);
    };
    await reachLunaEtherDecision();
    await etherAction('heavens-fall · 버스트 3 · AP 0');
    await etherPage.getByTestId('unit-luna').getByText('outerplane-ether-boost', { exact: false }).waitFor({ state: 'detached' });
    await etherPage.close();

    const expiryPage = await browser.newPage({ viewport: { width: 1440, height: 1100 } });
    expiryPage.setDefaultTimeout(15000);
    await expiryPage.goto(url);
    await expiryPage.waitForFunction(() => document.querySelector('#fixture').options.length === 8);
    const expiryEditor = expiryPage.getByRole('textbox', { name: 'DSL 원문' });
    const expiryButton = name => expiryPage.getByRole('button', { name, exact: true });
    await expiryEditor.fill(battleSource);
    await expiryButton('Worker 시작').click();
    await expiryPage.waitForFunction(() => [...document.querySelectorAll('button')]
        .some(button => button.textContent.includes('\u0057orker \uC2DC\uC791') && button.disabled));
    await expiryButton('전투 준비').click();
    const advanceExpiry = async () => {
        await expiryPage.waitForFunction(() => [...document.querySelectorAll('button')]
            .some(button => button.textContent.trim() === '\uB2E4\uC74C \uACB0\uC815' && !button.disabled));
        await expiryButton('다음 결정').click();
        await expiryPage.locator('fieldset.skill-options input').first().waitFor();
    };
    const chooseExpiry = async (skill, target) => {
        await expiryPage.getByRole('radio', { name: skill, exact: true }).check();
        if (target) await expiryPage.getByRole('checkbox', { name: target, exact: true }).check();
        await expiryButton('행동 제출').click();
    };
    await advanceExpiry(); await chooseExpiry('drain-ap', 'luna');
    await advanceExpiry(); await chooseExpiry('code-reverse');
    await advanceExpiry(); await chooseExpiry('code-purifier', 'enemy');
    await advanceExpiry(); await chooseExpiry('time-of-enlightenment');
    await advanceExpiry();
    await expiryPage.getByTestId('unit-luna').getByRole('button', { name: 'luna 상세 스탯' }).click();
    await expiryPage.getByTestId('unit-luna').getByText('outerplane-ether-boost', { exact: false }).waitFor();
    await expiryPage.getByRole('radio', { name: 'abraxas', exact: true }).check();
    await expiryButton('행동 제출').click();
    await advanceExpiry();
    await expiryPage.getByTestId('unit-luna').getByText('outerplane-ether-boost', { exact: false }).waitFor({ state: 'detached' });
    await expiryPage.getByTestId('unit-luna').getByText('AP 25', { exact: false }).waitFor();
    const restoredBurstOption = expiryPage.getByRole('radio', { name: 'heavens-fall · 버스트 3 · AP 200', exact: true });
    await restoredBurstOption.waitFor();
    assert.equal(await restoredBurstOption.isEnabled(), false);
    await expiryPage.close();
    console.log(JSON.stringify({ browser: browser.version(), renderedBatchMs, ...lifetime,
        verified: 'production editor, steps, branches, timeline, storage, mobile, single flight, discarded replies, Ether Boost burst cost and availability' }, null, 2));
} finally {
    await browser?.close();
    await production?.close();
    await dev?.close();
}
