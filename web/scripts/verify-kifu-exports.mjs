import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { createServer } from 'vite';

const web = fileURLToPath(new URL('../', import.meta.url));
const dev = await createServer({ root: web, server: { host: '127.0.0.1', port: 0 } });
await dev.listen();
const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH });
try {
    const page = await browser.newPage();
    page.setDefaultTimeout(120_000);
    page.on('console', entry => { if (entry.text().startsWith('kifu regression:')) console.log(entry.text()); });
    const url = dev.resolvedUrls.local[0];
    await page.goto(url);
    const result = await page.evaluate(async () => {
        const { makeStore } = await import('/src/simulator/store.ts');
        const { compactRecord, missingObservationOwners, observationsAt } = await import('/src/simulator/kifu.ts');
        const store = makeStore();
        const documents = [{ file: 'long-kifu.battle', source: `
            (unit dummy (stats (speed 100) (max_hp 1000))
              (skill wait (input_targets none))
              (skill alt (input_targets none)))
            (scenario (seed 42) (max_turns 160)
              (fighter blue-dummy dummy blue)
              (fighter red-dummy dummy red))
        ` }];
        const get = () => {
            const s = store.getState();
            if (s.error) throw Error(s.error.message);
            return s.record;
        };
        try {
            await store.start('prepare', documents);
            await store.advance();
            await store.submit({ skillId: 'alt', burstLevel: 0, targets: [] });
            const alternative = get().live.parent;
            store.viewAt('root');
            await store.completeView();
            for (let turn = 0; turn < 160; turn++) {
                await store.submit({ skillId: 'wait', burstLevel: 0, targets: [] }, 'manual', true);
                get();
                await store.completeView();
                get();
            }
            const full = get();
            console.log('kifu regression: synthetic 160-turn recording generated');
            const light = compactRecord(full);
            const signature = record => JSON.stringify([
                record.initial, Object.entries(record.nodes).map(([id, node]) => [id, node.frames]),
                Object.entries(record.transitions).map(([id, row]) => [id, row.frames]),
            ]);
            if (missingObservationOwners(full).length || !missingObservationOwners(light).length) throw Error('unexpected frame coverage');
            // No local persistence: the explicit full export is independent of the tab's quota.
            window.recordExportFixture = { full, light, alternative };
            const compactAgain = await store.fullRecording(light);
            if (store.getState().record !== full) throw Error('replay replaced the active record');
            if (!compactAgain || signature(full) !== signature(compactAgain)) throw Error('recorded frames were not recovered exactly');
            console.log('kifu regression: all frames restored; checking mismatch and version');
            const broken = { ...light, nodes: { ...light.nodes, [alternative]: { ...light.nodes[alternative], check: 'wrong' } } };
            if (await store.fullRecording(broken) || !store.getState().error?.message.includes('일치하지 않습니다'))
                throw Error('hash mismatch was ignored');
            if (await store.fullRecording({ ...light, engine: 'old' }) || store.getState().error?.code !== 'incompatible_engine')
                throw Error('old engine acquired an inaccurate full export');
            return { actions: Object.keys(full.nodes).length, points: ['root', ...Object.keys(full.nodes)].reduce((n, id) => n + observationsAt(full, id).length, 0) };
        } finally { store.terminate(); }
    });
    assert.equal(result.actions, 161);
    assert(result.points > 320);

    // Exercise the real download actions; seed the tab with a legacy compacted
    // recording so a full download has to reconstruct observations.
    await page.evaluate(() => {
        const { light } = window.recordExportFixture;
        sessionStorage.setItem('battlelab.kifu.v1', JSON.stringify(light));
    });
    await page.reload();
    const button = name => page.getByRole('button', { name, exact: true });
    await button('전투 시뮬레이터').click();
    const readDownload = async name => {
        const [file] = await Promise.all([page.waitForEvent('download', { timeout: 120_000 }), button(name).click()]);
        return JSON.parse(await readFile(await file.path(), 'utf8'));
    };
    const light = await readDownload('경량 기보 저장');
    assert.equal(light.initial.length, 0);
    assert.equal(Object.keys(light.nodes).length, result.actions);
    const full = await readDownload('전체 기보 저장');
    assert.equal(full.initial.length > 0, true);
    assert.equal(Object.values(full.nodes).every(node => node.frames.length > 0), true);
    assert.equal(Object.values(full.transitions).every(row => !row.advances || row.frames.length), true);
    assert.deepEqual(Object.values(full.nodes).map(node => node.check), Object.values(light.nodes).map(node => node.check));
    await page.getByLabel('기보 파일', { exact: true }).setInputFiles({
        name: 'light-kifu.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(light))
    });
    await page.getByTestId('playback-position').waitFor();
    await page.locator('#status').filter({ hasText: /^실행 가능$/ }).waitFor();
    assert.equal(await page.getByTestId('runtime-error').count(), 0);
    console.log(`Chromium: ${result.actions} actions, ${result.points} verified frames, main + alternate, compact export/import, full download and corruption/build refusal.`);
} finally {
    await browser.close();
    await dev.close();
}
