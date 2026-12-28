import assert from 'node:assert/strict';
import { pathToFileURL } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';

// No status documents are supplied: candidate and manual compilation must use the
// canonical registered status source, with the same observable effects on every host.
const units = `
(unit gear-owner (stats (speed 100) (max_hp 20000) (attack 1000) (defense 0))
 (skill single-hit (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (scaled_damage 1000 normal (attack_rate 1000 1000)))) (burst 1 1 0))
 (skill area-hit (input_targets enemies 1) (damage_policy area allow_revival)
  (effect hit (targets enemies (scaled_damage 1000 normal (attack_rate 1000 1000)))))
 (skill support (input_targets none) (skill_class non_attack)))
(unit dummy (stats (speed 1) (max_hp 20000)) (skill wait (input_targets none)))
`;
const equipped = (id, tier, slot = 'weapon') =>
    `(equipment (outerplane-${slot}-${id} (breakthrough ${tier})))`;
const request = (equipment, act, extra = '', target = '') => ({ op: 'batch', documents: [
    { file: 'normal-status-effects.battle', source: units + `
      (scenario (seed 7) (max_turns 1)
       (fighter a gear-owner blue (gauge 100) (effectiveness 10000) (ap 10) ${equipment})
       (fighter h dummy blue)
       (fighter b dummy red ${target})
       (fighter c dummy red (immunity debuff))
       ${extra} (act a ${act}))` }
] });
const stateStatus = (result, actor, statusId) =>
    result.state.units.find(unit => unit.id === actor).statuses.find(status => status.id === statusId);
const comparable = ({ engine, ...data }) => data;
const check = response => {
    assert(response.ok, JSON.stringify(response.error));
    return response.data;
};

export function attackBoundaryRequests() {
    const start = request(equipped(770, 4), 'area-hit b', '', '(ap 20)');
    const precision = request(equipped(783, 4), 'area-hit b');
    const shock = request(equipped(777, 0), 'single-hit b');
    const exactControl = { op: 'analyze_conditions', mode: 'exact', documents: shock.documents,
        horizon: { maxDepth: 1 }, goals: [{ name: 'Shock', condition: { kind: 'compare', operator: 'eq', value: 1,
            metric: { kind: 'state', field: 'status_count', actorId: 'b', statusId: 'outerplane-stun' } } }] };
    const exactStart = { ...exactControl, documents: request(equipped(781, 0), 'single-hit b').documents,
        goals: [{ name: 'Aggression', condition: { kind: 'compare', operator: 'eq', value: 1,
            metric: { kind: 'state', field: 'status_count', actorId: 'a', statusId: 'outerplane-defense-up' } } }] };
    return [start, precision, shock, exactControl, exactStart];
}

