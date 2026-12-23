import assert from 'node:assert/strict';
import { loadLibrary, withManifest } from './library-assets.mjs';

const choice = (skillId, burstLevel = 0, targets = []) => ({ skillId, burstLevel, targets });
const priorities = rows => ({ kind: 'priorities', actors: rows.map(([actorId, ...choices]) => ({ actorId, choices })) });
export const value = ({ numerator, denominator }) => Number(numerator) / Number(denominator);
export const coverage = mass => 1 - value(mass.unrun) - value(mass.unresolved) - value(mass.error);
const killer = '(unit killer (stats (speed 100) (max_hp 100)) (skill hit (slot 1) (input_targets none) (effect hit (targets enemies (damage 1000)))))';
const waiting = '(unit waiting (stats (speed 100) (max_hp 100)) (skill wait (slot 1) (input_targets none)))';
const accelerator = '(unit accelerator (stats (speed 100) (max_hp 100)) (skill boost (slot 1) (input_targets none) (effect boost (targets enemies (gauge 100%p)))))';
const conditional = `(unit conditional (stats (speed 100) (max_hp 100)) (skill hit (slot 1) (input_targets none)
    (effect hit (targets (where enemies (or (< (stat target gauge) 42) (>= (stat target gauge) 44))) (damage 1000)))))`;
const entry = `(unit entry (stats (speed 100) (max_hp 100))
    (passive (trigger jump entered_battle owner 1 (targets self (gauge 100%p))))
    (skill hit (slot 1) (input_targets none)
        (effect hit (chance 50% (targets enemies (damage 1000)) (targets allies (damage 1000))))))`;
const fighter = ([id, unit, team, speed, gauge = 0]) => `(fighter ${id} ${unit} ${team} (speed ${speed}) (gauge ${gauge}))`;
const duel = (a, b, aType = 'killer', bType = 'killer', aGauge = 0, bGauge = 0) =>
    [['a', aType, 'blue', a, aGauge], ['b', bType, 'red', b, bGauge]];
const basic = (id, fighters, maxTurns = 2) => ({
    documents: [{ file: `${id}.battle`, source: [killer, waiting, accelerator, conditional, entry,
        `(scenario (seed 0) (initial_gauge_random on) (max_turns ${maxTurns}) ${fighters.map(fighter).join('\n')})`].join('\n') }]
});
const sparse = [
    ['a', 'killer', 'blue', 105], ['b', 'waiting', 'blue', 63], ['c', 'accelerator', 'blue', 100],
    ['d', 'waiting', 'blue', 60], ['e', 'killer', 'red', 80], ['f', 'waiting', 'red', 45],
    ['g', 'waiting', 'red', 35], ['h', 'waiting', 'red', 25]
];
const dense = [105, 104, 103, 102, 101, 102, 103, 104].map((speed, i) =>
    [String.fromCharCode(97 + i), 'killer', i < 4 ? 'blue' : 'red', speed]);
const entryShift = dense.map(([id, , team, speed]) => [id, id === 'e' ? 'entry' : 'waiting', team, speed]);

// Independent integer oracle for the one-turn-kill fixture. Compare (100-AG)/speed
// by cross multiplication, then use higher speed and participant order at ties.
function enumerateDense() {
    const counts = Array(8).fill(0);
    const visit = (index, best, remaining) => {
        if (index === dense.length) {
            counts[best]++;
            return;
        }
        for (let bonus = 0; bonus <= 5; bonus++) {
            const speed = dense[index][3];
            const fastest = dense[best][3];
            const delta = (100 - bonus) * fastest - remaining * speed;
            if (delta < 0 || (delta === 0 && speed > fastest)) visit(index + 1, index, 100 - bonus);
            else visit(index + 1, best, remaining);
        }
    };
    visit(0, 0, 100);
    return counts;
}

