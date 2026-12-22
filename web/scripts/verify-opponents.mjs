import assert from 'node:assert/strict';
import { pathToFileURL } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';
import { startServer } from './http-runtime.mjs';

const choice = (skillId, targets) => ({ skillId, targets, burstLevel: 0 });
const policy = (id, skillId) => ({ id, actors: [{ actorId: 'a', choices: [choice(skillId, ['b'])] }] });
export const opponentExample = {
    op: 'evaluate_opponents', mode: 'exact', teamId: 'blue',
    documents: [{ file: 'opponents.battle', source: `
      (status witness-mark (category buff) (duration owner_turn_end 2))
      (unit ally (stats (speed 100) (max_hp 100))
        (skill risky (slot 1) (input_targets enemies 1)
          (effect hit (chance 75% (targets chosen (damage 70)) (targets chosen (damage 0)))))
        (skill safe (slot 3) (input_targets enemies 1)
          (effect hit (chance 50% (targets chosen (damage 120)) (targets chosen (damage 0))))))
      (unit weak (stats (speed 10) (max_hp 60)) (skill wait (slot 1) (input_targets none)))
      (unit strong (stats (speed 10) (max_hp 120))
        (skill counter (slot 3) (input_targets enemies 1) (effect mark (targets self (apply witness-mark)))
          (effect hit (targets chosen (damage 100))) (burst 1 100 0))
        (skill spare (slot 1) (input_targets none)))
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
    const witness = { policyId: 'safe', hypothesisId: 'strong' };
    const exactTrace = await run({ ...opponentExample, witness });
    const pair = exactTrace.policies[1].results[1].witnesses;
    delete exactTrace.policies[1].results[1].witnesses;
    assert.deepEqual(exactTrace, exact, 'Witness selection preserves the evaluation grid');
    const seedTrace = await run({ ...opponentExample, mode: 'seed', seeds: ['0', '1', '2', '3', '4', '5', '6', '7'], witness });
    const sampled = seedTrace.policies[1].results[1].witnesses;
    const canonicalEvents = events => events.map(({ kind, data }) => {
        if (kind !== 'random_decision' && kind !== 'probability_decision') return { kind, data };
        const { drawsBefore, drawsAfter, result: { sample, ...result }, ...site } = data;
        return { kind: 'branch_decision', data: { ...site, result } };
    });
    for (const [kind, victor, actions] of [['win', 'blue', ['safe']], ['loss', 'red', ['safe', 'counter']]]) {
        const path = pair[kind];
        assert.equal(path.outcome.team, victor);
        assert.equal(path.replay.kind, 'exact');
        assert.equal(number(path.replay.weight), 0.5);
        assert.deepEqual(path.actions.map(row => row.skillId), actions);
        assert.deepEqual(path.replay.route.filter(step => step.kind === 'action').map(step => step.action), path.actions);
        assert.equal(path.initialState.units.find(unit => unit.id === 'b').hp, 120);
        assert.equal(sampled[kind].replay.kind, 'seed');
        assert.deepEqual(sampled[kind].actions, path.actions);
        assert.deepEqual(canonicalEvents(sampled[kind].events), canonicalEvents(path.events),
            'Seed draw metadata and Exact branch metadata differ, while the ordered battle events agree');
        assert.deepEqual(sampled[kind].outcome, path.outcome);
        assert(path.events.some(event => event.kind === 'died'));
        assert(path.events.some(event => event.kind === 'hp_changed'));
        if (kind === 'loss') assert(path.events.some(event => event.kind === 'status_applied'));
    }
    const onlyLoss = await run({ ...opponentExample, witness: { ...witness, policyId: 'risky' } });
    assert.equal(onlyLoss.policies[0].results[1].witnesses.win, null);
    const cutoff = await run({ ...opponentExample, witness, budget: { maxSplits: 0 } });
    assert.deepEqual(cutoff.policies[1].results[1].witnesses, { win: null, loss: null });
    const rejectedWitness = await run({ ...opponentExample, witness,
        hypotheses: opponentExample.hypotheses.map(({ actors, ...row }) => ({ ...row, legalPolicy: { skillSlots: [2] } })) });
    assert.equal(rejectedWitness.policies[1].results[1].witnesses.loss, null);
    const rejected = await native({ ...opponentExample, policies: [policy('invalid', 'safe')].map(row => ({
        ...row, actors: [{ actorId: 'b', choices: [choice('wait', [])] }]
    })) });
    assert.equal(rejected.error.code, 'invalid_analysis');
    const withLegal = (hypotheses, legalPolicy) => hypotheses.map(({ actors, ...row }) => ({ ...row, legalPolicy }));
    const legal = { ...opponentExample, hypotheses: withLegal(opponentExample.hypotheses, {}) };
    assert.deepEqual(await run(legal), exact);
    const twoSides = { ...legal, policies: [
        { id: 'risky', firstLegal: true },
        { id: 'safe', legalPolicy: { skillSlots: [3, 1] } }
    ] };
    assert.deepEqual(await run(twoSides), exact);
    const ambiguous = await native({ ...twoSides, policies: [{ id: 'ambiguous', firstLegal: true, legalPolicy: {} }] });
    assert.equal(ambiguous.error.code, 'invalid_analysis');
    const throughBattleEnd = await run({ ...twoSides, requireBattleEnd: true, horizon: { maxDepth: 1 },
        goals: [{ name: 'blue victory', condition: { kind: 'victory', teamId: 'blue' } }] });
    const depthCutoff = throughBattleEnd.policies[1].results[1];
    assert.equal(number(depthCutoff.success.lower), 0.5);
    assert.equal(number(depthCutoff.success.upper), 1);
    assert.equal(number(depthCutoff.evidence.unexplored), 0.5);
    const seedLegal = { ...legal, mode: 'seed', seeds: Array.from({ length: 64 }, (_, i) => String(i)) };
    assert.deepEqual(await run(seedLegal), seed);
    const bySlot = await run({ ...legal, hypotheses: withLegal(legal.hypotheses, { skillSlots: [1, 3, 2] }) });
    assert.deepEqual(bySlot.policies.map(row => row.results.map(item => number(item.victoryRate))), grid);
    assert.equal(number(bySlot.policies[0].results[1].expectedSurvivors), 1);
    const noMatch = await run({ ...legal, hypotheses: withLegal(legal.hypotheses, { skillSlots: [2] }) });
    assert.equal(number(noMatch.policies[0].results[1].evidence.policyRejected), 1);
    const noMatchSeed = await run({ ...seedLegal, evidenceDetail: 'summary',
        hypotheses: withLegal(legal.hypotheses, { skillSlots: [2] }) });
    assert.deepEqual(noMatchSeed.policies[0].results[1].evidence.groups.map(row => [row.status, row.count]), [['policy_rejected', 64]]);
    const targetRequest = {
        ...legal, horizon: { maxDepth: 1 },
        documents: [{ file: 'targets.battle', source: `
          (unit ally (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
          (unit enemy (stats (speed 100) (max_hp 100))
            (skill hit (slot 1) (input_targets enemies 1)
              (effect hit (targets chosen (damage 10)))
              (burst 1 50 0 (effect hit (targets chosen (damage 50))))))
          (scenario (seed 0) (max_turns 1)
            (fighter a ally blue) (fighter c ally blue (hp 50)) (fighter b enemy red (gauge 100) (ap 50)))
        ` }],
        policies: [{ id: 'wait', actors: ['a', 'c'].map(actorId => ({ actorId, choices: [choice('wait', [])] })) }],
        hypotheses: [
            { id: 'first', fighters: [], legalPolicy: { burst: 'highest_available' } },
            { id: 'weakest', fighters: [], legalPolicy: { burst: 'highest_available', targets: 'lowest_hp' } },
            { id: 'no-ap', fighters: [{ actorId: 'b', definitionId: 'enemy', fighter: '(fighter b enemy red (gauge 100))' }],
                legalPolicy: { burst: 'highest_available', targets: 'lowest_hp' } },
            { id: 'no-burst', fighters: [], legalPolicy: { targets: 'lowest_hp' } }
        ],
        goals: [{ name: 'weaker ally defeated', condition: { kind: 'compare',
            metric: { kind: 'state', field: 'hp', actorId: 'c' }, operator: 'eq', value: 0 } }]
    };
    const targeted = await run(targetRequest);
    assert.deepEqual(targeted.policies[0].results.map(row => number(row.success.lower)), [0, 1, 0, 0]);
    return { exact: grid, seed: seed.policies.map(row => row.results.map(item => number(item.success.lower))) };
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
    if (process.argv.includes('--request')) console.log(JSON.stringify(opponentExample, null, 2));
    else {
        const host = nativeRuntime('Release');
        let server;
        try {
            if (process.argv.includes('--http')) server = await startServer({}, 'Release');
            console.log(JSON.stringify(await verifyOpponents(host.request, server?.request)));
        } finally { host.close(); await server?.close(); }
    }
}
