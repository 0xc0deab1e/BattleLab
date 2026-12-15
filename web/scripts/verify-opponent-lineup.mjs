import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';

const host = await browserHost(fileURLToPath(new URL('../', import.meta.url)), true);
let browser;
try {
    await host.listen();
    const url = host.resolvedUrls.local[0];
    const contentVersion = (await (await fetch(new URL('library/index.json', url))).json())
        .packs.find(pack => pack.id === 'outerplane').version;
    browser = await chromium.launch({ executablePath: process.env.BATTLELAB_CHROMIUM });
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.goto(url);
    const button = name => page.getByRole('button', { name, exact: true });
    await button('설정').click();
    await page.getByLabel('실행 위치', { exact: true }).selectOption('server');
    await button('시나리오 빌더').click();
    await page.getByText('정제된 상대 편성 가져오기', { exact: true }).click();
    const input = page.getByLabel('정제된 상대 편성 JSON', { exact: true });
    const add = button('미리 본 상대 편성을 적군에 추가');
    const card = (speed, version = contentVersion) => ({
        format: 'battlelab-outerplane-assembled-card', version: 1, source: 'stat-assembly', units: 'battlelab-dsl-v1',
        dataVersion: { schema: 1, resource: 'synthetic', hash: 'opponent-lineup' },
        content: { pack: 'outerplane', version, definition: 'santa-sweetheart-luna' },
        identity: { definitionId: 2000125, effectiveDefinitionId: 2000125, fusionDefinitionId: null },
        progress: { earnedLevel: 60, effectiveLevel: 60, maximumLevel: 100, transcendence: 3, displayStars: 3, plusSteps: 0 },
        stats: { attack: '140', defense: '100', max_hp: '5000', speed, critical_rate: '0.05', critical_damage: '1.5',
            effectiveness: '0', resilience: '0', penetration: '0', damage_increase: '0', damage_reduction: '0', critical_damage_reduction: '0' },
        skillLevels: [null, 1, 2], levels: { 'santas-spree': 1, 'gifty-holiday': 2 },
        effects: [{ id: 'talisman-mages-charm', rank: { stars: 6, enhancement: 9 }, shared: true }],
        complete: false, diagnosticCount: 1
    });
    const lineup = (...participants) => ({ format: 'battlelab-outerplane-opponent-lineup', version: 1, participants });
    const upload = value => input.setInputFiles({ name: 'anonymous-lineup.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(value)) });
    const read = () => page.evaluate(() => JSON.parse(sessionStorage.getItem('battlelab.builder.v1'))?.participants ?? []);

    await upload({ CharList: [], ItemList: [] });
    await page.getByRole('alert').filter({ hasText: /상대 편성 v1/ }).waitFor();
    assert(await add.isDisabled());

    await upload(lineup({ slot: 1, card: card('190') }, { slot: 1, card: card('191') }));
    await page.getByRole('alert').filter({ hasText: /participants/ }).waitFor();
    assert(await add.isDisabled());

    await upload(lineup({ slot: 1, card: card('190') }, { slot: 2, card: card('191', 'unknown-version') }));
    await add.click();
    await page.getByRole('alert').filter({ hasText: /버전이 현재 도감과 일치/ }).waitFor();
    assert.deepEqual(await read(), [], 'the whole ordered envelope is rejected on incompatible content');

    const missing = card('191');
    delete missing.stats.critical_rate;
    await upload(lineup({ slot: 1, card: card('190') }, { slot: 2, card: missing }));
    await add.click();
    await page.getByRole('alert').filter({ hasText: /필요한 조립 스탯이 없습니다/ }).waitFor();
    assert.deepEqual(await read(), []);

    await upload(lineup({ slot: 2, card: card('191') }, { slot: 1, card: card('190') }));
    await page.getByText(/속도 190 · 부분 계산 · 미확인 강화/).waitFor();
    await add.click();
    await page.waitForFunction(() => JSON.parse(sessionStorage.getItem('battlelab.builder.v1'))?.participants.length === 2);
    const participants = await read();
    assert.deepEqual(participants.map(row => [row.team, row.stats.speed]), [['red', '190'], ['red', '191']]);
    for (const row of participants) {
        assert.deepEqual(row.missingImportedSkillSlots, [1]);
        assert.equal(row.levels['santa-cannon'], undefined);
        assert.equal(row.equipmentRanks['talisman-mages-charm'].enhancement, 9);
        assert.equal(row.stats.growth, '3');
        assert.equal(row.imported.evidence, 'ImportedAssembledCard');
    }
    await upload(lineup({ slot: 1, card: card('192') }));
    assert(await add.isDisabled(), 'do not reorder or replace the existing enemy side implicitly');
    assert.deepEqual(await read(), participants);
    assert.deepEqual(errors, []);
    console.log('Opponent lineup: anonymous schema, order, missing skills, equipment, atomic failures and occupied side verified.');
} finally {
    try { await browser?.close(); }
    finally { await host.close(); }
}