async function registeredCases() {
    return withManifest(async schema => {
        const { packs, resolver, files } = await loadLibrary(schema);
        const pack = packs.find(item => item.id === 'outerplane');
        const fixture = pack.scenarios.find(item => item.id === 'd16-notia-mandala');
        const read = (owner, file) => ({ file: schema.documentName(owner, file),
            source: files.get(schema.assetPath(owner, file)).toString('utf8') });
        const source = read(pack, fixture.file);
        const definitions = resolver.resolve(fixture.definitions).map(({ pack, entry }) => read(pack, entry.file));
        const fixtureBatch = { op: 'batch', documents: [source, ...definitions] };
        const mandala = {
            documents: [{ ...source, source: source.source.replace('(seed 44)', '(seed 44) (initial_gauge_random on)') }, ...definitions],
            policy: priorities([['ame', choice('time-of-enlightenment'), choice('repent', 0, ['foe'])],
                ['notia', choice('nimble-dance', 3), choice('nimble-dance')], ['foe', choice('wait')]])
        };
        const kill = {
            documents: [{ ...source, source: `(unit target (stats (speed 100) (max_hp 10)) (skill wait (input_targets none)))
                (scenario (seed 44) (initial_gauge_random on) (max_turns 1)
                (fighter ame mystic-sage-ame blue (gauge 110) (growth 3) (attack 3000))
                ${['e', 'f', 'g', 'h'].map(id => `(fighter ${id} target red (speed 80))`).join('\n')}
                ${['b', 'c', 'd'].map(id => `(fighter ${id} target blue (speed 90))`).join('\n')})` }, ...definitions],
            policy: priorities([['ame', choice('sacred-paw')]])
        };
        const roster = [
            ['a', 'gnosis-nella', 'blue', 105], ['b', 'christina', 'blue', 70],
            ['c', 'christina', 'blue', 64], ['d', 'christina', 'blue', 45],
            ['e', 'gnosis-nella', 'red', 100], ['f', 'christina', 'red', 58],
            ['g', 'christina', 'red', 52], ['h', 'christina', 'red', 34]
        ];
        const resourceEntry = {
            documents: [{ file: 'registered-entry-4v4.battle', source: `(scenario (seed 44) (initial_gauge_random on) (max_turns 1)
                ${roster.map(([id, unit, team, speed]) =>
                    `(fighter ${id} ${unit} ${team} (speed ${speed}) (growth 5) (max_hp 10) (attack 4000) (defense 0))`).join('\n')})` },
            ...resolver.resolve(['outerplane/gnosis-nella', 'outerplane/christina'])
                .map(({ pack, entry }) => read(pack, entry.file))],
            policy: priorities([['a', choice('edict-of-salvation')], ['e', choice('edict-of-salvation')]])
        };
        return { fixtureBatch, mandala, kill, resourceEntry };
    });
}

export async function fixtures() {
    const { fixtureBatch, mandala, kill, resourceEntry } = await registeredCases();
    return {
        fixtureBatch,
        cases: [
            { id: 'rare-duel', input: basic('rare-duel', duel(105, 100)), truth: 35 / 36, rare: 'lost' },
            { id: 'alternative', input: basic('alternative', duel(104, 100)), truth: 33 / 36, rare: 'lost' },
            { id: 'middle-only', input: basic('middle-only', duel(100, 101, 'conditional', 'killer', 100, 40)), truth: 24 / 36, rare: 'lost' },
            { id: 'entry-gauge-shift', input: basic('entry-gauge-shift', entryShift), truth: 0.5 },
            { id: 'sparse-allied', input: basic('sparse-allied', sparse), truth: 35 / 36, rare: 'lost' },
            { id: 'dense', input: basic('dense', dense), truth: undefined },
            { id: 'registered-mandala', input: mandala, truth: undefined },
            { id: 'registered-entry-4v4', input: resourceEntry, truth: 35 / 36, rare: 'lost' },
            { id: 'registered-one-turn', input: kill, truth: 1 }
        ]
    };
}

