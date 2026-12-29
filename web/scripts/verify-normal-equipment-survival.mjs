import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { pathToFileURL } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';
import { startServer } from './http-runtime.mjs';
import { opponentSpecExample } from './verify-opponent-specs.mjs';

const source = `
(unit attacker (stats (max_hp 10000) (speed 1000) (attack 1000) (defense 0))
 (skill hit (input_targets enemies 1) (skill_class attack)
  (effect hit (targets chosen (integer_damage 1000 normal (attack_rate 1000 1000)))))
 (skill kill (input_targets enemies 1) (effect lethal (targets chosen (damage 20000))))
 (skill defeat (input_targets enemies 1) (effect lethal (targets chosen (defeat fixture))))
 (skill wait (input_targets none) (skill_class non_attack)))
(unit santa-sweetheart-luna (stats (max_hp 10000) (speed 1) (defense 0))
 (skill hit (slot 1) (input_targets enemies 1) (effect hit (targets chosen (damage 1000))))
 (skill wait (slot 2) (input_targets none) (skill_class non_attack))
 (skill rest (slot 3) (input_targets none) (skill_class non_attack)))
(unit dummy (stats (max_hp 10000) (speed 1) (defense 0)) (skill wait (input_targets none)))
`;
const documents=(body,turns=1,seed=7)=>[{file:'normal-gear-survival.battle',source:source+`(scenario (seed ${seed}) (max_turns ${turns}) ${body})`}];
const gearId=id=>`outerplane-accessory-${id}`;
const equipped=(id,tier=4)=>id ? `(equipment (${gearId(id)} (breakthrough ${tier})))`:'';
const unit=(id,type,team,options='')=>`(fighter ${id} ${type} ${team} ${options})`;
const hp=(result,id)=>result.state.units.find(u=>u.id===id).hp;
const statuses=(result,id)=>result.state.units.find(u=>u.id===id).statuses;
const shield='outerplane-normal-gear-splendor';
const solidarity='outerplane-normal-stack-solidarity-300';
const stateGoal=(actorId,field,operator,value,statusId)=>({name:'normal gear survival witness',condition:{kind:'compare',operator,value,
    metric:{kind:'state',actorId,field,...(statusId?{statusId}:{})}}});
const action=(skillId,targets=[])=>({skillId,targets,burstLevel:0});
const comparable=({engine,...result})=>{
    if(result.evaluation?.engine) {
        const {engine:_,...evaluation}=result.evaluation;
        return {...result,evaluation};
    }
    return result;
};
const update=(inventory,file,change)=>{
    const entry=inventory.files.find(row=>row.file===file);
    const data=JSON.parse(entry.source); change(data); entry.source=JSON.stringify(data);
};
function loadout(inventory,id,tier=4) {
    update(inventory,'equipment.json',x=>{x[id]={...x[207],grade:'unique',star:6};});
    update(inventory,'enhance.json',x=>{x.expCurves['accessory|unique|6']=Array.from({length:11},(_,i)=>i*100);});
    update(inventory,'equipment-passives.json',x=>{x[id]={textByTier:['opaque']};});
    update(inventory,'user_item.json',x=>{
        const weapon=x.ItemList.find(row=>row.ItemUID===301);
        x.ItemList=x.ItemList.filter(row=>![306,308].includes(row.ItemUID));
        x.ItemList.push({...weapon,ItemUID:308,ItemID:id,BreakLimitLevel:tier,OptionList:[],SubOptionList:[],SmeltingCount:0});
    });
    return inventory;
}
const remove=inventory=>update(inventory,'user_item.json',x=>{x.ItemList.find(row=>row.ItemUID===308).CharUID=0;});

