import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { pathToFileURL } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';
import { opponentSpecExample } from './verify-opponent-specs.mjs';
import { verifyNormalEquipmentCounterGauge } from './verify-normal-equipment-counter-gauge.mjs';

// Synthetic parties; all amounts are GV802's listed tier values, not in-game observations.
const fixture = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
const units = `
(unit probe (stats (speed 100) (max_hp 10000) (attack 1000)) (ultimate ultimate)
  (passive (trigger entry entered_battle owner 1
    (each self (set_cooldown second 4) (set_cooldown ultimate 5))))
  (skill basic (slot 1) (input_targets enemies 1) (skill_class attack)
    (effect hit (targets chosen (damage 1000))) (burst 1 1 0))
  (skill second (slot 2) (input_targets enemies 1))
  (skill ultimate (slot 3) (input_targets enemies 1))
  (skill support (input_targets none) (skill_class non_attack))
  (skill area (input_targets none) (skill_class attack) (damage_policy area allow_revival)
    (effect hit (targets enemies (damage 1000))))
  (skill assist-probe (input_targets enemies 1) (skill_class attack) (effect hit (targets chosen (scaled_damage 100 normal)))
    (effect follow (targets other_allies (assist)))))
(unit idle (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
`;
const gearId = (id, slot='weapon') => `outerplane-${slot}-${id}`;
const equipped = (id, tier, slot) => id ? `(equipment (${gearId(id, slot)} (breakthrough ${tier})))` : '';
const fighter = (id, gear, team='blue', gauge=100, speed=100) =>
    `(fighter ${id} probe ${team} (gauge ${gauge}) (speed ${speed}) (ap 20) ${gear})`;
const foes = '(fighter foe idle red (hp 1000)) (fighter reserve idle red)';
const scenario = (participants, actions, turns=1, seed=17, opponents=foes) =>
    [{ file:'normal-equipment-actions.battle', source: units + `
        (scenario (seed ${seed}) (max_turns ${turns}) ${participants} ${opponents} ${actions})` }];
const byId = (result, id) => result.state.units.find(u=>u.id===id);
const gauge = (result, id) => {
    const {numerator, denominator} = byId(result,id).gauge;
    return Number(numerator)/Number(denominator);
};
const activations = (result,id,gear) => result.events.filter(e=>e.kind==='effect_activated' &&
    e.data.action.actorId===id && e.data.triggerId===`equipment/${gear}/passive`).length;
const goal = (actorId, field, operator, value, skillId) => ({name:`${actorId} ${field} ${operator} ${value}`,
    condition:{kind:'compare',operator,value,metric:{kind:'state',actorId,field,...(skillId?{skillId}:{})}}});
const mass = (numerator,denominator=1) => ({numerator:String(numerator),denominator:String(denominator)});
const fraction = amount => {
    let d=1000,n=amount;
    for(let i=Math.min(n,d);i>1;i--)if(n%i===0&&d%i===0){n/=i;d/=i;break;}
    return mass(n,d);
};
const normalize = ({engine,...rest}) => {
    if(rest.evaluation?.engine){const {engine:_,...evaluation}=rest.evaluation;return {...rest,evaluation};}
    return rest;
};
const unwrap = response => {
    assert(response.ok, JSON.stringify(response.error));
    return response.data;
};

