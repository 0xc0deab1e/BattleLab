import assert from 'node:assert/strict';
import { readFile, writeFile } from 'node:fs/promises';
import { nativeRuntime } from './native-runtime.mjs';
import { observationRequests } from './verify-play-observation.mjs';

const native = nativeRuntime('Release');
const run = async request => {
    const response = await native.request(request);
    assert(response.ok, JSON.stringify(response.error));
    return response.data;
};
const actor = actorId => ({ actorId });
const team = teamId => ({ teamId });
const source = (source, target, range) => ({ kind: 'damage', source, target, range });
const selected = (actorId, skillId) => ({ kind: 'skill_used', actorId, skillId, actionKind: 'selected' });
const occurrence = (event, number = 1) => ({ event, number });
const condition = (metric, value, operator = 'eq') => ({ name: 'damage', condition: { kind: 'compare', metric, value, operator } });
const occurs = (actorId, skillId) => [{ name: 'opening', condition: { kind: 'occurs', event: selected(actorId, skillId) } }];
const objective = (metric, direction = 'maximize') => ({ kind: 'damage', direction, metric });
const numeric = value => value === null ? null : Number(value.numerator) / Number(value.denominator);
const query = (documents, depth, goal, mode = 'seed') => ({
    op: 'analyze_conditions', mode, documents, horizon: { maxDepth: depth }, goals: [goal]
});
const files = text => [{ file: 'damage-probe.battle', source: text }];
const duel = `
(status barrier (interceptor incoming 0 (shield)))
(unit striker (stats (speed 100) (max_hp 100) (attack 30))
  (skill strike (input_targets enemies 1) (effect harm (targets chosen (damage (stat actor attack))))))
(unit guard (stats (speed 90) (max_hp 100))
  (passive (trigger entry entered_battle owner 1 (targets self (apply barrier 5))))
  (skill contact (input_targets enemies 1) (effect touch (targets chosen (attack_contact)))))
(scenario (seed 77) (max_turns 2)
 (fighter a striker blue (gauge 101)) (fighter b guard red (gauge 100))
 (act a strike b) (act b contact a))`;

