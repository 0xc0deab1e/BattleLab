import assert from 'node:assert/strict';
import { readdir, readFile } from 'node:fs/promises';

export async function verifyShichifujaCap(native, other) {
    const pack = new URL('../../content/packs/outerplane/', import.meta.url);
    const read = file => readFile(new URL(file, pack), 'utf8');
    const load = async file => ({ file, source: await read(file) });
    const statuses = (await readdir(new URL('statuses/', pack))).filter(file => file.endsWith('.battle')).sort();
    const definitions = [{ file: 'pack-statuses.battle', source: (await Promise.all(statuses.map(file => read('statuses/' + file)))).join('\n') },
        ...await Promise.all(['shichifuja-very-hard', 'laplace', 'santa-sweetheart-luna', 'summer-knights-dream-ember']
            .map(id => load('units/' + id + '.battle')))];
    async function run(source) {
        const request = { op: 'batch', documents: [...definitions, { file: 'shichifuja-cap-fixture.battle', source }] };
        const result = await native(request);
        assert(result.ok, JSON.stringify(result.error));
        if (other) {
            const compared = await other(request);
            assert(compared.ok, JSON.stringify(compared.error));
            assert.deepEqual(compared.data, result.data);
        }
        return result.data.events.filter(event => event.kind === 'damage_resolved').map(event => event.data);
    }
    const regular = await run(`
      (status probe-curse (category debuff) (periodic_damage curse owner_turn_start (fixed 2000) 1000 dynamic once))
      (status probe-burn (category debuff) (periodic_damage burn owner_turn_start (fixed 2000) 1000 dynamic once))
      (status probe-shield (category buff) (interceptor incoming 0 (shield)))
      (unit probe (stats (speed 500) (max_hp 200000) (attack 20000))
        (skill compare (input_targets none)
          (effect fixed (targets enemies (damage 2000)))
          (effect shield (targets enemies (apply probe-shield 400)))
          (effect additional (targets enemies (additional_damage 2000)))
          (effect scaled (targets enemies (scaled_damage 1000 normal)))
          (effect dots (each enemies (apply probe-curse) (apply probe-burn)))
          (effect separate (targets enemies (explode_dot (family curse) 1000 keep)))))
      (unit control (stats (speed 1) (max_hp 25000)) (skill wait (input_targets none)))
      (scenario (seed 12) (max_turns 3)
        (fighter a probe blue (gauge 101))
        (fighter boss shichifuja-very-hard red (gauge 100) (max_hp 25000))
        (fighter control control red (gauge 100))
        (act a compare) (act boss creeping-toxin) (act control wait))
    `);
    const summarize = (events, id) => events.filter(hit => hit.context.targetId === id)
        .map(hit => [hit.context.kind, hit.context.dotFamily ?? null, hit.context.requested, hit.blocked, hit.absorbed, hit.hpLost]);
    assert.deepEqual(summarize(regular, 'boss'), [
        ['AttackDamageKind', null, 2000, 1000, 0, 1000],
        ['AdditionalDamage', null, 2000, 1000, 400, 600],
        ['AttackDamageKind', null, 1760, 0, 0, 1760],
        ['PeriodicDamage', 'curse', 2000, 0, 0, 2000],
        ['PeriodicDamage', 'burn', 2000, 0, 0, 2000],
        ['PeriodicDamage', 'curse', 2000, 1000, 0, 1000]
    ]);
    assert.deepEqual(summarize(regular, 'control'), [
        ['AttackDamageKind', null, 2000, 0, 0, 2000],
        ['AdditionalDamage', null, 2000, 0, 400, 1600],
        ['AttackDamageKind', null, 2000, 0, 0, 2000],
        ['PeriodicDamage', 'curse', 2000, 0, 0, 2000],
        ['PeriodicDamage', 'burn', 2000, 0, 0, 2000],
        ['PeriodicDamage', 'curse', 2000, 0, 0, 2000]
    ]);
    const chain = await run(`
      (unit opener (stats (speed 500) (max_hp 10000))
        (skill chain (input_targets none)
          (effect fixed (targets enemies (damage 2000)))
          (effect finish (targets other_allies (chain_member chain-strike)))))
      (scenario (seed 12) (max_turns 1)
        (fighter a opener blue (gauge 100))
        (fighter l laplace blue (growth 3))
        (fighter boss shichifuja-very-hard red (max_hp 25000))
        (act a chain))
    `);
    assert.deepEqual(summarize(chain, 'boss').filter(([kind, , amount]) => amount === 2000 && kind !== 'PeriodicDamage'), [
        ['AttackDamageKind', null, 2000, 0, 0, 2000], ['AdditionalDamage', null, 2000, 0, 0, 2000]
    ]);

    // Ember's team cover first scales the incoming 3000 to 2700.
    for (const [id, extra, hpLoss] of [['santa-sweetheart-luna', '(growth 3)', [3000, 1500]],
        ['summer-knights-dream-ember', '(growth 3) (levels (master-spike 5))', [2700, 1800]]]) {
        const budget = await run(`
          (unit probe (stats (speed 500) (max_hp 10000))
            (skill check (input_targets enemies 1)
              (effect first (targets chosen (damage 3000)))
              (effect second (targets chosen (additional_damage 3000)))))
          (scenario (seed 12) (max_turns 1)
            (fighter a probe blue (gauge 100))
            (fighter t ${id} red (max_hp 10000) ${extra})
            (act a check t))
        `);
        assert.deepEqual(summarize(budget, 't').map(hit => hit.at(-1)), hpLoss, id);
    }
    return { fixed: 1000, curse: 1000, chain: 2000, santaAndEmber: 4500 };
}