function update(inventory,file,change){
    const entry=inventory.files.find(row=>row.file===file);
    const source=JSON.parse(entry.source);
    change(source);
    entry.source=JSON.stringify(source);
}
function equipmentInventory(source=fixture.inventory, accessory=1662){
    const inventory=structuredClone(source);
    const extraAxes=[[19,'ST_HP','hp'],[20,'ST_DEF','def'],[21,'ST_RES','resRate']];
    update(inventory,'equipment.json',data=>{
        for(const id of [771,790])data[id]={...data[201],grade:'unique',star:6};
        data[accessory]={...data[207],grade:'unique',star:6};
    });
    update(inventory,'enhance.json',data=>{
        data.expCurves['weapon|unique|6']=Array.from({length:11},(_,level)=>level*100);
        data.expCurves['accessory|unique|6']=Array.from({length:11},(_,level)=>level*100);
        data.reforge={countByStar:{6:6},ascendedBonus:3,maxTicksPerSub:6};
    });
    update(inventory,'equipment-passives.json',data=>{
        for(const id of [771,790,accessory])data[id]={textByTier:['opaque to runtime']};
    });
    update(inventory,'options.json',data=>{
        for(const [id,st] of extraAxes)data[id]={st,ap:'add',v:1};
    });
    update(inventory,'stat-keys.json',data=>{
        for(const [,stat,key] of extraAxes)data[stat]={add:{key,percent:key==='resRate'}};
    });
    update(inventory,'user_item.json',data=>{
        const base=data.ItemList.find(item=>item.ItemUID===301);
        const weapon={...base,ItemID:771,BreakLimitLevel:4,SmeltingCount:3,
            SubOptionList:base.SubOptionList.filter(x=>x.OptionID===12).concat(
                extraAxes.map(([OptionID])=>({OptionID,Level:0,BaseLevel:0})))};
        data.ItemList=data.ItemList.filter(item=>![301,302,306].includes(item.ItemUID)).concat([
            weapon,{...weapon,ItemID:790,ItemUID:307,CharUID:0},
            {...base,ItemID:accessory,ItemUID:308,BreakLimitLevel:4,OptionList:[],SubOptionList:[]}
        ]);
    });
    return inventory;
}
export async function verifyNormalEquipmentActions(native, peers=[]) {
    const run = async request => {
        const result=unwrap(await native(request));
        for(const peer of peers)assert.deepEqual(normalize(unwrap(await peer(request))),normalize(result));
        return result;
    };
    const batch = (documents) => run({op:'batch',documents});
    const exact = (documents,condition,depth=1) => {
        const forced = documents.map(doc=>({...doc,source:doc.source
            .replace('(burst 1 1 0)','')
            .replace('(skill support ','(skill support (selectable false) ')
            .replace('(skill area ','(skill area (selectable false) ')
            .replace('(skill assist-probe ','(skill assist-probe (selectable false) ')}));
        return run({op:'analyze_conditions',mode:'exact',documents:forced,horizon:{maxDepth:depth},goals:[condition]});
    };
    const single = (id,tier,action,opponents=foes,slot) => batch(scenario(fighter('a',equipped(id,tier,slot)),action,1,17,opponents));
    const basic='(act a basic foe)';
    const base=await single(null,0,basic);
    assert.deepEqual(byId(base,'a').cooldowns,{second:3,ultimate:4});
    const recovery=await single(92193,4,basic);
    assert.deepEqual(byId(recovery,'a').cooldowns,{second:2,ultimate:3});
    assert.equal(activations(recovery,'a',gearId(92193)),1);
    assert.deepEqual(byId(await single(621,4,basic),'a').cooldowns,{second:2,ultimate:3});
    assert.deepEqual(byId(await single(771,4,'(act a basic (burst 1) foe)'),'a').cooldowns,{second:3,ultimate:4});
    const clear=await single(757,4,basic);
    assert.deepEqual(byId(clear,'a').cooldowns,{second:3,ultimate:3});
    assert.deepEqual(byId(await single(757,4,'(act a basic reserve)'),'a').cooldowns,{second:3,ultimate:4});
    const multi=await single(93453,4,'(act a area)', '(fighter foe idle red (hp 1000)) (fighter second-foe idle red (hp 1000)) (fighter reserve idle red)');
    assert.equal(activations(multi,'a',gearId(93453)),1);
    assert.deepEqual(byId(multi,'a').cooldowns,{second:3,ultimate:3});

    // Each listed probability is asserted against the Exact mass, not one sampled seed.
    for(const [tier,amount] of [500,625,750,875,1000].entries()){
        for(const id of [771,757]){
            const docs=scenario(fighter('a',equipped(id,tier)),'',1);
            const report=await exact(docs,goal('a','cooldown','eq',3,'ultimate'));
            assert.deepEqual(report.statistics.success, fraction(amount), JSON.stringify({id,tier,report}));
        }
    }
    for(const [tier,amount] of [300,375,450,525,600].entries()){
        const docs=scenario(fighter('a',equipped(649,tier)),'',1);
        const report=await exact(docs,goal('a','cooldown','eq',3,'ultimate'));
        assert.deepEqual(report.statistics.success, fraction(amount), JSON.stringify({id:649,tier,report}));
    }
    const festivalOff=await single(649,4,'(act a basic (burst 1) foe)');
    assert.deepEqual(byId(festivalOff,'a').cooldowns,{second:3,ultimate:4});
    assert.equal(activations(festivalOff,'a',gearId(649)),0);
    await verifyFestivalRecuperation(run, scenario, fighter, basic, batch);
    // The second selected action belongs to the wearer only if Alacrity granted an extra turn.
    // The enemy starts at AG 99 so ordinary speed alone cannot deliver another wearer turn.
    for(const [tier,amount] of [60,75,90,105,120].entries()){
        const docs=scenario(fighter('a',equipped(773,tier)), '',2,17,
            '(fighter foe idle red (gauge 99) (speed 100))');
        const condition={name:'wearer acts twice',condition:{kind:'compare',operator:'eq',value:2,
            metric:{kind:'count',event:{kind:'skill_used',actorId:'a',actionKind:'selected'}}}};
        // Additional actions of the wearer need a legal target; the forced skill remains basic.
        const report=await exact(docs,condition,2);
        assert.deepEqual(report.statistics.success,fraction(amount));
    }
    assert.equal((await single(773,4,'(act a area)')).state.extraTurn,null);

    for(const [tier,amount] of [10,12.5,15,17.5,20].entries())
        assert.equal(gauge(await single(790,tier,'(act a support)'),'a'),amount);
    assert.equal(gauge(await single(790,4,basic),'a'),0);
    const consecutive=await batch(scenario(fighter('a',equipped(92343,4)),'(act a support) (act a support) (act a support)',3));
    assert.equal(activations(consecutive,'a',gearId(92343)),2);

    // Nonattack can never be an AoE attack merely because its damage policy is area.
    for(const [tier,amount] of [5,6.2,7.5,8.7,10].entries()){
        const docs=scenario(fighter('a','')+fighter('b',equipped(1662,tier,'accessory'),'blue',0,1),'(act a area)');
        assert.equal(gauge(await batch(docs),'b'),amount);
    }
    const warm=equipped(1662,4,'accessory');
    const both=await batch(scenario(fighter('a',warm)+fighter('b',warm,'blue',0,1),'(act a area)'));
    assert.equal(gauge(both,'a'),0);
    assert.equal(gauge(both,'b'),10);
    assert.equal(gauge(await batch(scenario(fighter('a','')+fighter('b',warm,'blue',0,1),basic)),'b'),0);
    assert.equal(gauge(await batch(scenario(fighter('a','')+fighter('b',warm,'blue',0,1),'(act a support)')),'b'),0);
    assert.equal(gauge(await batch(scenario(fighter('a','')+fighter('b',warm,'red',0,1),'(act a area)')),'b'),0);
    const repeatedWarm=await batch(scenario(fighter('a','')+fighter('b',warm,'blue',0,1),
        '(act a area) (act a area)',2));
    assert.equal(activations(repeatedWarm,'b',gearId(1662,'accessory')),1);
    const expiredWarm=await batch(scenario(fighter('a','')+fighter('b',warm,'blue',99,100),
        '(act a area) (act b support) (act a area) (act b support) (act a area)',5,17,
        '(fighter foe idle red) (fighter reserve idle red)'));
    assert.equal(activations(expiredWarm,'b',gearId(1662,'accessory')),2);
    // Recuperation follows the existing Reliability basic-attack kind boundary; assist is excluded.
    const auto=await batch(scenario(fighter('a','')+fighter('b',equipped(771,4),'blue',0,90),'(act a assist-probe reserve)'));
    assert(auto.events.some(e=>e.kind==='skill_used'&&e.data.action.actorId==='b'&&e.data.action.actionKind==='Assist'), JSON.stringify(auto.events.filter(e=>['skill_used','action_cancelled','action_started'].includes(e.kind))));
    assert.equal(activations(auto,'b',gearId(771)),0);
    const counterDocs=scenario(fighter('a','')+fighter('b',equipped(771,4),'red',0,90),
        '(act a assist-probe b)',1,17,'').map(doc=>({...doc,source:doc.source.replace('(ultimate ultimate)',
        '(ultimate ultimate) (passive (trigger counter-probe attack_contact enemy (per_action 1) (target owner) (counter_basic)))')}));
    const counter=await batch(counterDocs);
    assert(counter.events.some(e=>e.kind==='skill_used'&&e.data.action.actorId==='b'&&e.data.action.actionKind==='Counter'));
    assert.equal(activations(counter,'b',gearId(771)),1);
    assert.deepEqual(byId(counter,'b').cooldowns,{second:3,ultimate:4});
    // The ranked weapon and accessory must survive actual Import, then disappear when removed.
    const inventory=equipmentInventory();
    const imported=await run({...inventory,op:'import_outerplane',includeInventory:true});
    const character=imported.characters.find(row=>row.position===1);
    assert.deepEqual(character.equipmentRanks[gearId(771)],{stars:6,enhancement:0,breakthrough:4});
    assert.deepEqual(character.equipmentRanks[gearId(1662,'accessory')],{stars:6,enhancement:0,breakthrough:4});
    assert(!character.unsupported.includes('equipment-passive/771'));
    assert(!character.unsupported.includes('equipment-passive/1662'));
    const unarmed=structuredClone(inventory);
    update(unarmed,'user_item.json',({ItemList})=>{
        ItemList.find(item=>item.ItemUID===301).CharUID=0;
        ItemList.find(item=>item.ItemUID===308).CharUID=0;
    });
    const without=(await run({...unarmed,op:'import_outerplane'})).characters.find(row=>row.position===1);
    assert(!without.equipment.includes(gearId(771)));
    assert(!without.equipment.includes(gearId(1662,'accessory')));

    // Existing candidate reassembly replaces the complete equipment contribution, not just its static stats.
    const candidateRequest={...fixture,inventory,actors:[fixture.actors[0]],
        slots:[{actorId:'santa',slot:'weapon',candidates:['301','307',null]},
            {actorId:'santa',slot:'accessory',candidates:['308',null]}],
        documents:[{file:'normal-equipment-action-gear.battle',source:units.replace('(unit probe ','(unit santa-sweetheart-luna ')+`
            (scenario (seed 17) (max_turns 1) (fighter santa santa-sweetheart-luna blue (gauge 100))
            (fighter foe idle red))`}],
        goals:[goal('santa','gauge','gte',20),goal('santa','cooldown','eq',3,'ultimate')],
        policy:{kind:'priorities',actors:[{actorId:'santa',choices:[{skillId:'support',burstLevel:0,targets:[]}]}]}};
    const candidate=(await run(candidateRequest));
    for(const weapon of ['301','307',null])for(const accessory of ['308',null]){
        const row=candidate.candidates.find(c=>c.assignment.some(x=>x.slot==='weapon'&&x.itemId===weapon)&&
            c.assignment.some(x=>x.slot==='accessory'&&x.itemId===accessory));
        assert(row,JSON.stringify(candidate.candidates));
        assert.deepEqual(row.goalObservations.map(x=>x.observed),[[weapon==='307'?'Yes':'No'],['No']]);
        assert(!row.deferred.santa.includes('equipment-passive/771'));
        assert(!row.deferred.santa.includes('equipment-passive/790'));
        assert(!row.deferred.santa.includes('equipment-passive/1662'));
    }
    const basicCandidate=await run({...candidateRequest,policy:{kind:'priorities',actors:[
        {actorId:'santa',choices:[{skillId:'basic',burstLevel:0,targets:['foe']}]}]}});
    for(const row of basicCandidate.candidates){
        const weapon=row.assignment.find(x=>x.slot==='weapon').itemId;
        assert.deepEqual(row.goalObservations.map(x=>x.observed),[['No'],[weapon==='301'?'Yes':'No']]);
    }
    await verifyDerisionAssembly(run, candidateRequest);
    const opponent=await opponentSpecExample();
    const originalOpponentInventory=structuredClone(opponent.teamSpec.inventory);
    opponent.teamSpec.inventory=equipmentInventory(opponent.teamSpec.inventory);
    opponent.documents=[{file:'normal-equipment-actions-opponent.battle',source:
        units.replace('(unit probe ','(unit santa-sweetheart-luna ')+`
        (scenario (seed 17) (max_turns 1) (fighter a idle blue)
            ${opponent.teamSpec.actors.map(({actorId},i)=>`(fighter ${actorId} santa-sweetheart-luna red (gauge ${i===1?100:0}))`).join(' ')})`}];
    opponent.teamSpec.actors=opponent.teamSpec.actors.map(({actorId})=>({actorId,
        choices:[{skillId:'area',burstLevel:0,targets:[]}]}));
    opponent.goals=[goal('r1','gauge','gte',10)];
    const withWarm=await run(opponent);
    assert(withWarm.evaluation.policies[0].results.every(row=>row.goalObservations[0].observed[0]==='Yes'));
    update(opponent.teamSpec.inventory,'user_item.json',({ItemList})=>{
        ItemList.find(item=>item.ItemUID===308).CharUID=0;
    });
    const noWarm=await run(opponent);
    assert(noWarm.evaluation.policies[0].results.every(row=>row.goalObservations[0].observed[0]==='No'));
    opponent.teamSpec.inventory=originalOpponentInventory;
    await verifyGaugeGear(run, opponent, candidateRequest);
    await verifyNormalEquipmentCounterGauge(native, peers);
    console.log('Normal equipment actions: tier probabilities, CT, extra turn, skill gauge, activation limits and Import/reassembly');
}

