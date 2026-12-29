import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { opponentSpecExample } from './verify-opponent-specs.mjs';

const fixture = JSON.parse(await readFile(new URL('../../examples/analysis/gear-request.json', import.meta.url), 'utf8'));
const gear = (id, tier, slot) => id ? `(equipment (outerplane-${slot}-${id} (breakthrough ${tier})))` : '';
const hit = '(targets chosen (scaled_damage 1000 normal (attack_rate 1000 1000)))';
const attack = '(act a hit foe)';
const foe = '(fighter foe target red)';
const actor = (options = '') => `(fighter a santa-sweetheart-luna blue (gauge 100) ${options})`;
const provider = (id, tier = 4, defense = 1000, options = '') =>
    `(fighter ${id} provider blue (defense ${defense}) ${gear(775,tier,'weapon')} ${options})`;
const definitions = (effects = hit, prep = '') => `
    (status buff-a (category buff) (duration permanent))
    (status buff-b (category buff) (duration permanent))
    (status unique-a (category unique) (duration permanent))
    (status debuff-a (category debuff) (duration permanent))
    (status laine-poison (semantic_group ordinary-poison) (category debuff) (duration owner_turn_end 2) (periodic_damage poison owner_turn_start source_attack 755 dynamic once))
    (status gnosis-viella-acid-poison (semantic_group acid-poison) (category debuff) (duration owner_turn_end 2) (periodic_damage poison owner_turn_start source_max_hp 360 dynamic once))
    (status effectiveness-up (category buff) (duration permanent) (modifier effectiveness flat 231 always dynamic))
    (status defense-up (category buff) (duration permanent) (modifier defense rate 50% always dynamic))
    (status defense-flat (category buff) (duration permanent) (modifier defense flat 1000 always dynamic))
    (unit santa-sweetheart-luna (stats (speed 100) (max_hp 10000) (attack 1000))
      ${prep}
      (skill hit (slot 1) (input_targets enemies 1) (effect cast (sequence ${effects})))
      (skill second (slot 2) (input_targets none)) (skill ultimate (slot 3) (input_targets none)))
    (unit provider (stats (speed 1) (max_hp 10000) (attack 1000) (defense 1000))
      (skill wait (input_targets none)))
    (unit target (stats (speed 1) (max_hp 20000)) (skill wait (input_targets none)))`;
const docs = (body, effects = hit, prep = '') => [
    { file:'dynamic-gear-damage.battle', source:definitions(effects, prep) +
       `(scenario (seed 7) (max_turns 1) ${body})` }
];
const damage = result => result.events.filter(e => e.kind === 'damage_resolved' && e.data.context.targetId === 'foe').map(e => e.data.hpLost);
const goal = (id, value, operator = 'eq') => ({
    name: 'remaining HP', condition: { kind:'compare', metric:{kind:'state', actorId:id, field:'hp'}, operator, value }
});
const action = (target='foe') => ({ skillId:'hit', burstLevel:0, targets:[target] });
const addBuff = name => `(targets self (apply ${name}))`;
const buffSetup = '(passive (trigger buffs entered_battle owner 1 (sequence ' + addBuff('buff-a') + addBuff('buff-b') + ')))';

function edit(inventory,file,fn) {
    const row = inventory.files.find(x => x.file === file);
    const data = JSON.parse(row.source);
    fn(data);
    row.source = JSON.stringify(data);
}

