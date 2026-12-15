import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { verifyDisplayPowerComparison } from './verify-display-power-comparison.mjs';

const gear = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
const reference = Object.fromEntries(gear.inventory.files.map(({ file, source }) => [file, JSON.parse(source)]));
const weapon = reference['user_item.json'].ItemList[0];
const bareWeapon = { ...weapon, SubOptionList: [] };
const gearItem = (id, definition, options = {}) => ({ ...bareWeapon, ItemUID: id, ItemID: definition,
    OptionList: [], ...options });
const statsFile = (object, name = 'observation.json') =>
    ({ name, mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(object)) });

function input({ items, star, editTables } = {}) {
    const snapshot = structuredClone(reference);
    if (items !== undefined) snapshot['user_item.json'].ItemList = items;
    if (star !== undefined) snapshot['user_character.json'].CharList[0].TransStar = star;
    if (editTables) editTables(snapshot);
    return { op: 'import_outerplane', version: gear.inventory.version,
        files: Object.entries(snapshot).map(([file, value]) => ({ file, source: JSON.stringify(value) })) };
}

function verified(reply, expected) {
    assert(reply.ok, reply.error?.message);
    const rows = reply.data.characters;
    const santa = rows.find(row => row.definitionId === 2000125);
    assert(santa);
    for (const [key, value] of Object.entries(expected.stats)) assert.equal(santa.stats[key], value);
    assert.equal(santa.complete, expected.complete !== false);
    if (expected.diagnostic) assert(santa.diagnostics.some(row => row.code === expected.diagnostic));
    if (expected.shared) assert(santa.sharedEquipment.includes(expected.shared));
    assert.equal(santa.displayPower.model, 'gear-solver-cformula-1.4.9');
    assert(Number.isSafeInteger(santa.displayPower.value) && santa.displayPower.value > 0);
    assert.equal(santa.displayPower.complete, false, 'D34 fixture does not supply chain skill level');
    assert(santa.displayPower.omissions.includes('skill-chain-passive'));
    return reply.data;
}

