import assert from 'node:assert/strict';

const roots = ['maxwell', 'mystic-sage-ame', 'beth', 'kanon', 'talisman-prophets-charm'].map(id => 'outerplane/' + id);
const fighter = (id, definition, team, stats = {}) => ({
    id, definition, team, stats, element: '', levels: {}, equipment: [], immunity: [], restrictions: []
});
const m = fighter('m', 'maxwell', 'blue', { gauge: '99', ap: '120' });
const a = fighter('a', 'mystic-sage-ame', 'blue', { gauge: '100' });
const r = fighter('r', 'beth', 'blue');
const k = { ...fighter('k', 'kanon', 'blue', { defense: '100' }), equipment: ['talisman-prophets-charm'],
    equipmentRanks: { 'talisman-prophets-charm': { stars: 6, enhancement: 10 } }, sharedEquipment: ['talisman-prophets-charm'] };
const foe = { ...fighter('x', 'reserve', 'red', { speed: '5', max_hp: '90000', defense: '85' }), weaknessGauge: '2' };
const first = { actor: 'a', skill: 'time-of-enlightenment', burst: '0', targets: '' };
const burst = { actor: 'm', skill: 'mana-converter', burst: '1', targets: '' };
const chain = { actor: 'm', skill: 'outerplane-pve-chain-open', burst: '0', targets: 'r a m k' };
const draft = { version: 1, seed: '19', limit: '2', teams: ['blue', 'red'], libraryRoots: [...roots, 'synthetic/reserve'],
    participants: [m, a, r, k, foe], pveInitialCp: '30', actions: [first, burst] };