async function verifyDerisionAssembly(run, candidateRequest) {
    const derisionInventory = source => {
        const inventory = equipmentInventory(source);
        for (const file of ['equipment.json', 'equipment-passives.json']) {
            update(inventory, file, data => { data[770] = data[771]; });
        }
        update(inventory, 'user_item.json', ({ ItemList }) => {
            ItemList.find(item => item.ItemUID === 301).ItemID = 770;
        });
        return inventory;
    };
    const inventory = derisionInventory(fixture.inventory);
    const wearer = result => result.characters.find(row => row.position === 1);
    const equipped = wearer(await run({ ...inventory, op: 'import_outerplane' }));
    assert.equal(equipped.equipmentRanks[gearId(770)].breakthrough, 4);
    assert(!equipped.unsupported.includes('equipment-passive/770'));
    const removed = structuredClone(inventory);
    update(removed, 'user_item.json', ({ ItemList }) => { ItemList.find(item => item.ItemUID === 301).CharUID = 0; });
    assert(!wearer(await run({ ...removed, op: 'import_outerplane' })).equipment.includes(gearId(770)));

    const candidates = await run({ ...candidateRequest, inventory, slots: [candidateRequest.slots[0]],
        documents: candidateRequest.documents.map(doc => ({ ...doc,
            source: doc.source.replace('(fighter foe idle red)', '(fighter foe idle red (ap 20))') })),
        goals: [goal('foe', 'ap', 'eq', 0)], policy: { kind: 'priorities', actors: [{ actorId: 'santa',
            choices: [{ skillId: 'basic', burstLevel: 0, targets: ['foe'] }] }] } });
    for (const row of candidates.candidates) {
        assert.equal(row.goalObservations[0].observed[0], row.assignment[0].itemId === '301' ? 'Yes' : 'No');
    }

    const opponent = await opponentSpecExample();
    opponent.teamSpec.inventory = derisionInventory(opponent.teamSpec.inventory);
    opponent.documents = [{ file: 'derision-opponent.battle', source:
        units.replace('(unit probe ', '(unit santa-sweetheart-luna ') +
        `(scenario (seed 17) (max_turns 1) (fighter a idle blue (ap 20))
        ${opponent.teamSpec.actors.map(({ actorId }, i) =>
            `(fighter ${actorId} santa-sweetheart-luna red (gauge ${i === 0 ? 100 : 0}))`).join(' ')})` }];
    opponent.teamSpec.actors = opponent.teamSpec.actors.map(({ actorId }) => ({ actorId,
        choices: [{ skillId: 'basic', burstLevel: 0, targets: ['a'] }] }));
    opponent.goals = [goal('a', 'ap', 'eq', 0)];
    const outcomes = result => result.evaluation.policies[0].results.map(row => row.goalObservations[0].observed[0]);
    assert(outcomes(await run(opponent)).every(value => value === 'Yes'));
    update(opponent.teamSpec.inventory, 'user_item.json', ({ ItemList }) => {
        ItemList.find(item => item.ItemUID === 301).CharUID = 0;
    });
    assert(outcomes(await run(opponent)).every(value => value === 'No'));
}

