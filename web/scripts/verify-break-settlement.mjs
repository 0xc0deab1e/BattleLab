import assert from 'node:assert/strict';
import { pathToFileURL } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';

const documents = [{ file: 'break-settlement.battle', source: `
(unit attacker (stats (speed 100) (max_hp 1000))
  (skill open (input_targets enemies 1)
    (effect wg (targets chosen (wg_damage 2)))
    (effect probe (each chosen (damage (if (is_break_active target) 50 10))))
    (effect gain (targets self (extra_turn))))
  (skill follow (input_targets enemies 1)
    (effect probe (each chosen (damage (if (is_break_active target) 50 10))))
    (effect wake (targets chosen (restore_wg)))))
(unit defender (stats (speed 1) (max_hp 1000)) (skill idle (input_targets none)))
(scenario (seed 19) (max_turns 2) (fighter a attacker blue (gauge 101))
  (fighter b defender red (weakness_gauge 2)) (act a open b) (act a follow b))` }];

export function breakSettlementRequests() {
    return [{ op: 'batch', documents }, { op: 'analyze_conditions', mode: 'exact', documents, horizon: { maxDepth: 2 },
        goals: [{ name: 'Break only on the extra turn', condition: { kind: 'compare', operator: 'eq', value: 60,
            metric: { kind: 'damage', target: { actorId: 'b' } } } }] }];
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const native = nativeRuntime('Release');
    try {
        const [batch, exact] = breakSettlementRequests();
        const replay = await native.request(batch);
        assert(replay.ok, JSON.stringify(replay.error));
        const watched = new Set(['weakness_gauge_changed', 'damage_resolved', 'turn_ended', 'break_entered', 'break_recovered']);
        assert.deepEqual(replay.data.events.filter(event => watched.has(event.kind)).map(event => event.kind),
            ['weakness_gauge_changed', 'damage_resolved', 'turn_ended', 'break_entered', 'damage_resolved',
                'weakness_gauge_changed', 'break_recovered', 'turn_ended']);
        assert.equal(replay.data.state.units.find(unit => unit.id === 'b').isBreakActive, false);
        const report = await native.request(exact);
        assert(report.ok, JSON.stringify(report.error));
        assert.deepEqual(report.data.statistics.success, { numerator: '1', denominator: '1' });
        console.log('Break occurred after WG 0 and the first turn, and was recovered on the extra turn');
    } finally { native.close(); }
}
