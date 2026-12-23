import assert from 'node:assert/strict';
import { opponentSpecExample } from './verify-opponent-specs.mjs';

const number = ({ numerator, denominator }) => Number(numerator) / Number(denominator);
const mass = row => Object.fromEntries(Object.entries(row.evidence.mass).map(([key, value]) => [key, number(value)]));
const settings = { mode: 'stratified', seed: '17', maxDepth: 2, maxSamples: 12, maxNodes: 20, minSuccess: 0.95 };
const input = {
    op: 'evaluate_opponents', teamId: 'blue', ...settings,
    documents: [{ file: 'rare-opponent-order.battle', source: `
      (unit ally (stats (speed 100) (max_hp 100))
        (skill light (slot 1) (input_targets enemies 1) (effect hit (targets chosen (damage 100))))
        (skill heavy (slot 2) (input_targets enemies 1) (effect hit (targets chosen (damage 200)))))
      (unit rival (stats (speed 100) (max_hp 100))
        (skill counter (slot 1) (input_targets enemies 1) (effect hit (targets chosen (damage 100)))))
      (unit sturdy (stats (speed 100) (max_hp 200))
        (skill counter (slot 1) (input_targets enemies 1) (effect hit (targets chosen (damage 100)))))
      (scenario (seed 17) (initial_gauge_random on) (max_turns 2)
        (fighter a ally blue (gauge 104)) (fighter b rival red (gauge 100)))
    ` }],
    policies: [{ id: 'light', legalPolicy: { skillSlots: [1] } }, { id: 'heavy', legalPolicy: { skillSlots: [2] } }],
    hypotheses: [
        { id: 'rare-loss', firstLegal: true, weight: 3, fighters: [] },
        { id: 'sturdy', firstLegal: true, weight: 1, fighters: [
            { actorId: 'b', definitionId: 'sturdy', fighter: '(fighter b sturdy red (gauge 100))' }
        ] }
    ],
    witness: { policyId: 'heavy', hypothesisId: 'rare-loss' }
};

export async function verifyOpponentStrata(native, other) {
    const data = response => { assert(response.ok, JSON.stringify(response.error)); return response.data; };
    const comparable = value => JSON.parse(JSON.stringify(value, (key, item) =>
        ['engine', 'classificationMs', 'samplingMs', 'sensitivityMs'].includes(key) ? undefined : item));
    const run = async request => {
        const result = data(await native(request));
        if (other) assert.deepEqual(comparable(data(await other(request))), comparable(result));
        return result;
    };
    const report = await run(input);
    // At equal speeds the single losing grid point is a+0/b+5.
    assert.deepEqual(report.policies.map(row => row.results.map(item => number(item.victoryRate))),
        [[35 / 36, 0], [35 / 36, 35 / 36]]);
    assert.equal(number(report.policies[0].aggregate.weighted.lower), 35 / 48);
    const row = report.policies[1].results[0];
    assert.deepEqual(mass(row), { win: 35 / 36, loss: 1 / 36, draw: 0, unrun: 0, unresolved: 0, error: 0 });
    for (const [kind, team, outcome] of [['win', 'blue', 'won'], ['loss', 'red', 'lost']]) {
        const trace = row.witnesses[kind];
        const sample = row.evidence.strata.flatMap(layer => layer.trials).find(trial => trial.seed === trace.replay.seed);
        assert.equal(sample.outcome, outcome);
        assert.deepEqual(trace.replay.initialGaugeBonuses, Object.fromEntries(
            row.evidence.actors.map((actor, i) => [actor, sample.bonuses[i]])));
        assert.equal(trace.outcome.team, team);
        assert(trace.events.some(event => event.kind === 'died'));
        assert.equal(trace.actions.length, 1);
    }
    assert.deepEqual(row.witnesses.loss.replay.initialGaugeBonuses, { a: 0, b: 5 });
    const cutoff = (await run({ ...input, maxSamples: 1 })).policies[1].results[0];
    assert.equal(number(cutoff.evidence.mass.unrun), 1 / 36);
    assert.equal(number(cutoff.success.upper), 1);
    assert.equal(cutoff.victoryRate, null);
    const limited = (await run({ ...input, maxDepth: 1 })).policies[0].results[1];
    assert.equal(number(limited.evidence.mass.unresolved), 35 / 36);
    const overBudget = { ...input, maxSamples: 4096, maxNodes: 123 };
    for (const host of [native, other].filter(Boolean))
        assert.equal((await host(overBudget)).error.code, 'invalid_analysis');

    const { goals, horizon, ...spec } = await opponentSpecExample();
    const document = spec.documents.at(-1);
    document.source = document.source.replace('(max_turns 1)', '(max_turns 1) (initial_gauge_random on)')
        .replace('(fighter a target blue)', '(fighter a target blue (gauge 105))')
        .replace('(skill wait (input_targets none))', `(skill wait (slot 1) (input_targets none))
           (skill sweep (slot 2) (input_targets none) (effect strike (targets enemies (damage 10000000))))`);
    const assembled = await run({ ...spec, ...settings, policies: [spec.policies[0],
        { id: 'sweep', legalPolicy: { skillSlots: [2] } }],
        witness: { policyId: 'sweep', hypothesisId: 'team-spec-2' } });
    assert.deepEqual(assembled.coverage, { total: 6, attempted: 5, unexplored: 1, unassemblable: 1 });
    assert.deepEqual(assembled.evaluation.hypotheses.map(row => row.id),
        ['team-spec-1', 'team-spec-2', 'team-spec-4', 'team-spec-5']);
    const [low, high] = assembled.candidates;
    assert.notEqual(low.slots[0].stats.max_hp, high.slots[0].stats.max_hp);
    const swept = assembled.evaluation.policies[1].results[1];
    const actualHp = swept.witnesses.win.initialState.units.find(unit => unit.id === 'r1').hp;
    assert.equal(actualHp, Number(high.slots[0].stats.max_hp));
    assert.notEqual(number(assembled.evaluation.policies[0].results[1].evidence.mass.win), number(swept.evidence.mass.win));
    return { rareLoss: number(row.evidence.mass.loss), coverage: assembled.coverage };
}
