import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { pathToFileURL } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';
import { startServer } from './http-runtime.mjs';
import { opponentSpecExample } from './verify-opponent-specs.mjs';

const source = `
(status curse (category debuff) (duration owner_turn_end 1) (blocks_action true))
(status longer (category debuff) (duration owner_turn_end 3))
(unit afflicted (stats (max_hp 10000) (speed 1))
 (passive (trigger begin entered_battle owner 1 (each self (apply curse) (apply longer))))
 (skill wait (input_targets none)))
(unit attacker (stats (max_hp 10000) (speed 1000))
 (skill wait (input_targets none) (skill_class non_attack))
 (skill hit (input_targets enemies 1) (effect hit (targets chosen (damage 100))))
 (skill area (input_targets none) (damage_policy area allow_revival) (effect hit (targets enemies (damage 100)))))
(unit santa-sweetheart-luna (stats (max_hp 10000) (speed 1000))
 (skill single (slot 1) (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (damage 1))) (burst 1 1 0))
 (skill support (slot 2) (input_targets none) (skill_class non_attack)
  (effect heal (targets self (heal 1))) (burst 1 1 0))
 (skill rest (slot 3) (input_targets none) (skill_class non_attack)))
(unit dummy (stats (max_hp 10000) (speed 1)) (skill wait (input_targets none)))
`;
const documents=(body,turns=1,seed=7)=>[{file:'normal-gear-duration-stealth.battle',source:source+`(scenario (seed ${seed}) (max_turns ${turns}) ${body})`}];
const gearId=(id,slot)=>`outerplane-${slot}-${id}`;
const equip=(id,slot,tier=4)=>id?`(equipment (${gearId(id,slot)} (breakthrough ${tier})))`:'';
const fighter=(id,definition,team,opts='')=>`(fighter ${id} ${definition} ${team} ${opts})`;
const statuses=(result,id)=>result.state.units.find(u=>u.id===id).statuses;
const has=(result,id,status)=>statuses(result,id).some(s=>s.id===status);
const stealth='fatal-stealth';
const goal=(actorId,statusId,value)=>({name:'normal gear duration/stealth witness',condition:{kind:'compare',operator:'eq',value,
    metric:{kind:'state',actorId,field:'status_count',statusId}}});