function account(inventory,id,slot,star = 6) {
    const asset = slot === 'weapon' ? 201 : 207;
    edit(inventory,'equipment.json',data => { data[id] = {...data[asset],grade:'unique',star}; });
    edit(inventory,'enhance.json',data => { data.expCurves[`${slot}|unique|${star}`] = Array.from({length:11},(_,i)=>i*100); });
    edit(inventory,'equipment-passives.json',data => { data[id] = {textByTier:['opaque']}; });
    const itemId = slot === 'weapon' ? 301 : 308;
    edit(inventory,'user_item.json',({ItemList}) => {
        const talisman = ItemList.findIndex(x=>x.ItemUID===306); if(talisman>=0) ItemList.splice(talisman,1);
        const base = ItemList.find(x=>x.ItemUID===301);
        if (slot === 'weapon') Object.assign(base,{ItemID:id,BreakLimitLevel:4});
        else {
            const previous = ItemList.find(x=>x.ItemUID===308);
            const item = {...base,ItemID:id,ItemUID:308,BreakLimitLevel:4,OptionList:[],SubOptionList:[]};
            if (previous) Object.assign(previous,item);
            else ItemList.push(item);
        }
    });
    return String(itemId);
}

export async function verifyDynamicGearDamage(run) {
    const batch = (body,effects,prep) => run({op:'batch',documents:docs(body,effects,prep)});
    const aliases = [
        [[14,164,314,464,614,764,92101,92102,92103,93371,93372,93373],[300,375,450,525,600],'weapon',
            (id,tier)=>batch(actor('(hp 5000) '+gear(id,tier,'weapon'))+foe+attack),
            rate=>Math.trunc(rate/2)],
        [[1800,93321,93322,93323],[100,125,150,175,200],'accessory',
            (id,tier)=>batch(actor(gear(id,tier,'accessory'))+foe+attack,hit,buffSetup),
            rate=>rate*2],
        [[25,175,325,475,625,646,775,92211,92212,92213],[25,31,37,43,50],'weapon',
            (id,tier)=>batch(actor()+foe+`(fighter p provider blue ${gear(id,tier,'weapon')})`+attack),
            rate=>rate]
    ];
    for (const [ids,tiers,slot,runTier,expected] of aliases) {
        for (const [tier,rate] of tiers.entries()) {
            for (const id of tier===4 ? ids : ids.includes(646) ? [ids[0],646] : ids.slice(0,1)) {
                assert.deepEqual(damage(await runTier(id,tier)),[1000+expected(rate)],JSON.stringify({id,slot,tier}));
            }
        }
        assert.deepEqual(damage(await runTier(undefined,4)),[1000]);
    }
    const powerful = gear(764,4,'weapon'), vanity=gear(1800,4,'accessory'), militarism=gear(775,4,'weapon');
    const lossSequence = [hit,'(targets self (damage 5000))',hit,'(targets self (heal 5000))',hit].join(' ');
    assert.deepEqual(damage(await batch(actor(powerful)+foe+attack,lossSequence)),[1000,1300,1000]);
    const buffSequence = [hit,addBuff('unique-a'),addBuff('debuff-a'),hit,addBuff('buff-a'),hit,addBuff('buff-b'),hit,
        '(targets self (force_remove buff-a))',hit,'(targets self (force_remove buff-b))',hit].join(' ');
    assert.deepEqual(damage(await batch(actor(vanity)+foe+attack,buffSequence)),[1000,1000,1200,1400,1200,1000]);
    const defenseSequence = [hit,'(targets other_allies (apply defense-up))',hit,
        '(targets other_allies (force_remove defense-up))',hit,'(targets other_allies (defeat synthetic))',hit].join(' ');
    assert.deepEqual(damage(await batch(actor()+foe+provider('p')+attack,defenseSequence)),[1050,1075,1050,1000]);
    assert.deepEqual(damage(await batch(actor(militarism)+foe+attack)),[1000]);
    assert.deepEqual(damage(await batch(actor()+foe+provider('p')+provider('q',4,2000)+attack)),[1150]);
    assert.deepEqual(damage(await batch(actor()+foe+provider('p',4,1019)+attack)),[1050]); // per-mille truncation
    const enemyProvider = '(fighter p provider red '+militarism+')';
    assert.deepEqual(damage(await batch(actor()+foe+enemyProvider+attack)),[1000]);
    const mixed = actor('(hp 5000) (equipment (outerplane-weapon-764 (breakthrough 4)) (outerplane-accessory-1800 (breakthrough 4)))')+foe+provider('p')+attack;
    assert.deepEqual(damage(await batch(mixed,[hit,'(targets chosen (scaled_damage 1000 critical (attack_rate 1000 1000)))',
        '(targets chosen (damage 1000))','(targets chosen (dot_damage 1000 1000))'].join(' '),buffSetup)),[1750,2250,1000,1000]);
    const reduced = '(fighter foe target red (damage_reduction 10%) (final_damage_reduction 20%))';
    assert.deepEqual(damage(await batch(actor('(hp 5000) '+powerful)+reduced+attack)),[960]);

    const stochastic = actor('(hp 5000) (critical_rate 50%) '+powerful)+foe;
    const rolled = hit.replace('normal','roll');
    for(const hp of [18700,18200]) {
        const exact = await run({op:'analyze_conditions',mode:'exact',documents:docs(stochastic,rolled),
            horizon:{maxDepth:1},policy:{kind:'priorities',actors:[{actorId:'a',choices:[action()]}]},
            goals:[goal('foe',hp)]});
        assert.deepEqual(exact.statistics.success,{numerator:'1',denominator:'2'});
    }
    const samples=new Set();
    for(const seed of [1,2,3,4,5,6,7,8]) {
        const documents=docs(stochastic+attack,rolled).map(row=>({...row,source:row.source.replace('(seed 7)',`(seed ${seed})`)}));
        samples.add(damage(await run({op:'batch',documents}))[0]);
    }
    assert.deepEqual([...samples].sort(),[1300,1800]);

    // The public Import + optimize_gear + opponent team spec route must activate and remove
    // the same dynamic expressions, not only mark the item supported.
    for (const [id,slot,prep,initial] of [
        [764,'weapon','(passive (trigger cost entered_battle owner 1 (targets self (damage (* (stat actor max_hp) 0.5)))))',1300],
        [1800,'accessory',buffSetup,1400]
    ]) {
        const inventory=structuredClone(fixture.inventory);
        const itemId=account(inventory,id,slot);
        const imported=(await run({...inventory,op:'import_outerplane'})).characters.find(r=>r.position===1);
        const gearId=`outerplane-${slot}-${id}`;
        assert.equal(imported.equipmentRanks[gearId].breakthrough,4);
        assert(!imported.unsupported.includes(`equipment-passive/${id}`));
        const candidate=await run({...fixture,inventory,actors:[fixture.actors[0]],
            slots:[{actorId:'santa',slot,candidates:[itemId,null]}],
            documents:docs('(fighter santa santa-sweetheart-luna blue (gauge 100))'+foe,hit,prep),
            goals:[goal('foe',20000-initial+(id===764?1:0),'lte')],policy:{kind:'priorities',actors:[{actorId:'santa',choices:[action()]}]}});
        assert.equal(candidate.candidates.length,2);
        for(const row of candidate.candidates)
            assert.equal(row.goalObservations[0].observed[0],row.assignment.some(x=>x.itemId===itemId)?'Yes':'No',JSON.stringify(row));
        const remove=inventory => edit(inventory,'user_item.json',({ItemList})=>{
            ItemList.find(x=>String(x.ItemUID)===itemId).CharUID=0;
        });
        const removed=structuredClone(inventory); remove(removed);
        assert(!(await run({...removed,op:'import_outerplane'})).characters.find(r=>r.position===1).equipment.includes(gearId));

        const opponent=await opponentSpecExample();
        account(opponent.teamSpec.inventory,id,slot);
        opponent.documents=docs('(fighter a target blue)'+opponent.teamSpec.actors.map(({actorId},i)=>
            `(fighter ${actorId} santa-sweetheart-luna red ${i===0?'(gauge 100)':''})`).join(' '),hit,prep);
        opponent.teamSpec.actors=opponent.teamSpec.actors.map(({actorId})=>({actorId,choices:[action('a')]}));
        opponent.goals=[goal('a',20000-initial+(id===764?1:0),'lte')];
        const observations=result => {
            assert(result.evaluation,JSON.stringify(result));
            return result.evaluation.policies[0].results.map(r=>r.goalObservations[0].observed[0]);
        };
        const equipped=observations(await run(opponent));
        assert(equipped.length && equipped.every(x=>x==='Yes'));
        remove(opponent.teamSpec.inventory);
        assert(observations(await run(opponent)).every(x=>x==='No'));
    }
    for (const militarismId of [646,775]) {
        const defensePrep='(passive (trigger prep entered_battle owner 1 (targets self (apply defense-flat))))';
        const inventory=structuredClone(fixture.inventory);
        const itemId=account(inventory,militarismId,'weapon');
        const imported=(await run({...inventory,op:'import_outerplane'})).characters.find(r=>r.position===1);
        assert.equal(imported.equipmentRanks[`outerplane-weapon-${militarismId}`].breakthrough,4);
        assert(!imported.unsupported.includes(`equipment-passive/${militarismId}`));
        const candidate=await run({...fixture,inventory,actors:[fixture.actors[0]],
            slots:[{actorId:'santa',slot:'weapon',candidates:[itemId,null]}],
            documents:docs(actor()+'(fighter santa santa-sweetheart-luna blue)'+foe,hit,defensePrep),
            goals:[goal('foe',18950)],
            policy:{kind:'priorities',actors:[{actorId:'a',choices:[action()]}]}});
        assert.equal(candidate.candidates.length,2);
        for(const row of candidate.candidates)
            assert.equal(row.goalObservations[0]?.observed[0],row.assignment.some(x=>x.itemId===itemId)?'Yes':'No',JSON.stringify(row));
        const opponent=await opponentSpecExample();
        account(opponent.teamSpec.inventory,militarismId,'weapon');
        opponent.documents=docs('(fighter a target blue)'+opponent.teamSpec.actors.map(({actorId},i)=>
            `(fighter ${actorId} santa-sweetheart-luna red ${i===1?'(gauge 100)':''})`).join(' '),hit,defensePrep);
        opponent.teamSpec.actors=opponent.teamSpec.actors.map(({actorId})=>({actorId,choices:[action('a')]}));
        opponent.goals=[goal('a',18950)];
        for(const expect of ['Yes','No']) {
            if(expect==='No') edit(opponent.teamSpec.inventory,'user_item.json',({ItemList})=>{ItemList.find(x=>x.ItemUID===301).CharUID=0;});
            const results=(await run(opponent)).evaluation.policies[0].results;
            assert(results.length && results.every(row=>row.goalObservations[0].observed[0]===expect),JSON.stringify(results));
        }
    }
    console.log('Dynamic gear damage: aliases, stages, live loss/buff/defense, source lifetime, Import and reassembly');
    await verifyEventGearDamage(run);
    await verifyAmbitionPrecision(run);
    await verifyVanityAggression(run);
}