export async function verifyNormalEquipmentStatusEffects(native, peers = []) {
    const run = async input => {
        const first = check(await native(input));
        for (const peer of peers)
            assert.deepEqual(comparable(check(await peer(input))), comparable(first));
        return first;
    };
    const burn = await run(request(equipped(606, 4), 'single-hit b'));
    assert.equal(stateStatus(burn, 'b', 'outerplane-burn')?.remainingTurns, 2);
    const mark = await run(request(equipped(761, 4), 'single-hit b'));
    assert.equal(stateStatus(mark, 'b', 'outerplane-chain-marked')?.remainingTurns, 1);
    const bleed = await run(request(equipped(762, 4), 'area-hit b'));
    assert.equal(stateStatus(bleed, 'b', 'outerplane-bleed')?.remainingTurns, 1);
    assert.equal(stateStatus(bleed, 'c', 'outerplane-bleed'), undefined);

    const [start, precision, shock, exactControl, exactStart] = attackBoundaryRequests();
    const startResult = await run(start);
    const apChange = startResult.events.findIndex(e => e.kind === 'action_points_changed' &&
        e.data.unitId === 'b' && e.data.before === 20 && e.data.after === 0);
    assert(apChange >= 0 && apChange < startResult.events.findIndex(e => e.kind === 'attack_hit'));
    assert.equal(stateStatus(await run(precision), 'a', 'outerplane-effectiveness-up')?.remainingTurns, 1);
    const shockResult = await run(shock);
    const controlChecks = shockResult.events.filter(e => e.kind === 'effect_application_checked');
    assert.equal(controlChecks.length, 1);
    assert.equal(controlChecks[0].data.targetId, 'b');
    assert.deepEqual((await run(exactControl)).statistics.success, { numerator: '3', denominator: '20' });
    assert.deepEqual((await run(exactStart)).statistics.success, { numerator: '1', denominator: '2' });

    for (const [id, slot, act, status, ally] of [
        [763, 'weapon', 'single-hit (burst 1) b', 'outerplane-defense-up', true],
        [778, 'weapon', 'support', 'outerplane-speed-up', false],
        [789, 'weapon', 'single-hit (burst 1) b', 'outerplane-effect-resistance', false],
        [1802, 'accessory', 'single-hit (burst 1) b', 'outerplane-effectiveness-up', true],
    ]) {
        const result = await run(request(equipped(id, 4, slot), act));
        assert.equal(stateStatus(result, 'a', status)?.remainingTurns, 1, status);
        assert.equal(!!stateStatus(result, 'h', status), ally, status);
    }
    const kill = await run(request(equipped(786, 4), 'single-hit b', '', '(hp 1)'));
    assert.equal(stateStatus(kill, 'a', 'outerplane-attack-up')?.remainingTurns, 1);
    assert.equal(stateStatus(kill, 'a', 'outerplane-debuff-immunity')?.remainingTurns, 1);
    // Equipment entry attempts, with owner not yet taking a turn.
    const entry = (id, tier, seed) => ({ op: 'batch', documents: [{
        file: 'entry-status.battle', source: units + `
        (scenario (seed ${seed}) (max_turns 1)
         (fighter a gear-owner blue (gauge 99) (effectiveness 10000) ${equipped(id,tier,'accessory')})
         (fighter h gear-owner blue (gauge 100))
         (fighter b dummy red)
         (fighter c dummy red (immunity debuff))
         (act h support))`
    }] });
    let pair;
    for (let seed = 0; seed <= 20 && !pair; seed++) {
        const result = await run(entry(1767,4,seed));
        if (stateStatus(result,'a','outerplane-critical-up') && stateStatus(result,'a','outerplane-effectiveness-up')) {
            pair = result;
            const alias = await run(entry(1655,4,seed));
            assert.equal(stateStatus(alias,'a','outerplane-critical-up')?.remainingTurns,1);
            assert.equal(stateStatus(alias,'a','outerplane-effectiveness-up')?.remainingTurns,1);
        }
    }
    assert(pair,'Calm Mind dual proc witness');
    assert.equal(stateStatus(pair,'a','outerplane-critical-up')?.remainingTurns,1);
    let scorn;
    for (let seed = 0; seed <= 20 && !scorn; seed++) {
        const result = await run(entry(1783,4,seed));
        assert.equal(stateStatus(result,'c','outerplane-critical-damage-down'),undefined);
        if (stateStatus(result,'b','outerplane-critical-damage-down')) scorn = result;
    }
    assert(scorn,'Scorn target proc witness');
    assert.equal(stateStatus(scorn,'b','outerplane-critical-damage-down')?.remainingTurns,1);
    for (const [id, skill, statusId, expected] of [
        [756, 'single-hit b', 'outerplane-burn', { numerator: '1', denominator: '2' }],
        [655, 'area-hit b', 'outerplane-bleed', { numerator: '7', denominator: '20' }]
    ]) {
        const { documents } = request(equipped(id, 0), skill);
        const exact = await run({ op: 'analyze_conditions', mode: 'exact', documents, horizon: { maxDepth: 1 },
            goals: [{ name: 'gear proc', condition: { kind: 'compare', operator: 'eq', value: 1,
                metric: { kind: 'state', field: 'status_count', actorId: 'b', statusId } } }] });
        assert.deepEqual(exact.statistics.success, expected);
    }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    const native = nativeRuntime('Release');
    try {
        await verifyNormalEquipmentStatusEffects(native.request);
        console.log('Normal gear attack status and conditional buff checks passed');
    } finally { native.close(); }
}