export function request(input, options = {}) {
    return { op: 'initial_gauge_analysis', mode: 'stratified', seed: '44', winTeam: 'blue',
        maxSamples: 24, maxSensitivity: 0, maxDepth: 4, maxNodes: 16, policy: { kind: 'first_legal' }, ...input, ...options };
}

export function result(response) {
    assert(response.ok, JSON.stringify(response.error));
    return response.data;
}

const comparable = ({ classificationMs, samplingMs, sensitivityMs, ...data }) => data;
const allTrials = report => report.strata.flatMap(layer => layer.trials);
const exactRequest = (input, teamId = 'blue') => ({
    op: 'inverse_search', mode: 'exact', documents: input.documents, policy: { kind: 'first_legal' },
    variables: [{ actorId: 'a', field: 'initial_ap', values: [0] }], minSuccess: 1, horizon: { maxDepth: 4 },
    budget: { maxAttempts: 512, maxNodes: 128, maxSplits: 128 },
    goals: [{ name: 'victory', condition: { kind: 'victory', teamId } }]
});

const contactBattle = (team, contact, draw) => ({ documents: [{ file: 'contact.battle', source: `
    (unit striker (stats (speed 100) (max_hp 100))
        (skill hit (slot 1) (input_targets none) ${contact ? '(effect contact (targets enemies (attack_contact)))' : ''}
            (effect lethal (targets enemies (damage 1000))) ${draw ? '(effect mutual (targets self (damage 1000)))' : ''}))
    ${waiting}
    (scenario (seed 0) (initial_gauge_random on) (max_turns 1)
        (fighter a striker ${team} (gauge 100)) (fighter b waiting ${team === 'blue' ? 'red' : 'blue'}))` }] });

