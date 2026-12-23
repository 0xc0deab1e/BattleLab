import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

export async function verifyReceiverMarking(native, other) {
    const file = 'statuses/outerplane-chain-marked.battle';
    const source = await readFile(new URL('../../content/packs/outerplane/' + file, import.meta.url), 'utf8');
    const request = { op: 'batch', documents: [{ file, source }, { file: 'receiver-marking.battle', source: `
      (unit attacker (stats (speed 200) (max_hp 2000) (attack 1000))
        (skill combo (input_targets enemies 1)
          (effect before (targets chosen (scaled_damage 1000 normal)))
          (effect mark (targets chosen (apply outerplane-chain-marked)))
          (effect area (targets enemies (scaled_damage 1000 normal)))
          (effect legacy (targets chosen (scaled_damage 1000 normal (marked))))
          (effect fixed (targets chosen (damage 1000)))
          (effect dot (targets chosen (dot_damage 1000 1000)))
          (effect cleanse (targets chosen (remove outerplane-chain-marked)))
          (effect after-cleanse (targets chosen (scaled_damage 1000 normal)))
          (effect remark (targets chosen (apply outerplane-chain-marked)))
          (effect defeat (targets chosen (defeat synthetic)))
          (effect revive (targets (life enemies dead) (revive 5000)))
          (effect after-revival (targets chosen (scaled_damage 1000 normal)))))
      (unit target (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
      (scenario (seed 17) (max_turns 1)
        (fighter a attacker blue (gauge 100))
        (fighter b target red) (fighter c target red)
        (act a combo b))
    ` }] };
    const result = await native(request);
    assert(result.ok, JSON.stringify(result.error));
    if (other) {
        const compared = await other(request);
        assert(compared.ok, JSON.stringify(compared.error));
        assert.deepEqual(compared.data, result.data);
    }
    const events = result.data.events;
    const calculated = events.filter(event => event.kind === 'damage_calculated')
        .map(({ data }) => [data.targetId, data.requested]);
    assert.deepEqual(calculated, [['b', 1000], ['b', 1150], ['c', 1000], ['b', 1150], ['b', 1000], ['b', 1000]]);
    const resolved = events.filter(event => event.kind === 'damage_resolved')
        .map(({ data }) => [data.context.targetId, data.hpLost]);
    assert.deepEqual(resolved, [['b', 1000], ['b', 1150], ['c', 1000], ['b', 1150], ['b', 1000], ['b', 1000], ['b', 1000], ['b', 1000]]);
    assert.equal(events.filter(event => event.kind === 'status_removed').length, 2);
    assert(events.some(event => event.kind === 'died'));
    assert(events.some(event => event.kind === 'revived'));
    return calculated;
}
