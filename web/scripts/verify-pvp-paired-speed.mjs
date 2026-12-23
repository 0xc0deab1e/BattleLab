import assert from 'node:assert/strict';
import { pvpSeedExample } from './verify-pvp-seed-core.mjs';
import { seedCounts, pairedTransitions } from '../src/scenario-builder/pvpSamples.ts';

export async function verifyPvpPairedSpeed(native,other){
    const seeds=Array.from({length:64},(_,i)=>String(i));
    const fixture=await pvpSeedExample({allies:4,speed:230});
    const selected=fixture.documents.at(-1);
    selected.source=selected.source.replace(/\(fighter a([234]) seed-probe blue\)/g,'(fighter a$1 seed-probe blue (speed 1))');
    const {evidenceDetail:_summary,...input}=fixture;
    const run=async request=>{
        const report=await native(request);assert(report.ok,JSON.stringify(report.error));
        const compare=({evaluation,...result})=>({...result,evaluation:{...evaluation,engine:undefined}});
        if(other){const response=await other(request);assert(response.ok,JSON.stringify(response.error));assert.deepEqual(compare(response.data),compare(report.data));}
        return report.data;
    };
    const row=report=>report.evaluation.policies[0].results[0];
    const request=(speed,mode='on')=>({...input,mode:'seed',seeds,budget:{maxNodes:3000,maxSeeds:64},documents:input.documents.map(d=>({...d,
        source:d===selected?d.source.replace('(speed 230)','(speed '+speed+')').replace('(initial_gauge_random on)','(initial_gauge_random '+mode+')'):d.source}))});
    const reports=[];for(const speed of [230,233,235,240])reports.push(await run(request(speed)));
    assert.equal(Math.max(...reports[0].candidates[0].slots.map(s=>Number(s.stats.speed))),230);
    assert.deepEqual(reports.map(r=>seedCounts(row(r).evidence,64).groups.success),[41,46,53,64]);
    const pairs=pairedTransitions(row(reports[0]).evidence,row(reports[3]).evidence);
    assert.equal(pairs.lossToWin.length,23);assert.equal(pairs.winToLoss.length,0);
    const seed=pairs.lossToWin[0], witness={policyId:'first',hypothesisId:'team-spec-1'};
    const before=await run({...request(230),seeds:[seed],witness}),after=await run({...request(240),seeds:[seed],witness});
    assert.equal(row(before).witnesses.loss.replay.seed,seed);assert.equal(row(after).witnesses.win.replay.seed,seed);
    const capped=await run({...request(230),budget:{maxNodes:3000,maxSeeds:3}});
    assert.equal(seedCounts(row(capped).evidence,64).unrun,61);
    const limited=await run({...request(230),horizon:{maxDepth:1},budget:{maxNodes:1,maxSeeds:64}});
    assert(seedCounts(row(limited).evidence,64).groups.undetermined>0);
    const off=await run(request(230,'off'));
    assert.equal(seedCounts(row(off).evidence,64).executed,64);
    console.log('PvP paired speed', [41,46,53,64],pairs.lossToWin.length,'loss→win', 'OFF sample wins',seedCounts(row(off).evidence,64).groups.success);
}
