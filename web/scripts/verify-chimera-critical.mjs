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
    return 'Chimera stage 13: 0% and 100% initial Crit Chance both crit; -85%p Crit DMG, ordinary control unchanged';
}
