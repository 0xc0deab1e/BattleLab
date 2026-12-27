import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { pathToFileURL } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';
import { opponentSpecExample } from './verify-opponent-specs.mjs';

const hit = '(integer_damage 1000 normal (attack_rate 1000 1000))';
const source = `
(status boon (category buff) (duration owner_turn_end 20))
(status permanent-boon (category buff) (duration permanent))
(unit santa-sweetheart-luna (stats (speed 100) (max_hp 10000) (attack 1000))
 (passive (trigger begin entered_battle owner 1 (each self (apply boon) (apply permanent-boon))))
 (skill hit (slot 1) (skill_class attack) (input_targets enemies 1)
  (effect hit (targets chosen ${hit})))
 (skill area (slot 2) (skill_class attack) (input_targets enemies 1) (damage_policy area allow_revival)
  (effect hit (targets enemies ${hit})))
 (skill wait (slot 3) (input_targets none) (skill_class non_attack)))
(unit counter (stats (speed 1) (max_hp 20000) (attack 1000))
 (passive (trigger reply attack_contact enemy (per_action 1) (target owner) (counter_basic)))
 (skill hit (slot 1) (skill_class attack) (input_targets enemies 1) (effect hit (targets chosen ${hit}))))
(unit dummy (stats (speed 1) (max_hp 20000)) (skill wait (input_targets none)))
`;
const gear = (slot, id, tier) => `(outerplane-${slot}-${id} (breakthrough ${tier}))`;
const resonance = 'outerplane-normal-gear-resonance';
const vanguard = 'outerplane-normal-gear-vanguard';
const request = (body, turns = 1) => ({op:'batch',documents:[{file:'normal-gear-shields.battle',source:source+`(scenario (seed 7) (max_turns ${turns}) ${body})`}]});
const values = (result, id) => result.events.filter(e=>['status_applied','status_replaced'].includes(e.kind)&&e.data.statusId===id)
    .map(e=>[e.data.targetId,Number(e.data.status.value.numerator)/Number(e.data.status.value.denominator)]);
const comparable = ({engine,...result})=>{
    if(result.evaluation?.engine) {
        const {engine:_,...evaluation}=result.evaluation;
        return {...result,evaluation};
    }
    return result;
};
const update = (inventory,file,modify) => {
    const row=inventory.files.find(x=>x.file===file);
    const data=JSON.parse(row.source); modify(data); row.source=JSON.stringify(data);
};

