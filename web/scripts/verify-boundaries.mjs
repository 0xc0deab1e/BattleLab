import assert from 'node:assert/strict';
import { pathToFileURL } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';

const skill = (skillId, burstLevel, targets) => ({ skillId, burstLevel, targets });
const blue = { actorId: 'a', choices: [skill('hit', 1, ['b']), skill('hit', 0, ['b'])] };
const hit = { kind: 'occurs', event: { kind: 'skill_used', actorId: 'a', skillId: 'hit' } };
const defeated = { kind: 'compare', metric: { kind: 'state', field: 'hp', actorId: 'b' }, operator: 'eq', value: 0 };
export function boundaryExample(kind = 'speed') {
    const field = kind === 'ap' ? 'initial_ap' : kind;
    const values = kind === 'speed' ? [90, 95, 99, 100, 101, 105, 110, 120]
        : kind === 'ap' ? [0, 2, 4, 5, 6, 7, 8, 10] : [5, 10, 20, 29, 30, 31, 40, 60];
    const source = `
        (unit ally (stats (speed 100) (max_hp 100) (attack ${kind === 'ap' ? 10 : 20}))
          (skill hit (input_targets enemies 1)
            (effect hit (targets chosen (damage (stat actor attack))))
            (burst 1 5 0 (effect stronger (targets chosen (damage 50))))))
        (unit foe (stats (speed ${kind === 'speed' ? 100 : 1}) (max_hp 30)) (skill wait (input_targets none)))
        (scenario (seed 0) (max_turns 1) (fighter a ally blue) (fighter b foe red))
    `;
    return { op: 'find_battle_boundaries', mode: 'seed', seeds: ['17'],
        documents: [{ file: 'boundaries.battle', source }],
        horizon: { maxDepth: 1 }, minSuccess: 1, policy: { kind: 'priorities', actors: [blue] },
        variable: { actorId: 'a', field, values },
        goals: [{ name: kind === 'speed' ? 'ally acts first' : 'foe defeated', condition: kind === 'speed' ? hit : defeated }],
        budget: { maxCombinations: values.length } };
}

export async function verifyBoundaries(native, wasm) {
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
    const comparison = [];
    for (const [kind, expected] of [['speed', '100'], ['ap', '5'], ['attack', '30']]) {
        const input = boundaryExample(kind);
        const full = await run(input);
        assert.equal(full.evaluatedCount, 8);
        assert(full.complete);
        const goal = full.boundaries.find(row => row.successDelta?.numerator === '1');
        assert(goal?.provenOnGrid);
        assert.equal(full.grid[goal.afterIndex], expected);
        assert(goal.firstEventDifferences[0].event);
        const truth = new Set(full.boundaries.map(row => row.afterIndex));
        for (const strategy of ['uniform', 'adaptive']) {
            const partial = await run({ ...input, strategy, budget: { maxCombinations: 5 } });
            assert.equal(partial.evaluatedCount, 5);
            assert.equal(partial.untested.length, 3);
            assert(!partial.complete && partial.unresolved.length > 0);
            const proven = partial.boundaries.filter(row => row.provenOnGrid);
            assert(proven.every(row => truth.has(row.afterIndex)));
            comparison.push({ kind, strategy, evaluated: partial.evaluatedCount, detected: proven.length,
                total: truth.size, missed: [...truth].filter(index => !proven.some(row => row.afterIndex === index)) });
        }
    }
    // The complete grid may have multiple distinct adjacent boundaries.
    const nonmonotone = boundaryExample('attack');
    nonmonotone.goals = [{ name: 'exactly 20 HP lost', condition: {
        kind: 'compare', metric: { kind: 'damage', source: { actorId: 'a' } }, operator: 'eq', value: 20
    } }];
    const curve = await run(nonmonotone);
    assert.deepEqual(curve.boundaries.flatMap(row =>
        row.successDelta?.numerator === '0' ? [] : [row.successDelta?.numerator]), ['1', '-1']);
    return comparison;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    if (process.argv.includes('--request')) console.log(JSON.stringify(boundaryExample(), null, 2));
    else {
        const host = nativeRuntime('Release');
        try { console.log(JSON.stringify(await verifyBoundaries(host.request))); }
        finally { host.close(); }
    }
}
