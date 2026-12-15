import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

const speedFixture = (blue, who) => `
(unit actor (stats (speed 100) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 1)
  (fighter a actor blue (speed ${blue}))
  (fighter b actor red (speed 100))
  (act ${who} wait))
`;

const contactFixture = (extra, damage = 5) => `
(unit actor (stats (speed 110) (max_hp 100))
  (skill tap (input_targets none)
    ${extra ? '(effect contact (targets enemies (attack_contact)))' : ''}
    (effect hit (targets enemies (damage ${damage}))))
  (skill wait (input_targets none)))
(scenario (seed 7) (max_turns 2)
  (fighter a actor blue (gauge 100))
  (fighter b actor red (gauge 95))
  (act a tap) (act b wait))
`;

const fighter = (id, team, definition, stats, levels = {}) =>
    ({ id, team, definition, stats, element: '', levels, equipment: [], immunity: [], restrictions: [] });
const santa = success => ({
    version: 1, seed: '77', limit: '4', teams: ['blue', 'red'],
    libraryRoots: ['outerplane/santa-sweetheart-luna', 'outerplane/delta', 'synthetic/reserve'],
    participants: [
        fighter('santa', 'blue', 'santa-sweetheart-luna', {
            speed: '230', max_hp: '1000', hp: '400', attack: '100', critical_rate: '0%', gauge: '100',
            ap: success ? '150' : '149', growth: '5'
        }, { 'santa-cannon': '5', 'gifty-holiday': '5' }),
        fighter('delta', 'blue', 'delta', { speed: '200', max_hp: '1000', attack: '15', critical_rate: '0%', gauge: '95', growth: '6' },
            { 'forbidden-technique': '5' }),
        fighter('foe', 'red', 'reserve', { speed: '120', max_hp: '20000', gauge: '20' })
    ],
    actions: [
        ['santa','gifty-holiday','0'], ['delta','forbidden-technique','0'],
        ['santa','santa-cannon',success ? '3' : '0'],
        success ? ['santa','gifty-holiday','0'] : ['delta','delta-burst','0']
    ].map(([actor, skill, burst]) => ({ actor, skill, burst, targets: 'foe' }))
});

