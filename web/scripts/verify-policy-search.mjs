import assert from 'node:assert/strict';
import { readFile, readdir } from 'node:fs/promises';

const action = (skillId, targets = [], burstLevel = 0, actorId) => ({ skillId, targets, burstLevel, actorId });
const priority = (...actions) => ({ actions });
const document = (file, source) => [{ file, source }];
const q = (numerator, denominator = '1') => ({ numerator, denominator });

// C24 prepare / blast / gamble witness, with the same stats and effects.
const setup = rate => `
    (status prepared (category buff))
    (unit player (stats (speed 100) (max_hp 100))
      (skill blast (input_targets enemies 1)
        (effect hit (if (has_status actor prepared)
          (each chosen (chance ${rate}% (damage 110) (damage 70))) (targets chosen (damage 70)))))
      (skill prepare (input_targets none) (cooldown 3)
        (effect setup (each self (apply prepared) (extra_turn))))
      (skill gamble (input_targets enemies 1) (effect hit (each chosen (chance 50% (damage 110) (damage 0))))))
    (unit enemy (stats (speed 1) (max_hp 100))
      (skill punish (input_targets enemies 1) (effect lethal (targets chosen (damage 150)))))
    (scenario (seed 0) (max_turns 4)
      (fighter p player blue (gauge 100)) (fighter e enemy red (gauge 99.75)) (act p prepare))
`;
const targeting = `
    (unit player (stats (speed 100) (max_hp 100))
      (skill strike (input_targets enemies 1) (cooldown 2)
        (effect hit (targets chosen (damage 60)))
        (burst 1 40 0 (effect push (targets chosen (damage 40)))))
      (skill sweep (input_targets none) (effect hit (targets enemies (damage 60)))))
    (unit enemy (stats (speed 1) (max_hp 100))
      (skill punish (input_targets enemies 1) (effect lethal (targets chosen (damage 150)))))
    (scenario (seed 0) (max_turns 4)
      (fighter p player blue (gauge 100) (ap 40))
      (fighter x enemy red (gauge 99.75) (hp 95)) (fighter y enemy red (hp 50)))
`;

function checkMass(evaluation) {
    const fields = ['success', 'failure', 'indeterminate', 'policyRejected', 'constraintExcluded', 'unexplored', 'error'];
    const sum = fields.reduce(([a, b], name) => {
        const { numerator, denominator } = evaluation[name];
        const n = BigInt(numerator);
        const d = BigInt(denominator);
        assert(n >= 0n && d > 0n);
        return [a * d + b * n, b * d];
    }, [0n, 1n]);
    assert.equal(sum[0], sum[1]);
}