try {
    const observed = await observationRequests();
    const s3 = selected('santa', 'gifty-holiday');
    const window = { kind: 'between', first: occurrence(s3), last: occurrence(s3, 2) };
    const santaDamage = source(actor('santa'), actor('foe'), window);
    const measured = await run(query(observed.battle200.documents, 4, condition(santaDamage, 1434)));
    assert.equal(measured.statistics.successPaths, 1);
    const missing = await run(query(observed.battle199.documents, 4, condition(santaDamage, 0)));
    assert.equal(missing.statistics.indeterminatePaths, 1);
    const aToB = source(actor('a'), actor('b'));
    const aStrike = occurrence(selected('a', 'strike'));
    const checks = [
        [source(team('blue'), team('red')), 25], [source(undefined, actor('b')), 25],
        [source(actor('a'), undefined), 25], [source(actor('a'), actor('b'), { kind: 'before', anchor: aStrike }), 0],
        [source(actor('a'), actor('b'), { kind: 'after', anchor: aStrike }), 25]
    ];
    for (const [metric, value] of checks) {
        const result = await run(query(files(duel), 2, condition(metric, value), 'exact'));
        assert.equal(numeric(result.statistics.success), 1);
    }
    const unknown = await run(query(files(duel), 2, condition(source(team('red'), actor('a')), 0), 'exact'));
    assert.equal(numeric(unknown.statistics.indeterminate), 1);
    const unresolved = await run(query(files(duel), 2, condition(source(actor('missing'), actor('b')), 0)));
    assert.equal(unresolved.statistics.indeterminatePaths, 1);

    const contact = occurrence(selected('b', 'contact'));
    const fallback = { kind: 'before', anchor: contact, fallback: 'battle_end' };
    const throughFinish = source(actor('a'), actor('b'), fallback);
    const finish = duel.replace('(attack 30)', '(attack 200)');
    const victory = query(files(finish), 2, condition(throughFinish, 100));
    const count = range => ({ kind: 'count', event: aStrike.event, range });
    for (const mode of ['seed', 'exact']) {
        const stat = async (input, depth, goal, budget) =>
            (await run({ ...query(files(input), depth, goal, mode), budget })).statistics;
        const mass = (statistics, name) => mode === 'seed' ? statistics[name + 'Paths'] : numeric(statistics[name]);
        assert.equal(mass(await stat(duel, 2, condition(throughFinish, 25)), 'success'), 1);
        assert.equal(mass(await stat(finish, 2, condition(throughFinish, 100)), 'success'), 1);
        assert.equal(mass(await stat(finish, 2, condition(count(fallback), 1)), 'success'), 1);
        assert.equal(mass(await stat(finish, 2, condition(count({ kind: 'before', anchor: contact }), 1)), 'indeterminate'), 1);
        const between = { kind: 'between', first: aStrike, last: occurrence(aStrike.event, 2), fallback: 'battle_end' };
        assert.equal(mass(await stat(finish, 2, condition(source(actor('a'), actor('b'), between), 100)), 'success'), 1);
        assert.equal(mass(await stat(finish, 2, condition(count({ ...between, first: contact }), 0)), 'indeterminate'), 1);
        assert.equal(mass(await stat(duel, 1, condition(throughFinish, 25)), 'indeterminate'), 1);
        const afterContact = { ...fallback, anchor: occurrence(contact.event, 2) };
        const defeat = duel.replace('(effect touch (targets chosen (attack_contact)))',
            '(effect touch (targets chosen (attack_contact))) (effect finish (targets chosen (damage 200)))');
        assert.equal(mass(await stat(defeat, 2, condition(source(actor('a'), actor('b'), afterContact), 25)), 'success'), 1);
        assert.equal(mass(await stat(defeat, 2, condition(source(actor('b'), actor('a'), afterContact), 100)), 'indeterminate'), 1);
    }
    const mixedBattle = duel.replace('(targets chosen (damage (stat actor attack)))',
        '(each chosen (chance 50% (damage 200) (chance 50% (damage 30) (damage 0))))');
    const mixed = query(files(mixedBattle), 1, condition(throughFinish, 100), 'exact');
    const mixedStats = (await run(mixed)).statistics;
    assert.equal(numeric(mixedStats.success), 0.5);
    assert.equal(numeric(mixedStats.indeterminate), 0.5);
    const limited = { ...mixed, budget: { maxSplits: 1 } };
    const limitedStats = (await run(limited)).statistics;
    assert.equal(numeric(limitedStats.success), 0.5);
    assert.equal(numeric(limitedStats.unexplored), 0.5);

    const attackGrid = {
        op: 'inverse_search', mode: 'exact', documents: files(duel),
        horizon: { maxDepth: 1 }, goals: occurs('a', 'strike'), minSuccess: 1,
        variables: [{ actorId: 'a', field: 'attack', values: [4, 12, 200] }],
        policy: { kind: 'recorded' }, objective: objective(aToB)
    };
    const maximum = await run(attackGrid);
    assert.deepEqual(maximum.candidates.map(row => numeric(row.objective)), [0, 7, 100]);
    assert.equal(maximum.bestIndex, 2);
    assert(maximum.isProvenOptimal);
    const minimum = await run({ ...attackGrid, objective: objective(source(undefined, actor('b')), 'minimize') });
    assert.equal(minimum.bestIndex, 0);
    const sampled = await run({ ...attackGrid, mode: 'seed', seeds: ['0', '77'] });
    assert.deepEqual(sampled.candidates.map(row => numeric(row.objective)), [0, 7, 100]);
    const capped = await run({ ...attackGrid, mode: 'seed', seeds: ['0', '77'], budget: { maxSeeds: 1 } });
    assert(capped.candidates.every(row => row.objective === null) && !capped.isProvenOptimal);
    const unquantifiedObjective = await run({ ...attackGrid, objective: objective(source(actor('b'), actor('a'))),
        horizon: { maxDepth: 2 }, variables: [{ ...attackGrid.variables[0], values: [12] }] });
    assert.equal(unquantifiedObjective.candidates[0].objective, null);
    assert.equal(unquantifiedObjective.candidates[0].verdict, 'success');

    const stochastic = { ...attackGrid,
        documents: files(duel.replace('(targets chosen (damage (stat actor attack)))',
            '(each chosen (chance 50% (damage (stat actor attack)) (damage 0)))')),
        variables: [{ ...attackGrid.variables[0], values: [12] }] };
    const weighted = await run(stochastic);
    assert.deepEqual(weighted.candidates[0].objective, { numerator: '7', denominator: '2' });
    const splitLimit = await run({ ...stochastic, budget: { maxSplits: 0 } });
    assert.equal(splitLimit.candidates[0].objective, null);
    assert.equal(splitLimit.isProvenOptimal, false);

    const fixture = async name => JSON.parse(await readFile(new URL('../../examples/analysis/' + name + '-request.json', import.meta.url), 'utf8'));
    const gear = await fixture('gear');
    const equipped = await run({ ...gear, objective: objective(source(actor('santa'), actor('foe'))) });
    assert(equipped.candidates.some(row => numeric(row.objective) > 0));
    assert(equipped.bestIndex !== null);
    const party = await fixture('party');
    party.documents[0].source = party.documents[0].source.replace('(skill warm (input_targets none))',
        '(skill warm (input_targets none) (effect harm (targets enemies (damage (stat actor attack)))))');
    const arranged = await run({ ...party, objective: objective(source(undefined, actor('foe')), 'minimize') });
    assert(arranged.bestIndex !== null);
    assert(numeric(arranged.candidates[arranged.bestIndex].objective) > 0);
    if (process.argv[2]) await writeFile(process.argv[2], JSON.stringify([
        { id: 'damage-santa-window', request: query(observed.battle200.documents, 4, condition(santaDamage, 1434)) },
        { id: 'damage-exact-mean', request: stochastic },
        { id: 'damage-gear', request: { ...gear, objective: objective(source(actor('santa'), actor('foe'))) } },
        { id: 'damage-battle-end', request: victory },
        { id: 'damage-battle-end-exact-unexplored', request: limited }
    ]));
    console.log(JSON.stringify({ santaWindow: 1434, attackGrid: maximum.candidates.map(row => numeric(row.objective)),
        gearBest: numeric(equipped.candidates[equipped.bestIndex].objective),
        partyBest: numeric(arranged.candidates[arranged.bestIndex].objective) }));
} finally {
    native.close();
}
