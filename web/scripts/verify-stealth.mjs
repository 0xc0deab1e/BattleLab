import assert from 'node:assert/strict';
import { loadLibrary, withManifest } from './library-assets.mjs';

const definitions = ids => withManifest(async schema => {
    const { resolver, files } = await loadLibrary(schema);
    return resolver.resolve(ids.map(id => 'outerplane/' + id)).map(({ pack, entry }) => ({
        file: schema.documentName(pack, entry.file), source: files.get(schema.assetPath(pack, entry.file)).toString('utf8')
    }));
});

export async function verifyStealth(request) {
    const library = await definitions(['fatal', 'gnosis-beth', 'edelweiss']);
    const run = async input => {
        const response = await request(input);
        assert(response.ok, JSON.stringify(response.error));
        return response.data;
    };
    const documents = (scenario, hidden = 'self') => [...library, { file: 'stealth-test.battle', source: `
(unit attacker (stats (speed 200) (max_hp 10000))
 (skill hit (skill_class attack) (input_targets enemies 1) (effect strike (targets chosen (damage 100))))
 (skill aid (skill_class non_attack) (input_targets enemies 1))
 (skill sweep (skill_class attack) (input_targets none) (effect strike (targets enemies (damage 5))))
 (skill reveal (input_targets none) (effect clear (targets enemies (remove fatal-stealth)))))
(unit spy (stats (speed 100) (max_hp 100)) (skill wait (input_targets none))
 (passive (trigger cloak entered_battle owner 1 (targets ${hidden} (apply fatal-stealth)))))
(unit guard (stats (speed 1) (max_hp 100)) (skill wait (input_targets none)))
(scenario (seed 17) ${scenario})` }];
    const start = '(fighter a attacker blue (gauge 100)) (fighter b spy red (gauge 90)) (fighter c guard red)';
    for (const all of [false, true]) {
        const docs = documents('(max_turns 1) ' + start, all ? 'allies' : 'self');
        const prepared = await run({ op: 'prepare', documents: docs });
        const { decision, decisionId } = await run({ op: 'advance', simulationId: prepared.simulationId });
        const targets = skill => decision.options.find(option => option.skillId === skill).eligibleTargets;
        assert.deepEqual(targets('hit'), all ? ['b', 'c'] : ['c']);
        assert.deepEqual(targets('aid'), ['b', 'c']);
        assert.equal((await request({ op: 'submit', decisionId, skillId: 'hit', targets: ['b'] })).ok, all);
    }
    const policy = await run({
        op: 'search_policy', documents: documents('(max_turns 1) ' + start),
        optimize: { actorId: 'a' }, horizon: { maxDepth: 1 },
        opponent: { actions: [{ skillId: 'wait', targets: [] }] },
        baseline: { actions: [{ skillId: 'hit', targets: ['c'] }] },
        allowedActions: [{ skillId: 'hit' }], search: { mode: 'exact' }, verification: { mode: 'exact' }
    });
    assert.deepEqual(policy.firstActions.map(row => row.action.targets), [['c']]);
    const batch = scenario => run({ op: 'batch', documents: documents(scenario) });
    const area = await batch(`(max_turns 1) ${start} (act a sweep)`);
    assert.deepEqual(area.state.units.slice(1).map(unit => unit.hp), [95, 95]);
    for (const first of ['hit c', 'reveal', 'aid b']) {
        const expire = first === 'aid b';
        const fighters = expire ? start : start.replace('gauge 90', 'gauge 0');
        const result = await batch(`(max_turns ${expire ? 3 : 2}) ${fighters}
            (act a ${first}) ${expire ? '(act b wait)' : ''} (act a hit b)`);
        assert.equal(result.state.units[1].hp, 0);
    }
    for (const [unit, skill, options, duration] of [
        ['fatal', 'veil-of-night b', '', 1], ['fatal', 'veil-of-night (burst 2) b', '', 2],
        ['edelweiss', 'ninja-waterspout', '(equipment (edelweiss-ee (enhancement 9)))', 0],
        ['edelweiss', 'ninja-waterspout', '(equipment (edelweiss-ee (enhancement 10)))', 1],
        ['gnosis-beth', 'painful-frame', '', 1],
        ['gnosis-beth', 'painful-frame', '(levels (painful-frame 5))', 2]
    ]) {
        const docs = documents(`(max_turns 1) (fighter a ${unit} blue (gauge 100) (ap 200) (growth 5) ${options})
            (fighter b attacker red) (fighter c guard blue) (act a ${skill})`);
        const result = await run({ op: 'batch', documents: docs });
        const grants = result.events.filter(e => e.kind === 'status_applied' && e.data.statusId === 'fatal-stealth');
        if (duration) assert.equal(grants[0]?.data.targetId, unit === "gnosis-beth" ? "c" : "a");
        assert.deepEqual(grants.map(e => e.data.status.remainingTurns), duration ? [duration] : []);
        if (unit === 'edelweiss' && duration) {
            const exact = await run({ op: 'diagnose_analysis', mode: 'exact', depth: 1, documents: docs,
                goals: [{ name: 'cloak', event: 'status_applied', actorId: 'a', statusId: 'fatal-stealth' }] });
            assert.deepEqual(exact.statistics.success, { numerator: '1', denominator: '1' });
        }
    }
}
