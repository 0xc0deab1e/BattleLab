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
            await button('설정').click();
            await page.getByLabel('실행 위치', { exact: true }).selectOption('server');
            await page.getByRole('checkbox', { name: '계정 원본 및 인벤토리를 실행 서버로 보내기 허용' }).check();
        }
        await button('시나리오 빌더').click();
        await button('도감에서 추가').click();
        await page.getByRole('dialog').getByLabel('이름 검색',{exact:true}).fill('산타 걸프렌드 루나');
        await button('산타 걸프렌드 루나 아군에 추가').click();
        await page.waitForFunction(key=>JSON.parse(sessionStorage.getItem(key))?.participants.length===1,draftKey);
        await button('가져오기 닫기').click();
        await button('강화 일괄 적용').click();
        const skills = (await readDraft()).participants[0].levels;
        assert.equal(skills['santa-cannon'], '5');
        assert.equal(skills['santas-spree'], '5');
        assert.equal(skills['gifty-holiday'], '5');
        await page.getByLabel('일괄 강화 단계', { exact: true }).selectOption('3');
        await page.getByText('변경 미리보기 및 스킬 선택', { exact: true }).click();
        await page.getByRole('checkbox', { name: /기프티 홀리데이 ·/ }).uncheck();
        await button('강화 일괄 적용').click();
        assert.equal((await readDraft()).participants[0].levels['santa-cannon'], '3');
        assert.equal((await readDraft()).participants[0].levels['gifty-holiday'], '5');
        await page.getByRole('checkbox', { name: /기프티 홀리데이 ·/ }).check();
        await page.getByLabel('일괄 강화 단계', { exact: true }).selectOption('base');
        await button('강화 일괄 적용').click();
        assert.deepEqual((await readDraft()).participants[0].levels, {});
        await button('고체력 더미 추가').click();
        await page.waitForFunction(key=>JSON.parse(sessionStorage.getItem(key))?.participants.length===2,draftKey);
        assert.equal((await readDraft()).participants[1].preset, 'training-dummy-v1');
        await button('전투 시작').click();
        await page.getByTestId('unit-fighter-2').getByText(/100000/).first().waitFor();
        await button('시나리오 빌더').click();
        await button('콘텐츠 검증').click();
        await button('보유에서 추가').click();
        await page.getByText('OUTERPLANE 계정 가져오기', { exact: true }).click();
        await page.locator('input[name=tables]').setInputFiles(gear.inventory.files.filter(row => !/^(user_|synchro)/.test(row.file))
            .map(row => json(row.file, row.source)));
        await page.locator('input[name=account]').setInputFiles(gear.inventory.files.filter(row => /^(user_|synchro)/.test(row.file))
            .map(row => json(row.file, row.source)));
        await button('스탯 조립').click();
        await page.getByLabel('보유 캐릭터', { exact: true }).selectOption('1');
        await button('아군에 보유 캐릭터 추가').click();
        await page.waitForFunction(key => JSON.parse(sessionStorage.getItem(key))?.participants.length === 3, draftKey);
        await button('가져오기 닫기').click();
        const imported = (await readDraft()).participants[2];
        assert(imported.imported);
        const equipmentPanel = page.getByRole('region', { name: '실험용 장비 효과' });
        await equipmentPanel.getByLabel('전용장비', { exact: true }).selectOption('santa-sweetheart-luna-ee');
        await equipmentPanel.getByLabel('전용장비 강화', { exact: true }).selectOption('10');
        const plus10 = (await readDraft()).participants[2];
        assert.equal(plus10.equipmentRanks['santa-sweetheart-luna-ee'].enhancement, 10);
        assert.equal(plus10.equipment.filter(id => id === 'santa-sweetheart-luna-ee-plus10').length, 1);
        await equipmentPanel.getByLabel('전용장비 강화', { exact: true }).selectOption('9');
        assert(!(await readDraft()).participants[2].equipment.includes('santa-sweetheart-luna-ee-plus10'));
        await equipmentPanel.getByLabel('전용장비', { exact: true }).selectOption('');
        assert(!(await readDraft()).participants[2].equipment.includes('santa-sweetheart-luna-ee'));
        const gearEdited = (await readDraft()).participants[2];
        assert.deepEqual(gearEdited.stats, imported.stats);
        assert.deepEqual(gearEdited.imported, imported.imported);
        assert.deepEqual(gearEdited, imported);
        await equipmentPanel.getByLabel('전용장비', { exact: true }).selectOption('santa-sweetheart-luna-ee');
        await equipmentPanel.getByLabel('전용장비 강화', { exact: true }).selectOption('10');
        await equipmentPanel.getByLabel(/Mage's Charm 성급/).fill('5');
        await equipmentPanel.getByLabel(/Mage's Charm 강화/).fill('9');
        assert.deepEqual((await readDraft()).participants[2].equipmentRanks['talisman-mages-charm'], { stars:5, enhancement:9 });
        await equipmentPanel.getByRole('button', { name: '장비 조건 원복', exact: true }).click();
        assert.deepEqual((await readDraft()).participants[2], imported);
        const skillPanel = page.getByRole('region', { name: '조립 참가자의 실험 스킬 강화' });
        const santaCannon = skillPanel.getByLabel('산타 캐논 강화', { exact: true });
        await santaCannon.selectOption('3');
        const skillEdit = (await readDraft()).participants[2];
        assert.equal(skillEdit.levels['santa-cannon'], '3');
        assert.deepEqual(skillEdit.assembledSkillBaseline, imported.levels);
        assert.deepEqual(skillEdit.stats, imported.stats);
        assert.deepEqual(skillEdit.imported, imported.imported);
        await button('산타 캐논 강화 원복').click();
        assert.deepEqual((await readDraft()).participants[2].levels, imported.levels);
        await skillPanel.getByLabel('일괄 강화 단계', { exact: true }).selectOption('max');
        await skillPanel.getByRole('button', {name:'강화 일괄 적용', exact:true}).click();
        const bulkEdit = (await readDraft()).participants[2];
        assert.equal(bulkEdit.levels['santa-cannon'], '5');
        assert.equal(bulkEdit.levels['gifty-holiday'], '5');
        assert.deepEqual(bulkEdit.assembledSkillBaseline, imported.levels);
        await button('스킬 강화 모두 원복').click();
        assert.deepEqual((await readDraft()).participants[2].levels, imported.levels);
        // The shared account entry loads the unit and referenced talisman together.
        assert((await readDraft()).libraryRoots.includes('outerplane/talisman-mages-charm'));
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
        assert.equal(edited.assembledBaseline.version, 2);
        const advanced = page.getByText('고급 가상 스탯', { exact: true });
        const crit = page.getByRole('textbox', { name: '가상 치명 확률', exact: true });
        assert(!(await crit.isVisible()));
        await advanced.click();
        const statEdits = ['방어력', '치명 확률', '치명 피해', '효과 적중', '효과 저항', '관통력',
            '피해 증가', '피해 감소', '치명 피해 감소', '최종 피해 증가', '최종 피해 감소'];
        const dslKeys = ['defense', 'critical_rate', 'critical_damage', 'effectiveness', 'resilience', 'penetration',
            'damage_increase', 'damage_reduction', 'critical_damage_reduction', 'final_damage_increase', 'final_damage_reduction'];
        const values = ['211', '35%', '155%', '112', '93', '15%', '20%', '25%', '12%', '8%', '5%'];
        for (const [i, field] of statEdits.entries())
            await page.getByRole('textbox', { name: '가상 ' + field, exact: true }).fill(values[i]);
        const imaginary = (await readDraft()).participants[2];
        const fighter3 = (await generated()).split('\n').find(line => line.includes('(fighter fighter-3 '));
        for (const [i, key] of dslKeys.entries()) {
            assert.equal(imaginary.assembledBaseline[key], imported.stats[key]);
            assert(fighter3.includes('(' + key + ' ' + values[i] + ')'), key);
        }
        assert.equal(imaginary.stats.growth, imported.stats.growth);
        await button('전투 시작').click();
        await page.getByTestId('unit-fighter-3').getByText(/250/).first().waitFor();
        await button('시나리오 빌더').click();
        for (const field of ['속도', '공격력', '최대 HP', ...statEdits]) await button('가상 ' + field + ' 원복').click();
        assert.deepEqual((await readDraft()).participants[2].stats, imported.stats);
        assert.match(await generated(), /\(fighter fighter-3 .*\(stat_source assembled\)/);
        await button('전투 시작').click();
        await page.getByTestId('unit-fighter-3').waitFor();
        assert.deepEqual(errors, []);
        console.log(`Chromium (${location}): unowned lineup and training dummy, bulk skill reset, assembled virtual stats/HP guard and undo.`);
    } finally { await page.close(); }
    await verifyMissingImportedSkill(browser, url, location);
}

async function verifyMissingImportedSkill(browser, url, location) {
    const page = await browser.newPage();
    const button = name => page.getByRole('button', { name, exact: true });
    const readDraft = () => page.evaluate(key => JSON.parse(sessionStorage.getItem(key)), draftKey);
    try {
        await page.goto(url);
        if (location === 'server') {
            await button('설정').click();
            await page.getByLabel('실행 위치', { exact: true }).selectOption('server');
            await page.getByRole('checkbox', { name: '계정 원본 및 인벤토리를 실행 서버로 보내기 허용' }).check();
        }
        await button('시나리오 빌더').click();
        await button('보유에서 추가').click();
        await page.getByText('OUTERPLANE 계정 가져오기', { exact: true }).click();
        await page.locator('input[name=tables]').setInputFiles(gear.inventory.files.filter(row => !/^(user_|synchro)/.test(row.file))
            .map(row => json(row.file, row.source)));
        await page.locator('input[name=account]').setInputFiles(gear.inventory.files.filter(row => /^(user_|synchro)/.test(row.file))
            .map(row => {
                if (row.file !== 'user_character.json') return json(row.file, row.source);
                const snapshot = JSON.parse(row.source);
                delete snapshot.CharList[0].First;
                return json(row.file, JSON.stringify(snapshot));
            }));
        await button('스탯 조립').click();
        await page.getByLabel('보유 캐릭터', { exact: true }).selectOption('1');
        const add = button('아군에 보유 캐릭터 추가');
        await page.getByText(/미확인 스킬 단계는 편성에서 실험값으로 정할 수 있습니다/).waitFor();
        assert(await add.isDisabled());
        await page.getByRole('checkbox', { name: '이 캐릭터의 부분 결과 사용', exact: true }).check();
        await add.click();
        await page.waitForFunction(key=>JSON.parse(sessionStorage.getItem(key))?.participants.length===1,draftKey);
        await button('가져오기 닫기').click();
        await page.getByText(/원본에서 확인되지 않은 강화 슬롯: S1/).waitFor();
        const original = (await readDraft()).participants[0];
        assert.equal(original.levels['santa-cannon'], undefined);
        assert.deepEqual(original.missingImportedSkillSlots, [1]);
        const skill = page.getByLabel('산타 캐논 강화', { exact: true });
        assert.equal(await skill.inputValue(), '');
        await skill.selectOption('1');
        const edited = (await readDraft()).participants[0];
        assert.equal(edited.levels['santa-cannon'], '1');
        assert.equal(edited.assembledSkillBaseline['santa-cannon'], undefined);
        await button('산타 캐논 강화 원복').click();
        assert.equal(await skill.inputValue(), '');
        assert.equal((await readDraft()).participants[0].levels['santa-cannon'], undefined);
        console.log(`Chromium (${location}): an unrecorded level remains distinct from explicit experimental Lv 1 after reset.`);
    } finally { await page.close(); }
}
