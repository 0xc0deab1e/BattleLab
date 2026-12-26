import assert from 'node:assert/strict';
import { opponentSpecExample } from './verify-opponent-specs.mjs';

// GV802 #676. A hit before and after losing half HP must use different crit multipliers.
export async function verifyLostHpGear(run) {
    const documents = [{ file: 'lost-hp.battle', source: `
        (unit striker (stats (speed 100) (max_hp 1000) (attack 100) (critical_damage 1.5))
          (skill hit (slot 1) (input_targets enemies 1)
            (effect first (targets chosen (integer_damage 1000 critical)))
            (effect cost (targets self (damage 500)))
            (effect second (targets chosen (integer_damage 1000 critical)))))
        (unit idle (stats (speed 1) (max_hp 1000)) (skill wait (input_targets none)))
        (scenario (seed 42) (max_turns 1)
          (fighter a striker blue (gauge 100) (equipment (outerplane-accessory-1770 (breakthrough 4))))
          (fighter b idle red)
          (act a hit b))` }];
    const batch = await run({ op: 'batch', documents });
    assert.equal(batch.state.units.find(u => u.id === 'b').hp, 675);
    const exact = await run({
        op: 'analyze_conditions', mode: 'exact', documents, horizon: { maxDepth: 1 },
        policy: { kind: 'priorities', actors: [{ actorId: 'a', choices: [{ skillId: 'hit', burstLevel: 0, targets: ['b'] }] }] },
        goals: [{ name: '150 then 175', condition: { kind: 'compare',
            metric: { kind: 'state', actorId: 'b', field: 'hp' }, operator: 'eq', value: 675 } }]
    });
    assert.deepEqual(exact.statistics.successLowerBound, { numerator: '1', denominator: '1' });

    const opponent = await opponentSpecExample();
    const edit = (file, change) => {
        const row = opponent.teamSpec.inventory.files.find(item => item.file === file);
        const data = JSON.parse(row.source);
        change(data);
        row.source = JSON.stringify(data);
    };
    edit('equipment.json', data => { data[1801] = { ...data[207], grade: 'unique', star: 6 }; });
    edit('equipment-passives.json', data => { data[1801] = { textByTier: ['synthetic'] }; });
    edit('user_item.json', ({ ItemList }) => ItemList.push({
        ...ItemList.find(item => item.ItemUID === 301), ItemID: 1801, ItemUID: 308,
        BreakLimitLevel: 4, OptionList: [], SubOptionList: []
    }));
    opponent.goals = [{ name: 'speed accessory', condition: { kind: 'compare',
        metric: { kind: 'state', actorId: 'r1', field: 'status_stacks', statusId: 'outerplane-normal-stack-lost-hp-speed-500' },
        operator: 'eq', value: 1 } }];
    for (const expected of ['Yes', 'No']) {
        if (expected === 'No') edit('user_item.json', ({ ItemList }) => { ItemList.find(item => item.ItemUID === 308).CharUID = 0; });
        const results = (await run(opponent)).evaluation.policies[0].results;
        assert(results.length > 0);
        for (const item of results) assert.equal(item.goalObservations[0].observed[0], expected);
    }
}