export async function verifyNormalEquipmentSurvival(native, peers=[]) {
    const unwrap=r=>{assert(r.ok,JSON.stringify(r.error)); return r.data;};
    const run=async req=>{
        const result=unwrap(await native(req));
        for(const peer of peers) assert.deepEqual(comparable(unwrap(await peer(req))),comparable(result));
        return result;
    };
    const a=(id,tier)=>unit('a','dummy','blue',equipped(id,tier));
    const e=unit('e','attacker','red','(gauge 100)');
    const ally=unit('h','dummy','blue');
    const batch=(body,turns=1,seed=7)=>run({op:'batch',documents:documents(body,turns,seed)});
    for(const id of [1032,1182,1332,1482,1632,1654,1782,93161,93162,93163]) {
        const r=await batch(a(id,4)+e+'(act e hit a)');
        assert.equal(hp(r,'a'),10000);
        const barrier=statuses(r,'a').find(s=>s.id===shield);
        assert.equal(Number(barrier.value.numerator)/Number(barrier.value.denominator),1500);
    }
    for(const id of [1019,1169,1319,1469,1619,1769,93091,93092,93093]) {
        const r=await batch(a(id,4)+e+'(act e kill a)');
        assert.equal(hp(r,'a'),3000);
        assert.equal(r.events.filter(e=>e.kind==='revived').length,1);
    }
    for(const id of [1021,1171,1321,1471,1621,1771,93111,93112,93113]) {
        const r=await batch(a(id,4)+ally+e+'(act e hit h)');
        assert.equal(hp(r,'a'),9700); assert.equal(hp(r,'h'),9300);
        assert.equal(r.events.filter(e=>e.kind==='damage_shared').length,1);
    }
    assert.equal(hp(await batch(a()+e+'(act e hit a)'),'a'),9000);
    assert.equal(hp(await batch(a()+e+'(act e kill a)'),'a'),0);
    assert.equal(hp(await batch(a()+ally+e+'(act e hit h)'),'h'),9000);
    for(const [id,condition] of [
        [1654,stateGoal('a','status_count','eq',1,shield)],
        [1782,stateGoal('a','status_count','eq',1,shield)],
        [1769,stateGoal('a','hp','eq',1500)]
    ]) {
        const body=a(id,0)+e;
        const skill=[1654,1782].includes(id)?'wait':'kill';
        const inputs={op:'analyze_conditions',mode:'exact',horizon:{maxDepth:1},documents:documents(body+'(act e '+skill+(skill==='kill'?' a':'')+')'),goals:[condition],
            policy:{kind:'priorities',actors:[{actorId:'e',choices:[action(skill,skill==='kill'?['a']:[])]}]}};
        const exact=await run(inputs);
        assert.deepEqual(exact.statistics.success,{numerator:'1',denominator:'2'});
        const outcomes=new Set();
        for(const seed of [0,1,2,3,4,5,6,7]) {
            const r=await batch(body+'(act e '+skill+(skill==='kill'?' a':'')+')',1,seed);
            outcomes.add([1654,1782].includes(id)?statuses(r,'a').some(s=>s.id===shield):hp(r,'a')>0);
        }
        assert.deepEqual(outcomes,new Set([true,false]));
    }

    const example=JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json',import.meta.url),'utf8'));
    for(const id of [1654,1782,1769,1771]) {
        const inventory=loadout(structuredClone(example.inventory),id);
        const imported=(await run({...inventory,op:'import_outerplane'})).characters.find(row=>row.position===1);
        assert.equal(imported.equipmentRanks[gearId(id)].breakthrough,4);
        assert(!imported.unsupported.includes('equipment-passive/'+id));
        const off=structuredClone(inventory); remove(off);
        assert(!(await run({...off,op:'import_outerplane'})).characters.find(row=>row.position===1).equipment.includes(gearId(id)));
        const candidateActor=unit('santa','santa-sweetheart-luna','blue');
        const candidateGoal=[1654,1782].includes(id)?stateGoal('santa','status_count','eq',1,shield):
            id===1769?stateGoal('santa','hp','gt',0):stateGoal('h','hp','eq',9300);
        const testAction=[1654,1782].includes(id)?action('wait'):id===1769?action('kill',['santa']):action('hit',['h']);
        const candidate=await run({...example,inventory,actors:[example.actors[0]],
            slots:[{actorId:'santa',slot:'accessory',candidates:['308',null]}],
            documents:documents(candidateActor+ally+e),
            goals:[candidateGoal],policy:{kind:'priorities',actors:[{actorId:'e',choices:[testAction]},{actorId:'santa',choices:[action('wait')]}]}});
        assert.equal(candidate.candidates.length,2);
        for(const row of candidate.candidates)
            assert.equal(row.goalObservations[0].observed[0],row.assignment.some(x=>x.itemId==='308')?'Yes':'No',JSON.stringify(row));

        const opponent=await opponentSpecExample();
        loadout(opponent.teamSpec.inventory,id);
        // r2–r4 are assembled; use a direct entry/status witness for Solidarity and
        // the direct confirmed-death result for Reincarnation on r1.
        opponent.documents=documents(unit('a','attacker','blue','(gauge 100)')+
            opponent.teamSpec.actors.map(({actorId})=>unit(actorId,'santa-sweetheart-luna','red')).join(' '));
        opponent.teamSpec.actors=opponent.teamSpec.actors.map(({actorId})=>({actorId,choices:[action('wait')]}));
        opponent.policies=[{id:'survival',actors:[{actorId:'a',choices:[id===1769?action('kill',['r1']):action('wait')]}]}];
        opponent.goals=[[1654,1782].includes(id)?stateGoal('r1','status_count','eq',1,shield):
            id===1769?stateGoal('r1','hp','gt',0):stateGoal('r1','status_count','eq',1,solidarity)];
        const observations=result=>{
            assert(result.evaluation,JSON.stringify(result));
            return result.evaluation.policies[0].results.map(row=>row.goalObservations[0].observed[0]);
        };
        const on=observations(await run(opponent));
        assert(on.length && on.every(value=>value==='Yes'),JSON.stringify(on));
        remove(opponent.teamSpec.inventory);
        const absent=observations(await run(opponent));
        assert(absent.length && absent.every(value=>value==='No'),JSON.stringify(absent));
    }
    console.log('Normal equipment survival: 28 IDs, shield/revival/share, Seed/Exact, Import and two reassembly paths passed');
}

if(process.argv[1] && pathToFileURL(process.argv[1]).href===import.meta.url) {
    const configuration=process.env.BATTLELAB_BUILD??'Release';
    const native=nativeRuntime(configuration);
    let server;
    try {
        if(process.argv.includes('--http')) server=await startServer({},configuration);
        await verifyNormalEquipmentSurvival(native.request,server?[server.request]:[]);
    } finally {
        native.close(); await server?.close();
    }
}
