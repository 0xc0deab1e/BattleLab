import assert from 'node:assert/strict';
import { pathToFileURL } from 'node:url';
import { nativeRuntime } from './native-runtime.mjs';
import { startServer } from './http-runtime.mjs';
import { opponentSpecExample } from './verify-opponent-specs.mjs';
import { seedCounts } from '../src/scenario-builder/pvpSamples.ts';

const withoutEngine=({evaluation,...rest})=>({...rest,evaluation:evaluation&&Object.fromEntries(Object.entries(evaluation).filter(([k])=>k!=='engine'))});
const seeds=Array.from({length:64},(_,i)=>String(i));
const first=result=>result.evaluation.policies[0].results[0];
export async function pvpSeedExample({allies=4,speed=300,attack=true,random='on'}={}) {
    const base=await opponentSpecExample();
    const {actors:_,...teamSpec}=base.teamSpec;
    const scenario=`
      (unit seed-probe (stats (speed ${speed}) (max_hp 1))
        (skill strike (slot 1) (input_targets none) ${attack?'(effect damage (targets enemies (damage 1000000)))':''}))
      (scenario (seed 17) (max_turns 250) (initial_gauge_random ${random})
        ${Array.from({length:allies},(_,i)=>`(fighter a${i+1} seed-probe blue)`).join(' ')}
        ${teamSpec.slots.map(slot=>`(fighter ${slot.actorId} santa-sweetheart-luna red)`).join(' ')})`;
    return {...base,documents:[...base.documents.filter(d=>d.file!=='team-spec.battle'),{file:'team-spec.battle',source:scenario}],
        policies:[{id:'first',firstLegal:true}],teamSpec:{...teamSpec,firstLegal:true,budget:1,
            slots:teamSpec.slots.map(slot=>({...slot,profiles:slot.profiles.slice(0,1)})),
            accountProfiles:teamSpec.accountProfiles.slice(0,1)},
        goals:[{name:'victory',condition:{kind:'victory',teamId:'blue'}}],requireBattleEnd:true,minSuccess:1,evidenceDetail:'summary',horizon:{maxDepth:60},
        budget:{maxNodes:3000,maxAttempts:3000,maxSplits:256}};
}
export async function verifyPvpSeedCore(native,other){
    const run=async(input)=>{
        const reply=await native(input);assert(reply.ok,JSON.stringify(reply.error));const report=reply.data;
        if(other){const result=await other(input);assert(result.ok,JSON.stringify(result.error));assert.deepEqual(withoutEngine(result.data),withoutEngine(report));}
        return report;
    };
    const input=await pvpSeedExample();
    const exact=first(await run(input));
    assert.deepEqual(exact.evidence.unexplored,{numerator:'1678903',denominator:'1679616'});
    const sampled={...input,mode:'seed',seeds,budget:{maxNodes:3000,maxSeeds:64}};
    const seedResult=await run(sampled);
    const counts=seedCounts(first(seedResult).evidence,64);
    assert.deepEqual(counts,{requested:64,executed:64,unrun:0,groups:{success:64,failure:0,undetermined:0,policy_rejected:0,error:0,constraint_excluded:0}});
    const witness=first(await run({...sampled,witness:{policyId:'first',hypothesisId:'team-spec-1'}})).witnesses;
    assert.equal(witness.win.replay.kind,'seed');assert.equal(witness.loss,null);
    const limited=seedCounts(first(await run({...sampled,budget:{maxNodes:3000,maxSeeds:3}})).evidence,64);
    assert.equal(limited.executed,3);assert.equal(limited.unrun,61);assert.equal(limited.groups.success,3);
    const speed=Math.max(...seedResult.candidates[0].slots.map(slot=>Number(slot.stats.speed)));
    const mixed={...await pvpSeedExample({allies:1,speed}),mode:'seed',seeds,budget:{maxNodes:3000,maxSeeds:64}};
    const mixedResult=await run(mixed);
    const mixedCounts=seedCounts(first(mixedResult).evidence,64);
    assert(mixedCounts.groups.success>0&&mixedCounts.groups.failure>0,JSON.stringify(mixedCounts));
    const mixedWitness=first(await run({...mixed,witness:{policyId:'first',hypothesisId:'team-spec-1'}})).witnesses;
    assert.equal(mixedWitness.win.replay.kind,'seed');assert.equal(mixedWitness.loss.replay.kind,'seed');
    assert.notEqual(mixedWitness.win.replay.seed,mixedWitness.loss.replay.seed);
    const shallow=seedCounts(first(await run({...mixed,horizon:{maxDepth:1},budget:{maxNodes:1,maxSeeds:64}})).evidence,64);
    assert(shallow.groups.undetermined>0,JSON.stringify(shallow));
    console.log('PvP Seed core', {exactUnexplored:exact.evidence.unexplored,allWins:counts.groups.success,mixed:[mixedCounts.groups.success,mixedCounts.groups.failure],undetermined:shallow.groups.undetermined,unrun:limited.unrun});
}
if(process.argv[1]&&import.meta.url===pathToFileURL(process.argv[1]).href){
    const native=nativeRuntime('Release');let server;
    try{if(process.argv.includes('--http'))server=await startServer({},'Release');await verifyPvpSeedCore(native.request,server?.request);}
    finally{native.close();await server?.close();}
}