export async function verifyInitialGauge(native, wasm, setup) {
    const { cases, fixtureBatch } = setup ?? await fixtures();
    const run = async input => {
        const report = result(await native(input));
        if (wasm) assert.deepEqual(comparable(result(await wasm(input))), comparable(report));
        assert.equal(report.strata.reduce((n, row) => n + row.gridPoints, 0), report.gridPoints);
        assert(Math.abs(Object.values(report.mass).reduce((n, mass) => n + value(mass), 0) - 1) < 1e-12);
        assert.equal(allTrials(report).length, report.samples);
        return report;
    };
    const results = {};
    for (const fixture of cases) {
        const report = await run(request(fixture.input, { maxSensitivity: 64 }));
        results[fixture.id] = report;
        assert.equal(report.samples, 24);
        if (!fixture.id.startsWith('registered') && fixture.id !== 'entry-gauge-shift') assert.equal(report.firstActorMismatches, 0);
    }
    const shiftDuel = { input: basic('entry-gauge-duel', duel(105, 100, 'waiting', 'entry')), truth: 0.5 };
    for (const fixture of [...cases.slice(0, 3), shiftDuel]) {
        const { candidates } = result(await native(exactRequest(fixture.input)));
        const evidence = candidates[0].evidence;
        assert(evidence.complete, JSON.stringify(evidence));
        assert.equal(value(evidence.success), fixture.truth);
    }
    const rareReport = results['rare-duel'];
    assert.equal(value(rareReport.mass.win), 35 / 36);
    assert.deepEqual(rareReport.strata.map(row => row.gridPoints).sort((a, b) => a - b), [1, 35]);
    const seedReport = await run(request(cases[0].input, { mode: 'seed' }));
    const seedTrials = allTrials(seedReport);
    const { budget, ...exact } = exactRequest(cases[0].input);
    const existing = result(await native({ ...exact, mode: 'seed', seeds: seedTrials.map(row => row.seed),
        budget: { maxNodes: budget.maxNodes } })).candidates[0].evidence;
    assert.deepEqual(existing.samples.map(row => row.status), seedTrials.map(row => row.outcome === 'won' ? 'success' : 'failure'));
    const middleReport = results['middle-only'];
    assert(middleReport.sensitivity.filter(row => ['baseline_off', 'single_max'].includes(row.kind))
        .every(row => row.trial.outcome === 'won'));
    assert(middleReport.sensitivity.some(row => row.kind === 'single_interior' && row.trial.outcome === 'lost'
        && row.trial.predictedFirst === 'a' && row.trial.turns[0] === 'a'));
    const alliedReport = results['sparse-allied'];
    assert.deepEqual(alliedReport.reversiblePairs, [['a', 'c'], ['b', 'd']]);
    assert.equal(alliedReport.strata.length, 4);
    const expected = [1, 35].flatMap(top => [1, 35].map(bottom => top * bottom * 6 ** 4)).sort((a, b) => a - b);
    assert.deepEqual(alliedReport.strata.map(row => row.gridPoints).sort((a, b) => a - b), expected);
    for (const row of alliedReport.strata) {
        for (const sample of row.trials) {
            for (const [a, b] of row.orders) {
                const [i, j] = [a, b].map(id => alliedReport.actors.indexOf(id));
                const [speedA, speedB] = [sparse[i][3], sparse[j][3]];
                const delta = (100 - sample.bonuses[i]) * speedB - (100 - sample.bonuses[j]) * speedA;
                assert(delta < 0 || (delta === 0 && speedA > speedB));
            }
        }
    }
    assert.equal(value(alliedReport.mass.win), 35 / 36);
    assert(alliedReport.sensitivity.some(row => row.kind === 'single_max' && row.trial.bonuses[2] === 5
        && row.changedOrder && row.changedOutcome && row.trial.turns.join('') === 'ce' && row.trial.outcome === 'lost'));
    const counts = enumerateDense();
    const crowdedReport = results.dense;
    assert.equal(crowdedReport.strategy, 'first_actor');
    for (const row of crowdedReport.strata) {
        const first = row.orders[0][0];
        assert.equal(row.gridPoints, counts[crowdedReport.actors.indexOf(first)]);
        assert(row.trials.every(trial => trial.predictedFirst === first && trial.turns[0] === first));
    }
    const denseTruth = counts.slice(0, 4).reduce((sum, n) => sum + n, 0) / crowdedReport.gridPoints;
    assert.equal(value(crowdedReport.mass.win), denseTruth);
    const exactTie = await run(request(basic('tie', duel(100, 95))));
    assert.deepEqual(exactTie.reversiblePairs, []);
    const readyTie = await run(request(basic('ready-tie', duel(100, 99, 'killer', 'killer', 101, 101))));
    assert.equal(value(readyTie.mass.win), 21 / 36);
    const joint = await run(request(basic('joint-tie', [
        ...duel(100, 100), ['c', 'killer', 'red', 100]
    ])));
    assert.equal(joint.strategy, 'group_orders');
    assert.equal(joint.reversiblePairs.length, 3);
    assert.equal(new Set(joint.strata.map(row => row.orders[0].join(''))).size, 6);
    assert.deepEqual(joint.strata.map(row => row.gridPoints).sort((a, b) => a - b), [20, 35, 35, 35, 35, 56]);
    assert.equal(value(joint.mass.win), 91 / 216);
    const shifted = results['entry-gauge-shift'];
    assert.equal(shifted.strategy, 'first_actor');
    assert.deepEqual(shifted.strata.map(row => row.gridPoints), counts);
    assert.equal(shifted.firstActorCompared, 24);
    assert(shifted.firstActorMismatches > 0);
    assert(allTrials(shifted).every(row => row.turns[0] === 'e' && ['won', 'lost'].includes(row.outcome)));
    const shiftSeed = await run(request(cases.find(fixture => fixture.id === 'entry-gauge-shift').input, { mode: 'seed' }));
    assert(allTrials(shiftSeed).every(row => row.turns[0] === 'e'));
    const capped = await run(request(cases[0].input, { maxSamples: 1 }));
    assert.equal(value(capped.mass.unrun), 1 / 36);
    const unresolved = await run(request(cases[2].input, { maxNodes: 1 }));
    assert.equal(value(unresolved.mass.unresolved), 1);
    assert.notEqual(results['registered-mandala'].strategy, 'seed');
    const registeredEntry = results['registered-entry-4v4'];
    assert.equal(registeredEntry.strategy, 'group_orders');
    assert.deepEqual(registeredEntry.reversiblePairs, [['a', 'e']]);
    assert.equal(registeredEntry.firstActorCompared, 24);
    assert.equal(registeredEntry.firstActorMismatches, 0);
    assert.equal(value(registeredEntry.mass.win), 35 / 36);
    const { documents } = cases.find(fixture => fixture.id === 'registered-entry-4v4').input;
    const prepared = result(await native({ op: 'prepare', documents }));
    if (wasm) assert.deepEqual(result(await wasm({ op: 'prepare', documents })).events, prepared.events);
    assert(prepared.events.some(event => event.kind === 'action_points_changed' && event.data.after === 50));
    assert(prepared.events.some(event => event.kind === 'chain_points_changed' && event.data.after === 20));
    assert(prepared.events.some(event => event.kind === 'status_applied' && event.data.statusId === 'christina-protection'));
    assert.equal(value(results['registered-one-turn'].mass.win), 1);
    assert(allTrials(results['registered-one-turn']).every(row => row.turns.join() === 'ame'));
    const batch = result(await native(fixtureBatch));
    assert(batch.events.some(event => event.kind === 'skill_used' && event.data.action.skillId === 'repent'));
    assert(batch.events.some(event => event.kind === 'status_applied' && event.data.statusId === 'mystic-sage-ame-mandala'));
    assert.deepEqual(batch.events.filter(event => event.kind === 'turn_acquired').map(event => event.data.actorId),
        ['ame', 'notia', 'foe']);
    if (wasm) assert.deepEqual(result(await wasm(fixtureBatch)).events, batch.events);
    for (const [team, draw, outcome] of [['blue', false, 'won'], ['red', false, 'lost'], ['blue', true, 'draw']]) {
        const clean = await run(request(contactBattle(team, false, draw), { maxSamples: 2 }));
        assert(allTrials(clean).every(row => row.outcome === outcome));
        const input = contactBattle(team, true, draw);
        const dirty = await run(request(input, { maxSamples: 2 }));
        assert(allTrials(dirty).every(row => row.outcome === 'unresolved' && row.unquantifiedContacts === 1));
        assert.equal(value(dirty.mass.unresolved), 1);
        const exactInput = exactRequest(input, team);
        const evidence = result(await native(exactInput)).candidates[0].evidence;
        assert.equal(value(evidence.indeterminate), 1);
        const { budget, ...base } = exactInput;
        const seedEvidence = result(await native({ ...base, mode: 'seed', seeds: allTrials(dirty).map(row => row.seed),
            budget: { maxNodes: budget.maxNodes } })).candidates[0].evidence;
        assert(seedEvidence.samples.every(row => row.status === 'undetermined'));
    }
    for (const unitCount of [9, 10]) {
        for (const mode of ['stratified', 'seed']) {
            const oversized = request(basic('too-many', [...sparse,
                ...Array.from({ length: unitCount - 8 }, (_, i) => [`extra-${i}`, 'waiting', 'red', 5])]), { mode });
            const rejected = await native(oversized);
            assert.equal(rejected.ok, false);
            assert.equal(rejected.error.code, 'scenario_limit');
            assert.match(rejected.error.message, /at most 8 units/);
            if (wasm) assert.deepEqual((await wasm(oversized)).error, rejected.error);
        }
    }
    return { denseTruth, results };
}