async function verifyGaugeGear(run, opponent, candidateRequest) {
    const source = `
      (status weak (category debuff) (duration permanent))
      (status boon (category buff) (duration permanent))
      (unit striker (stats (speed 100) (max_hp 10000) (attack 1000))
        (skill strike (slot 1) (skill_class attack) (input_targets enemies 1)
          (effect first (targets chosen (scaled_damage 1000 critical)))
          (effect second (targets chosen (scaled_damage 1000 critical)))))
      (unit defender (stats (speed 100) (max_hp 10000) (attack 1000))
        (passive (trigger reply attack_contact enemy (per_action 1) (target owner) (counter_basic)))
        (skill weaken (slot 1) (skill_class attack) (input_targets none) (damage_policy area allow_revival)
          (effect clips (targets enemies (scaled_damage 1000 normal (hit 1000 2 reuse))))
          (effect weak (each enemies (attempt weak skip normal check (apply weak))))
          (effect repeat (each enemies (attempt weak skip normal check (apply weak))))))
      (unit idle (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))
      (unit immune (innate_immunity weak) (stats (speed 1) (max_hp 10000)) (skill wait (input_targets none)))`;
    const acc = (id, tier) => equipped(id, tier, 'accessory');
    const participant = (id, unit, team, stats, idGear, tier) =>
        `(fighter ${id} ${unit} ${team} ${stats} ${idGear ? acc(idGear, tier) : ''})`;
    const document = (body, turns=1, definitions=source) => [{file:'normal-equipment-gauge.battle',
        source:definitions+`(scenario (seed 17) (max_turns ${turns}) ${body})`}];
    const procCount = (result, who, id) => activations(result, who, gearId(id, 'accessory'));
    const batch = documents => run({op:'batch',documents});
    const exact = (documents, who, amount) => run({op:'analyze_conditions',mode:'exact',documents,
        horizon:{maxDepth:1}, goals:[goal(who,'gauge','eq',amount)]});
    const defender = '(fighter b idle red) (fighter c idle red)';
    const oneClip = source.replace('(effect second (targets chosen (scaled_damage 1000 critical)))','');
    for (const [tier, chance] of [500,625,750,875,1000].entries()) {
        const chill = participant('b','idle','red','',1766,tier);
        const hit = '(fighter a striker blue (gauge 100))' + chill;
        const chillDocs = document(hit, 1, oneClip);
        const report = await exact(chillDocs,'b',10);
        assert.deepEqual(report.statistics.success,fraction(chance));
        const seeded = await batch(document(hit+'(act a strike b)',1,oneClip));
        assert.equal(gauge(seeded,'b'),procCount(seeded,'b',1766) ? 10 : 0);
        if (tier === 4) assert.equal(procCount(seeded,'b',1766),1);

        const build = (id, unit, opponents) => participant('a',unit,'blue','(gauge 100) (effectiveness 100)',id,tier)+opponents;
        const harvest = build(1762,'striker','(fighter b idle red (hp 1)) (fighter c idle red)');
        const critical = build(1796,'striker','(fighter b idle red)');
        const weaken = build(1789,'defender',defender);
        const area = document(participant('a','defender','blue','(gauge 100) (effectiveness 100)')+
            participant('h','idle','blue','',1794,tier)+defender);
        for (const [docs,who,amount,act] of [
            [document(harvest.replace('(fighter c idle red)','')),'a',[15,18.5,22,25.5,30][tier],'(act a strike b)'],
            [document(critical),'a',[7.5,9,11.5,13,15][tier],'(act a strike b)'],
            [document(weaken),'a',[20,25,30,35,40][tier],'(act a weaken)'],
            [area,'h',[7.5,9,11.5,13,15][tier],'(act a weaken)']
        ]) {
            const seeded = await batch(docs.map(d=>({...d,source:d.source.slice(0,-1)+act+')'})));
            assert.equal(gauge(seeded,who),amount);
            assert.deepEqual((await exact(docs,who,amount)).statistics.success,mass(1));
        }
    }

    const wearer = participant('a','defender','blue','(gauge 100) (effectiveness 100)',93543,4);
    assert.equal(procCount(await batch(document(wearer+defender+'(act a weaken)')),'a',93543),1);
    for (const [targets,defs] of [
        ['(fighter b immune red)',source],
        ['(fighter b idle red (resilience 200))',source],
        [defender,source.replace('(category debuff)','(category buff)')]
    ]) {
        const rejected = await batch(document(wearer+targets+'(act a weaken)',1,defs));
        assert.equal(procCount(rejected,'a',93543),0,targets);
    }
    const recharged = await batch(document(wearer+defender+'(act a weaken) (act a weaken) (act a weaken)',3));
    assert.equal(procCount(recharged,'a',93543),2);
    const criticalContacts = await batch(document(participant('a','striker','blue','(gauge 100)',93283,4)+
        participant('b','idle','red','',93063,4)+'(act a strike b)'));
    assert.equal(procCount(criticalContacts,'a',93283),1);
    assert.equal(procCount(criticalContacts,'b',93063),1);
    const counterSource = source.replace('(input_targets none) (damage_policy area allow_revival)',
        '(input_targets enemies 1) (damage_policy area allow_revival)');
    const counter = await batch(document(participant('b','defender','red','(effectiveness 100)',1789,4)+
        '(fighter a striker blue (gauge 100)) (act a strike b)',1,counterSource));
    assert(counter.events.some(e=>e.kind==='status_applied'&&e.data.targetId==='a'));
    assert.equal(procCount(counter,'b',1789),0);
    const multiKill = source.replace('(effect clips (targets enemies (scaled_damage 1000 normal (hit 1000 2 reuse))))',
        '(effect clips (targets enemies (scaled_damage 1000 normal)))');
    const harvest = await batch(document(participant('a','defender','blue','(gauge 100)',93023,4)+
        '(fighter b idle red (hp 1)) (fighter c idle red (hp 1)) (fighter d idle red) (act a weaken)',1,multiKill));
    assert.equal(procCount(harvest,'a',93023),2);
    assert.equal(gauge(harvest,'a'),60);

    const ambition = acc(1794,4);
    const ally = fighter('a','');
    const owner = fighter('b',ambition,'blue',99,100);
    const opponents = '(fighter foe idle red) (fighter reserve idle red)';
    const warmBoundary = await batch(scenario(ally+owner,
        '(act a area) (act b support) (act a area) (act b support) (act a area)',5,17,opponents));
    assert.equal(procCount(warmBoundary,'b',1794),2);
    assert.equal(procCount(await batch(scenario(fighter('a',ambition)+owner,'(act a area)')),'a',1794),0);
    assert.equal(procCount(await batch(scenario(ally+owner,'(act a basic foe)')),'b',1794),0);
    for (const [ids, wearer, makeBattle] of [
        [[1012,1162,1312,1462,1612,1762,93021,93022,93023],'a',id=>
            document(participant('a','striker','blue','(gauge 100)',id,4)+'(fighter b idle red (hp 1)) (act a strike b)')],
        [[1016,1166,1316,1466,1616,1766,93061,93062,93063],'b',id=>
            document('(fighter a striker blue (gauge 100))'+participant('b','idle','red','',id,4)+'(act a strike b)')],
        [[1039,1189,1339,1489,1639,1789,93231,93232,93233,93541,93542,93543],'a',id=>
            document(participant('a','defender','blue','(gauge 100) (effectiveness 100)',id,4)+defender+'(act a weaken)')],
        [[1796,93281,93282,93283],'a',id=>
            document(participant('a','striker','blue','(gauge 100)',id,4)+'(fighter b idle red) (act a strike b)')],
        [[1794,93261,93262,93263],'b',id=>
            scenario(ally+fighter('b',acc(id,4),'blue',0,1),'(act a area)')]
    ]) {
        for (const id of ids) assert.equal(procCount(await batch(makeBattle(id)),wearer,id),1,JSON.stringify({id}));
    }

    const inventory = equipmentInventory(fixture.inventory,93263);
    const imported = (await run({...inventory,op:'import_outerplane'})).characters.find(row=>row.position===1);
    assert.equal(imported.equipmentRanks[gearId(93263,'accessory')].breakthrough,4);
    assert(!imported.unsupported.includes('equipment-passive/93263'));
    const gearResult = await run({...candidateRequest,inventory,slots:[candidateRequest.slots[1]],
        documents:scenario(fighter('starter','')+
            '(fighter santa santa-sweetheart-luna blue)', '',1,17,opponents)
            .map(doc=>({...doc,source:doc.source.replace('(unit probe ',
                '(unit santa-sweetheart-luna ').replace('starter probe','starter santa-sweetheart-luna')})),
        goals:[goal('santa','gauge','eq',15)],
        policy:{kind:'priorities',actors:[{actorId:'starter',choices:[{skillId:'area',burstLevel:0,targets:[]}]}]}});
    for (const row of gearResult.candidates) {
        assert(!row.deferred.santa.includes('equipment-passive/93263'));
        assert.equal(row.goalObservations[0].observed[0],row.assignment.some(x=>x.itemId==='308')?'Yes':'No');
    }
    opponent.teamSpec.inventory=equipmentInventory(opponent.teamSpec.inventory,93263);
    opponent.goals=[goal('r1','gauge','gte',15)];
    const outcomes = result => {
        assert(result.evaluation,JSON.stringify(result));
        return result.evaluation.policies[0].results.map(row=>row.goalObservations[0].observed[0]);
    };
    const withGear = outcomes(await run(opponent));
    assert(withGear.length && withGear.every(value=>value==='Yes'));
    update(opponent.teamSpec.inventory,'user_item.json',({ItemList})=>{
        ItemList.find(item=>item.ItemUID===308).CharUID=0;
    });
    assert(outcomes(await run(opponent)).every(value=>value==='No'));
}
if(process.argv[1] && import.meta.url===pathToFileURL(process.argv[1]).href){
    const native=nativeRuntime('Release');
    try { await verifyNormalEquipmentActions(native.request); }
    finally { native.close(); }
}