export async function verifyBattleModes(browser, url, native, withWasm) {
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
    const button = name => page.getByRole('button', { name, exact: true });
    const field = name => page.getByLabel(name, { exact: true });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    async function setup(location) {
        await page.goto(url);
        await button('설정').click();
        await field('실행 위치').selectOption(location);
        await button('시나리오 빌더').click();
    }
    async function open(input) {
        await field('초안 파일').setInputFiles({ name: 'battle-mode.json', mimeType: 'application/json',
            buffer: Buffer.from(JSON.stringify(input)) });
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
    }
    async function validate() {
        await button('콘텐츠 검증').click();
        await button('편성 검증').click();
        await page.getByText(/검증 완료 · 5개 객체/).waitFor();
        const dsl = page.getByTestId('generated-dsl');
        if (!(await dsl.isVisible())) await page.getByText('생성 DSL 보기', { exact: true }).click();
        return dsl.textContent();
    }
    async function readBatch() {
        const batch = page.waitForResponse(response => response.request().method() === 'POST'
            && response.request().postData()?.includes('"op":"batch"'));
        await button('계획 일괄 실행').click();
        const response = await batch;
        const request = response.request().postDataJSON();
        const payload = await response.json();
        const result = payload.response ?? payload;
        assert(result.ok, JSON.stringify(result.error));
        return { request, result: result.data };
    }
    async function compare(batch, expected) {
        const nativeResult = await native(batch.request);
        assert(nativeResult.ok, JSON.stringify(nativeResult.error));
        const clean = ({ ms, runtimeMs, ...rest }) => rest;
        assert.deepEqual(clean(batch.result), clean(nativeResult.data));
        if (withWasm) {
            const wasm = await page.evaluate(async request => {
                const { WasmExecutionClient } = await import('/src/execution/client.ts');
                const client = new WasmExecutionClient();
                try { return (await client.request(request)).response; }
                finally { await client.close(); }
            }, batch.request);
            assert(wasm.ok, JSON.stringify(wasm.error));
            assert.deepEqual(clean(wasm.data), clean(nativeResult.data));
        }
        expected(batch.result);
    }
    try {
        await setup('server');
        await open(draft);
        const custom = await validate();
        assert(!/battle_mode|enable_rule|enable_chain|team_cp|weakness_gauge/.test(custom), custom);
        await field('전투 모드').selectOption('pvp');
        const pvp = await validate();
        assert.match(pvp, /\(battle_mode pvp\)/);
        assert.match(pvp, /\(team_cp blue 0 0\)/);
        assert.match(pvp, /\(team_cp red 0 0\)/);
        assert.match(pvp, /\(enable_rule outerplane-natural-turn-ap\)/);
        assert(!/enable_chain|weakness_gauge|pve-observed/.test(pvp), pvp);
        assert.equal(await field('아군 초기 CP').count(), 0);
        assert.equal(await field('최대 WG').count(), 0);
        const pvpRun = await readBatch();
        assert(!pvpRun.request.documents.some(doc => doc.file.includes('pve-observed-cp') || doc.file.includes('pve-chain-open')));
        await compare(pvpRun, ({ state, events }) => {
            assert.deepEqual(state.teamChainPointLimits, { blue: 0, red: 0 });
            assert.equal(state.teamChainPoints, undefined);
            assert.equal(state.units.find(unit => unit.id === 'm').actionPoints, 45); // 120 + 5 class AP - 80 B1
            assert(!state.units.some(unit => unit.weaknessGauge));
            assert(!events.some(event => ['chain_points_changed', 'weakness_gauge_changed', 'break_entered', 'chain_finished'].includes(event.kind)));
        });
        await button('시나리오 빌더').click();
        await button('전투 시작').click();
        await page.getByRole('region', { name: '전투 현황' }).waitFor();
        assert.equal(await page.getByRole('group', { name: '체인 공격' }).count(), 0);

        await button('시나리오 빌더').click();
        await open({ ...draft, mode: 'pve-observed', actions: [first, chain] });
        const pve = await validate();
        assert.match(pve, /\(battle_mode pve\)/);
        assert.match(pve, /\(team_cp blue 30\)/);
        assert.match(pve, /\(weakness_gauge 2\)/);
        assert.match(pve, /\(enable_chain outerplane-pve-chain-open \(openers m a r k\) \(members m a r k\)\)/);
        const pveRun = await readBatch();
        for (const name of ['class-ap', 'pve-observed-cp', 'pve-chain-open'])
            assert.equal(pveRun.request.documents.filter(doc => doc.file.includes(name)).length, 1);
        await compare(pveRun, ({ state, events }) => {
            assert.deepEqual(state.teamChainPoints, { blue: 4 }); // 30 + 16 equipped + 4 per natural turn, cost once.
            assert.deepEqual(events.filter(e => e.kind === 'chain_points_changed').map(e => [e.data.before, e.data.after]),
                [[30, 46], [46, 50], [50, 54], [54, 4]]);
            assert.equal(state.units.find(unit => unit.id === 'x').weaknessGauge.current, 0);
            assert.equal(events.filter(e => e.kind === 'chain_finished').length, 1);
            assert.equal(events.filter(e => e.kind === 'break_entered').length, 1);
        });

        await button('시나리오 빌더').click();
        await field('전투 모드').selectOption('pvp');
        assert((await validate()).includes('(team_cp blue 0 0)'));
        assert.equal(await button('계획 일괄 실행').isEnabled(), false); // Previous PvE chain cannot be executed in PvP.
        await field('전투 모드').selectOption('pve-observed');
        assert.equal(await field('아군 초기 CP').inputValue(), '30');
        assert.match(await validate(), /\(act m outerplane-pve-chain-open r a m k\)/);
        const saved = page.waitForEvent('download');
        await button('초안 저장').click();
        const download = await saved;
        await setup('server'); // New page state defaults to the browser host.
        await field('초안 파일').setInputFiles(await download.path());
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        assert.equal(await field('전투 모드').inputValue(), 'pve-observed');
        assert.match(await validate(), /\(weakness_gauge 2\)/);

        assert.deepEqual(errors, []);
        console.log('Builder modes: legacy custom, capped PvP, PvE CP/chain/Break, switching and draft restore', withWasm ? '(Native/WASM/HTTP Native)' : '(Native/HTTP Native)');
    } finally { await page.close(); }
}
