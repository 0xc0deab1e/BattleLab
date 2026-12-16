import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { pathToFileURL } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';

export async function sharedTurnBudgetRequests() {
    const source = await readFile(new URL('../../examples/scenarios/shared-turn-budget.battle', import.meta.url), 'utf8');
    const documents = [{ file: 'shared-turn-budget.battle', source }];
    const linkedSource = `
(status shared-budget (interceptor incoming 0
  (turn_budget 45% hp_loss (cap attack additional shared) (consume attack additional shared))))
(unit leader (stats (speed 100) (max_hp 10000))
  (passive (trigger budget entered_battle owner 1 (targets self (apply shared-budget))))
  (skill open (input_targets enemies 1)
    (effect spend (targets self (damage 4000)))
    (effect hit (targets chosen (profile_damage attack true false true 2500)))
    (effect help (targets other_allies (assist)))))
(unit helper (stats (speed 1) (max_hp 10000)) (assist_skill echo)
  (skill echo (input_targets enemies 1)
    (effect hit (targets chosen (damage 3000)))
    (effect more (targets self (invoke last chosen))))
  (skill last (selectable false) (input_targets enemies 1) (effect hit (targets chosen (damage 1000)))))
(unit responder (stats (speed 1) (max_hp 10000))
  (passive (trigger budget entered_battle owner 1 (targets self (apply shared-budget))))
  (passive (trigger reply attack_contact enemy 1 (target owner) (counter_basic)))
  (skill counter (slot 1) (input_targets enemies 1)
    (effect hit (targets chosen (profile_damage attack true false true 1500)))
    (effect more (targets self (invoke last chosen))))
  (skill last (selectable false) (input_targets enemies 1) (effect hit (targets chosen (damage 1000)))))
(scenario (seed 13) (max_turns 1)
  (fighter a leader blue (gauge 101)) (fighter h helper blue) (fighter b responder red)
  (act a open b))`;
    const linked = { op: 'batch', documents: [{ file: 'linked-turn.battle', source: linkedSource }] };
    const periodicSource = `
(status shared-budget (interceptor incoming 0
  (turn_budget 45% hp_loss (cap additional) (consume additional))))
(status burn (category debuff) (duration owner_turn_end 3)
  (periodic_damage fire owner_turn_end (fixed 600) 1000 dynamic once))
(unit caster (stats (speed 100) (max_hp 10000))
  (skill cast (input_targets enemies 1)
    (effect before (targets chosen (additional_damage 2500)))
    (effect ignite (targets chosen (apply burn)))
    (effect burst (targets chosen (explode_dot (family fire) 1000 keep 0)))
    (effect after (targets chosen (additional_damage 6000)))))
(unit defender (stats (speed 1) (max_hp 10000))
  (passive (trigger budget entered_battle owner 1 (targets self (apply shared-budget))))
  (skill wait (input_targets none)))
(scenario (seed 13) (max_turns 2) (fighter a caster blue (gauge 101))
  (fighter b defender red (gauge 100)) (act a cast b) (act b wait))`;
    const periodic = { op: 'batch', documents: [{ file: 'periodic-budget.battle', source: periodicSource }] };
    return [{ op: 'batch', documents }, { op: 'analyze_conditions', mode: 'exact', documents, horizon: { maxDepth: 1 },
        goals: [{ name: 'shared across actions', condition: { kind: 'compare', operator: 'eq', value: 4500,
            metric: { kind: 'damage', target: { actorId: 'b' } } } }] }, linked, periodic];
}

export async function verifySharedTurnBudget(runtime) {
    const [batch, exact, linked, periodic] = await sharedTurnBudgetRequests();
    const query = async request => {
        const response = await runtime(request);
        assert(response.ok, JSON.stringify(response.error));
        return response.data;
    };
    const settled = new Set();
    for (let seed = 0; seed < 16; seed++) {
        const documents = batch.documents.map(doc => ({ ...doc, source: doc.source.replace('(seed 13)', `(seed ${seed})`) }));
        const battle = await query({ ...batch, documents });
        const hits = battle.events.filter(event => event.kind === 'damage_resolved').map(event => event.data.hpLost);
        const target = battle.state.units.find(unit => unit.id === 'b');
        assert.equal(target.hp, 5500);
        assert.equal(hits.length, 4);
        assert.equal(hits.at(-1), 0);
        assert.equal(hits.reduce((a, b) => a + b), 4500);
        settled.add(hits.join(','));
    }
    assert.deepEqual([...settled].sort(), ['2500,1500,500,0', '2500,2000,0,0']);
    const report = await query(exact);
    assert.deepEqual(report.statistics.success, { numerator: '1', denominator: '1' });
    const combo = await query(linked);
    const linkedHits = target => combo.events.filter(event => event.kind === 'damage_resolved' &&
        event.data.context.targetId === target).map(event => event.data.hpLost);
    assert.deepEqual(linkedHits('a'), [4000, 500, 0]);
    assert.deepEqual(linkedHits('b'), [2500, 2000, 0]);
    const periodicHits = battle => battle.events.filter(event => event.kind === 'damage_resolved').map(event => event.data.hpLost);
    assert.deepEqual(periodicHits(await query(periodic)), [2500, 600, 2000, 600]);
    const consuming = periodic.documents.map(doc => ({ ...doc,
        source: doc.source.replace('(consume additional)', '(consume additional periodic)') }));
    assert.deepEqual(periodicHits(await query({ ...periodic, documents: consuming })), [2500, 600, 1400, 600]);
    return { branches: settled.size, hpLost: 4500 };
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const native = nativeRuntime('Release');
    try { console.log(await verifySharedTurnBudget(native.request)); }
    finally { native.close(); }
}
