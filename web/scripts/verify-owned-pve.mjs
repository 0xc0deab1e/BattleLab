import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';
import { nativeRuntime } from './native-runtime.mjs';
import { lobbyFixture } from './pvp-lobby-fixture.mjs';
import { lobbyImport,parsePvpLobby } from '../src/scenario-builder/pvpLobby.ts';

const fixture = {
    version: 1, seed: '44', limit: '3', teams: ['my-team', 'other'],
    libraryRoots: ['outerplane/eternal', 'outerplane/aer'], actions: [],
    participants: [
        { id: 'mage', definition: 'eternal', team: 'my-team', stats: {
            growth: '3', speed: '191', max_hp: '10000', attack: '400', defense: '200',
            effectiveness: '0', resilience: '0', critical_rate: '0%', critical_damage: '150%',
            penetration: '0%', damage_increase: '0%', damage_reduction: '0%', critical_damage_reduction: '0%'
        }, element: '', levels: { 'feast-of-the-dead': '2' }, equipment: ['eternal-ee'],
        equipmentRanks: { 'eternal-ee': { enhancement: 10 } }, immunity: [], restrictions: [],
        imported: { version: { schema: 2, resource: 'synthetic-test', hash: 'test' }, evidence: 'FormulaDerived',
            progress: { earnedLevel: 100, effectiveLevel: 100, maximumLevel: 100, transcendence: 3, displayStars: 3, plusSteps: 0 },
            definitionId: 1, effectiveDefinitionId: 1, gear: [], complete: true, diagnostics: [], assumptions: [], unsupported: ['equipment-passive/754', 'trust-combat-effects'] } },
        { id: 'attacker', definition: 'aer', team: 'my-team', stats: { growth: '3', speed: '240', max_hp: '10000' },
            element: '', levels: {}, equipment: [], immunity: [], restrictions: [] }
    ]
};
const models = [
    ['gustav-very-hard-wg-opening', 'gustav'], ['chimera-13-turn-order', 'chimera'],
    ['glicys-13-boss-first', 'glicys']
];