export async function verifyRunComparison(browser, url, native, setup = async () => {}, location = 'wasm') {
    const page = await browser.newPage({ viewport: {width: 1280, height: 900} });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    page.on('dialog', dialog => void dialog.accept());
    // Avoid the unrelated built-in example loading into this DSL editor asynchronously.
    await page.addInitScript(() => sessionStorage.setItem('battlelab.workspace.v1', JSON.stringify({
        version: 1, fixture: '', documents: [{ file: 'comparison-test.battle', source: '' }],
        active: 0, theme: 'dark', last: null, branches: []
    })));
    await setup(page);
    const button = (name, on = page) => on.getByRole('button', { name, exact: true });
    const area = page.getByRole('region', { name: '전투 실행 비교' });
    const slot = side => area.getByRole('region', { name: '실행 ' + side });
    const workerIdle = () => page.locator('#status').getByText('실행 가능', { exact: true }).waitFor();
    async function choose(side, seed) {
        await button('현재 실행을 ' + side + '에 담기', area).click();
        await slot(side).getByText(new RegExp('Seed ' + seed + ' ·')).waitFor();
        await workerIdle();
    }
    async function dsl(source, run = true) {
        await page.locator('.cm-content').fill(source);
        await page.locator(run ? '#batch' : '#prepare').click();
        await workerIdle();
        assert.equal(await page.getByTestId('runtime-error').count(), 0);
    }
    async function exported() {
        const download = page.waitForEvent('download');
        await button('실행 비교 JSON 내보내기', area).click();
        return JSON.parse(await readFile(await (await download).path(), 'utf8'));
    }
    async function builderRun(high) {
        await button('시나리오 빌더').click();
        await page.getByLabel('초안 파일', { exact: true }).setInputFiles({ name:'d18-synthetic.json', mimeType:'application/json',
            buffer: Buffer.from(JSON.stringify(santa(high))) });
        await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
        await button('콘텐츠 검증').click();
        await button('편성 검증').click();
        await page.getByText(/검증 완료 · 3개 객체/).waitFor();
        await button('계획 일괄 실행').click();
        await page.getByTestId('unit-santa').waitFor();
        await workerIdle();
    }
    try {
        await page.goto(url);
        if (location === 'server') {
            await button('설정').click();
            await page.getByLabel('실행 위치', { exact: true }).selectOption('server');
        }
        await button('전투 시뮬레이터').click();
        await button('고급 DSL 편집').click();
        await dsl(speedFixture(110, 'a'));
        await button('전투 실행 비교', area).click();
        await choose('A', 7);
        await choose('B', 7);
        let view = await exported();
        assert.equal(view.comparison.firstEvent, -1);
        assert.equal(view.comparison.firstAction, -1);
        assert.equal(view.comparison.firstOrder, undefined);
        assert.deepEqual(view.comparison.final.differences, []);

        await dsl(speedFixture(90, 'b'));
        await choose('B', 7);
        view = await exported();
        assert.equal(view.comparison.firstOrder.ordinal, 1);
        assert.equal(view.comparison.firstOrder.left.value.data.actorId, 'a');
        assert.equal(view.comparison.firstOrder.right.value.data.actorId, 'b');
        assert(view.comparison.initial.differences.some(delta => delta.field === 'a 기본 speed'));
        await button('상세 기보 A 열기', area).click();
        await workerIdle();
        assert.equal(await page.getByTestId('runtime-error').count(), 0);

        await dsl(contactFixture(false));
        await choose('A', 7);
        await dsl(contactFixture(true));
        await choose('B', 7);
        await area.getByText('미산정 공격 접촉: A 0건 / B 1건.', { exact: false }).waitFor();
        await area.getByText('가한 정산 피해 합계 비교', { exact: true }).click();
        const damageTable = area.getByRole('table', {name: '출처별 정산 피해'});
        const sourceRow = id => damageTable.getByRole('row').filter({
            has: page.getByRole('rowheader', {name:id, exact:true})
        });
        await sourceRow('a').getByText(/5 HP · 미산정 1건/).waitFor();
        assert.equal(await sourceRow('a').getByText(/5 HP/).count(), 2);
        await button('최초 사건 차이 열기', area).click();
        await area.getByRole('region', { name: '분기 사건' }).waitFor();
        view = await exported();
        const rows = view.comparison.groups.flatMap(group => group.events);
        const inserted = rows.find(row => row.right?.value.kind === 'unquantified_attack_hit');
        assert(inserted && !inserted.left && inserted.changed);
        const aligned = rows.find(row => row.right?.value.kind === 'action_started' && row.right.value.data.actorId === 'b');
        assert.equal(aligned.left.value.data.actorId, 'b');
        assert.notEqual(aligned.left.index, aligned.right.index);
        assert.equal(aligned.changed, false);

        // Exercise the observed-kifu path, which does have action/settlement states.
        async function stepThenChoose(side, source) {
            await dsl(source, false);
            await button('다음 단계').click();
            await button('이번 행동만 자동 선택').click();
            await workerIdle();
            await choose(side, 7);
        }
        await stepThenChoose('A', contactFixture(false));
        await stepThenChoose('B', contactFixture(true, 8));
        view = await exported();
        assert.equal(view.runs[0].kind, 'kifu');
        assert(view.runs[0].checkpoints.some(point => point.kind === 'action'));
        assert.deepEqual(view.comparison.initial.differences, []);
        assert.deepEqual(view.comparison.firstState.differences.find(delta => delta.field === 'b HP'),
            { field: 'b HP', left: 95, right: 92 });
        assert.notEqual(view.comparison.firstState.left.after, view.comparison.firstState.right.after);
        await button('상세 기보 A 열기', area).click();
        await workerIdle();
        assert.equal(await page.getByTestId('runtime-error').count(), 0);

        await builderRun(true);
        await choose('A', 77);
        await builderRun(false);
        await choose('B', 77);
        await sourceRow('santa').getByText(/2,761 HP/).waitFor();
        await sourceRow('santa').getByText(/1,353 HP/).waitFor();
        view = await exported();
        assert.deepEqual(view.comparison.initial.differences.find(delta => delta.field === 'santa AP'),
            { field: 'santa AP', left: 200, right: 199 });
        assert(view.runs[0].events.some(event => event.kind === 'action_started' && event.data.actorId === 'santa' && event.data.burstLevel === 3));
        assert(view.runs[0].events.filter(event => event.kind === 'action_started' && event.data.skillId === 'gifty-holiday').length === 2);
        assert(view.runs[1].events.filter(event => event.kind === 'action_started' && event.data.skillId === 'gifty-holiday').length === 1);

        await area.getByLabel('목표 분석 JSON').setInputFiles({ name: 'goal.json', mimeType: 'application/json',
            buffer: Buffer.from(JSON.stringify({ request: { op:'analyze_conditions', mode:'seed', documents: view.runs[0].documents,
                horizon:{maxDepth: 4}, goals: [{ name: '궁극기 두 번',
                    condition: {kind:'compare', metric:{kind:'count', event:{kind:'skill_used', actorId:'santa', skillId:'gifty-holiday', actionKind:'selected'}},
                        operator:'eq', value:2} }] } })) });
        await button('두 실행의 목표 다시 평가', area).click();
        await area.getByText('목표 재평가: A 충족 / B 불충족', {exact: true}).waitFor();
        view = await exported();
        for (const [i, run] of view.runs.entries()) {
            const nativeBatch = await native({ op: 'batch', documents: run.documents });
            assert(nativeBatch.ok, JSON.stringify(nativeBatch.error));
            assert.deepEqual(run.events, nativeBatch.data.events);
            const browserGoal = view.goal.verdicts[i];
            const nativeGoal = await native(browserGoal.input);
            assert(nativeGoal.ok, JSON.stringify(nativeGoal.error));
            assert.deepEqual(browserGoal.statistics, nativeGoal.data.statistics);
        }
        const missingAnchor = { op:'analyze_conditions', mode:'seed', documents: view.runs[0].documents,
            horizon:{maxDepth: 4}, goals: [{ name: '관측되지 않은 상대 행동 이전',
                condition: {kind:'compare', metric:{kind:'count', event:{kind:'skill_used', actorId:'santa'},
                    range: {kind:'before', anchor:{event:{kind:'skill_used', actorId:'foe', actionKind:'selected'}, number:1}}},
                    operator:'gte', value:1} }] };
        await area.getByLabel('목표 분석 JSON').setInputFiles({name:'missing-anchor.json', mimeType:'application/json',
            buffer: Buffer.from(JSON.stringify({request: missingAnchor}))});
        await button('두 실행의 목표 다시 평가', area).click();
        await area.getByText('목표 재평가: A 미확정 / B 미확정', {exact: true}).waitFor();
        assert.deepEqual(errors, []);
    } finally {
        await page.close();
    }
}