export async function verifyPolicySearch(native, browser) {
    const data = response => {
        assert(response.ok, JSON.stringify(response.error));
        return response.data;
    };
    const stable = ({ engine, input, ...rest }) => rest;
    const run = async (request, counterpart = request) => {
        const result = data(await native(request));
        if (browser) assert.deepEqual(stable(data(await browser(counterpart))), stable(result));
        checkMass(result.verification);
        checkMass(result.baseline);
        return result;
    };
    const request = {
        op: 'search_policy', documents: document('c24-policy.battle', setup(100)),
        optimize: { actorId: 'p' }, horizon: { maxDepth: 4 },
        opponent: priority(action('punish', ['p'])), baseline: priority(action('blast', ['e'])),
        search: { mode: 'exact' }, verification: { mode: 'exact' }
    };
    const deterministic = await run(request);
    assert.equal(deterministic.firstActions[0].action.skillId, 'prepare');
    assert.deepEqual(deterministic.verification.success, q('1'));
    assert.deepEqual(deterministic.baseline.success, q('0'));
    assert(deterministic.optimalityProven);
    const replay = await run({ ...request, search: { mode: 'replay', policy: deterministic.policy } });
    assert.deepEqual(replay.verification, deterministic.verification);

    const limited = await run({ ...request, search: { mode: 'exact', maxAttempts: 1 },
        baseline: priority(action('blast', ['e']), action('prepare')),
        allowedActions: [{ skillId: 'prepare' }, { skillId: 'blast' }],
        goals: [{ name: 'first skill used', condition: { kind: 'occurs',
            event: { kind: 'skill_used', actorId: 'p' } } }]
    });
    assert(!limited.search.explorationComplete);
    assert.deepEqual(limited.verification.success, q('1'));
    assert(limited.optimalityProven);

    const random = { ...request, documents: document('c24-chance.battle', setup(75)) };
    const stochastic = await run(random);
    assert.deepEqual(stochastic.verification.success, q('3', '4'));
    assert.deepEqual(stochastic.verification.failure, q('1', '4'));
    const prefix = await run({ ...random, prefix: 1 });
    assert.equal(prefix.firstActions[0].action.skillId, 'blast');
    assert.deepEqual(prefix.verification.success, q('3', '4'));
    const decision = async host => {
        const prepared = data(await host({ op: 'prepare', documents: request.documents }));
        const opening = data(await host({ op: 'advance', simulationId: prepared.simulationId }));
        const settled = data(await host({ op: 'submit', decisionId: opening.decisionId, ...action('prepare') }));
        return data(await host({ op: 'advance', simulationId: settled.simulationId })).decisionId;
    };
    const nativeDecision = await decision(native);
    const browserDecision = browser ? await decision(browser) : nativeDecision;
    const fromDecision = { ...request, documents: undefined, op: 'search_policy_from_decision' };
    const current = await run({ ...fromDecision, decisionId: nativeDecision }, { ...fromDecision, decisionId: browserDecision });
    assert.equal(current.firstActions[0].action.skillId, 'blast');
    assert.deepEqual(current.verification.success, q('1'));

    const candidates = [priority(action('prepare'), action('blast', ['e'])), priority(action('gamble', ['e']))];
    const sampled = await run({ ...request, search: { mode: 'seed', seeds: ['10', '11'], candidates },
        verification: { mode: 'seed', seeds: ['20', '21'] } });
    assert.equal(sampled.search.selectedIndex, 1);
    assert.deepEqual(sampled.verification.success, q('1'));
    assert(!sampled.optimalityProven);
    const reused = await native({ ...request, search: { mode: 'seed', seeds: ['10'], candidates },
        verification: { mode: 'seed', seeds: ['10'] } });
    assert.equal(reused.error?.code, 'invalid_analysis');

    const unresolved = await run({ ...random, search: { mode: 'exact', maxSplits: 0 },
        allowedActions: [{ skillId: 'gamble' }], verification: { mode: 'exact', maxSplits: 0 } });
    assert.deepEqual(unresolved.verification.unexplored, q('1'));
    assert(!unresolved.optimalityProven);
    const rejected = await run({ ...request, search: { mode: 'replay', policy: {
        kind: 'priority', priority: { actions: [], otherwise: 'reject' }
    } } });
    assert.deepEqual(rejected.verification.policyRejected, q('1'));

    const burst = await run({ ...request, documents: document('c24-targeting.battle', targeting),
        optimize: { teamId: 'blue' }, baseline: priority(action('strike', ['y'], 1)) });
    assert.deepEqual(burst.firstActions[0].action, { skillId: 'strike', targets: ['x'], burstLevel: 1 });
    assert.deepEqual(burst.verification.success, q('1'));
    assert.deepEqual(burst.baseline.success, q('0'));
    assert(burst.policy.rules.some(row => row.action.skillId === 'sweep'));

    const crowded = document('c25-many-targets.battle', `
        (unit player (stats (speed 100) (max_hp 100))
            (skill blast (input_targets enemies 7) (effect hit (targets chosen (damage 70)))))
        (unit enemy (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
        (scenario (seed 0) (max_turns 2)
            (fighter p player blue (gauge 100)) (fighter e enemy red)
            ${Array.from({ length: 6 }, (_, index) => `(fighter e${index} enemy red)`).join(' ')})`);
    for (const host of [native, browser].filter(Boolean)) {
        const excess = await host({ ...request, documents: crowded });
        assert.equal(excess.error?.code, 'invalid_analysis');
        assert.match(excess.error.message, /5,000 legal choices/);
    }

    const content = new URL('../../content/packs/outerplane/', import.meta.url);
    const statuses = new URL('statuses/', content);
    const load = url => readFile(url, 'utf8');
    const definitions = await Promise.all((await readdir(statuses)).filter(file => file.endsWith('.battle')).sort()
        .map(file => load(new URL(file, statuses))));
    const docs = [
        { file: 'statuses.battle', source: definitions.join('\n') },
        { file: 'mystic-sage-ame.battle', source: await load(new URL('units/mystic-sage-ame.battle', content)) },
        { file: 'ame-policy.battle', source: `
            (unit enemy (stats (speed 1) (max_hp 80))
                (skill punish (input_targets enemies 1) (effect lethal (targets chosen (damage 150)))))
            (scenario (seed 33) (max_turns 4)
                (fighter p mystic-sage-ame blue (growth 3) (attack 120) (speed 100) (gauge 100) (ap 120))
                (fighter e enemy red (gauge 99.75)))` }
    ];
    const publicResult = await run({ ...request, documents: docs, baseline: priority(action('repent', ['e'])),
        search: { mode: 'exact', maxAttempts: 100 }, verification: { mode: 'exact', maxAttempts: 250 } });
    assert(publicResult.policy.rules.length > 0);
    return { deterministic: deterministic.verification.success, stochastic: stochastic.verification.success,
        limitedProven: limited.optimalityProven, burst: burst.firstActions[0], publicAme: publicResult.verification.success };
}
