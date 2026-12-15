import assert from 'node:assert/strict';
import { pathToFileURL } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';

const choice = (skillId, targets) => ({ skillId, targets, burstLevel: 0 });
const policy = (id, skillId) => ({ id, actors: [{ actorId: 'a', choices: [choice(skillId, ['b'])] }] });
export const opponentExample = {
    op: 'evaluate_opponents', mode: 'exact', teamId: 'blue',
    documents: [{ file: 'opponents.battle', source: `
      (unit ally (stats (speed 100) (max_hp 100))
        (skill risky (input_targets enemies 1)
          (effect hit (chance 75% (targets chosen (damage 70)) (targets chosen (damage 0)))))
        (skill safe (input_targets enemies 1)
          (effect hit (chance 50% (targets chosen (damage 120)) (targets chosen (damage 0))))))
      (unit weak (stats (speed 10) (max_hp 60)) (skill wait (input_targets none)))
      (unit strong (stats (speed 10) (max_hp 120))
        (skill counter (input_targets enemies 1) (effect hit (targets chosen (damage 100)))))
      (scenario (seed 0) (max_turns 2) (fighter a ally blue (gauge 101)) (fighter b weak red (gauge 100)))
    ` }],
    policies: [policy('risky', 'risky'), policy('safe', 'safe')],
    hypotheses: [
        { id: 'weak', fighters: [], weight: 3, actors: [{ actorId: 'b', choices: [choice('wait', [])] }] },
        { id: 'strong', weight: 1, fighters: [
            { actorId: 'b', definitionId: 'strong', fighter: '(fighter b strong red (gauge 100))' }
        ], actors: [{ actorId: 'b', choices: [choice('counter', ['a'])] }] }
    ],
    horizon: { maxDepth: 2 }, minSuccess: 0.5,
    goals: [{ name: 'enemy defeated', condition: { kind: 'compare',
        metric: { kind: 'state', field: 'hp', actorId: 'b' }, operator: 'eq', value: 0 } }]
};

const number = ({ numerator, denominator }) => Number(numerator) / Number(denominator);
export async function verifyOpponents(native, wasm) {
    const run = async input => {
        const result = await native(input);
        assert(result.ok, JSON.stringify(result.error));
        if (wasm) {
            const other = await wasm(input);
            assert(other.ok, JSON.stringify(other.error));
            const compare = ({ engine, ...row }) => row;
            assert.deepEqual(compare(other.data), compare(result.data));
        }
        return result.data;
    };
    const exact = await run(opponentExample);
    assert.deepEqual(exact.hypotheses.map(row => number(row.weight)), [0.75, 0.25]);
    const grid = exact.policies.map(row => row.results.map(item => number(item.success.lower)));
    assert.deepEqual(grid, [[0.75, 0], [0.5, 0.5]]);
    assert.deepEqual(exact.policies.map(row => row.results.map(item => number(item.expectedSurvivors))), [[1, 0], [1, 0.5]]);
    assert.deepEqual(exact.policies.map(row => row.results.map(item => number(item.expectedDamage))), [[45, 52.5], [30, 60]]);
    assert.deepEqual(exact.policies.map(row => row.results.map(item => number(item.victoryRate))), grid);
    for (const row of exact.policies.flatMap(policy => policy.results)) {
        assert.equal(number(row.evidence.total), 1);
        assert.equal(number(row.evidence.error), 0);
    }
    assert.deepEqual(exact.policies.map(row => number(row.aggregate.worst.lower)), [0, 0.5]);
    assert.deepEqual(exact.policies.map(row => number(row.aggregate.weighted.lower)), [0.5625, 0.5]);
    assert.equal(number(exact.completeInformation.aggregate.weighted.lower), 0.6875);
    const unweighted = await run({ ...opponentExample, hypotheses: opponentExample.hypotheses.map(({ weight, ...row }) => row) });
    assert.equal(unweighted.completeInformation.aggregate.weighted, null);
    const seed = await run({ ...opponentExample, mode: 'seed', seeds: Array.from({ length: 64 }, (_, i) => String(i)) });
    seed.policies.forEach((row, i) => row.results.forEach((item, j) => {
        assert(item.evidence.complete);
        assert(Math.abs(number(item.success.lower) - grid[i][j]) < 0.18);
    }));
    const rejected = await native({ ...opponentExample, policies: [policy('invalid', 'safe')].map(row => ({
        ...row, actors: [{ actorId: 'b', choices: [choice('wait', [])] }]
    })) });
    assert.equal(rejected.error.code, 'invalid_analysis');
    return { exact: grid, seed: seed.policies.map(row => row.results.map(item => number(item.success.lower))) };
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    if (process.argv.includes('--request')) console.log(JSON.stringify(opponentExample, null, 2));
    else {
        const host = nativeRuntime('Release');
        try { console.log(JSON.stringify(await verifyOpponents(host.request))); }
        finally { host.close(); }
    }
}