export async function verifyNormalEquipmentShields(native, peers = []) {
    const unwrap = r=>{assert(r.ok,JSON.stringify(r.error)); return r.data;};
    const run = async req => {
        const result=unwrap(await native(req));
        for(const peer of peers) assert.deepEqual(comparable(unwrap(await peer(req))),comparable(result));
        return result;
    };
    const resonanceBody = action => `(fighter a santa-sweetheart-luna blue (gauge 100) (hp 4000) (equipment ${gear('weapon',768,4)}))
      (fighter h dummy blue (hp 6000)) (fighter b dummy red) (act a ${action})`;
    const resonanceRequest = request(resonanceBody('hit b'));
    const barrier = await run(resonanceRequest);
    assert.deepEqual(values(barrier,resonance),[['h',6000]]);
    assert.deepEqual(values(await run(request(resonanceBody('area b'))),resonance),[]);
    const blocked=request(resonanceBody('hit b'));
    blocked.documents[0].source=blocked.documents[0].source.replace('(unit dummy ',`(status lock (category debuff) (duration owner_turn_end 3) (block_buffs new refresh stack extend))
      (unit dummy `).replace('(skill wait (input_targets none)))','(passive (trigger lock-entry entered_battle owner 1 (targets self (apply lock)))) (skill wait (input_targets none)))');
    assert.deepEqual(values(await run(blocked),resonance),[]);
    const expiry=await run(request(`(fighter a santa-sweetheart-luna blue (gauge 100) (hp 4000) (equipment ${gear('weapon',768,4)}))
      (fighter h dummy blue (hp 6000) (gauge 99) (speed 3)) (fighter b dummy red) (act a hit b) (act h wait)`,2));
    assert(expiry.events.some(e=>e.kind==='status_removed'&&e.data.statusId===resonance&&e.data.targetId==='h'));

    const counter = await run(request(`(fighter a santa-sweetheart-luna red (gauge 100))
      (fighter h counter blue (equipment ${gear('accessory',1786,4)}))
      (act a hit h) (act a hit h)`,2));
    assert.deepEqual(values(counter,vanguard),[['h',1000]]);
    const independent = await run(request(`(fighter a santa-sweetheart-luna red (gauge 100))
      (fighter h counter blue (equipment ${gear('weapon',768,4)} ${gear('accessory',1786,4)})) (act a hit h)`));
    assert.deepEqual(values(independent,vanguard),[['h',1000]]);
    assert.deepEqual(values(independent,resonance),[['h',6000]]);

    const precision = await run(request(`(fighter a santa-sweetheart-luna blue (gauge 100) (equipment ${gear('weapon',788,4)}))
      (fighter b dummy red) (act a area b)`));
    assert.deepEqual(precision.events.filter(e=>e.kind==='status_duration_extended').map(e=>e.data.statusId),['boon']);

    const exact = await run({op:'analyze_conditions',mode:'exact',horizon:{maxDepth:1},documents:resonanceRequest.documents,
        goals:[{name:'receiver barrier',condition:{kind:'compare',operator:'eq',value:1,metric:{kind:'count',event:{kind:'status_applied',actorId:'h',statusId:resonance}}}}]});
    assert.deepEqual(exact.statistics.success,{numerator:'1',denominator:'1'});

    const configure = inventory => {
        update(inventory,'equipment.json',x=>{
            x[768]={...x[201],grade:'unique',star:6};
            x[788]={...x[201],grade:'unique',star:6};
            x[1786]={...x[207],grade:'unique',star:6};
        });
        update(inventory,'enhance.json',x=>{
            for(const slot of ['weapon','accessory'])x.expCurves[`${slot}|unique|6`]=Array.from({length:11},(_,i)=>i*100);
        });
        update(inventory,'equipment-passives.json',x=>{for(const id of [768,788,1786])x[id]={textByTier:['opaque']};});
        update(inventory,'user_item.json',x=>{
            x.ItemList=x.ItemList.filter(i=>i.ItemUID!==306);
            const weapon=x.ItemList.find(i=>i.ItemUID===301);
            weapon.ItemID=768; weapon.BreakLimitLevel=4;
            x.ItemList.push({...weapon,ItemUID:308,ItemID:1786,BreakLimitLevel:2,OptionList:[],SubOptionList:[]});
        });
        return inventory;
    };
    const {inventory}=JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json',import.meta.url),'utf8'));
    configure(inventory);
    const imported=await run({...inventory,op:'import_outerplane',includeInventory:true});
    assert.equal(imported.characters[0].equipmentRanks['outerplane-weapon-768'].breakthrough,4);
    assert.equal(imported.characters[0].equipmentRanks['outerplane-accessory-1786'].breakthrough,2);
    assert(!imported.characters[0].unsupported.includes('equipment-passive/768'));
    assert(!imported.characters[0].unsupported.includes('equipment-passive/1786'));
    update(inventory,'user_item.json',x=>{x.ItemList.find(i=>i.ItemUID===301).BreakLimitLevel=2;});
    const preview=await run({...inventory,op:'import_outerplane',includeInventory:false,specPreview:{
        position:1,swapItemId:'301',equipmentGrowth:{breakthrough:4}}});
    const grown=preview.specPreview.rows.find(row=>row.kind==='equipment_growth');
    assert.equal(grown.equipmentRanks['outerplane-weapon-768'].breakthrough,4);

    update(inventory,'user_item.json',x=>{x.ItemList.find(i=>i.ItemUID===301).ItemID=788;});
    const replaced=await run({...inventory,op:'import_outerplane',includeInventory:true});
    assert(!replaced.characters[0].equipment.includes('outerplane-weapon-768'));
    assert(replaced.characters[0].equipment.includes('outerplane-weapon-788'));
    const opponent=await opponentSpecExample();
    configure(opponent.teamSpec.inventory);
    opponent.documents=[{file:'shield-opponent.battle',source:source+`(scenario (seed 7) (max_turns 1)
      (fighter a dummy blue)
      ${opponent.teamSpec.actors.map(({actorId},i)=>`(fighter ${actorId} santa-sweetheart-luna red (gauge ${i===0?100:0}))`).join(' ')})`}];
    opponent.teamSpec.actors=opponent.teamSpec.actors.map(({actorId})=>({actorId,choices:[{skillId:'hit',targets:['a'],burstLevel:0}]}));
    opponent.goals=[{name:'opponent shield',condition:{kind:'compare',operator:'eq',value:1,metric:{kind:'count',event:{kind:'status_applied',actorId:'r1',statusId:resonance}}}}];
    const report=await run(opponent);
    assert(report.evaluation.policies[0].results.length>0);
    assert(report.evaluation.policies[0].results.every(row=>row.goalObservations[0].observed[0]==='Yes'));
    console.log('Normal equipment ally/counter shields and buff duration regression passed');
}

if (process.argv[1] && pathToFileURL(process.argv[1]).href===import.meta.url) {
    const native=nativeRuntime(process.env.BATTLELAB_BUILD??'Release');
    try { await verifyNormalEquipmentShields(req=>native.request(req)); } finally { native.close(); }
}