export async function verifyStatComparison(browser, url, native, setup = async () => {}) {
    const page = await browser.newPage();
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    const request = input();
    const section = page.getByRole('region', { name: '게임 화면 스탯 대조' });
    const details = page.getByText('게임 화면 스탯 대조', { exact: true });
    const prepare = async source => {
        await page.locator('input[name=tables]').setInputFiles(source.files.filter(row => !/^(user_|synchro)/.test(row.file))
            .map(row => ({ name: row.file, mimeType: 'application/json', buffer: Buffer.from(row.source) })));
        await page.locator('input[name=account]').setInputFiles(source.files.filter(row => /^(user_|synchro)/.test(row.file))
            .map(row => ({ name: row.file, mimeType: 'application/json', buffer: Buffer.from(row.source) })));
        await page.getByRole('button', { name: '스탯 조립', exact: true }).click();
        await page.getByRole('button', { name: '스탯 조립', exact: true }).waitFor();
        await page.getByLabel('보유 캐릭터', { exact: true }).selectOption('1');
        await details.click();
    };
    const cells = label => section.locator('tr').filter({ has: page.getByRole('rowheader', { name: label, exact: true }) });
    const valueIn = async (label, contents) => {
        const texts = await cells(label).getByRole('cell').allTextContents();
        assert.deepEqual(texts.slice(1), contents, label);
    };
    try {
        const cases = [
            ['no gear', input({items: []}), { stats: { max_hp: '501', attack: '101', defense: '11', speed: '172',
                critical_rate: '0.05', critical_damage: '1.5', effectiveness: '10', resilience: '10', penetration: '0' } }],
            ['ordinary weapon', input({items: [bareWeapon]}), { stats: { attack: '141', speed: '172' } }],
            ['ordinary enhancement', input({items: [{ ...bareWeapon, Exp: 200 }]}), { stats: { attack: '173' } }],
            ['four-piece speed', input({items: [bareWeapon, gearItem(401, 202), gearItem(402, 203), gearItem(403, 204)]}),
                { stats: { attack: '141', speed: '215', critical_rate: '0.05' } }],
            ['gem only', input({items: [gearItem(401, 201, {SubOptionList: [{OptionID: 13, Level: 0, BaseLevel: 0}]})]}),
                { stats: { attack: '101', critical_rate: '0.075' } }],
            // Character-table 25% is normalized to 250‰; truncate 101 × 1.25, then add the +3 skill passive.
            ['transcendence only', input({items: [], star: 7}), { stats: { attack: '129' } }],
            ['exclusive below threshold', input({items: [gearItem(401, 206)], editTables: tables => {
                tables['ee-passives.json'][2000125] = [{ st: 'ST_ATK', ap: 'add', v: 17, levelThreshold: 2 }];
            }}), { stats: { attack: '101' } }],
            ['exclusive reached threshold', input({items: [gearItem(401, 206, { Exp: 200 })], editTables: tables => {
                tables['ee-passives.json'][2000125] = [{ st: 'ST_ATK', ap: 'add', v: 17, levelThreshold: 2 }];
            }}), { stats: { attack: '118' } }],
            ['talisman assembly and shared mapping', input({items: [gearItem(401, 95083, {OptionList: [11]})]}),
                { stats: { attack: '141' }, shared: 'talisman-mages-charm' }],
            ['supported numeric special option', input({items: [gearItem(401, 207, {
                SingularityStep: 1, SingularityOptionID: 17
            })], editTables: tables => {
                tables['singularity-options.json'][17] = { st: 'ST_ATK', ap: 'add', v: 8 };
            }}), { stats: { attack: '109' } }],
            ['combined', request, { stats: { attack: '141', speed: '230', critical_rate: '0.075' } }],
            ['unsupported option', input({items: [gearItem(401, 201, {OptionList: [99999]})]}),
                { stats: { attack: '101' }, complete: false, diagnostic: 'missing-main-option' }]
        ];
        await setup(page);
        await page.goto(url);
        await page.getByRole('button', { name: '내 계정', exact: true }).click();
        await page.getByText('OUTERPLANE 계정 가져오기', { exact: true }).click();
        for (const [label, scenario, expected] of cases) {
            try {
                const result = verified(await native(scenario), expected);
                const wasm = await page.evaluate(async scenario => {
                    const { BattleLabClient } = await import('/src/wasm/client.ts');
                    window.statTestClient ??= new BattleLabClient();
                    return (await window.statTestClient.request(scenario)).response;
                }, scenario);
                assert.deepEqual(verified(wasm, expected), result);
            } catch (error) { throw new Error('Synthetic D34 case: ' + label, { cause: error }); }
        }

        await prepare(request);
        const power = (await native(request)).data.characters.find(row => row.definitionId === 2000125).displayPower.value;
        await valueIn('전투력', [String(power), '—', '—']);
        await section.getByLabel('관측 전투력', { exact: true }).fill(String(power));
        await valueIn('전투력', [String(power), '0', '0%']);
        await valueIn('공격력', ['141', '—', '—']);
        await valueIn('치명타 피해 (%)', ['150%', '—', '—']);
        await section.getByLabel('관측 공격력', { exact: true }).fill('140');
        await valueIn('공격력', ['141', '1', '0.7143%']);
        await section.getByLabel('관측 치명타 확률', { exact: true }).fill('7.4%');
        await valueIn('치명타 확률 (%)', ['7.5%', '0.1%p', '1.3514%']);
        await section.getByLabel('관측 관통', { exact: true }).fill('0');
        await valueIn('관통 (%)', ['0%', '0%p', '—']);
        await section.getByLabel('관측 최대 HP', { exact: true }).fill('5,000');
        assert.equal(await section.getByLabel('관측 최대 HP', { exact: true }).getAttribute('aria-invalid'), 'true');
        await valueIn('최대 HP', ['501', '—', '—']);

        const witness = { format: 'battlelab-outerplane-stat-observation', version: 1,
            source: 'synthetic-fixture', gameVersion: 'D34-only-local-version',
            character: { definitionId: 2000125, effectiveDefinitionId: 2000125 },
            stats: { attack: '141', speed: '229', critical_rate: '7.5%', battle_power: String(power) } };
        const upload = value => section.getByLabel('관측 JSON', { exact: true }).setInputFiles(statsFile(value));
        await upload(witness);
        await section.getByText(/리소스 버전 표기 불일치/).waitFor();
        await valueIn('속도', ['230', '1', '0.4367%']);
        await valueIn('전투력', [String(power), '0', '0%']);
        assert.equal(await section.getByLabel('관측 출처').inputValue(), 'synthetic-fixture');
        assert(!await page.evaluate(() => JSON.stringify(sessionStorage).includes('D34-only-local-version')));
        await upload({ ...witness, character: { ...witness.character, effectiveDefinitionId: 2000099 } });
        await section.getByRole('alert').getByText(/정의 ID가 현재 선택과 다릅니다/).waitFor();
        await upload({ ...witness, version: 2 });
        await section.getByRole('alert').getByText(/형식 또는 버전/).waitFor();
        await upload({ ...witness, stats: { ...witness.stats, CharUID: '101' } });
        await section.getByRole('alert').getByText(/형식 또는 버전/).waitFor();
        assert.equal(await section.getByLabel('관측 공격력', { exact: true }).inputValue(), '141');

        const roster = page.getByLabel('보유 캐릭터', { exact: true });
        await roster.selectOption('2');
        await details.click();
        assert.equal(await section.getByLabel('관측 공격력', { exact: true }).inputValue(), '');
        await roster.selectOption('1');
        await details.click();
        assert.equal(await section.getByLabel('관측 공격력', { exact: true }).inputValue(), '141');

        await prepare(cases.at(-1)[1]);
        await section.getByLabel('관측 공격력', { exact: true }).fill('101');
        await section.getByRole('status').getByText(/부분 결과.*수치 일치 1개/).waitFor();
        await valueIn('공격력', ['101', '0', '0%']);
        assert.deepEqual(errors, []);
        console.log('D34 Chromium stat observations and Native/WASM parity: ' + cases.length + ' synthetic assembly cases.');
        await verifyDisplayPowerComparison(browser, url, native);
    } finally {
        await page.close();
    }
}