// Focused cross-host checks for #712. Synthetic stat tables; item IDs and
// stage magnitudes were checked against GV 1.11.802.
export async function verifyEventGearDamage(run) {
    for (const [id,slot,prep,effects] of [
        [637,'weapon',buffSetup,hit],
        [1645,'accessory','',[ '(targets chosen (apply laine-poison))',hit ].join(' ')]
    ]) {
        const equip=gear(id,4,slot);
        const batch = (options,effect=effects) => run({op:'batch',
            documents:docs(actor(options)+foe+attack,effect,prep)});
        assert.deepEqual(damage(await batch(equip)),[1200]);
        assert.deepEqual(damage(await batch('')),[1000]);
        if(id===1645)
            assert.deepEqual(damage(await batch(equip,effects.replace('laine-poison','gnosis-viella-acid-poison'))),[1000]);

        const stochastic=actor('(critical_rate 50%) '+equip)+foe;
        const rolled=effects.replace(' normal ',' roll ');
        const result=await run({op:'analyze_conditions',mode:'exact',documents:docs(stochastic,rolled,prep),
            horizon:{maxDepth:1},policy:{kind:'priorities',actors:[{actorId:'a',choices:[action()]}]},
            goals:[goal('foe',18800)]});
        assert.deepEqual(result.statistics.success,{numerator:'1',denominator:'2'});
        const samples=new Set();
        for (const seed of [1,2,3,4,5,6,7,8]) {
            const documents=docs(stochastic+attack,rolled,prep).map(row=>({...row,source:row.source.replace('(seed 7)',`(seed ${seed})`)}));
            samples.add(damage(await run({op:'batch',documents}))[0]);
        }
        assert.deepEqual([...samples].sort(),[1200,1700]);

        const inventory=structuredClone(fixture.inventory);
        const itemId=account(inventory,id,slot,5);
        const imported=(await run({...inventory,op:'import_outerplane'})).characters.find(r=>r.position===1);
        const gearId=`outerplane-${slot}-${id}`;
        assert.equal(imported.equipmentRanks[gearId].breakthrough,4);
        assert(!imported.unsupported.includes(`equipment-passive/${id}`));
        const candidate=await run({...fixture,inventory,actors:[fixture.actors[0]],
            slots:[{actorId:'santa',slot,candidates:[itemId,null]}],
            documents:docs('(fighter santa santa-sweetheart-luna blue (gauge 100))'+foe,effects,prep),
            goals:[goal('foe',18800,'lte')],policy:{kind:'priorities',actors:[{actorId:'santa',choices:[action()]}]}});
        assert.equal(candidate.candidates.length,2);
        for(const row of candidate.candidates)
            assert.equal(row.goalObservations[0].observed[0],row.assignment.some(x=>x.itemId===itemId)?'Yes':'No',JSON.stringify(row));
        const remove=inventory => edit(inventory,'user_item.json',({ItemList})=>{
            ItemList.find(x=>String(x.ItemUID)===itemId).CharUID=0;
        });
        const removed=structuredClone(inventory); remove(removed);
        assert(!(await run({...removed,op:'import_outerplane'})).characters.find(r=>r.position===1).equipment.includes(gearId));

        const opponent=await opponentSpecExample();
        account(opponent.teamSpec.inventory,id,slot,5);
        opponent.documents=docs('(fighter a target blue)'+opponent.teamSpec.actors.map(({actorId},i)=>
            `(fighter ${actorId} santa-sweetheart-luna red ${i===0?'(gauge 100)':''})`).join(' '),effects,prep);
        opponent.teamSpec.actors=opponent.teamSpec.actors.map(({actorId})=>({actorId,choices:[action('a')]}));
        opponent.goals=[goal('a',18800,'lte')];
        const observations=result => {
            assert(result.evaluation,JSON.stringify(result));
            return result.evaluation.policies[0].results.map(r=>r.goalObservations[0].observed[0]);
        };
        const equipped=observations(await run(opponent));
        assert(equipped.length && equipped.every(x=>x==='Yes'));
        remove(opponent.teamSpec.inventory);
        assert(observations(await run(opponent)).every(x=>x==='No'));
    }
    console.log('Event gear damage: Seed/Exact, ordinary poison identity, Import and reassembly');
}

