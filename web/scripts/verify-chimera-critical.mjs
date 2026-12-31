import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

export async function verifyChimeraCritical(native, compare = null) {
    const pack = new URL('../../content/packs/outerplane/', import.meta.url);
    const registry = JSON.parse(await readFile(new URL('registrations/pve-opening-models.json', pack), 'utf8'));
    const boss = registry.entries.find(entry => entry.id === 'unidentified-chimera-13');
    const files = [boss.file, ...boss.dependencies.map(ref => `statuses/${ref.split('/')[1]}.battle`)];
    const production = await Promise.all(files.map(async file => ({
        file, source: await readFile(new URL(file, pack), 'utf8'),
    })));
    for (const [opponent, expected] of [
        ['unidentified-chimera-13', [['low', true, 650], ['high', true, 1650]]],
        ['ordinary', [['low', false, 1000], ['high', true, 2500]]],
    ]) {
        const request = { op: 'batch', documents: [...production, { file: 'chimera-critical.battle', source: `
            (unit striker (element earth) (stats (speed 1) (attack 1000) (max_hp 10000))
              (skill hit (input_targets enemies 1)
                (effect hit (targets chosen (scaled_damage 1000 roll (hit 1000 1 reuse))))))
            (unit ordinary (element earth) (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
            (scenario (seed 12) (max_turns 2)
              (fighter low striker blue (speed 300) (gauge 100) (critical_rate 0%) (critical_damage 150%))
              (fighter high striker blue (speed 299) (gauge 100) (critical_rate 100%) (critical_damage 250%))
              (fighter boss ${opponent} red (speed 1) (gauge 0) (defense 0) (damage_reduction 0%))
              (fighter boss-ally ordinary red (gauge 0))
              (act low hit boss) (act high hit boss))
        ` }] };
        const baseline = await native(request);
        assert(baseline.ok, JSON.stringify(baseline.error));
        const observed = compare ? await compare(request) : baseline;
        assert(observed.ok, JSON.stringify(observed.error));
        const { engine: nativeEngine, ...baselineData } = baseline.data;
        const { engine: otherEngine, ...observedData } = observed.data;
        assert.deepEqual(observedData, baselineData);
        const hits = observedData.events.filter(event => event.kind === 'attack_hit')
            .map(({ data }) => [data.context.actorId, data.context.critical, data.hpLost]);
        assert.deepEqual(hits, expected, opponent);
        const affected = observedData.state.units
            .filter(unit => unit.statuses.some(status => status.id === 'chimera-13-critical-environment'))
            .map(unit => unit.id).sort();
        assert.deepEqual(affected, opponent === 'unidentified-chimera-13' ? ['high', 'low'] : []);
    }
    // Source aggregate factors, starting cooldowns and real-target scope in one deterministic plan.
    const selectedSource = `
        (unit ordinary (element earth) (stats (speed 1) (max_hp 50000) (defense 0))
          (skill wait (input_targets none)))
        (scenario (seed 12) (max_turns 4) (team_cp blue 40) (team_cp red 50)
          (fighter boss unidentified-chimera-13 blue (gauge 100) (speed 1000)
            (max_hp 10000) (hp 5000) (attack 1000) (defense 1000)
            (critical_rate 0%) (damage_increase 0%) (effectiveness 10000))
          (fighter first ordinary red (resilience 100000) (weakness_gauge 15))
          (fighter second ordinary red (weakness_gauge 15))
          (fighter third ordinary red (weakness_gauge 15) (immunity outerplane-burn))
          (act boss where-am-i first second)
          (act boss thank-you-for-this-meal)
          (act boss who-are-you)
          (act boss where-am-i))
    `;
    const check = async request => {
        const baseline = await native(request);
        assert(baseline.ok, JSON.stringify(baseline.error));
        const observed = compare ? await compare(request) : baseline;
        assert(observed.ok, JSON.stringify(observed.error));
        const { engine: nativeEngine, ...baselineData } = baseline.data;
        const { engine: otherEngine, ...observedData } = observed.data;
        assert.deepEqual(observedData, baselineData);
        return observedData;
    };
    const documents = [...production, { file: 'chimera-selected.battle', source: selectedSource }];
    const selected = await check({ op: 'batch', documents });
    assert.deepEqual(selected.events.filter(e => e.kind === 'attack_hit').map(e =>
        [e.data.context.targetId, e.data.hpLost]), [
        ['first',1320],['second',1320], // two-target S1; DEF 1000 -> +100‰
        ['first',1935],['second',1935],['third',1935], // half HP S3; +75‰
        ['first',1500],['second',1500],['third',1500], // S2; burn and DEF-up after attack
        ['first',1380],['second',1380],['third',1380], // DEF 1500 -> +150‰ and area
    ]);
    assert.equal(selected.events.filter(e => e.kind === 'unquantified_attack_hit').length, 0);
    const bossAfter = selected.state.units.find(unit => unit.id === 'boss');
    assert.deepEqual(bossAfter.effectiveStats.criticalRate, { numerator: '3', denominator: '25' });
    const stacks = bossAfter.statuses.find(status => status.id === 'chimera-13-critical-stacks');
    assert.equal(stacks.stacks, 4);
    assert.equal(stacks.remainingTurns, null);
    // S1/S3/S2/dynamic-area S1 each drain the opposing pool exactly once;
    // the fourth clamps CP 5 -> 0 rather than applying once per target.
    assert.deepEqual(selected.events.filter(e => e.kind === 'chain_points_changed').map(e =>
        [e.data.team, e.data.before, e.data.after]), [
        ['red', 50, 35], ['red', 35, 20], ['red', 20, 5], ['red', 5, 0],
    ]);
    assert.equal(selected.state.teamChainPoints.blue, 40);
    for (const [id, status, source, turns] of [
        ['boss','chimera-13-shield','boss',3],
        ['boss','outerplane-speed-up','boss',3],
        ['boss','outerplane-defense-up','boss',4],
        ['first','outerplane-burn','boss',5], ['second','outerplane-burn','boss',5]
    ]) {
        assert(selected.state.units.find(u => u.id === id).statuses.some(s =>
            s.id === status && s.sourceId === source && s.remainingTurns === turns), status);
    }
    assert(!selected.state.units.find(u => u.id === 'third').statuses.some(s => s.id === 'outerplane-burn'));
    assert(selected.state.units.filter(u => u.id !== 'boss').every(u => u.weaknessGauge.current === 15));
    const burnSource = selectedSource
        .replace('(fighter first ordinary red (resilience 100000)', '(fighter first ordinary red (speed 300) (gauge 30) (resilience 100000)')
        .replace('(act boss where-am-i))', '(act first wait))');
    const burnTick = await check({ op: 'batch', documents: [...production, { file: 'chimera-burn-tick.battle', source: burnSource }] });
    assert.deepEqual(burnTick.events.filter(e => e.kind === 'damage_resolved' && e.data.context.dotFamily === 'burn')
        .map(e => [e.data.context.actorId, e.data.context.targetId, e.data.hpLost]), [['boss','first',500]]);
    assert(burnTick.state.units.find(u => u.id === 'first').statuses.some(s =>
        s.id === 'outerplane-burn' && s.remainingTurns === 4));
    // At the boss's first turn, each S1 clip has a 3% critical chance.
    // Both selected targets take the non-critical 1320 only with (97/100)^2.
    // The CP drain is deterministic and introduces no separate target RNG.
    const exact = await check({ op: 'analyze_conditions', mode: 'exact', documents,
        horizon: { maxDepth: 1 },
        goals: [{ name: 'Two selected S1 contacts', condition: {
            kind: 'and', items: [['first',48680],['second',48680],['third',50000]].map(([actorId,value]) =>
                ({ kind: 'compare', operator: 'eq', value, metric: { kind: 'state', field: 'hp', actorId } }))
        } }]
    });
    assert.deepEqual(exact.statistics.success, { numerator: '9409', denominator: '10000' });
    return 'Chimera stage 13: critical environment and turn stacks, selected attack damage, dynamic area and status settlement, shared CP drain; Exact first S1';

}
