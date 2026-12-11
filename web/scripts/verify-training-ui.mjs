import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

const gear = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
const json = (name, source) => ({ name, mimeType: 'application/json', buffer: Buffer.from(source) });
const draftKey = 'battlelab.builder.v1';

export async function verifyTrainingUi(browser, url, location = 'wasm') {
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    const button = name => page.getByRole('button', { name, exact: true });
    const readDraft = () => page.evaluate(key => JSON.parse(sessionStorage.getItem(key)), draftKey);
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    try {
        await page.addInitScript(() => {
            if (!sessionStorage.getItem('battlelab.workspace.v1')) sessionStorage.setItem('battlelab.workspace.v1', JSON.stringify({
                version: 1, fixture: '', documents: [{ file: 'empty.battle', source: '' }], active: 0, theme: 'dark', last: null, branches: []
            }));
        });
        await page.goto(url);
        if (location === 'server') {
            await page.getByLabel('실행 위치', { exact: true }).selectOption('server');
            await page.getByRole('checkbox', { name: '계정 원본 및 인벤토리를 실행 서버로 보내기 허용' }).check();
        }
        await button('시나리오 빌더').click();
        await page.getByText('콘텐츠 라이브러리', { exact: true }).click();
        await page.getByLabel('캐릭터 검색', { exact: true }).fill('santa-sweetheart-luna');
        await button('라이브러리 참가 추가').click();
        await button('강화 일괄 적용').click();
        const skills = (await readDraft()).participants[0].levels;
        assert.equal(skills['santa-cannon'], '5');
        assert.equal(skills['santas-spree'], '5');
        assert.equal(skills['gifty-holiday'], '5');
        await page.getByLabel('일괄 강화 단계', { exact: true }).selectOption('3');
        await page.getByText('변경 미리보기 및 스킬 선택', { exact: true }).click();
        await page.getByRole('checkbox', { name: /gifty-holiday ·/ }).uncheck();
        await button('강화 일괄 적용').click();
        assert.equal((await readDraft()).participants[0].levels['santa-cannon'], '3');
        assert.equal((await readDraft()).participants[0].levels['gifty-holiday'], '5');
        await page.getByRole('checkbox', { name: /gifty-holiday ·/ }).check();
        await page.getByLabel('일괄 강화 단계', { exact: true }).selectOption('base');
        await button('강화 일괄 적용').click();
        assert.deepEqual((await readDraft()).participants[0].levels, {});
        await button('고체력 더미 추가').click();
        await page.getByText('분석용 고체력 더미를 적군에 추가했습니다.', { exact: true }).waitFor();
        assert.equal((await readDraft()).participants[1].preset, 'training-dummy-v1');
        await button('전투 시작').click();
        await page.getByTestId('unit-fighter-2').getByText(/100000/).first().waitFor();
        await button('시나리오 빌더').click();
        await button('콘텐츠 검증').click();
        await page.getByText('OUTERPLANE 계정 가져오기', { exact: true }).click();
        await page.locator('input[name=tables]').setInputFiles(gear.inventory.files.filter(row => !/^(user_|synchro)/.test(row.file))
            .map(row => json(row.file, row.source)));
        await page.locator('input[name=account]').setInputFiles(gear.inventory.files.filter(row => /^(user_|synchro)/.test(row.file))
            .map(row => json(row.file, row.source)));
        await button('스탯 조립').click();
        await page.getByLabel('보유 캐릭터', { exact: true }).selectOption('1');
        await button('아군에 보유 캐릭터 추가').click();
        await page.waitForFunction(key => JSON.parse(sessionStorage.getItem(key))?.participants.length === 3, draftKey);
        const imported = (await readDraft()).participants[2];
        assert(imported.imported);
        // Import's shared equipment reference is loaded through the existing library path.
        if (await page.locator('.library-picker').getAttribute('open') === null)
            await page.getByText('콘텐츠 라이브러리', { exact: true }).click();
        await page.locator('.library-picker select').filter({ has: page.locator('option[value=equipment]') }).selectOption('equipment');
        await page.getByLabel('공통 장비 검색', { exact: true }).fill('talisman-mages-charm');
        await button('문서 선택').click();
        await page.waitForFunction(key => JSON.parse(sessionStorage.getItem(key))?.libraryRoots.includes('outerplane/talisman-mages-charm'), draftKey);
        await page.getByText('가상 스탯 변경', { exact: true }).click();
        await page.getByRole('textbox', { name: '가상 속도', exact: true }).fill('233');
        await page.getByRole('textbox', { name: '가상 공격력', exact: true }).fill('330');
        await page.getByRole('textbox', { name: '가상 초기 HP', exact: true }).fill('300');
        await page.getByRole('textbox', { name: '가상 최대 HP', exact: true }).fill('250');
        await page.getByText(/초기 HP가 최대 HP보다 높습니다/).waitFor();
        assert(await button('전투 시작').isDisabled());
        await button('최대 HP로 시작').click();
        await page.getByText('생성 DSL 보기', { exact: true }).click();
        const generated = () => page.getByTestId('generated-dsl').textContent();
        assert.match(await generated(), /\(fighter fighter-3 .*\(speed 233\).*\(max_hp 250\).*\(attack 330\).*\(stat_source assembled\)/);
        const edited = (await readDraft()).participants[2];
        assert.equal(edited.assembledBaseline.speed, imported.stats.speed);
        assert.equal(edited.assembledBaseline.attack, imported.stats.attack);
        assert.equal(edited.assembledBaseline.max_hp, imported.stats.max_hp);
        assert.deepEqual(edited.imported, imported.imported);
        assert.deepEqual(edited.equipment, imported.equipment);
        await button('전투 시작').click();
        await page.getByTestId('unit-fighter-3').getByText(/250/).first().waitFor();
        await button('시나리오 빌더').click();
        for (const field of ['속도', '공격력', '최대 HP']) await button('가상 ' + field + ' 원복').click();
        assert.deepEqual((await readDraft()).participants[2].stats, imported.stats);
        assert.match(await generated(), /\(fighter fighter-3 .*\(stat_source assembled\)/);
        await button('전투 시작').click();
        await page.getByTestId('unit-fighter-3').waitFor();
        assert.deepEqual(errors, []);
        console.log(`Chromium (${location}): unowned lineup and training dummy, bulk skill reset, assembled virtual stats/HP guard and undo.`);
    } finally { await page.close(); }
}
