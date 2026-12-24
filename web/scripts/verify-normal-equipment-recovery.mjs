import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { pathToFileURL } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';

// Real GV802 effect IDs; all character stats/instance IDs are synthetic.
const hit = '(integer_damage 1000 normal (attack_rate 1000 1000))';
const crit = '(integer_damage 1000 critical (attack_rate 1000 1000))';
const miss = '(integer_damage 1000 missed (attack_rate 1000 1000))';
const unit = `
(unit santa-sweetheart-luna (stats (speed 100) (max_hp 10000) (attack 1000))
  (skill hit (slot 1) (input_targets enemies 1) (effect hit (targets chosen ${hit})) (burst 1 1 0))
  (skill miss (input_targets enemies 1) (effect hit (targets chosen ${miss})))
  (skill crit (input_targets enemies 1) (effect hit (targets chosen ${crit})))
  (skill double (input_targets enemies 1) (effect first (targets chosen ${hit})) (effect second (targets chosen ${hit})))
  (skill follow (input_targets enemies 1) (effect follow (targets self (follow_up hit chosen))))
  (skill wait (input_targets none)))
(unit target (stats (speed 1) (max_hp 10000) (attack 1000))
  (skill hit (slot 1) (input_targets enemies 1) (effect hit (targets chosen ${hit})))
  (skill double (input_targets enemies 1) (effect first (targets chosen ${hit})) (effect second (targets chosen ${hit})))
  (skill miss (input_targets enemies 1) (effect hit (targets chosen ${miss})))
  (skill wait (input_targets none)))
(unit counter (stats (speed 1) (max_hp 10000) (attack 1000))
  (passive (trigger reply attack_hit enemy (per_action 1) (target owner) (boundary after_action) (counter_basic)))
  (skill hit (slot 1) (input_targets enemies 1) (effect hit (targets chosen ${hit}))))
`;
const equipment = (slot, id, tier) => `(outerplane-${slot}-${id} (breakthrough ${tier}))`;
const fighter = (gear, options = '') => `(fighter a santa-sweetheart-luna blue ${options} ${gear ? `(equipment ${gear})` : ''})`;
const request = (body, {seed = 7, turns = 1, extra = ''} = {}) =>
    ({ op: 'batch', documents: [{ file:'recovery-equipment.battle', source: unit+extra+`(scenario (seed ${seed}) (max_turns ${turns}) ${body})` }] });
const values = (rows, id) => rows.events.filter(e => ['status_applied','status_replaced'].includes(e.kind) && e.data.statusId === id)
    .map(e=>Number(e.data.status.value.numerator)/Number(e.data.status.value.denominator));
const heals = rows => rows.events.filter(e=>e.kind==='healed').map(e=>[e.data.targetId,e.data.after-e.data.before]);
const hp = (rows,id) => rows.state.units.find(x=>x.id===id).hp;
function update(inventory,file,change) {
    const row=inventory.files.find(x=>x.file===file), source=JSON.parse(row.source);
    change(source); row.source=JSON.stringify(source);
}
const comparable = ({ engine, ...rest }) => rest;
function unwrap(r) { assert(r.ok,JSON.stringify(r.error)); return r.data; }