async function verifyStageEnd(page, native, location) {
    const results = await page.evaluate(async location => {
        const { WasmExecutionClient, ServerExecutionClient, comparableResponse } = await import('/src/execution/client.ts');
        const { makeStore } = await import('/src/simulator/store.ts');
        const { compactRecord } = await import('/src/simulator/kifu.ts');
        const { fromKifu } = await import('/src/simulator/compare.ts');
        const { imported } = await import('/src/workspace/model.ts');
        const { matrixConditionDetail } = await import('/src/scenario-builder/scenarioMatrixModel.ts');
        const { stageBattleStatus } = await import('/src/scenario-builder/stageBattleModel.ts');
        const { pveVictorySummary } = await import('/src/scenario-builder/pveVictoryModel.ts');
        const factory = () => location === 'wasm' ? new WasmExecutionClient() : new ServerExecutionClient();
        const client = factory();
        const pairs = [];
        const run = async request => {
            const { response } = await client.request(request);
            if (!response.ok) throw Error(JSON.stringify(response.error));
            pairs.push([request, comparableResponse(response)]);
            return response.data;
        };
        const fixture = ({ hp, budget, actions, rule = true, hit = '(damage 10)' }) => [{
            file: 'synthetic-763.battle',
            source: `(unit hero (stats (speed 1000) (max_hp 100))
  (skill hit (input_targets enemies 1) (effect hit (targets chosen ${hit}))))
(unit boss (stats (speed 1) (max_hp ${hp}))
  (skill tap (input_targets enemies 1) (effect hit (targets chosen (damage 1)))))
(scenario (seed 42) (max_turns ${budget})
  ${rule ? '(stage_turn_limit 3 settled_turns (defeat_enemies blue) synthetic-763)' : ''}
  (fighter a hero blue (gauge 101)) (fighter b boss red)
  ${'(act a hit b) '.repeat(actions)})`
        }];
        const cases = [
            ['early', { hp: 20, budget: 3, actions: 2 }, 3],
            ['last', { hp: 30, budget: 3, actions: 3 }, 3],
            ['timeout', { hp: 40, budget: 3, actions: 3 }, 3],
            ['turn-budget', { hp: 30, budget: 2, actions: 2 }, 3],
            ['choice-budget', { hp: 30, budget: 3, actions: 3 }, 2],
            ['node-budget', { hp: 30, budget: 3, actions: 3 }, 3, 3],
            ['unquantified', { hp: 30, budget: 3, actions: 3, hit: '(attack_contact)' }, 3],
            ['no-rule', { hp: 40, budget: 3, actions: 3, rule: false }, 3]
        ];
        try {
            const rows = {};
            for (const [id, options, maxDepth, maxNodes = 4] of cases) {
                const documents = fixture(options);
                const batch = await run({ op: 'batch', documents });
                const analyze = (mode, teamId = 'blue') => run({ op: 'analyze_conditions', mode, documents,
                    horizon: { maxDepth }, budget: { maxNodes },
                    ...matrixConditionDetail(mode, documents),
                    goals: [{ name: 'victory', condition: { kind: 'victory', teamId } }] });
                rows[id] = { batch, seed: await analyze('seed'), exact: await analyze('exact') };
                if (id === 'timeout') rows[id].enemy = await analyze('seed', 'red');
            }
            const storage = new Map();
            const adapter = { getItem: key => storage.get(key) ?? null, setItem: (key, value) => storage.set(key, value),
                removeItem: key => storage.delete(key) };
            const documents = rows.timeout.seed.input.documents;
            const simulator = makeStore(adapter, factory);
            await simulator.start('batch', documents);
            const batchRestored = makeStore(adapter, factory).getState().last?.state.stage;
            await simulator.start('prepare', documents);
            const turns = [];
            for (let i = 0; i < 3; i++) {
                await simulator.advance();
                turns.push(simulator.getState().live?.snapshot.state.stage);
                await simulator.submit({ skillId: 'hit', burstLevel: 0, targets: ['b'] }, 'manual', true);
                const problem = simulator.getState().error;
                if (problem) throw Error(problem.message);
            }
            const restored = makeStore(adapter, factory);
            const record = restored.getState().record;
            const fullRun = fromKifu(record, record.live.parent);
            const rebuiltRecord = await restored.fullRecording(compactRecord(record));
            const rebuiltRun = fromKifu(rebuiltRecord, rebuiltRecord.live.parent);
            const comparison = imported(JSON.parse(JSON.stringify({
                format: 'battlelab-run-comparison', version: 1, runs: [fullRun, rebuiltRun],
                goal: { goals: rows.timeout.seed.input.goals, verdicts: [rows.timeout.seed, rows.timeout.exact] }
            })), documents).payload;
            const stageOf = item => item.checkpoints.at(-1).state.stage;
            simulator.terminate();
            restored.terminate();
            return { pairs, rows, turns, batchRestored, saved: comparison.runs.map(stageOf),
                outcome: fullRun.outcome, events: fullRun.events, verdicts: comparison.verdicts.map(item => item.stage),
                batchLabels: Object.fromEntries(Object.entries(rows).map(([name, row]) => [name, stageBattleStatus(row.batch.state)])),
                legacyStageSummary: pveVictorySummary(rows.timeout.seed, rows.timeout.enemy) };
        } finally {
            await client.close();
        }
    }, location);
    const { rows } = results;
    for (const [request, response] of results.pairs) {
        const reply = await native(request);
        assert(reply.ok, JSON.stringify(reply.error));
        const normalized = await page.evaluate(async value => (await import('/src/execution/client.ts')).comparableResponse(value), reply);
        assert.deepEqual(response, normalized);
    }
    const limit = { turns: 3, count: 'settled_turns', objective: 'defeat_enemies', team: 'blue', evidence: 'synthetic-763' };
    for (const [name, count] of [['early', '2'], ['last', '3']]) {
        assert.deepEqual(rows[name].batch.state.stage, { limit, countedTurns: count, result: { kind: 'success' } });
        assert.deepEqual(rows[name].batch.outcome, { kind: 'victory', team: 'blue' });
    }
    const failed = { limit, countedTurns: '3', result: { kind: 'failure', reason: 'turn_limit' } };
    assert.deepEqual(rows.timeout.batch.state.stage, failed);
    assert.deepEqual(rows['turn-budget'].batch.state.stage, { limit, countedTurns: '2' });
    assert.equal(rows['turn-budget'].batch.kind, 'turn_limit');
    assert.deepEqual(rows.timeout.batch.outcome, { kind: 'stage_turn_limit_failed' });
    assert.equal(rows.timeout.enemy.statistics.successPaths, 0);
    assert.deepEqual(rows.timeout.batch.events, rows['no-rule'].batch.events);
    assert.deepEqual(rows['no-rule'].batch.outcome, { kind: 'ongoing' });
    assert.equal(rows['no-rule'].batch.state.stage, undefined);
    assert.equal(rows['no-rule'].seed.stage, undefined);
    assert.equal(rows['no-rule'].exact.stage, undefined);
    // Matrix Exact retains the stage summary but keeps the cheaper no-stage request.
    assert.equal(rows.timeout.exact.input.conditionResult, undefined);
    assert.equal(rows['turn-budget'].exact.input.conditionResult, undefined);
    assert.equal(rows['no-rule'].exact.input.conditionResult, 'goal_only');
    assert.match(results.batchLabels.timeout, /스테이지 실패 · 콘텐츠 제한 도달 · 콘텐츠 제한 3\/3턴.*근거 synthetic-763/);
    assert.match(results.batchLabels['turn-budget'], /분석 종료 · 스테이지 미확정 · 콘텐츠 제한 2\/3턴.*근거 synthetic-763/);
    assert.match(results.batchLabels.last, /스테이지 격파 성공 · 콘텐츠 제한 3\/3턴/);
    assert.equal(results.batchLabels['no-rule'], undefined);
    assert.equal(results.legacyStageSummary, undefined);
    for (const [name, key] of [['early', 'success'], ['last', 'success'], ['timeout', 'turnLimit'],
        ['turn-budget', 'unresolved'], ['choice-budget', 'unresolved'], ['unquantified', 'turnLimit']]) {
        assert.equal(rows[name].seed.stage[key], 1, name);
        assert.deepEqual(rows[name].exact.stage[key], { numerator: '1', denominator: '1' }, name);
    }
    assert.equal(rows['node-budget'].seed.statistics.complete, false);
    assert.equal(rows['node-budget'].seed.stage.success, 0);
    assert.deepEqual(rows['node-budget'].exact.stage.unresolved, { numerator: '1', denominator: '1' });
    assert.equal(rows.unquantified.seed.stage.unquantified, 1);
    assert.deepEqual(rows.unquantified.exact.stage.unquantified, { numerator: '1', denominator: '1' });
    assert.deepEqual(results.turns, ['0', '1', '2'].map(countedTurns => ({ limit, countedTurns })));
    assert.deepEqual(results.batchRestored, failed);
    assert.deepEqual(results.saved, [failed, failed]);
    assert.deepEqual(results.outcome, rows.timeout.batch.outcome);
    assert.deepEqual(results.events, rows.timeout.batch.events);
    assert.deepEqual(results.verdicts, [rows.timeout.seed.stage, rows.timeout.exact.stage]);
    console.log('PvE stage settlement, analysis budgets, snapshot and compact kifu recovery:', location);
}

