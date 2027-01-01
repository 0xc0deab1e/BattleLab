import assert from 'node:assert/strict';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { chromium } from 'playwright';
import { browserHost } from './execution-hosts.mjs';
import { nativeRuntime } from './native-runtime.mjs';

const own = '(rage (own_turns 4) 5 before_own_turn repeat cancel_on_break (enter enter) (exit leave))';
const hp = '(rage (hp_at_most 600) 4 before_own_turn repeat cancel_on_break (enter enter) (exit leave))';
const rounds = (count, a = 'tap') => Array.from({ length: count }, () => [['a', a], ['b', 'wait']]).flat();

function documents({ rage = hp, actions, limit = actions.length, stage, bossGauge = 0, heroSpeed = 100, initialHp = 100 }) {
    const source = `
(status stun (blocks_action true) (duration permanent))
(unit attacker (stats (speed ${heroSpeed}) (max_hp 100))
  (passive (trigger watch action_finished owner unlimited
    (when (and (event_action_kind selected) (> (target_count (where event_action_targets (is_rage_active target))) 0)))
    (targets self (ap 1))))
  (skill tap (input_targets enemies 1) (effect hit (targets chosen (damage 1))))
  (skill cross (input_targets enemies 1) (effect hit (targets chosen (damage 40))))
  (skill break (input_targets enemies 1) (effect hit (targets chosen (wg_damage 5))))
  (skill cross-break (input_targets enemies 1) (effect hit (each chosen (damage 40) (wg_damage 5))))
  (skill cross-block (input_targets enemies 1) (effect hit (each chosen (damage 40) (apply stun))))
  (skill kill (input_targets enemies 1) (effect hit (targets chosen (damage 100)))))
(unit boss (stats (speed 100) (max_hp 100))
  ${rage}
  (skill wait (input_targets none)
    (effect active (targets (where self (is_rage_active target)) (ap 100))))
  (skill recover (input_targets none) (effect heal (targets self (heal 45))))
  (skill enter (selectable false) (input_targets none) (effect display (targets self (ap 10))))
  (skill leave (selectable false) (input_targets none) (effect display (targets self (ap 20)))))
(scenario (seed 42) (max_turns ${limit})
  ${stage ? `(stage_turn_limit ${stage} settled_turns (defeat_enemies blue) synthetic-768)` : ''}
  (fighter a attacker blue (gauge ${bossGauge ? 0 : 50}))
  (fighter b boss red (hp ${initialHp}) (gauge ${bossGauge}) (weakness_gauge 5))
  ${actions.map(([actor, skill]) => `(act ${actor} ${skill}${actor === 'a' ? ' b' : ''})`).join('\n  ')})
`;
    return [{ file: 'synthetic-768.battle', source }];
}

const ownActions = rounds(9).map((_, i) => i % 2 === 0 ? ['b', 'wait'] : ['a', 'tap']);
const cases = {
    own: documents({ rage: own, actions: ownActions, bossGauge: 50 }),
    hp: documents({ actions: [['a', 'cross'], ['b', 'wait'], ...rounds(3)] }),
    after: documents({ rage: hp.replace('before_own_turn', 'after_own_turn'), actions: [['a', 'cross'], ['b', 'wait'], ...rounds(3)] }),
    repeat: documents({ actions: [['a', 'cross'], ['b', 'recover'], ...rounds(3), ['a', 'cross']] }),
    once: documents({ rage: hp.replace('repeat', 'once'), actions: [['a', 'cross'], ['b', 'recover'], ...rounds(3), ['a', 'cross']] }),
    break: documents({ actions: [['a', 'cross'], ['b', 'wait'], ['a', 'break']] }),
    death: documents({ actions: [['a', 'cross'], ['b', 'wait'], ['a', 'kill']] }),
    blocked: documents({ actions: [['a', 'cross-block']], limit: 2 }),
    simultaneous: documents({ actions: [['a', 'cross-break']] }),
    keep: documents({ rage: hp.replace('cancel_on_break', 'keep_on_break'), actions: [['a', 'cross-break']] }),
    stage: documents({ actions: [['a', 'cross']], stage: 1 }),
    stageExpiry: documents({ actions: [['a', 'cross'], ['b', 'wait'], ...rounds(3)], stage: 8 }),
    budget: documents({ actions: [['a', 'cross']], stage: 2 }),
    legacy: documents({ rage: '', actions: [['a', 'cross'], ['b', 'wait'], ['a', 'break']] }),
};
const boss = result => result.state.units.find(unit => unit.id === 'b');
const events = result => result.events.filter(event => event.kind.startsWith('rage_'));
const skill = (result, kind, id) => result.events.filter(event => event.kind === kind &&
    (event.data.action?.skillId ?? event.data.skillId) === id).length;

