import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { opponentSpecExample } from './verify-opponent-specs.mjs';
import { loadLibrary, withManifest } from './library-assets.mjs';

const specs = [
    [630,'outerplane-critical-up',0,true,300],
    [643,'outerplane-critical-up',0,true,300],
    [634,'outerplane-critical-damage-up',1,true,400],
    [636,'outerplane-attack-down',0,false,300],
    [642,'outerplane-defense-down',0,false,300],
    [631,'outerplane-bleed',0,false,700],
    [632,'core-fusion-notia-poison',0,false,700],
    [640,'sigma-shock',0,false,1000],
];
const units = `
(unit santa-sweetheart-luna (stats (speed 100) (max_hp 20000) (attack 1000) (effectiveness 10000))
  (skill hit (slot 1) (input_targets enemies 1) (skill_class attack)
    (effect first (targets chosen (scaled_damage 1000 normal (attack_rate 1000 1000))))
    (effect second (targets chosen (scaled_damage 1000 normal (attack_rate 1000 1000))))
    (burst 1 1 0))
  (skill wait (slot 2) (input_targets none))
  (skill ultimate (slot 3) (input_targets none)))
(unit target (stats (speed 1) (max_hp 20000)) (skill wait (slot 1) (input_targets none)))
`;
const docs = fighters => [{file:'event-weapon-actions.battle',source:units+`(scenario (seed 7) (max_turns 1) ${fighters})`}];
const goal = (actorId,statusId) => ({name:'weapon status',condition:{kind:'compare',
    metric:{kind:'state',actorId,field:'status_count',statusId},operator:'gte',value:1}});
const pick = (target,burstLevel) => ({skillId:'hit',burstLevel,targets:[target]});
const edit = (inventory,name,fn) => {
    const row=inventory.files.find(f=>f.file===name), source=JSON.parse(row.source);
    fn(source);row.source=JSON.stringify(source);
};
function equip(inventory,id,tier) {
    edit(inventory,'equipment.json',d=>{d[id]={...d[201],grade:'unique',star:5,armorSetId:null,enchantCostRate:0};});
    edit(inventory,'enhance.json',d=>{d.expCurves['weapon|unique|5']=Array.from({length:11},(_,i)=>i*100);});
    edit(inventory,'equipment-passives.json',d=>{d[id]={textByTier:['opaque']};});
    edit(inventory,'user_item.json',({ItemList})=>{
        const talisman=ItemList.findIndex(x=>x.ItemUID===306);
        if(talisman>=0)ItemList.splice(talisman,1);
        Object.assign(ItemList.find(x=>x.ItemUID===301),{ItemID:id,BreakLimitLevel:tier});
    });
}
const remove = inventory => edit(inventory,'user_item.json',({ItemList})=>{ItemList.find(x=>x.ItemUID===301).CharUID=0;});
const check = response => {assert(response.ok, JSON.stringify(response.error)); return response.data;};
const comparable = ({engine,...data})=>{
    if (data.evaluation?.engine) {const {engine:_,...evaluation}=data.evaluation;return {...data,evaluation};}
    return data;
};
const visible = row=>row.goalObservations[0].observed;

export async function verifyEventGearActions(native, peers=[]) {
    const run=async request=>{
        const expected=check(await native(request));
        for(const peer of peers)assert.deepEqual(comparable(check(await peer(request))),comparable(expected));
        return expected;
    };
    const fixture=JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json',import.meta.url),'utf8'));
    const registered=await withManifest(async schema=>{
        const {resolver,files}=await loadLibrary(schema);
        const rows={};
        for(const key of new Set(specs.map(row=>row[1]))) {
            rows[key]=resolver.resolve([`outerplane/${key}`]).map(({pack,entry})=>({
                file:schema.documentName(pack,entry.file),source:files.get(schema.assetPath(pack,entry.file)).toString('utf8')
            }));
            const catalog=await run({op:'catalog',documents:rows[key]});
            assert.equal(catalog.statuses.filter(x=>x.id===key).length,1);
        }
        return rows;
    });
    for(const [id,status,burst,self,prob] of specs) {
        const manual=docs(`(fighter santa santa-sweetheart-luna blue (gauge 100) (ap 100) (equipment (outerplane-weapon-${id} (breakthrough 4)))) (fighter foe target red)`);
        const condition=goal(self?'santa':'foe',status);
        const policy={kind:'priorities',actors:[{actorId:'santa',choices:[pick('foe',burst)]}]};
        const seeded=manual.map(row=>({...row,source:row.source.replace('(fighter foe target red))',`(fighter foe target red) (act santa hit ${burst?'(burst 1) ':''}foe))`)}));
        const exact=await run({op:'analyze_conditions',mode:'exact',documents:seeded,horizon:{maxDepth:1},
            policy,goals:[condition]});
        const success=exact.statistics.success;
        assert.equal(Number(success.numerator)/Number(success.denominator),prob/1000,JSON.stringify(exact.statistics));
        const fallback=await run({op:'batch',documents:seeded});
        const explicit=await run({op:'batch',documents:[...registered[status],...seeded]});
        assert.deepEqual(explicit.state,fallback.state);
        assert.deepEqual(explicit.events,fallback.events);

        // Every actual original ID and tier imports as supported; exact candidate
        // execution is exercised at T4, distinguishing a successful branch from
        // the unequipped world without relying on an arbitrary lucky Seed.
        const inventory=structuredClone(fixture.inventory);
        const gearId=`outerplane-weapon-${id}`;
        for(let tier=0;tier<=4;tier++){
            equip(inventory,id,tier);
            const imported=(await run({...inventory,op:'import_outerplane'})).characters.find(row=>row.position===1);
            assert.equal(imported.equipmentRanks[gearId].breakthrough,tier);
            assert(!imported.unsupported.includes(`equipment-passive/${id}`));
        }
        const {seeds:_,...candidateFixture}=fixture;
        const candidates=await run({...candidateFixture,mode:'exact',minSuccess:0.01,inventory,actors:[fixture.actors[0]],
            slots:[{actorId:'santa',slot:'weapon',candidates:['301',null]}],
            documents:docs('(fighter santa santa-sweetheart-luna blue (gauge 100) (ap 100)) (fighter foe target red)'),
            policy,goals:[condition]});
        assert.equal(candidates.candidates.length,2);
        for(const row of candidates.candidates){
            const equipped=row.assignment.some(x=>x.itemId==='301');
            assert.equal(visible(row).includes('Yes'),equipped,JSON.stringify(row));
        }
        remove(inventory);
        const removed=(await run({...inventory,op:'import_outerplane'})).characters.find(row=>row.position===1);
        assert(!removed.equipment.includes(gearId));

        const opponent=await opponentSpecExample();
        equip(opponent.teamSpec.inventory,id,4);
        opponent.documents=docs('(fighter a target blue)'+opponent.teamSpec.actors.map(({actorId},i)=>
            `(fighter ${actorId} santa-sweetheart-luna red (ap 100) (gauge ${i===0?100:0}))`).join(' '));
        opponent.teamSpec.actors=opponent.teamSpec.actors.map(({actorId})=>({actorId,choices:[pick('a',burst)]}));
        opponent.goals=[goal(self?'r1':'a',status)];
        for(const expected of [true,false]){
            if(!expected)remove(opponent.teamSpec.inventory);
            const result=await run(opponent);
            const selected=result.evaluation?.policies[0].results;
            assert(selected?.length && selected.every(row=>visible(row).includes('Yes')===expected),JSON.stringify(result));
        }
    }
}
