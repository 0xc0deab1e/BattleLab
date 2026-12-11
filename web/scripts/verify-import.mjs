import assert from 'node:assert/strict';
import { readFile, readdir } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { createServer } from 'vite';
import { nativeRuntime } from './native-runtime.mjs';

const root = process.env.BATTLELAB_IMPORT_KIT;
assert(root, 'Set BATTLELAB_IMPORT_KIT to the local input kit.');
const web = fileURLToPath(new URL('../', import.meta.url));
const list = async folder => (await readdir(path.join(root, folder))).filter(file => file.endsWith('.json'))
    .map(file => path.join(root, folder, file));
const tables = await list('static');
const account = await list('account');
const files = await Promise.all([...tables, ...account].map(async file => ({ file: path.basename(file), source: await readFile(file, 'utf8') })));
const metadata = JSON.parse(files.find(file => file.file === 'version.json').source);
const request = { op: 'import_outerplane', files, version: { schema: metadata.schema, resource: metadata.resVersion, hash: metadata.hash } };
const data = reply => {
    assert(reply.ok, reply.error?.message ?? 'Runtime request failed');
    return reply.data;
};
const native = nativeRuntime();
let server;
let browser;
try {
    const roster = data(await native.request(request));
    assert.equal(roster.characters.length, 78);
    assert.equal(roster.characters.filter(row => row.complete).length, 73);
    assert(roster.characters.some(row => row.contentId && row.stats));
    assert(roster.characters.some(row => row.fusionDefinitionId && row.contentId));
    server = await createServer({ root: web, server: { host: '127.0.0.1', port: 0, hmr: false, watch: null } });
    await server.listen();
    browser = await chromium.launch();
    const page = await browser.newPage();
    await page.goto(server.resolvedUrls.local[0]);
    const wasm = input => page.evaluate(async input => {
        const { BattleLabClient } = await import('/src/wasm/client.ts');
        globalThis.importTestClient ??= new BattleLabClient();
        return (await globalThis.importTestClient.request(input)).response;
    }, input);
    assert.deepEqual(data(await wasm(request)), roster);
    // A fully registered roster need not contain an unsupported account character.
    // Check that fallback explicitly, without modifying any file in the import kit.
    const unknownId = 2147483647;
    const unknownRequest = { ...request, files: request.files.map(file => {
        if (file.file !== 'user_character.json') return file;
        const snapshot = JSON.parse(file.source);
        snapshot.CharList[0] = { ...snapshot.CharList[0], CharID: unknownId, FusionCharID: 0 };
        return { ...file, source: JSON.stringify(snapshot) };
    }) };
    const withUnknown = data(await native.request(unknownRequest));
    const unknown = withUnknown.characters.find(row => row.definitionId === unknownId);
    assert(unknown);
    assert.equal(unknown.contentId, null);
    assert.deepEqual(data(await wasm(unknownRequest)), withUnknown);
    const partial = roster.characters.find(row => row.stats && row.diagnostics.some(d => d.code === 'effective-level-unverified'));
    const override = { ...request, overrides: [{ position: partial.position, level: partial.progress.earnedLevel }] };
    const overridden = data(await native.request(override));
    assert.equal(overridden.characters.find(row => row.position === partial.position).complete, true);
    assert.deepEqual(data(await wasm(override)), overridden);
    const limit = { ...request, files: [{ file: 'test.json', source: ' '.repeat(4194305) }] };
    const limited = await native.request(limit);
    assert.equal(limited.error?.code, 'import_error');
    assert.deepEqual((await wasm(limit)).error, limited.error);

    await page.getByRole('button', { name: '시나리오 빌더', exact: true }).click();
    await page.getByRole('button', { name: '보유에서 추가', exact: true }).click();
    await page.getByText('OUTERPLANE 계정 가져오기', { exact: true }).click();
    await page.locator('input[name=tables]').setInputFiles(tables);
    await page.locator('input[name=account]').setInputFiles(account);
    await page.getByRole('button', { name: '스탯 조립', exact: true }).click();
    await page.getByText('OUTERPLANE 계정 가져오기 · 78명', { exact: true }).waitFor();
    const selector = page.getByLabel('보유 캐릭터', { exact: true });
    const addable = roster.characters.filter(row => row.contentId && row.complete && row.skillLevels.every(level => level >= 1 && level <= 5));
    assert(addable.length > 0);
    const savedDraft = () => page.evaluate(() => JSON.parse(sessionStorage.getItem('battlelab.builder.v1')));
    const add = async (side, index) => {
        await selector.selectOption(String(addable[index].position));
        await page.getByRole('button', { name: side + '에 보유 캐릭터 추가', exact: true }).click();
    };
    await add('아군', 0);
    await page.waitForFunction(() => JSON.parse(sessionStorage.getItem('battlelab.builder.v1')).participants.length === 1);
    await page.getByLabel('추가할 진영').selectOption('1');
    await add('적군', Math.min(1, addable.length - 1));
    await page.waitForFunction(() => JSON.parse(sessionStorage.getItem('battlelab.builder.v1')).participants.length === 2);
    const gear = new Set([0, Math.min(1, addable.length - 1)].flatMap(index => addable[index].sharedEquipment ?? []));
    if (gear.size) {
        await page.getByText('콘텐츠 라이브러리', { exact: true }).click();
        await page.getByLabel('콘텐츠 유형').selectOption('equipment');
        for (const id of gear) {
            await page.getByLabel('공통 장비 검색').fill(id);
            await page.getByRole('button', { name: '문서 선택', exact: true }).click();
            await page.getByRole('button', { name: 'outerplane/' + id + ' 분리' }).waitFor();
        }
    }
    const draft = await savedDraft();
    assert.equal(draft.participants[0].stats.max_hp, addable[0].stats.max_hp);
    assert.equal(draft.participants[0].stats.growth, String(addable[0].progress.displayStars));
    assert.equal(draft.participants[0].imported.progress.transcendence, addable[0].progress.transcendence);
    await page.locator('input[name=account]').setInputFiles({ name: 'user_character.json', mimeType: 'application/json', buffer: Buffer.from('{') });
    await page.getByRole('button', { name: '스탯 조립', exact: true }).click();
    await page.getByText('계정 데이터를 가져오지 못했습니다. 파일과 오류 내용을 확인하세요.').first().waitFor();
    assert.equal(await selector.locator('option').count(), 78);
    assert.deepEqual(await savedDraft(), draft);
    await page.getByRole('button', { name: '전투 시작', exact: true }).click();
    await page.getByTestId('unit-fighter-2').waitFor();
    const record = await page.evaluate(() => sessionStorage.getItem('battlelab.kifu.v1'));
    assert(record?.includes('(stat_source assembled)'));
    assert(!record.includes('CharUID') && !record.includes('ItemList'));

    await page.getByRole('button', { name: '시나리오 빌더', exact: true }).click();
    const snapshot = name => JSON.parse(files.find(file => file.file === name).source);
    const chosen = addable[0];
    const character = snapshot('user_character.json').CharList[chosen.position - 1];
    const synchro = snapshot('synchro_info.json');
    synchro.SynchroList[0].CharUID = character.CharUID;
    const replacement = await Promise.all(account.map(async file => ({
        name: path.basename(file), mimeType: 'application/json',
        buffer: path.basename(file) === 'synchro_info.json' ? Buffer.from(JSON.stringify(synchro)) : await readFile(file)
    })));
    await page.locator('input[name=account]').setInputFiles(replacement);
    await page.getByRole('button', { name: '스탯 조립', exact: true }).click();
    const row = selector.locator(`option[value="${chosen.position}"]`);
    await page.waitForFunction(position => document.querySelector(`select[aria-label="보유 캐릭터"] option[value="${position}"]`)?.textContent.includes('부분 결과'), chosen.position);
    await selector.selectOption(String(chosen.position));
    const addPartial = page.getByRole('button', { name: '적군에 보유 캐릭터 추가', exact: true });
    assert(await addPartial.isDisabled());
    await page.getByLabel('이 캐릭터의 부분 결과 사용').check();
    assert(await addPartial.isEnabled());
    await page.getByLabel('유효 레벨', { exact: true }).fill(String(chosen.progress.effectiveLevel));
    await page.getByRole('button', { name: '유효 레벨 적용', exact: true }).click();
    await page.waitForFunction(position => document.querySelector(`select[aria-label="보유 캐릭터"] option[value="${position}"]`)?.textContent.includes('계산 완료'), chosen.position);
    assert((await row.textContent()).includes('계산 완료'));
    assert.deepEqual(await savedDraft(), draft);
    assert.equal(await page.evaluate(() => sessionStorage.getItem('battlelab.kifu.v1')), record);
    console.log(`Import parity and builder: ${roster.characters.length} characters, ${addable.length} complete mapped, 2 participants prepared. Replacement, partial consent, and overrides passed.`);
} finally {
    native.close();
    await browser?.close();
    await server?.close();
}
