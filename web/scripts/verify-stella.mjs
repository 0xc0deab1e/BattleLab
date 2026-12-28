import assert from 'node:assert/strict';
import { loadLibrary, withManifest } from './library-assets.mjs';

const definitions = ids => withManifest(async schema => {
    const { resolver, files } = await loadLibrary(schema);
    return resolver.resolve(ids.map(id => 'outerplane/' + id)).map(({ pack, entry }) => ({
        file: schema.documentName(pack, entry.file), source: files.get(schema.assetPath(pack, entry.file)).toString('utf8')
    }));
});

export async function verifyStella(request) {
    const library = await definitions(['stella']);
    const run = async (action, options = '', enemies = ['b', 'c', 'd'], exact = false) => {
        const source = `
(status haste (category buff) (modifier speed rate 30% always dynamic))
(unit runner (stats (speed 80) (max_hp 10000) (resilience 0)) (skill wait (input_targets none))
 (passive (trigger boost entered_battle owner 1 (targets self (apply haste)))))
(status prize (category buff))
(status locked (category buff) (dispellable false))
(unit dummy (stats (max_hp 10000) (speed 1) (resilience 0)) (skill wait (input_targets none))
  (passive (trigger grant entered_battle owner 1 (each self (apply prize) (apply locked)))))
(scenario (seed 17) (max_turns 1)
 (fighter a stella blue (gauge 100) (ap 200) (growth 5) (attack 100) (critical_rate 0%) ${options})
 ${enemies.map(id => `(fighter ${id} ${id === "fast" ? "runner" : "dummy"} red ${id === "fragile" ? "(max_hp 1)" : ""} (speed ${id === 'b' ? 1 : id === 'fast' ? 80 : 90}) (gauge 60) (weakness_gauge 30))`).join('\n')}
 (act a ${action}))`;
        const documents = [...library, { file: 'stella-test.battle', source }];
        const reply = await request(exact ? { op: 'diagnose_analysis', mode: 'exact', depth: 1, documents,
            goals: [{ name: 'transfer', event: 'status_applied', actorId: 'a', statusId: 'prize' }] }
            : { op: 'batch', documents });
        assert(reply.ok, JSON.stringify(reply.error));
        return reply.data;
    };
    for (const [chosen, expected] of [['b', ['b', 'c']], ['c', ['c', 'd']], ['d', ['c', 'd']]]) {
        const result = await run('equal-judgment ' + chosen, '(levels (equal-judgment 5))');
        for (const unit of result.state.units.slice(1)) {
            const hit = expected.includes(unit.id);
            assert.equal(unit.hp < 10000, hit);
            assert.equal(unit.weaknessGauge.current, hit ? 28 : 30);
            assert.equal(unit.gauge.numerator, hit ? '40' : '60');
        }
    }
    for (const [level, numerator] of [[1, '3'], [3, '4']]) {
        const ranked = await run('equal-judgment b', `(levels (equal-judgment ${level}))`, ['b', 'c', 'fast']);
        const checks = ranked.events.filter(e => e.kind === 'effect_application_checked');
        assert.deepEqual(checks.map(e => e.data.targetId), ['b', 'fast']);
        for (const check of checks) assert.deepEqual(check.data.activationRate, { numerator, denominator: '5' });
    }
    const lethal = await run("equal-judgment fragile", "", ["fragile", "c", "d"]);
    assert(lethal.state.units[1].isDead);
    assert.equal(lethal.state.units[2].weaknessGauge.current, 29);
    assert.equal(lethal.state.units[3].hp, 10000);
    const solo = await run('equal-judgment b', '', ['b']);
    assert.equal(solo.state.units[1].weaknessGauge.current, 29);
    const shock = '(equipment (outerplane-weapon-777 (breakthrough 4)))';
    const weaponChecks = result => result.events.filter(e => e.kind === 'effect_application_checked' &&
        e.data.triggerId === 'equipment/outerplane-weapon-777/passive').map(e => e.data.targetId);
    assert.deepEqual(weaponChecks(await run('equal-judgment b', shock, ['b'])), ['b']);
    assert.deepEqual(weaponChecks(await run('equal-judgment b', shock, ['b', 'c'])), []);
    assert.deepEqual(weaponChecks(await run('equal-judgment (burst 1)', shock, ['b'])), []);
    for (const burst of [1, 2, 3]) {
        const result = await run(`equal-judgment (burst ${burst})`);
        assert(result.state.units.slice(1).every(unit => unit.hp < 10000 && unit.weaknessGauge.current === 28));
    }
    const gear = await run("unforgivable-sinner b", "(equipment stella-ee) (levels (unforgivable-sinner 4))", ["b"]);
    assert(gear.state.units[0].statuses.some(s => s.id === "prize"));
    assert(gear.state.units[1].statuses.some(s => s.id === "locked"));
    assert.equal(gear.state.units[1].gauge.numerator, "30");
    for (const level of [1, 3, 4, 5]) {
        const result = await run('unforgivable-sinner b', `(levels (unforgivable-sinner ${level}))`, ['b'], true);
        assert.deepEqual(result.statistics.success, level < 4
            ? { numerator: '17', denominator: '20' } : { numerator: '1', denominator: '1' });
    }
}