// #741: user-adopted wearer effectiveness, not target effectiveness.
export async function verifyAmbitionPrecision(run) {
    const id=1795, equip=gear(id,4,'accessory');
    const batch=(rating,gearOptions=equip,effects=hit)=>run({op:'batch',
        documents:docs(actor(`(effectiveness ${rating}) ${gearOptions}`)+
            '(fighter foe target red (effectiveness 500))'+attack,effects)});
    for (const [rating,expected] of [[0,1000],[70,1233],[300,1999],[301,2000]]) {
        assert.deepEqual(damage(await batch(rating)),[expected]);
        assert.deepEqual(damage(await batch(rating,'')),[1000]);
    }
    assert.deepEqual(damage(await batch(70,equip,[hit,
        '(targets chosen (apply effectiveness-up))',hit,
        '(targets self (apply effectiveness-up))',hit,
        '(targets self (force_remove effectiveness-up))',hit,
        '(targets chosen (damage 1000))','(targets chosen (dot_damage 1000 1000))'].join(' '))),
        [1233,1233,2000,1233,1000,1000]);

    const stochastic=actor('(effectiveness 70) (critical_rate 50%) '+equip)+foe;
    const rolled=hit.replace(' normal ',' roll ');
    const exact=await run({op:'analyze_conditions',mode:'exact',documents:docs(stochastic,rolled),
        horizon:{maxDepth:1},policy:{kind:'priorities',actors:[{actorId:'a',choices:[action()]}]},
        goals:[goal('foe',18767)]});
    assert.deepEqual(exact.statistics.success,{numerator:'1',denominator:'2'});
    const samples=new Set();
    for(const seed of [1,2,3,4,5,6,7,8]) {
        const documents=docs(stochastic+attack,rolled).map(row=>({...row,source:row.source.replace('(seed 7)',`(seed ${seed})`)}));
        samples.add(damage(await run({op:'batch',documents}))[0]);
    }
    assert.deepEqual([...samples].sort(),[1233,1733]);

    const inventory=structuredClone(fixture.inventory);
    const itemId=account(inventory,id,'accessory');
    const imported=(await run({...inventory,op:'import_outerplane'})).characters.find(r=>r.position===1);
    const gearId=`outerplane-accessory-${id}`;
    assert.equal(imported.equipmentRanks[gearId].breakthrough,4);
    assert(!imported.unsupported.includes(`equipment-passive/${id}`));
    const candidate=await run({...fixture,inventory,actors:[fixture.actors[0]],
        slots:[{actorId:'santa',slot:'accessory',candidates:[itemId,null]}],
        documents:docs('(fighter santa santa-sweetheart-luna blue (gauge 100))'+foe),
        goals:[goal('foe',18999,'lte')],policy:{kind:'priorities',actors:[{actorId:'santa',choices:[action()]}]}});
    assert.equal(candidate.candidates.length,2);
    for(const row of candidate.candidates)
        assert.equal(row.goalObservations[0].observed[0],row.assignment.some(x=>x.itemId===itemId)?'Yes':'No',JSON.stringify(row));
    const remove=inventory => edit(inventory,'user_item.json',({ItemList})=>{
        ItemList.find(x=>String(x.ItemUID)===itemId).CharUID=0;
    });
    const removed=structuredClone(inventory); remove(removed);
    assert(!(await run({...removed,op:'import_outerplane'})).characters.find(r=>r.position===1).equipment.includes(gearId));
    const opponent=await opponentSpecExample();
    account(opponent.teamSpec.inventory,id,'accessory');
    opponent.documents=docs('(fighter a target blue)'+opponent.teamSpec.actors.map(({actorId},i)=>
        `(fighter ${actorId} santa-sweetheart-luna red ${i===0?'(gauge 100)':''})`).join(' '));
    opponent.teamSpec.actors=opponent.teamSpec.actors.map(({actorId})=>({actorId,choices:[action('a')]}));
    opponent.goals=[goal('a',18999,'lte')];
    const observations=result => {
        assert(result.evaluation,JSON.stringify(result));
        return result.evaluation.policies[0].results.map(r=>r.goalObservations[0].observed[0]);
    };
    const equipped=observations(await run(opponent));
    assert(equipped.length && equipped.every(x=>x==='Yes'));
    remove(opponent.teamSpec.inventory);
    assert(observations(await run(opponent)).every(x=>x==='No'));
    console.log('Ambition Precision: wearer stat, cap, Seed/Exact, Import and reassembly');
}