const action=(skillId,targets=[],burstLevel=0)=>({skillId,targets,burstLevel});
const comparable=({engine,...result})=>{
    if(result.evaluation?.engine){const {engine:_,...evaluation}=result.evaluation;return {...result,evaluation};}
    return result;
};
const update=(inventory,file,change)=>{
    const entry=inventory.files.find(row=>row.file===file);
    const data=JSON.parse(entry.source); change(data); entry.source=JSON.stringify(data);
};
const loadout=(inventory,id,slot,tier=4)=>{
    update(inventory,'equipment.json',x=>{x[id]={...x[slot==='accessory'?207:201],grade:'unique',star:6};});
    update(inventory,'enhance.json',x=>{x.expCurves[`${slot}|unique|6`]=Array.from({length:11},(_,i)=>i*100);});
    update(inventory,'equipment-passives.json',x=>{x[id]={textByTier:['opaque']};});
    const uid=slot==='weapon'?301:308;
    update(inventory,'user_item.json',x=>{
        const item=x.ItemList.find(row=>row.ItemUID===301);
        if(slot==='accessory') x.ItemList=x.ItemList.filter(row=>![306,308].includes(row.ItemUID));
        else x.ItemList=x.ItemList.filter(row=>![301,306].includes(row.ItemUID));
        x.ItemList.push({...item,ItemUID:uid,ItemID:id,BreakLimitLevel:tier,OptionList:[],SubOptionList:[],SmeltingCount:0});
    });
    return uid;
};
const remove=(inventory,uid)=>update(inventory,'user_item.json',x=>{x.ItemList.find(row=>row.ItemUID===uid).CharUID=0;});
export async function verifyNormalEquipmentDurationStealth(native,peers=[]){
    const unwrap=r=>{assert(r.ok,JSON.stringify(r.error));return r.data;};
    const run=async req=>{
        const result=unwrap(await native(req));
        for(const peer of peers) assert.deepEqual(comparable(unwrap(await peer(req))),comparable(result));
        return result;
    };
    const batch=(body,turns=1,seed=7)=>run({op:'batch',documents:documents(body,turns,seed)});
    const e=fighter('e','attacker','red','(gauge 100)');
    const a=(id,tier=4)=>fighter('a','afflicted','blue',equip(id,'accessory',tier));
    for(const id of [1038,1188,1338,1488,1638,1657,1788,93241,93242,93243]){
        const result=await batch(a(id)+e+'(act e wait)');
        assert(!has(result,'a','curse'));
        assert(has(result,'a','longer'));
    }
    assert(has(await batch(a()+e+'(act e wait)'),'a','curse'));
    const exact=await run({op:'analyze_conditions',mode:'exact',horizon:{maxDepth:1},documents:documents(a(1788,0)+e),
        goals:[goal('a','curse',0)],policy:{kind:'priorities',actors:[{actorId:'e',choices:[action('wait')]}]}});
    assert.deepEqual(exact.statistics.success,{numerator:'1',denominator:'2'});
    const outcomes=new Set();
    for(let seed=0;seed<8;seed++) outcomes.add(has(await batch(a(1788,0)+e+'(act e wait)',1,seed),'a','curse'));
    assert.deepEqual(outcomes,new Set([true,false]));
    const owner=(id,tier=4)=>fighter('a','santa-sweetheart-luna','blue','(gauge 100) (ap 100) '+equip(id,'weapon',tier));
    const ally=fighter('h','dummy','blue','(hp 500)');
    const foe=fighter('e','dummy','red');
    for(const id of [785,92291,92292,92293]){
        assert(has(await batch(owner(id)+ally+foe+'(act a single (burst 1) e)'),'h',stealth));
        assert(!has(await batch(owner(id)+ally+foe+'(act a single e)'),'h',stealth));
    }
    assert(has(await batch(owner(785)+ally+foe+'(act a support (burst 1))'),'h',stealth));
    for(const [burstLevel,expected] of [[1,'1'],[0,'0']]){
        const blessingExact=await run({op:'analyze_conditions',mode:'exact',horizon:{maxDepth:1},
            documents:documents(owner(785)+ally+foe+`(act a single ${burstLevel?'(burst 1) ':''}e)`),
            goals:[goal('h',stealth,1)]});
        assert.deepEqual(blessingExact.statistics.success,{numerator:expected,denominator:'1'},JSON.stringify(blessingExact).slice(0,8000));
    }
    const example=JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json',import.meta.url),'utf8'));
    for(const [id,slot] of [[1788,'accessory'],[785,'weapon']]){
        const courage=slot==='accessory';
        const inventory=structuredClone(example.inventory);
        const uid=loadout(inventory,id,slot);
        const imported=(await run({...inventory,op:'import_outerplane'})).characters.find(r=>r.position===1);
        assert.equal(imported.equipmentRanks[gearId(id,slot)].breakthrough,4);
        assert(!imported.unsupported.includes('equipment-passive/'+id));
        const off=structuredClone(inventory);remove(off,uid);
        assert(!(await run({...off,op:'import_outerplane'})).characters.find(r=>r.position===1).equipment.includes(gearId(id,slot)));
        // Use real reassembly paths, with the same synthetic entry/attack conditions.
        // The registered imported character ID is santa; grant curse from an enemy at entry instead.
        const curseGrant='(unit curse-enemy (stats (max_hp 10000) (speed 1000)) (passive (trigger grant entered_battle owner 1 (targets enemies (apply curse)))) (skill wait (input_targets none)))';
        const doc=(body)=>[{file:'normal-equipment-candidate.battle',source:source+curseGrant+`(scenario (seed 7) (max_turns 1) ${body})`}];
        const santa=fighter('santa','santa-sweetheart-luna','blue',courage?'':'(gauge 100) (ap 100)');
        const opponent=fighter('e',courage?'curse-enemy':'dummy','red',courage?'(gauge 100)':'');
        const low=fighter('h','dummy','blue','(hp 1)');
        const candidate=await run({...example,inventory,actors:[example.actors[0]],
            slots:[{actorId:'santa',slot,candidates:[String(uid),null]}],documents:doc(santa+opponent+low),
            goals:[courage?goal('santa','curse',0):goal('h',stealth,1)],policy:{kind:'priorities',actors:[
                {actorId:'e',choices:[action('wait')]},{actorId:'santa',choices:[action('single',['e'],courage?0:1)]}]}});
        assert.equal(candidate.candidates.length,2);
        for(const row of candidate.candidates)
            assert.equal(row.goalObservations[0]?.observed[0],row.assignment.some(x=>x.itemId===String(uid))?'Yes':'No',JSON.stringify(row));
        const spec=await opponentSpecExample();
        const specUid=loadout(spec.teamSpec.inventory,id,slot);
        spec.documents=doc(fighter('a',courage?'curse-enemy':'dummy','blue',courage?'(gauge 100)':'')+
            spec.teamSpec.actors.map(({actorId})=>fighter(actorId,'santa-sweetheart-luna','red',
                courage?'':actorId==='r1'?'(gauge 100) (ap 100)':actorId==='r2'?'(hp 1)':'')).join(' '));
        spec.teamSpec.actors=spec.teamSpec.actors.map(({actorId})=>({actorId,choices:[action('single',['a'],courage?0:1)]}));
        spec.policies=[{id:'duration-stealth',actors:[{actorId:'a',choices:[action('wait')]}]}];
        spec.goals=[courage?goal('r1','curse',0):goal('r2',stealth,1)];
        const observed=result=>{
            assert(result.evaluation,JSON.stringify(result));
            return result.evaluation.policies[0].results.map(row=>row.goalObservations[0].observed[0]);
        };
        const on=observed(await run(spec));
        assert(on.length&&on.every(x=>x==='Yes'),JSON.stringify(on));
        remove(spec.teamSpec.inventory,specUid);
        const off2=observed(await run(spec));
        assert(off2.length&&off2.every(x=>x==='No'),JSON.stringify(off2));
    }
    console.log('Normal equipment duration/stealth: 14 IDs, Seed/Exact, Import and reassembly passed');
}
if(process.argv[1]&&pathToFileURL(process.argv[1]).href===import.meta.url){
    const configuration=process.env.BATTLELAB_BUILD??'Release';
    const native=nativeRuntime(configuration);let server;
    try{
        if(process.argv.includes('--http'))server=await startServer({},configuration);
        await verifyNormalEquipmentDurationStealth(native.request,server?[server.request]:[]);
    }finally{native.close();await server?.close();}
}
