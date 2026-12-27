import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

// GV802 #640/#681. Synthetic combatants, zero defense, no other damage modifiers.
export async function verifyReceivedHealing(run) {
    const mero = await readFile(new URL('../../content/packs/outerplane/statuses/mero-vampiric.battle', import.meta.url), 'utf8');
    const weapon = (tier, id = 776) => tier === null ? '' : `(equipment (outerplane-weapon-${id} (breakthrough ${tier})))`;
    const scenario = ({ tier = null, id, amount = 1000, rate = 0, damage = 0, hp = 1000,
        foe = '', extra = '', setup = '', effects = '', copies = 1, healer = false, dot = false } = {}) => ({
        op: 'batch', documents: [{ file: 'received.battle', source: `
        ${mero}
        (status burn (category debuff) (duration owner_turn_end 2) (periodic_damage burn owner_turn_start source_attack 500 dynamic once))
        (status regen (category buff) (duration permanent)
          (trigger tick turn_started owner unlimited (targets self (heal 1000))))
        (status block (category debuff) (duration permanent) (blocks_healing true))
        (status barrier (category buff) (duration permanent) (interceptor incoming 1 (shield)))
        (unit probe (stats (speed 100) (max_hp 10000))
          ${setup ? `(passive (trigger setup entered_battle owner 1 ${setup}))` : ''}
          (skill cast (input_targets enemies 1) (skill_class attack)
            ${effects || (damage ? Array.from({length:copies}, (_, i) =>
                `(effect hit${i} (targets chosen (integer_damage 1000 normal (hit 1000 1 reuse))))`).join(' ')
                : `(effect heal (targets self (heal ${amount})))`)}))
        (unit support (stats (speed 1) (max_hp 100000))
          ${healer ? '(passive (trigger assist entered_battle owner 1 (targets allies (heal 1000))))' : ''}
          (skill wait (input_targets none)))
        (scenario (seed 7) (max_turns ${dot ? 2 : 1})
          (fighter a probe blue (gauge 100) (hp ${hp}) (attack ${damage}) (lifesteal ${rate}))
          (fighter b support blue ${weapon(tier,id)})
          (fighter f support red ${foe}) ${extra} (act a cast f) ${dot ? '(act f wait)' : ''})` }]
    });
    const check = async (options, expected) => {
        const request = scenario(options);
        const result = await run(request);
        assert.deepEqual(result.events.filter(e => e.kind === 'healed').map(e => e.data.after - e.data.before),
            expected, JSON.stringify(options));
        return {documents:request.documents, state:result.state};
    };
    await check({}, [1000]);
    for (const [i,id] of [26,176,326,476,626,776,92241,92242,92243].entries())
        await check({id,tier:i%5}, [1100+25*(i%5)]);
    await check({foe:weapon(4)}, [1000]);
    await check({tier:4, amount:3000}, [3600]);
    await check({tier:4, hp:9990}, [10]);
    await check({tier:4, extra:`(fighter c support blue ${weapon(1)})`, amount:101}, [133]);
    await check({tier:4, setup:'(targets self (apply block))'}, []);
    await check({tier:4, damage:1000}, []);
    await check({tier:4, damage:1000, rate:100, setup:'(targets self (apply block))'}, []);
    await check({tier:4, damage:1000, rate:100, setup:'(targets enemies (apply barrier 1000))'}, []);
    await check({tier:4, damage:1000, rate:100, setup:'(targets enemies (apply barrier 500))'}, [60]);
    await check({tier:4, damage:1000, rate:100, foe:'(hp 500)'}, [60]);
    await check({tier:4, damage:1000, rate:100, setup:'(targets self (apply mero-vampiric))'}, [120,240]);
    await check({tier:4, healer:true}, [1200,1200]);
    await check({tier:4, damage:1000, rate:100, setup:'(targets self (apply mero-vampiric))', effects:`
        (effect cleanse (targets self (remove mero-vampiric)))
        (effect hit (targets chosen (integer_damage 1000 normal (hit 1000 1 reuse))))`}, [120]);
    await check({damage:30000, rate:100, extra:'(fighter g support red (hp 1000))',
        effects:'(effect aoe (targets enemies (integer_damage 1000 normal (hit 1000 1 reuse))))'}, [2500,100]);
    await check({tier:4, setup:'(targets self (apply regen))'}, [1200,1200]);
    const periodic = await check({damage:1000, rate:100, dot:true, foe:'(gauge 99.9)',
        effects:'(effect burn (targets chosen (apply burn)))'}, []);
    assert.equal(periodic.state.units.find(unit => unit.id === 'f').hp, 99500);
    await check({tier:4, rate:100, effects:'(effect fixed (targets chosen (additional_damage 1000)))'}, []);
    await check({tier:4, rate:100, damage:1000, effects:`
        (effect hit (targets chosen (integer_damage 1000 normal (hit 1000 1 reuse))))
        (effect fenrir (targets self (heal (* 10% (total_hp_lost previous)))))`}, [120,120]);
    const revived = await check({tier:4, setup:'(each allies (when (> (stat target max_hp) 10000) (additional_damage 100000)))', effects:`
        (effect recover (targets self (heal 1000)))
        (effect revive (each (life allies dead) (revive 1)))
        (effect again (targets self (heal 1000)))`}, [1000,1200]);
    assert.equal(revived.state.units.find(unit => unit.id === 'b').hp, 1);
    await check({damage:30000, rate:100, copies:2}, [2500,2500]);
    for (const [tier,expected] of [[null,[2300,2500]],[4,[2760,3000]]]) {
        await check({tier,damage:23000,rate:100}, [expected[0]]);
        const {documents} = await check({tier,damage:30000,rate:100}, [expected[1]]);
        const exact = await run({op:'analyze_conditions', mode:'exact', horizon:{maxDepth:1}, documents,
            goals:[{name:'capped recovery',condition:{kind:'compare',operator:'eq',value:1000+expected[1],
                metric:{kind:'state',actorId:'a',field:'hp'}}}]});
        assert.deepEqual(exact.statistics.success,{numerator:'1',denominator:'1'});
    }
}