async function verifyFestivalRecuperation(run, scenario, fighter, basic, batch) {
    let witness;
    for (const seed of [0,1,2,3,4,5,6,7]) {
        const result=await batch(scenario(fighter('a',equipped(649,4)),basic,1,seed));
        if(activations(result,'a',gearId(649))===1) {
            assert.deepEqual(byId(result,'a').cooldowns,{second:2,ultimate:3});
            const finish=result.events.findIndex(e=>e.kind==='action_finished'&&e.data.actorId==='a');
            const proc=result.events.findIndex(e=>e.kind==='effect_activated'&&e.data.triggerId===`equipment/${gearId(649)}/passive`);
            assert(finish>=0&&proc>finish,JSON.stringify(result.events.filter(e=>e.kind==='action_finished'||e.kind==='effect_activated')));
            witness=seed; break;
        }
    }
    assert.notEqual(witness,undefined);
    const festival=source=>{
        const inventory=equipmentInventory(source);
        for(const file of ['equipment.json','equipment-passives.json'])
            update(inventory,file,data=>{data[649]=data[771];});
        update(inventory,'user_item.json',({ItemList})=>{ItemList.find(x=>x.ItemUID===301).ItemID=649;});
        return inventory;
    };
    const inventory=festival(fixture.inventory);
    const imported=(await run({...inventory,op:'import_outerplane'})).characters.find(r=>r.position===1);
    assert.equal(imported.equipmentRanks[gearId(649)].breakthrough,4);
    assert(!imported.unsupported.includes('equipment-passive/649'));
    const remove=inventory=>update(inventory,'user_item.json',({ItemList})=>{ItemList.find(x=>x.ItemUID===301).CharUID=0;});
    const off=structuredClone(inventory);remove(off);
    assert(!(await run({...off,op:'import_outerplane'})).characters.find(r=>r.position===1).equipment.includes(gearId(649)));
    const candidates=await run({...fixture,inventory,mode:'exact',seeds:undefined,actors:[fixture.actors[0]],
        slots:[{actorId:'santa',slot:'weapon',candidates:['301',null]}],
        documents:[{file:'festival-recovery.battle',source:units.replace('(unit probe ','(unit santa-sweetheart-luna ')+
            `(scenario (seed ${witness}) (max_turns 1) (fighter santa santa-sweetheart-luna blue (gauge 100)) (fighter foe idle red))`}],
        goals:[goal('santa','cooldown','eq',3,'ultimate')],
        policy:{kind:'priorities',actors:[{actorId:'santa',choices:[{skillId:'basic',burstLevel:0,targets:['foe']}]}]}});
    assert.equal(candidates.candidates.length,2);
    // Exact candidate result is conditional: equipment makes the 60% outcome possible.
    const present=candidates.candidates.find(row=>row.assignment.some(x=>x.itemId==='301'));
    const absent=candidates.candidates.find(row=>!row.assignment.some(x=>x.itemId==='301'));
    assert(present&&absent,JSON.stringify(candidates));
    assert.notDeepEqual(present.goalObservations,absent.goalObservations,JSON.stringify(candidates));
    const opponent=await opponentSpecExample();
    opponent.teamSpec.inventory=festival(opponent.teamSpec.inventory);
    opponent.documents=[{file:'festival-recovery-opponent.battle',source:units.replace('(unit probe ','(unit santa-sweetheart-luna ')+
        `(scenario (seed ${witness}) (max_turns 1) (fighter a idle blue) ${opponent.teamSpec.actors.map(({actorId},i)=>`(fighter ${actorId} santa-sweetheart-luna red (gauge ${i===0?100:0}))`).join(' ')})`}];
    opponent.teamSpec.actors=opponent.teamSpec.actors.map(({actorId})=>({actorId,choices:[{skillId:'basic',burstLevel:0,targets:['a']}]}));
    opponent.goals=[goal('r1','cooldown','eq',3,'ultimate')];
    opponent.mode='exact';
    const on=await run(opponent);
    remove(opponent.teamSpec.inventory);
    const without=await run(opponent);
    assert.notDeepEqual(on.evaluation.policies[0].results.map(r=>r.goalObservations),without.evaluation.policies[0].results.map(r=>r.goalObservations));
}
