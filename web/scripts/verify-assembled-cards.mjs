import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { santaDraft } from './verify-analysis-ui.mjs';

const gear = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
// Two versions of the same weapon, plus definitions that occur only in inventory.
const importFiles = gear.inventory.files.map(row => {
    if (row.file === 'equipment.json') {
        const definitions = JSON.parse(row.source);
        definitions[201].name = '합성 검증 무기';
        definitions[207].name = '합성 미장착 장신구';
        return { ...row, source: JSON.stringify(definitions) };
    }
    if (row.file !== 'user_item.json') return row;
    const items = JSON.parse(row.source);
    const spare = items.ItemList[1];
    spare.CharUID = 0;
    items.ItemList.push({ ...spare, ItemUID: 307, ItemID: 207 }, { ...spare, ItemUID: 308, ItemID: 205 });
    return { ...row, source: JSON.stringify(items) };
});
const json = (name, object) => ({
    name, mimeType: 'application/json', buffer: Buffer.from(typeof object === 'string' ? object : JSON.stringify(object))
});

export async function verifyAssembledCards(browser, url, { nativeHttp = false } = {}) {
    const draft = santaDraft(true);
    draft.participants = draft.participants.filter(actor => actor.id === 'foe');
    draft.actions = [];
    draft.libraryRoots = ['synthetic/reserve', 'outerplane/talisman-mages-charm'];
    const storageKey = 'battlelab.builder.v1';
    async function open() {
        const page = await browser.newPage({ acceptDownloads: true });
        const errors = [];
        page.setDefaultTimeout(10_000);
        page.on('pageerror', error => errors.push(error.message));
        await page.addInitScript(({ key, draft }) => {
            sessionStorage.setItem('battlelab.workspace.v1', JSON.stringify({
                version: 1, fixture: '', documents: [{ file: 'empty.battle', source: '' }], active: 0,
                theme: 'dark', last: null, branches: []
            }));
            sessionStorage.setItem(key, JSON.stringify(draft));
        }, { key: storageKey, draft });
        const button = name => page.getByRole('button', { name, exact: true });
        const requests = [];
        page.on('request', request => { if (request.method() === 'POST') requests.push(request.url()); });
        await page.goto(url);
        if (nativeHttp) {
            await button('설정').click();
            await page.getByLabel('실행 위치', { exact: true }).selectOption('server');
            await page.getByRole('region', { name: '실행 위치 설정' })
                .getByRole('checkbox', { name: '계정 원본 및 인벤토리를 실행 서버로 보내기 허용' }).check();
        }
        await button('시나리오 빌더').click();
        return { page, button, requests, close: async () => { await page.close(); assert.deepEqual(errors, []); } };
    }
    const imported = await open();
    let card;
    try {
        const { page, button } = imported;
        await button('보유에서 추가').click();
        await page.getByText('OUTERPLANE 계정 가져오기', { exact: true }).click();
        for (const [name, fromAccount] of [['tables', false], ['account', true]]) {
            await page.locator(`input[name=${name}]`).setInputFiles(importFiles
                .filter(row => /^(user_|synchro)/.test(row.file) === fromAccount).map(row => json(row.file, row.source)));
        }
        await button('스탯 조립').click();
        await page.getByLabel('보유 캐릭터', { exact: true }).selectOption('1');
        await page.getByText('장착·미장착 장비 인벤토리', { exact: true }).click();
        const inventory = page.getByRole('region', { name: '보유 장비 인벤토리', exact: true });
        assert.equal(await inventory.count(), 0, 'inventory is opt-in');
        await button('이 계정의 장비 목록 가져오기').click();
        await inventory.getByText('보유 장비 8개 · 장착 5개 · 미장착 3개').waitFor();
        assert.equal(await inventory.getByText('합성 검증 무기', { exact: true }).count(), 2);
        await inventory.getByText('합성 미장착 장신구', { exact: true }).waitFor();
        const search = inventory.getByLabel('이름·세트·장착 캐릭터·공개 번호 검색', { exact: true });
        await search.fill('#205');
        await inventory.getByText('이름 미확인 장비 · 정의 #205', { exact: true }).waitFor();
        await inventory.getByText(/주옵션 #11 · 부옵션 #12 단계 0/).waitFor();
        assert.equal(await inventory.getByText('합성 검증 무기', { exact: true }).count(), 0);
        await search.fill('합성 검증 무기');
        await inventory.getByLabel('장착 상태', { exact: true }).selectOption('free');
        assert.equal(await inventory.getByText('합성 검증 무기', { exact: true }).count(), 1);
        assert.equal(await inventory.locator('[data-slot=badge]').filter({ hasText: /^미장착$/ }).count(), 1);
        await inventory.getByLabel('장착 상태', { exact: true }).selectOption('equipped');
        assert.equal(await inventory.getByText('합성 검증 무기', { exact: true }).count(), 1);
        assert.equal(await inventory.locator('[data-slot=badge]').filter({ hasText: /^미장착$/ }).count(), 0);
        const pending = page.waitForEvent('download');
        await button('선택 캐릭터 조립 카드 내보내기').click();
        card = JSON.parse(await readFile(await (await pending).path(), 'utf8'));
        assert.equal(card.stats.speed, '230');
        assert.equal(card.stats.attack, '141');
        assert.equal(card.content.definition, 'santa-sweetheart-luna');
        assert.equal(card.dataVersion.resource, 'synthetic');
        assert.deepEqual(card.effects, [
            { id: 'talisman-mages-charm', rank: { stars: 6, enhancement: 0 }, shared: true },
            { id: 'outerplane-weapon-201', rank: { stars: 5, enhancement: 0, breakthrough: 0 }, shared: false }
        ]);
        assert(!/(itemId|characterId|inventory|user_item|files|position|account)/i.test(Object.keys(card).join(' ')));
        assert(!/(ItemUID|CharUID|user_item|user_character)/.test(JSON.stringify(card)));
    } finally { await imported.close(); }

    // A completely new browser context, with no account files and no Native consent.
    const portable = await open();
    try {
        const { page, button, requests } = portable;
        await button('보유에서 추가').click();
        await page.getByText('조립된 카드 가져오기', { exact: true }).click();
        const input = page.getByLabel('조립 카드 JSON', { exact: true });
        const stage = page.getByRole('region', { name: '가져온 조립 카드', exact: true });
        const saved = page.getByRole('region', { name: '등록된 조립 카드', exact: true });
        const stagedRows = stage.locator('.card-choice');
        const savedRows = saved.locator('.card-choice');
        const atSpeed = speed => savedRows.filter({hasText: new RegExp('속도 '+speed+' ·')});
        const done = count => page.waitForFunction(({key,count}) => JSON.parse(sessionStorage.getItem(key))?.participants.length === count,{key:storageKey,count});
        await input.setInputFiles(json('not-a-card.json', { format: 'battlelab-outerplane-stat-observation', version: 1 }));
        await page.getByRole('alert').filter({ hasText: /조립 카드 파일이 아닙니다/ }).waitFor();
        await input.setInputFiles(json('newer.json', { ...card, version: 2 }));
        await page.getByRole('alert').filter({ hasText: /지원하지 않는 조립 카드 버전/ }).waitFor();
        await input.setInputFiles(json('private.json', { ...card, inventory: [] }));
        await page.getByRole('alert').filter({ hasText: /지원 필드를 확인/ }).waitFor();
        await input.setInputFiles(json('malformed.json', { ...card, stats: { ...card.stats, speed: '0' } }));
        await page.getByRole('alert').filter({ hasText: /stats.speed/ }).waitFor();
        await input.setInputFiles(json('old-content.json', { ...card, content: { ...card.content, version: '0.0.1' } }));
        await stage.getByText(/동일한 실행 결과가 보장되지/).waitFor();
        assert(await button('아군에 일괄 추가').isDisabled());
        await stage.getByRole('checkbox', { name: /동일한 실행 결과가 보장되지/ }).check();
        const chooseOld = stagedRows.first().locator('label.model-check').first().locator('input');
        await chooseOld.check();
        assert(await button('아군에 일괄 추가').isEnabled());
        await button('가져온 목록 닫기').click();

        const partial = { ...card, stats: { ...card.stats, speed: '229' }, complete: false, diagnosticCount: 1 };
        const missingSkill = { ...card, stats: { ...card.stats, speed: '228' }, skillLevels: [null, ...card.skillLevels.slice(1)], levels: { ...card.levels } };
        delete missingSkill.levels['santa-cannon'];
        const bundle = { format: 'battlelab-outerplane-assembled-card-bundle', version: 1, cards: [
            missingSkill, { ...card, version: 2 }, { ...card, stats: { ...card.stats, speed: '227' } }
        ] };
        await input.setInputFiles([json('partial.json', partial), json('bundle.json', bundle),
            json('portable.json', card), json('duplicate.json', card), json('bad.json', '{')]);
        await page.getByRole('alert').filter({ hasText: /bundle.json #2/ }).getByText(/bad.json/).waitFor();
        assert.equal(await stagedRows.count(), 5);
        await stage.getByText(/부분 계산/).first().waitFor();
        assert(await button('아군에 일괄 추가').isDisabled(), 'No silent truncation at capacity');
        await button('목록에만 등록').click();
        await savedRows.nth(3).waitFor();
        assert.equal(await savedRows.count(),4,'Storage deduplication is separate from lineup selection');
        await atSpeed(227).getByText('카드 상세 및 관리',{exact:true}).click();
        await atSpeed(227).getByLabel('같은 캐릭터 카드로 갱신',{exact:true})
            .setInputFiles(json('updated.json',{...card,stats:{...card.stats,speed:'226'}}));
        await atSpeed(226).waitFor();
        assert.equal(await savedRows.count(),4);

        // Failing writes do not replace saved cards or consume the staged selection.
        await page.evaluate(() => {
            const before = IDBDatabase.prototype.transaction;
            IDBDatabase.prototype.transaction = function (stores, mode, options) {
                if (this.name === 'battlelab.assembled-cards' && mode === 'readwrite') throw new DOMException('검증용 저장 공간 오류', 'QuotaExceededError');
                return before.call(this, stores, mode, options);
            };
        });
        await input.setInputFiles(json('cannot-save.json',{...card,stats:{...card.stats,speed:'224'}}));
        await button('목록에만 등록').click();
        await page.getByRole('alert').filter({hasText:/검증용 저장 공간 오류/}).waitFor();
        await input.dispatchEvent('cancel',{bubbles:true});
        assert(await stage.isVisible());
        assert.equal(await stagedRows.count(),1);
        await button('가져온 목록 닫기').click();
        assert.equal(await savedRows.count(),4);
        await atSpeed(226).waitFor();
        await page.reload();
        await button('시나리오 빌더').click();
        await button('보유에서 추가').click();
        await page.getByText(/^조립된 카드 가져오기/).first().click();
        await savedRows.nth(3).waitFor();
        assert.equal(await savedRows.count(),4);
        await atSpeed(230).locator('label.model-check').first().locator('input').check();
        await button('아군에 일괄 추가').click();
        await done(2);
        if (await button('가져오기 닫기').isVisible()) await button('가져오기 닫기').click();
        await page.getByText('생성 DSL 보기', { exact: true }).click();
        const generated = await page.getByTestId('generated-dsl').textContent();
        assert.match(generated, /\(speed 230\)/);
        assert.match(generated, /\(stat_source assembled\)/);
        assert.match(generated, /\(talisman-mages-charm \(stars 6\) \(enhancement 0\)\)/);
        assert.match(generated, /\(outerplane-weapon-201 \(stars 5\) \(enhancement 0\) \(breakthrough 0\)\)/);
        const draft = await page.evaluate(key => JSON.parse(sessionStorage.getItem(key)), storageKey);
        assert.equal(draft.participants.find(actor => actor.definition === card.content.definition)?.imported.evidence, 'ImportedAssembledCard');
        await button('편성 검증').click();
        await page.getByText(/검증 완료 · 2개 객체/).waitFor();
        await button('전투 시작').click();
        await page.getByRole('heading', { name: '전투 시뮬레이터' }).waitFor();
        assert(!requests.some(url => url.includes('import_outerplane') || url.includes('optimize_gear')));
    } finally { await portable.close(); }
    console.log('Chromium account inventory and portable assembled card: export, rejected malformed/private formats, local multi-card reload, updates, duplicate and partial isolation, source-preserving battle.');
}