export async function verifyOwnedPveUi(browser, url, native, location) {
    const page = await browser.newPage({ acceptDownloads: true });
    try {
        page.setDefaultTimeout(30000);
        await page.goto(url);
        const button = (name, root = page) => root.getByRole('button', { name, exact: true });
        const field = (name, root = page) => root.getByLabel(name, { exact: true });
        if (location === 'server') {
            await button('설정').click();
            await field('실행 위치').selectOption('server');
        }
        await button('시나리오 빌더').click();
        async function load(draft) {
            await field('초안 파일').setInputFiles({ name: 'pve-draft.json', mimeType: 'application/json',
                buffer: Buffer.from(JSON.stringify(draft)) });
            await page.getByText(/초안을 열었습니다. 참가자/).waitFor();
            await button('콘텐츠 검증').click();
        }
        await load(fixture);
        const parent = page.locator('details').filter({ has: page.locator('summary').getByText('PvE 공개 모델 재현', { exact: true }) });
        await parent.locator(':scope > summary').click();
        const panel = page.getByRole('group', { name: '보유 편성 PvE 비교' });
        await field('PvE 전투 모델', parent).selectOption('shichifuja-very-hard-left-mage');
        await field('PvE 행동 조건', panel).selectOption('boss');
        await field('PvE 후보 이름', panel).fill('마법형 왼쪽');
        await button('현재 PvE 아군 담기', panel).click();
        await panel.getByText(/eternal \(보유 조립\)/).waitFor();
        const swapped = { ...fixture, participants: [...fixture.participants].reverse().map(actor => actor.imported ?
            {...actor, imported: {...actor.imported, unsupported: []}} : actor) }; // same battle inputs, distinct Import coverage
        await load(swapped);
        await field('PvE 후보 이름', panel).fill('비마법형 왼쪽');
        await button('현재 PvE 아군 담기', panel).click();
        const readDraft = () => page.evaluate(() => JSON.parse(sessionStorage.getItem('battlelab.builder.v1')));
        const original = await readDraft();
        await field('PvE 비교 목표', panel).selectOption('victory');
        await button('보유 편성 PvE 비교 실행', panel).click();
        const victoryRegion = page.getByRole('region', {name:'보유 편성 PvE 결과'});
        await victoryRegion.getByLabel('모델상 격파 판정').nth(1).waitFor();
        assert.equal(await victoryRegion.getByText(/경로 수는 승률이 아닙니다/).count(),2);
        await field('PvE 비교 목표', panel).selectOption('break');
        await button('보유 편성 PvE 비교 실행', panel).click();
        const result = page.getByRole('region', { name: '보유 편성 PvE 결과' });
        await result.getByText('보스 WG 60/60', { exact: true }).nth(1).waitFor();
        assert.equal(await result.getByText('보스 WG 60/60', { exact: true }).count(), 2);
        const coverage = result.getByLabel('평가 당시 모델 적용 범위');
        await coverage.nth(0).getByText(/확인된 미지원 효과 1자리/).waitFor();
        await coverage.nth(1).getByText(/확인된 미지원 효과 0자리/).waitFor();
        await coverage.nth(0).getByText('평가 당시 아군 모델 적용 근거',{exact:true}).click();
        await coverage.nth(0).getByText(/equipment-passive\/754.*trust-combat-effects/).waitFor();
        await coverage.nth(0).getByText(/수동 모델 입력/).waitFor();
        assert.deepEqual(await readDraft(), original);
        await button('첫 PvE 후보와 기보 A/B', result).click();

        const compare = page.getByRole('region', { name: '전투 실행 비교' });
        async function exported() {
            const saving = page.waitForEvent('download');
            await button('실행 비교 JSON 내보내기', compare).click();
            return JSON.parse(await readFile(await (await saving).path(), 'utf8'));
        }
        const doc = await exported();
        const { runs } = doc;
        assert.deepEqual(doc.modelCoverage[0].allies[0].unsupported,['equipment-passive/754','trust-combat-effects']);
        assert.deepEqual(doc.modelCoverage[1].allies[1].unsupported,[]);
        assert(!JSON.stringify(doc.modelCoverage).includes('synthetic-test'));
        assert(!JSON.stringify(doc.modelCoverage).includes('attacker'));
        assert(doc.modelCoverage.every(x=>x.publicOpponent));
        for (const [i, [expectWg, openingId, participantOrder]] of [
            [60, 'shichifuja-very-hard-left-mage', ['mage', 'attacker']],
            [60, 'shichifuja-very-hard-left-non-mage', ['attacker', 'mage']]
        ].entries()) {
            const run = runs[i];
            const dsl = run.documents.find(row => row.source.includes('(scenario')).source;
            assert.match(dsl, /\(stat_source assembled\).*\(equipment \(eternal-ee \(enhancement 10\)\)\)/);
            assert(!dsl.includes('synthetic-test'));
            assert.deepEqual([...dsl.matchAll(/\(fighter (mage|attacker) [^ ]+ blue/g)].map(m => m[1]), participantOrder);
            const reply = await native({ op: 'batch', documents: run.documents });
            assert(reply.ok, JSON.stringify(reply.error));
            assert.deepEqual(run.events, reply.data.events);
            assert.deepEqual(run.checkpoints.at(-1).state, reply.data.state);
            assert.equal(reply.data.state.units.find(unit => unit.id === 'shichifuja').weaknessGauge.current, expectWg);
            const opening = await page.evaluate(async id => (await import('/src/content-library/library.ts')).resolveScenario('outerplane', id), openingId);
            const baseline = await native({ op: 'batch', documents: opening.documents });
            assert(baseline.ok, JSON.stringify(baseline.error));
            assert.equal(baseline.data.state.units.find(unit => unit.id === 'shichifuja').weaknessGauge.current, expectWg);
            // The actual registered case stays WG55. As a separate causal control,
            // WG48 leaves enough room for both +6 and the non-Mage S1 full restore.
            const control = { op: 'batch', documents: run.documents.map(doc => ({
                ...doc, source: doc.source.replace('(weakness_gauge 60 55)', '(weakness_gauge 60 48)')
            })) };
            const expected = await native(control);
            assert(expected.ok, JSON.stringify(expected.error));
            assert.equal(expected.data.state.units.find(unit => unit.id === 'shichifuja').weaknessGauge.current, i === 0 ? 54 : 60);
            const parity = await page.evaluate(async ({ control, location, expected }) => {
                const { WasmExecutionClient, ServerExecutionClient, comparableResponse } = await import('/src/execution/client.ts');
                const client = new (location === 'wasm' ? WasmExecutionClient : ServerExecutionClient)();
                const actual = comparableResponse((await client.request(control)).response);
                return { actual, native: comparableResponse(expected) };
            }, { control, location, expected });
            assert.deepEqual(parity.actual, parity.native);
        }
        await button('작업공간').click();
        const workspace = page.getByRole('region', { name: '저장 작업공간' });
        await field('저장할 자료', workspace).selectOption('comparison');
        await field('새 작업 이름', workspace).fill('PvE 편성 비교');
        await button('현재 작업 저장', workspace).click();
        await button('PvE 편성 비교', workspace).waitFor();
        await page.reload();
        await button('작업공간').click();
        await button('PvE 편성 비교', workspace).click();
        await button('원본 작업 열기', workspace).click();
        const reopened = await exported();
        const reopen = reopened.runs;
        assert.deepEqual(reopened.modelCoverage,doc.modelCoverage);
        const persisted = values => values.map(({ documents, events, checkpoints, outcome }) => ({ documents, events, outcome,
            checkpoints: checkpoints.map(point => ({ ...point, state: { ...point.state,
                units: point.state.units.map(({ combatTags, ...unit }) => unit) } })) }));
        assert.deepEqual(persisted(reopen), persisted(runs));
        assert.deepEqual(await readDraft(), original);

        // Other model documents may include inline unit definitions or two enemies.
        // Test their actual transformed requests through the same browser/Native hosts.
        const other = await page.evaluate(async models => {
            const { resolveScenario } = await import('/src/content-library/library.ts');
            const { publicPveTeam } = await import('/src/scenario-builder/scenarioMatrixModel.ts');
            const { WasmExecutionClient, ServerExecutionClient, comparableResponse } = await import('/src/execution/client.ts');
            const base = { name: 'test', team: 'blue', draft: { participants: [{ id: 'old-enemy', team: 'red' }],
                actions: [{ actor: 'probe', skill: 'hit', burst: '0', targets: 'old-enemy' }] },
                definitions: [{ file: 'probe.battle', source: '(unit pve-probe (stats (speed 200) (max_hp 10000)) (skill hit (input_targets enemies 1) (effect hit (targets chosen (attack_contact)))))' }],
                fighters: [{ id: 'probe', source: '(fighter probe pve-probe blue (gauge 101))' }] };
            const client = new (models.location === 'wasm' ? WasmExecutionClient : ServerExecutionClient)();
            return await Promise.all(models.rows.map(async ([id, expectedBoss]) => {
                const model = await resolveScenario('outerplane', id);
                const { documents, boss } = publicPveTeam(model.documents, base, '1', 'draft');
                const request = { op: 'analyze_conditions', mode: 'seed', documents, horizon: { maxDepth: 1 },
                    goals: [{ name: 'Break', condition: { kind: 'occurs', event: { kind: 'break_entered', actorId: expectedBoss } } }] };
                return { request, boss, expectedBoss, response: comparableResponse((await client.request(request)).response) };
            }));
        }, { rows: models, location });
        for (const { request, boss, expectedBoss, response } of other) {
            assert.equal(boss, expectedBoss);
            assert(request.documents.some(doc => doc.source.includes('(act probe hit ' + boss + ')')));
            const reply = await native(request);
            assert(reply.ok, JSON.stringify(reply.error));
            const normalized = await page.evaluate(async x => (await import('/src/execution/client.ts')).comparableResponse(x), reply);
            assert.deepEqual(response, normalized);
        }
        // The victory predicate alone calls an unfinished battle a failed goal. With both
        // team predicates, it is not falsely classified as a lost battle; unquantified
        // contacts remain unknown even if the model has a nominal winner.
        const cases = await page.evaluate(async location => {
            const { quantifiedVictoryGoal, pveVictorySummary } = await import('/src/scenario-builder/pveVictoryModel.ts');
            const { WasmExecutionClient, ServerExecutionClient, comparableResponse } = await import('/src/execution/client.ts');
            const client = new (location === 'wasm' ? WasmExecutionClient : ServerExecutionClient)();
            try {
                const out = [];
                for (const [name, hit] of [['win','(damage 150)'],['break-loss','(wg_damage 10)'],['limit','(damage 1)'],['unquantified','(attack_contact)']]) {
                    const documents=[{file:'victory-fixture.battle',source:`(unit hero (stats (speed 100) (max_hp 100)) (skill hit (input_targets enemies 1) (effect hit (targets chosen ${hit}))))
(unit boss (stats (speed 200) (max_hp 100)) (passive (trigger retaliation break_entered any 1 (target owner) (targets enemies (damage 150)))) (skill slam (input_targets enemies 1) (effect hit (targets chosen (damage 150)))))
(scenario (seed 42) (max_turns 1) (fighter a hero blue (gauge 101)) (fighter b boss red (weakness_gauge 10)) (act a hit b))`}];
                    const requests=['blue','red'].map(teamId=>({op:'analyze_conditions',mode:'seed',documents,horizon:{maxDepth:1},goals:[quantifiedVictoryGoal(teamId)],budget:{maxNodes:1200}}));
                    const replies=[];
                    for(const request of requests) replies.push((await client.request(request)).response);
                    const batch=(await client.request({op:'batch',documents})).response;
                    if(!batch.ok||replies.some(x=>!x.ok)) throw Error(JSON.stringify({batch,replies}));
                    out.push({name,requests,replies:replies.map(comparableResponse),batch:comparableResponse(batch),documents,
                        summary:pveVictorySummary(replies[0].data,replies[1].data)});
                }
                return out;
            } finally {await client.close();}
        },location);
        for(const [i,row] of cases.entries()) {
            assert.deepEqual([row.summary.wins,row.summary.losses,row.summary.unresolved,row.summary.unquantified],
                [[1,0,0,0],[0,1,0,0],[0,0,1,0],[0,0,1,1]][i]);
            const normalize=async reply=>page.evaluate(async r=>(await import('/src/execution/client.ts')).comparableResponse(r),reply);
            for(const [j,request] of row.requests.entries()) assert.deepEqual(row.replies[j],await normalize(await native(request)));
            assert.deepEqual(row.batch,await normalize(await native({op:'batch',documents:row.documents})));
            const events=row.batch.data.events;
            assert.equal(events.some(e=>e.kind==='break_entered'),row.name==='break-loss');
            assert.deepEqual(row.batch.data.outcome, i===0?{kind:'victory',team:'blue'}:i===1?{kind:'victory',team:'red'}:{kind:'ongoing'});
        }
        // Real synthetic Import reassembly: change only a text-only deferred passive
        // ID; the underlying weapon options and assembled battle stats stay equal.
        const {lobby,tables}=lobbyFixture();
        const edit=(name,fn)=>{const file=tables.find(d=>d.file===name),data=JSON.parse(file.source);fn(data);file.source=JSON.stringify(data);};
        edit('equipment.json',data=>{data['754']={...data['201'],name:'Deferred weapon (synthetic)'};});
        edit('equipment-passives.json',data=>{data['754']={name:'Destruction',textByTier:['single-target max-HP damage effect (model fixture)']};});
        const control=lobbyImport(parsePvpLobby(JSON.stringify(lobby))[0],tables,1);
        lobby.PVPMatchInfo.MatchList[0].ItemList[0].find(item=>item.ItemID===201).ItemID=754;
        const omitted=lobbyImport(parsePvpLobby(JSON.stringify(lobby))[0],tables,1);
        const a=await native(control), b=await native(omitted);
        assert(a.ok&&b.ok,JSON.stringify({a:a.error,b:b.error}));
        const [supported,deferred]=[a,b].map(reply=>reply.data.characters[0]);
        assert.deepEqual(supported.stats,deferred.stats);
        assert(!supported.unsupported.includes('equipment-passive/754'));
        assert(deferred.unsupported.includes('equipment-passive/754'));
        const importedCoverage=await page.evaluate(async ({a,b})=>{
            const {ownedParticipant}=await import('/src/scenario-builder/draft.ts');
            const {captureComparisonCoverage}=await import('/src/scenario-builder/pvpCoverage.ts');
            return [a,b].map(reply=>captureComparisonCoverage([ownedParticipant(reply.characters[0],reply.version,'blue',true)],'blue',true));
        },{a:a.data,b:b.data});
        assert(!importedCoverage[0].allies[0].unsupported.includes('equipment-passive/754'));
        assert(importedCoverage[1].allies[0].unsupported.includes('equipment-passive/754'));
        await verifyStageEnd(page, native, location);
        console.log('PvE victory',location,cases.map(row=>[row.name,row.summary.wins,row.summary.losses,row.summary.unresolved]));
        console.log('Owned PvE', location, 'Shichifuja WG 60/60 in both lineups; four models match Native; workspace reopens and source draft stays intact.');
    } finally { await page.close(); }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const location = process.argv.includes('--http') ? 'server' : 'wasm';
    const configuration = process.env.BATTLELAB_CONFIGURATION ?? 'Debug';
    const host = await browserHost(fileURLToPath(new URL('../', import.meta.url)), location === 'server', configuration);
    const native = nativeRuntime(configuration);
    let browser;
    try {
        await host.listen();
        browser = await chromium.launch({ executablePath: process.env.BATTLELAB_CHROMIUM });
        await verifyOwnedPveUi(browser, host.resolvedUrls.local[0], native.request, location);
    } finally { await browser?.close(); native.close(); await host.close(); }
}
