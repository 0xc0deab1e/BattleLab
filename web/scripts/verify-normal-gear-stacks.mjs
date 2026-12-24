import assert from 'node:assert/strict';

// GV802 normal gear stacking: synthetic stable skill/turn sequences, the
// actual normal equipment IDs and the exact registered tier modifiers.
const definitions = `
(unit striker (stats (speed 100) (max_hp 100000) (attack 100)
                     (critical_rate 0.1) (critical_damage 1.5) (penetration 0.05))
 (skill hit (slot 1) (input_targets enemies 1)
  (effect strike (targets chosen (integer_damage 1000 normal))))
 (skill critical (input_targets enemies 1)
  (effect strike (targets chosen (integer_damage 1000 critical))))
 (skill repeated (input_targets enemies 1)
  (effect strike1 (targets chosen (integer_damage 1000 critical)))
  (effect strike2 (targets chosen (integer_damage 1000 critical))))
 (skill wait (input_targets none)))
(unit idle (stats (speed 1) (max_hp 100000) (attack 10))
 (skill hit (slot 1) (input_targets enemies 1)
  (effect strike (targets chosen (integer_damage 1000 normal)))))
`;
function documents(gearA, gearB, skill, turns) {
    const act = skill === 'wait' ? '(act a wait)' : `(act a ${skill} b)`;
    return [{ file: 'normal-gear-stacks.battle', source: definitions + `
        (scenario (seed 42) (max_turns ${turns})
            (fighter a striker blue (gauge 100) ${gearA})
            (fighter b idle red ${gearB})
            ${Array(turns).fill(act).join(' ')})
    ` }];
}
const rational = (n, d = 1) => ({ numerator: String(n), denominator: String(d) });
const compareData = ({ engine, ...data }) => data;
const unwrap = (response) => {
    assert(response.ok, JSON.stringify(response.error));
    return response.data;
};

export async function verifyNormalGearStacks(native, peers = []) {
    const run = async request => {
        const expected = unwrap(await native(request));
        for (const peer of peers) assert.deepEqual(compareData(unwrap(await peer(request))), compareData(expected));
        return expected;
    };
    const batch = (a, b, skill, turns) => run({ op: 'batch', documents: documents(a, b, skill, turns) });
    const unit = (result, id) => result.state.units.find(row => row.id === id);
    const stacks = (result, id, state, expected) => assert.equal(unit(result, id).statuses.find(s => s.id === state)?.stacks, expected);
    const damage = result => result.events.filter(e => e.kind === 'damage_resolved').map(e => e.data.hpLost);

    const both = await batch('(equipment (outerplane-accessory-93512 (breakthrough 4)) (outerplane-weapon-759 (breakthrough 4)))', '', 'wait', 7);
    stacks(both, 'a', 'outerplane-normal-stack-minds-eye-60', 5);
    stacks(both, 'a', 'outerplane-normal-stack-organization-70', 5);
    assert.deepEqual(unit(both, 'a').effectiveStats.criticalRate, rational(3, 4));
    const blade = await batch('(equipment (outerplane-weapon-92123 (breakthrough 4)))', '', 'repeated', 7);
    stacks(blade, 'a', 'outerplane-normal-stack-sword-dance-100', 5);
    assert.deepEqual(damage(blade), [150,150,160,160,170,170,180,180,190,190,200,200,200,200]);
    const revenge = await batch('', '(equipment (outerplane-accessory-93402 (breakthrough 4)))', 'repeated', 9);
    stacks(revenge, 'b', 'outerplane-normal-stack-revenge-30', 7);
    assert.deepEqual(unit(revenge, 'b').effectiveStats.penetration, rational(21, 100));
    const maturity = await batch('(equipment (outerplane-accessory-93523 (breakthrough 4)))', '', 'hit', 7);
    stacks(maturity, 'a', 'outerplane-normal-stack-maturation-80', 5);
    assert.deepEqual(unit(maturity, 'a').effectiveStats.attack, rational(140));
    assert.deepEqual(damage(maturity), [108,116,124,132,140,140,140]);

    const exact = await run({
        op: 'analyze_conditions', mode: 'exact', horizon: {maxDepth: 1},
        documents: documents('(equipment (outerplane-weapon-766 (breakthrough 1)))', '', 'critical', 1),
        policy: {kind: 'priorities', actors: [{actorId: 'a', choices: [{skillId: 'critical', burstLevel: 0, targets: ['b']}]}]},
        goals: [{name: 'Sword Dance at T1', condition: {kind: 'compare',
            metric: {kind: 'state', actorId: 'a', field: 'status_stacks', statusId: 'outerplane-normal-stack-sword-dance-100'},
            operator: 'gte', value: 1}}]
    });
    assert.deepEqual(exact.statistics.successLowerBound, rational(5,8));
    assert.deepEqual(exact.statistics.successUpperBound, rational(5,8));
}