export async function verifyBossRage(browser, url, native) {
    const page = await browser.newPage();
    try {
        await page.goto(new URL('fixtures.json', url).href);
        const run = async request => {
            const baseline = await native(request);
            assert(baseline.ok, JSON.stringify(baseline.error));
            const replies = await page.evaluate(async request => {
                const { WasmExecutionClient, ServerExecutionClient, comparableResponse } = await import('/src/execution/client.ts');
                globalThis.rageClients ??= [new WasmExecutionClient(), new ServerExecutionClient()];
                return Promise.all(rageClients.map(async client => comparableResponse((await client.request(request)).response)));
            }, request);
            const expected = await page.evaluate(async reply => (await import('/src/execution/client.ts')).comparableResponse(reply), baseline);
            for (const reply of replies) assert.deepEqual(reply, expected);
            return baseline.data;
        };
        const batch = {};
        for (const [name, documents] of Object.entries(cases)) batch[name] = await run({ op: 'batch', documents });
        assert.equal(boss(batch.own).actionPoints, 430); // Four active turns, one expiry. The eighth-turn trigger is already active.
        assert.equal(boss(batch.hp).actionPoints, 330);
        assert.equal(boss(batch.after).actionPoints, 430);
        assert.equal(batch.hp.state.units.find(unit => unit.id === 'a').actionPoints, 3); // Actual recipients at ActionFinished.
        assert.equal(events(batch.repeat).filter(event => event.kind === 'rage_entered').length, 2);
        assert.equal(events(batch.once).filter(event => event.kind === 'rage_entered').length, 1);
        assert.deepEqual(events(batch.break).map(event => event.data.reason), [undefined, 'break']);
        assert.deepEqual(events(batch.death).map(event => event.data.reason), [undefined, 'death']);
        assert.equal(skill(batch.death, 'skill_used', 'leave'), 0);
        assert.equal(skill(batch.blocked, 'action_cancelled', 'enter'), 1);
        assert.equal(boss(batch.blocked).rage.active, true);
        assert.equal(events(batch.simultaneous).length, 0);
        assert.equal(boss(batch.keep).rage.active, true);
        assert.equal(boss(batch.keep).isBreakActive, true);
        assert.equal(boss(batch.legacy).rage, undefined);
        assert.deepEqual(events(batch.legacy), []);
        assert.equal(boss(batch.stage).rage.active, true);
        assert.equal(batch.stage.outcome.kind, 'stage_turn_limit_failed');
        assert.equal(boss(batch.stageExpiry).rage.active, false);
        assert.equal(events(batch.stageExpiry).at(-1).data.reason, 'expired');
        assert.equal(batch.stageExpiry.outcome.kind, 'stage_turn_limit_failed');
        assert.equal(boss(batch.budget).rage.active, true);
        assert.equal(batch.budget.outcome.kind, 'ongoing');
        for (const mode of ['seed', 'exact']) {
            for (const name of ['stage', 'budget']) {
                const data = await run({ op: 'analyze_conditions', mode, documents: cases[name],
                    horizon: { maxDepth: 1 }, goals: [{ name: 'win', condition: { kind: 'victory', teamId: 'blue' } }] });
                const mass = mode === 'seed' ? 1 : { numerator: '1', denominator: '1' };
                assert.deepEqual(data.stage[name === 'stage' ? 'turnLimit' : 'unresolved'], mass);
            }
        }
        for (const mode of ['seed', 'exact']) {
            const result = await run({ op: 'evaluate_opponents', mode, teamId: 'blue',
                documents: documents({ actions: [['a', 'kill']], initialHp: 60 }),
                policies: [{ id: 'kill', actors: [{ actorId: 'a', choices: [{ skillId: 'kill', targets: ['b'], burstLevel: 0 }] }] }],
                hypotheses: [{ id: 'boss', fighters: [], firstLegal: true }],
                horizon: { maxDepth: 1 }, seeds: mode === 'seed' ? ['42'] : undefined,
                minSuccess: 1, goals: [{ name: 'win', condition: { kind: 'victory', teamId: 'blue' } }],
                witness: { policyId: 'kill', hypothesisId: 'boss' } });
            const witness = result.policies[0].results[0].witnesses.win;
            assert.equal(witness.replay.kind, mode);
            assert.equal(witness.initialState.units.find(unit => unit.id === 'b').rage.active, true);
            assert.equal(witness.state.units.find(unit => unit.id === 'b').rage.active, false);
            assert.equal(events(witness).at(-1).data.reason, 'death');
            assert.deepEqual(witness.actions.map(action => action.skillId), ['kill']);
        }
        const recordings = await page.evaluate(async documents => {
            const { WasmExecutionClient, ServerExecutionClient } = await import('/src/execution/client.ts');
            const { makeStore } = await import('/src/simulator/store.ts');
            const { compactRecord } = await import('/src/simulator/kifu.ts');
            const { fromKifu } = await import('/src/simulator/compare.ts');
            return Promise.all([WasmExecutionClient, ServerExecutionClient].map(async Client => {
                const factory = () => new Client();
                const map = new Map();
                const storage = { getItem: key => map.get(key) ?? null, setItem: (key, value) => map.set(key, value),
                    removeItem: key => map.delete(key) };
                const live = makeStore(storage, factory);
                const restored = makeStore(storage, factory);
                try {
                    await live.start('prepare', documents);
                    await live.advance();
                    await live.submit({ skillId: 'cross', burstLevel: 0, targets: ['b'] }, 'manual', true);
                    if (live.getState().error) throw Error(live.getState().error.message);
                    const record = live.getState().record;
                    const rebuilt = await restored.fullRecording(compactRecord(record));
                    return [record, rebuilt].map(item => {
                        const run = fromKifu(item, item.live.parent);
                        return { events: run.events, state: run.checkpoints.at(-1).state, outcome: run.outcome };
                    });
                } finally {
                    live.terminate();
                    restored.terminate();
                }
            }));
        }, cases.stage);
        for (const pair of recordings) for (const actual of pair) {
            assert.deepEqual(actual.events, batch.stage.events);
            assert.deepEqual(boss(actual).rage, boss(batch.stage).rage);
            assert.deepEqual(actual.outcome, batch.stage.outcome);
        }
        console.log('Boss rage: count and HP boundaries, Break, one-shot and repeat, stage and budget, compact kifu, three hosts.');
    } finally {
        await page.evaluate(async () => { await Promise.all((globalThis.rageClients ?? []).map(client => client.close())); });
        await page.close();
    }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const host = await browserHost(fileURLToPath(new URL('../', import.meta.url)), true);
    const native = nativeRuntime();
    let browser;
    try {
        await host.listen();
        browser = await chromium.launch({ executablePath: process.env.BATTLELAB_CHROMIUM });
        await verifyBossRage(browser, host.resolvedUrls.local[0], native.request);
    } finally { native.close(); await browser?.close(); await host.close(); }
}
