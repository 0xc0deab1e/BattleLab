import { browserHost } from './execution-hosts.mjs';
import { chromium } from 'playwright';
import { fileURLToPath } from 'node:url';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

const fixture = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
// Numeric (not quoted) account IDs intentionally exceed JS safe integer limits.
const bigWeapon = '18446744073709551610';
const bigOwner = '18446744073709551611';
const inventory = fixture.inventory.files.map(doc => ({ ...doc, source: doc.source
    .replace(/("ItemUID":)301(?=[,}])/g, (_all, key) => key + bigWeapon)
    .replace(/\"ItemUID\":302,\"ItemID\":201,\"CharUID\":102/g, '"ItemUID":302,"ItemID":201,"CharUID":0')
    .replace(/("CharUID":)101(?=[,}])/g, (_all, key) => key + bigOwner) }));

const participant = (id, definition, team, stats, levels = {}) =>
    ({ id, definition, team, stats, element: '', levels, equipment: [], immunity: [], restrictions: [] });
const draft = { version: 1, seed: '77', limit: '1', teams: ['blue', 'red'],
    libraryRoots: ['outerplane/santa-sweetheart-luna', 'outerplane/delta', 'synthetic/reserve', 'outerplane/talisman-mages-charm'],
    participants: [
        participant('santa', 'santa-sweetheart-luna', 'blue', { speed: '200', gauge: '90', ap: '120', growth: '5' }),
        participant('delta', 'delta', 'blue', { gauge: '90' }),
        participant('foe', 'reserve', 'red', { speed: '224', max_hp: '20000', gauge: '90' })
    ], actions: [{ actor: 'santa', skill: 'santas-spree', burst: '0', targets: '' }] };

export async function verifyGearUi(browser, url, native, init, location = "wasm") {
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    if (init) await init(page);
    const buttons = (name, root = page) => root.getByRole('button', {name, exact:true});
    const field = (name, root = page) => root.getByLabel(name, {exact:true});
    const payload = rows => rows.map(doc => ({ name:doc.file, mimeType:'application/json', buffer:Buffer.from(doc.source) }));
    try {
        await page.goto(url);
        if (location === "server") {
            await buttons('설정').click();
            await field('실행 위치').selectOption('server');
            await page.getByRole('checkbox', {name:'계정 원본 및 인벤토리를 실행 서버로 보내기 허용', exact:true}).check();
        }
        await buttons('시나리오 빌더').click();
        const response = await native({ ...fixture.inventory, files:inventory, op:'import_outerplane' });
        assert(response.ok, JSON.stringify(response.error));
        const actor = await page.evaluate(async ({row,version}) => (await import('/src/scenario-builder/draft.ts')).ownedParticipant(row,version,'blue',false),
            {row:response.data.characters.find(row=>row.contentId==='santa-sweetheart-luna'),version:response.data.version});
        draft.participants[0] = {...actor,id:'santa',stats:{...actor.stats,gauge:'90',ap:'120'}};
        await field('초안 파일').setInputFiles({ name:'d29.json', mimeType:'application/json', buffer:Buffer.from(JSON.stringify(draft)) });
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await buttons('콘텐츠 검증').click();
        await buttons('편성 검증').click();
        await page.getByText(/검증 완료 · 3개 객체/).waitFor();
        await buttons('보유에서 추가').click();
        await page.getByText('OUTERPLANE 계정 가져오기', {exact:true}).click();
        await field('정적 테이블').setInputFiles(payload(inventory.filter(doc => !/^(user_|synchro)/.test(doc.file))));
        await field('계정 JSON').setInputFiles(payload(inventory.filter(doc => /^(user_|synchro)/.test(doc.file))));
        await field('이 탭에서 장비 인벤토리도 불러오기 (자동 저장하지 않음)').check();
        await buttons('스탯 조립').click();
        await field('보유 캐릭터').waitFor();
        await buttons('가져오기 닫기').click();
        await page.locator('.participant-order button').filter({ has: page.locator('[title="santa"]') }).click();
        const comparison = page.locator('details[aria-label="성장 전투 비교"]');
        await comparison.getByText('성장·장비의 전투 결과 비교', {exact:true}).click();
        await buttons('현재 편성을 기준으로 고정', comparison).click();
        const spec = page.locator('details[aria-label="유효 스펙 비교"]');
        await spec.getByText('유효 스펙 비교 (계정 기준)', { exact: true }).click();
        await field('스펙 비교 교체할 보유 장비', spec).selectOption('302');
        await field('스펙 비교 가상 유효 레벨', spec).fill('120');
        await buttons('계정과 가상 스펙 비교', spec).click();
        const previews = spec.getByRole('region', { name: '유효 스펙 비교 결과' });
        await previews.getByText('현재 장착 · 스냅샷의 현재 장착', { exact: true }).waitFor();
        await previews.getByText('선택 장비 재배정 · 보유 장비 구성 확인', { exact: true }).waitFor();
        await previews.getByText('가상 캐릭터 성장 · 확인된 제약 위반', { exact: true }).waitFor();
        await previews.getByText(/표시 전투력 추정: [0-9,]+ → [0-9,]+/).first().waitFor();
        const DSL = () => page.getByTestId('generated-dsl').textContent();
        assert.match(await DSL(), /\(speed 230\)/);
        await buttons('미장착 장비를 이 편성에 적용', spec).click();
        await buttons('장비 적용 원복', spec).waitFor();
        assert.match(await DSL(), /\(speed 218\)/);
        assert.match(await DSL(), /talisman-mages-charm/);
        await buttons('현재 캐릭터를 대안에 담기', comparison).click();
        await buttons('같은 조건으로 전투 비교', comparison).click();
        const results = comparison.getByRole('region', {name:'성장 전투 비교 결과'});
        const before = results.getByRole('row').nth(1);
        const after = results.getByRole('row').nth(2);
        await before.getByText(/턴 한도/).waitFor();
        assert(Number((await before.locator('td').nth(1).innerText()).replaceAll(',','')) > 0);
        await after.getByText(/실행 실패/).waitFor();
        await after.getByText('실패 원인', {exact:true}).click();
        assert.match(await after.innerText(), /foe.*santa/s);
        console.log({before: await before.innerText(), after: await after.innerText()});
        await buttons('장비 적용 원복', spec).click();
        assert.match(await DSL(), /\(speed 230\)/);
    } finally { await page.close(); }
}
const root = fileURLToPath(new URL('../', import.meta.url));
const host = await browserHost(root,true);
let browser;
try {
    await host.listen();
    browser = await chromium.launch({executablePath:process.env.BATTLELAB_CHROMIUM});
    const native = (await import('./native-runtime.mjs')).nativeRuntime();
    try { await verifyGearUi(browser,host.resolvedUrls.local[0],native.request,undefined,'server'); }
    finally { native.close(); }
    console.log('Chromium: owned gear apply/undo, display-power preview and fixed action mismatch verified');
} finally { await browser?.close(); await host.close(); }