export async function verifyVanityAggression(run) {
    const id=1798;
    const tagged=(body,effects=hit,mode='pve')=>docs(body,effects).map(doc=>({...doc,source:doc.source
        .replace('(unit target (stats', '(unit target (combat_tags boss irregular) (stats')
        .replace('(scenario (seed 7)',`(scenario (battle_mode ${mode}) (seed 7)`)}));
    for(const [tier,bonus] of [200,250,300,350,400].entries())
        for(const alias of [1798,93301,93302,93303])
            assert.deepEqual(damage(await run({op:'batch',documents:tagged(actor(gear(alias,tier,'accessory'))+foe+attack)})),[1000+bonus]);
    assert.deepEqual(damage(await run({op:'batch',documents:docs(actor(gear(id,4,'accessory'))+foe+attack)})),[1000]);
    assert.deepEqual(damage(await run({op:'batch',documents:tagged(actor()+foe+attack)})),[1000]);
    const stochastic=actor('(critical_rate 50%) '+gear(id,4,'accessory'))+foe;
    const rolled=hit.replace(' normal ',' roll ');
    const exact=await run({op:'analyze_conditions',mode:'exact',documents:tagged(stochastic,rolled),
        horizon:{maxDepth:1},policy:{kind:'priorities',actors:[{actorId:'a',choices:[action()]}]},
        goals:[goal('foe',18600)]});
    assert.deepEqual(exact.statistics.success,{numerator:'1',denominator:'2'});

    const inventory=structuredClone(fixture.inventory);
    const itemId=account(inventory,id,'accessory');
    const imported=(await run({...inventory,op:'import_outerplane'})).characters.find(r=>r.position===1);
    const gearId=`outerplane-accessory-${id}`;
    assert.equal(imported.equipmentRanks[gearId].breakthrough,4);
    assert(!imported.unsupported.includes(`equipment-passive/${id}`));
    const candidate=await run({...fixture,inventory,actors:[fixture.actors[0]],
        slots:[{actorId:'santa',slot:'accessory',candidates:[itemId,null]}],
        documents:tagged('(fighter santa santa-sweetheart-luna blue (gauge 100))'+foe),
        goals:[goal('foe',18600,'lte')],policy:{kind:'priorities',actors:[{actorId:'santa',choices:[action()]}]}});
    assert.equal(candidate.candidates.length,2);
    for(const row of candidate.candidates)
        assert.equal(row.goalObservations[0].observed[0],row.assignment.some(x=>x.itemId===itemId)?'Yes':'No',JSON.stringify(row));
    const remove=inventory => edit(inventory,'user_item.json',({ItemList})=>{
        ItemList.find(x=>String(x.ItemUID)===itemId).CharUID=0;
    });
    const removed=structuredClone(inventory); remove(removed);
    assert(!(await run({...removed,op:'import_outerplane'})).characters.find(r=>r.position===1).equipment.includes(gearId));
    const opponent=await opponentSpecExample();
    account(opponent.teamSpec.inventory,id,'accessory');
    opponent.documents=tagged('(fighter a target blue)'+opponent.teamSpec.actors.map(({actorId},i)=>
        `(fighter ${actorId} santa-sweetheart-luna red ${i===0?'(gauge 100)':''})`).join(' '));
    opponent.teamSpec.actors=opponent.teamSpec.actors.map(({actorId})=>({actorId,choices:[action('a')]}));
    opponent.goals=[goal('a',18600,'lte')];
    const observations=result => {
        assert(result.evaluation,JSON.stringify(result));
        return result.evaluation.policies[0].results.map(r=>r.goalObservations[0].observed[0]);
    };
    const equipped=observations(await run(opponent));
    assert(equipped.length && equipped.every(x=>x==='Yes'));
    remove(opponent.teamSpec.inventory);
    assert(observations(await run(opponent)).every(x=>x==='No'));
    console.log('Vanity Aggression: tagged recipient, stages, Exact and reassembly');
}
