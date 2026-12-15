import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

const { inventory } = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
const account = row => /^(user_|synchro)/.test(row.file);
const candidateBuff = [{ stat: 'ST_ATK', apply: 'OAT_ADD', value: 60 }];
const files = changed => inventory.files.map(row => {
    let data;
    if (row.file === 'trust-buffs.json') data = candidateBuff;
    else if (changed && row.file === 'user_character.json') {
        data = JSON.parse(row.source);
        data.CharList[0].Exp = 900;
    } else if (changed && row.file === 'user_item.json') {
        data = JSON.parse(row.source);
        const weapon = data.ItemList.find(row => row.ItemUID === 301);
        weapon.Exp = 200;
    }
    return data ? { file: row.file, source: JSON.stringify(data) } : row;
});
const upload = row => ({ name: row.file, mimeType: 'application/json', buffer: Buffer.from(row.source) });
const request = (changed, affinity) => ({ op: 'import_outerplane', version: inventory.version,
    files: files(changed), ...(affinity !== undefined && { displayPowerAffinityAt: affinity }) });
const signed = delta => delta > 0 ? `+${delta}` : String(delta);

export async function verifyDisplayPowerComparison(browser, url, native, setup = async () => {}) {
    const call = async (changed, affinity) => {
        const reply = await native(request(changed, affinity));
        assert(reply.ok, JSON.stringify(reply.error));
        return reply.data.characters;
    };
    const a = await call(false), b = await call(true), preview = await call(true, 1);
    const score = rows => rows.reduce((sum, row) => sum + row.displayPower.value, 0);
    assert.notEqual(score(a), score(b));
    assert.notEqual(a[0].progress.effectiveLevel, b[0].progress.effectiveLevel);
    assert.notEqual(a[0].gear[0].enhancement, b[0].gear[0].enhancement);
    assert.deepEqual(preview[0].stats, b[0].stats);
    assert.equal(preview[0].displayPower.value, b[0].displayPower.value);
    assert.equal(b[0].displayPower.affinityHypotheses, undefined);
    assert.equal(preview[1].displayPower.affinityHypotheses, undefined);
    assert.equal((await native(request(true, 99))).ok, false, 'Out-of-roster affinity target should fail');
    const [trial] = preview[0].displayPower.affinityHypotheses;
    assert.equal(trial.stat, 'ST_ATK');

    const page = await browser.newPage();
    page.setDefaultTimeout(15000);
    const button = name => page.getByRole('button', { name, exact: true });
    const section = page.getByRole('region', { name: '개인·편성 전투력 비교' });
    const pair = async label => {
        for (const id of ['1', '2']) {
            await section.getByLabel('비교 편성 캐릭터').selectOption(id);
            await button('비교 편성에 추가').click();
        }
        await button(`구성 ${label}에 담기`).click();
    };
    const load = async changed => {
        await page.locator('input[name=tables]').setInputFiles(files(changed).filter(row => !account(row)).map(upload));
        await page.locator('input[name=account]').setInputFiles(files(changed).filter(account).map(upload));
        await button('저장 없이 비교용으로 불러오기').click();
        await page.getByLabel('보유 캐릭터', { exact: true }).selectOption('1');
    };
    try {
        await page.goto(url);
        await setup(page);
        await button('내 계정').click();
        await page.getByText('OUTERPLANE 계정 가져오기', { exact: true }).click();
        await load(false);
        await page.getByText('개인·편성 전투력 비교', { exact: true }).click();
        await pair('A');
        await section.getByRole('cell', { name: String(score(a)), exact: true }).waitFor();
        await load(true);
        await pair('B');
        await section.getByRole('cell', { name: String(score(b)), exact: true }).waitFor();
        await section.getByText(`B − A: ${signed(score(b) - score(a))} · 부분 계산 포함`, { exact: true }).waitFor();
        await page.getByText('애정도 수치 민감도 · 가설', { exact: true }).click();
        await button('선택 캐릭터 가설 계산').click();
        await section.getByText(`공격력 +60: ${trial.value} (${signed(trial.value - b[0].displayPower.value)})`, { exact: true }).waitFor();
        await section.getByRole('cell', { name: String(score(b)), exact: true }).waitFor();
        console.log(`Display power A/B ${score(a)} → ${score(b)}; explicit affinity trial ${trial.value}; roster baseline unchanged.`);
    } finally { await page.close(); }
}