export async function verifyNormalEquipmentRecovery(native, peers = []) {
    const run=async req=>{
        const result=unwrap(await native(req));
        for(const peer of peers) assert.deepEqual(comparable(unwrap(await peer(req))),comparable(result));
        return result;
    };
    const normalFoe='(fighter foe target red)';
    const ownerTurn='(gauge 100) (ap 20)';
    const protection='outerplane-normal-gear-protection';
    const solidity='outerplane-normal-gear-solidity';
    // Incoming hit triggers independent of owner skill; two same-action hits are one activation.
    for (const [tier, amount] of [400,500,600,700,800].entries()) {
        const result=await run(request(`${fighter(equipment('accessory',tier===4?93533:tier===0?1034:1663,tier),'(speed 1)')} (fighter foe target red (gauge 100) (speed 100)) (act foe double a)`));
        assert.deepEqual(values(result,protection),[amount]);
    }
    const protectedTwice=await run(request(`${fighter(equipment('accessory',1784,4),'(speed 1)')} (fighter foe target red (gauge 100) (speed 100)) (act foe hit a) (act foe hit a)`,{turns:2}));
    assert.deepEqual(values(protectedTwice,protection),[800,800]);
    assert.equal(hp(protectedTwice,'a'),8800);
    assert.deepEqual(protectedTwice.events.filter(e=>e.kind==='shield_absorbed').map(e=>e.data.amount),[800]);

    for(const [tier,amount] of [1000,1250,1500,1750,2000].entries()) {
        const result=await run(request(`${fighter(equipment('weapon',tier===4?92063:tier===0?10:760,tier),ownerTurn)} ${normalFoe} (act a wait)`));
        assert.deepEqual(values(result,solidity),[amount]);
    }
    const follow=await run(request(`${fighter(equipment('weapon',760,4),ownerTurn)} ${normalFoe} (act a follow foe)`));
    assert.deepEqual(values(follow,solidity),[2000,2000]);
    const dual=await run(request(`${fighter(equipment('weapon',760,4)+' '+equipment('accessory',1784,4),'(gauge 100) (speed 1)')} (fighter foe target red (speed 100)) (act a wait) (act foe hit a)`,{turns:2}));
    assert.deepEqual(values(dual,solidity),[2000]);
    assert.deepEqual(values(dual,protection),[800]);
    assert.equal(hp(dual,'a'),10000);
    const buffLock='(status lock (category debuff) (duration owner_turn_end 3) (block_buffs new refresh stack extend)) (unit locked-source (stats (speed 1) (max_hp 10000)) (passive (trigger set entered_battle owner 1 (targets enemies (apply lock)))) (skill wait (input_targets none)))';
    const locked=await run(request(`${fighter(equipment('weapon',760,4),ownerTurn)} (fighter foe locked-source red) (act a wait)`,{extra:buffLock}));
    assert.deepEqual(values(locked,solidity),[]);
    // Entry buff uses the shared canonical ID even when the unit did not itself request that document.
    const entry=await run(request(`${fighter(equipment('accessory',93503,4),ownerTurn)} ${normalFoe} (act a wait)`));
    assert(entry.events.some(e=>e.kind==='status_applied'&&e.data.statusId==='outerplane-attack-up'&&e.data.targetId==='a'));
    for(const [tier,[numerator,denominator]] of [['1','2'],['5','8'],['3','4'],['7','8'],['1','1']].entries()) {
        const {documents}=request(`${fighter(equipment('accessory',1763,tier),ownerTurn)} ${normalFoe} (act a wait)`);
        const exact=await run({op:'analyze_conditions',mode:'exact',horizon:{maxDepth:1},documents,
            goals:[{name:'entry attack buff',condition:{kind:'compare',operator:'eq',value:1,metric:{kind:'count',event:{kind:'status_applied',actorId:'a',statusId:'outerplane-attack-up'}}}}]});
        assert.deepEqual(exact.statistics.success,{numerator,denominator});
    }
    const noEntry=await run(request(`${fighter('',ownerTurn)} ${normalFoe} (act a wait)`));
    assert(!noEntry.events.some(e=>e.kind==='status_applied'&&e.data.statusId==='outerplane-attack-up'));

    const missed=await run(request(`${fighter(equipment('accessory',1784,4),'(speed 1) (hp 5000)')} (fighter foe target red (gauge 100) (speed 100)) (act foe miss a)`));
    // The current engine may resolve a glancing hit as damage: count it only if damage settled.
    const glance=5000-hp(missed,'a'); assert.equal(glance,500);
    assert.deepEqual(values(missed,protection),glance>0?[800]:[]);
    const missedManeuver=await run(request(`${fighter(equipment('accessory',1772,4),'(speed 1) (hp 5000)')} (fighter foe target red (gauge 100) (speed 100)) (act foe miss a)`));
    assert.deepEqual(heals(missedManeuver),glance>0?[['a',3000]]:[]);
    const noDamage='(status ward (category buff) (duration owner_turn_end 2) (interceptor incoming 0 (block))) (unit ward-source (stats (speed 1) (max_hp 10000)) (passive (trigger set entered_battle owner 1 (targets enemies (apply ward)))) (skill hit (input_targets enemies 1) (effect hit (targets chosen '+hit+'))))';
    const blockedHit=await run(request(`${fighter(equipment('accessory',1784,4),'(speed 1) (hp 5000)')} (fighter foe ward-source red (gauge 100) (speed 100)) (act foe hit a)`,{extra:noDamage}));
    assert.equal(hp(blockedHit,'a'),5000);
    assert.deepEqual(values(blockedHit,protection),[]);
    const shieldedHeal=await run(request(`${fighter(equipment('weapon',760,4)+' '+equipment('accessory',1772,4),'(gauge 100) (speed 1) (hp 5000)')} (fighter foe target red (speed 100)) (act a wait) (act foe hit a)`,{turns:2}));
    assert.deepEqual(heals(shieldedHeal),[['a',3000]]);
    // Healing uses recipient's maximum HP; lowest ratio is intentionally not lowest absolute HP.
    for (const [tier, amount] of [3000,3700,4400,5100,6000].entries()) {
        const result=await run(request(`${fighter(equipment('weapon',tier===4?92043:tier===0?8:758,tier),ownerTurn+' (hp 9000)')} (fighter b target blue (max_hp 20000) (hp 2000)) (fighter c target blue (max_hp 3000) (hp 1000)) ${normalFoe} (act a hit (burst 1) foe)`));
        assert.deepEqual(heals(result),[['b',amount]]);
    }
    const ordinary=await run(request(`${fighter(equipment('weapon',758,4),ownerTurn+' (hp 5000)')} ${normalFoe} (act a hit foe)`));
    assert.deepEqual(heals(ordinary),[]);
    const block='(status healing-block (category debuff) (duration owner_turn_end 3) (blocks_healing true)) (unit source (stats (speed 1) (max_hp 10000)) (passive (trigger set entered_battle owner 1 (targets enemies (apply healing-block)))) (skill wait (input_targets none)))';
    const blocked=await run(request(`${fighter(equipment('weapon',758,4),ownerTurn+' (hp 5000)')} (fighter foe source red) (act a hit (burst 1) foe)`,{extra:block}));
    assert.equal(hp(blocked,'a'),5000);
    const cap=await run(request(`${fighter(equipment('weapon',758,4),ownerTurn+' (hp 9500)')} ${normalFoe} (act a hit (burst 1) foe)`));
    assert.deepEqual(heals(cap),[['a',500]]);

    // Critical 20% independent probability: test both fixed Seed outcomes without requiring any particular seed algorithm.
    let critSuccess=false, critFail=false;
    for(let seed=1;seed<=32&&(!critSuccess||!critFail);seed++) {
        const result=await run(request(`${fighter(equipment('weapon',999,4),ownerTurn+' (hp 5000)')} ${normalFoe} (act a crit foe)`,{seed}));
        const got=heals(result);
        if(got.length) { assert.deepEqual(got,[['a',2000]]); critSuccess=true; }
        else critFail=true;
    }
    assert(critSuccess&&critFail);
    const notCritical=await run(request(`${fighter(equipment('weapon',641,4),ownerTurn+' (hp 5000)')} ${normalFoe} (act a hit foe)`));
    assert.deepEqual(heals(notCritical),[]);
    const missedCritical=await run(request(`${fighter(equipment('weapon',641,4),ownerTurn+' (hp 5000)')} ${normalFoe} (act a miss foe)`));
    assert.deepEqual(heals(missedCritical),[]);
    // Consecration watches enemy counter completion regardless of counter target.
    const counter=await run(request(`${fighter(equipment('accessory',93043,4),ownerTurn+' (hp 5000)')} (fighter foe counter red) (act a hit foe)`));
    assert.deepEqual(heals(counter),[['a',2000]]);
    const noCounter=await run(request(`${fighter(equipment('accessory',1764,4),ownerTurn+' (hp 5000)')} ${normalFoe} (act a hit foe)`));
    assert.deepEqual(heals(noCounter),[]);

    const maneuver=await run(request(`${fighter(equipment('accessory',93123,4),'(speed 1) (hp 6000)')} (fighter foe target red (gauge 100) (speed 100)) (act foe hit a) (act foe hit a) (act foe hit a)`,{turns:3}));
    assert.deepEqual(heals(maneuver),[['a',3000],['a',3000]]);
    const afflictions=`
      (status one (category debuff) (duration owner_turn_end 4))
      (status two (category debuff) (duration owner_turn_end 4))
      (status locked (category debuff) (duration owner_turn_end 4) (dispellable false))
      (unit source (stats (speed 1) (max_hp 10000))
        (passive (trigger set entered_battle owner 1 (each enemies (apply one) (apply two) (apply locked))))
        (skill wait (input_targets none)))
    `;
    for(const gear of [equipment('weapon',92113,4),equipment('accessory',93143,4)]) {
        const result=await run(request(`${fighter(gear,ownerTurn)} (fighter foe source red) (act a wait)`,{extra:afflictions}));
        const remaining=result.state.units.find(u=>u.id==='a').statuses.map(s=>s.id);
        assert(remaining.includes('locked'));
        assert.equal(remaining.filter(id=>id==='one'||id==='two').length,1);
    }

    // Import real definition IDs, not the private account inventory. The rows are known supported and tiered.
    const fixture=JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json',import.meta.url),'utf8'));
    const {inventory}=fixture;
    update(inventory,'equipment.json',data=>{
        data[758]={...data[201],grade:'unique',star:6};
        data[1772]={...data[207],grade:'unique',star:6};
    });
    update(inventory,'enhance.json',data=>{
        for(const slot of ['weapon','accessory'])data.expCurves[`${slot}|unique|6`]=Array.from({length:11},(_,i)=>i*100);
    });
    update(inventory,'equipment-passives.json',data=>{
        data[758]={textByTier:['opaque']}; data[1772]={textByTier:['opaque']};
    });
    update(inventory,'user_item.json',data=>{
        const main=data.ItemList.find(x=>x.ItemUID===301);
        main.ItemID=758; main.BreakLimitLevel=4;
        data.ItemList.push({...main,ItemUID:308,ItemID:1772,BreakLimitLevel:2,OptionList:[],SubOptionList:[]});
    });
    const importReq={...inventory,op:'import_outerplane',includeInventory:true};
    const imported=await run(importReq);
    const row=imported.characters[0];
    assert.equal(row.equipmentRanks['outerplane-weapon-758'].breakthrough,4);
    assert.equal(row.equipmentRanks['outerplane-accessory-1772'].breakthrough,2);
    assert(!row.unsupported.includes('equipment-passive/758'));
    assert(!row.unsupported.includes('equipment-passive/1772'));
    const unarmed=structuredClone(importReq);
    update(unarmed,'user_item.json',x=>{x.ItemList.find(x=>x.ItemUID===301).CharUID=0;});
    const replacement=(await run(unarmed)).characters[0];
    assert(!replacement.equipment.includes('outerplane-weapon-758'));
    assert(replacement.equipment.includes('outerplane-accessory-1772'));
    console.log('Normal equipment recovery/barrier/cleanse regression passed');
}
if (process.argv[1] && pathToFileURL(process.argv[1]).href===import.meta.url) {
    const native=nativeRuntime(process.env.BATTLELAB_BUILD??'Release');
    try { await verifyNormalEquipmentRecovery(req=>native.request(req)); } finally { native.close(); }
}
