import test from 'node:test';
import assert from 'node:assert/strict';
import { lobbyFixture } from './pvp-lobby-fixture.mjs';
import { planOwnedGearCandidates, moveOwnedGearCandidate } from '../src/scenario-builder/ownedGearSelection.ts';
import { gearOptionDetails, readGearOptionStats } from '../src/scenario-builder/gearOptionLabels.ts';
import { lobbyImport, lobbyStaticTables, parsePvpLobby } from '../src/scenario-builder/pvpLobby.ts';

test('three team order, synthetic identities, explicit assumptions and no account data',()=>{
    const {lobby,tables}=lobbyFixture();
    const teams=parsePvpLobby(JSON.stringify(lobby));
    assert.equal(teams.length,3);
    for(const [index,team] of teams.entries()){
        assert.equal(team.slot,index+1);
        assert.deepEqual(team.characters.map(c=>c.CharUID),['1','2','3','4']);
        assert.equal(team.problem,undefined);
        assert.equal(team.items.length,lobby.PVPMatchInfo.MatchList[index].ItemList.flat().length);
        const request=lobbyImport(team,[...tables,{file:'user_gift.json',source:'SECRET'}],5);
        const payload=JSON.stringify(request.files);
        assert(!payload.includes('9007199254741000'));
        assert(!payload.includes('9107199254741000'));
        assert(!payload.includes('SECRET'));
        assert(!payload.includes('synthetic-private-name'));
        assert(!payload.includes('Authentication'));
        assert(!request.files.some(f=>f.file==='user_gift.json'));
        const chars=JSON.parse(request.files.find(f=>f.file==='user_character.json').source).CharList;
        assert(chars.every(c=>c.First===5&&c.Second===5&&c.Ultimate===5&&!('TrustExp' in c)));
        assert.equal(request.includeInventory,false);
        const partial=lobbyImport(team,tables);
        const unassumed=JSON.parse(partial.files.find(f=>f.file==='user_character.json').source).CharList;
        assert(unassumed.every(c=>!('First' in c)&&!('Second' in c)&&!('Ultimate' in c)));
    }
});

test('mismatch, duplicate, and blind teams remain unassessable; other teams still usable',()=>{
    const {lobby}=lobbyFixture();
    const m=lobby.PVPMatchInfo.MatchList;
    m[0].ItemList[0][0].CharUID=m[0].CharList[1];
    m[1].CharList[1]=m[1].CharList[0];
    m[2].BlindDeck[0]=1;
    const teams=parsePvpLobby(JSON.stringify(lobby));
    assert(teams.every(t=>t.problem&&t.characters.length===0));
    assert.throws(()=>lobbyImport(teams[0],[],1),/유효/);
    assert.throws(()=>parsePvpLobby('{}'));
    const other=lobbyFixture().lobby;
    other.PVPMatchInfo.MatchList[0].CharList[0]='9999999999';
    const result=parsePvpLobby(JSON.stringify(other));
    assert(result[0].problem&&!result[1].problem&&!result[2].problem);
});

import { thresholdSummary } from '../src/scenario-builder/pvpDecision.ts';
const rat = n => ({numerator:String(n),denominator:'100'});
const fixtureDecision = (bounds, opts={})=>{
    const input={teamSpec:{slots:[{profiles:bounds.map(()=>({}))}],accountProfiles:[{}]},policies:[{id:'p'}]};
    const omitted=opts.omit??0;
    const declared=bounds.slice(0,bounds.length-omitted);
    const result={coverage:{total:bounds.length,attempted:declared.length,unexplored:omitted,unassemblable:0},
        candidates:declared.map((_,i)=>({id:'h'+i,status:'evaluated'})),
        evaluation:{hypotheses:declared.map((_,i)=>({id:'h'+i})),policies:[{id:'p',results:declared.map(([low,high])=>({
            success:{lower:rat(low),upper:rat(high)},evidence:{kind:'exact',complete:!opts.incomplete,
                unexplored:rat(opts.incomplete?high-low:0),indeterminate:rat(0),policyRejected:rat(opts.rejected??0),
                error:rat(0),constraintExcluded:rat(0)}
        }))}]}};
    return [{policy:'r',input,result}];
};
test('attack threshold: exact boundary, all misses, mixed, partial and policy rejection',()=>{
    assert.equal(thresholdSummary(fixtureDecision([[90,90],[50,50]]),50).decision,'met');
    assert.equal(thresholdSummary(fixtureDecision([[20,20],[49,49]]),50).decision,'not_met');
    assert.equal(thresholdSummary(fixtureDecision([[100,100],[0,0]]),50).decision,'uncertain');
    assert.equal(thresholdSummary(fixtureDecision([[55,100]],{incomplete:true}),50).decision,'uncertain');
    const missing=thresholdSummary(fixtureDecision([[100,100],[100,100]],{omit:1}),50);
    assert.deepEqual(missing,{decision:'uncertain',expected:2,evaluated:1,missing:1,incomplete:0});
    assert.equal(thresholdSummary(fixtureDecision([[10,10]],{rejected:90}),50).decision,'uncertain');
    assert.equal(thresholdSummary([],50).decision,'uncertain');
});
import { profileInput } from '../src/scenario-builder/pvpProfiles.ts';
test('profile forms preserve omitted versus explicitly empty account assumptions',()=>{
    const knownOnly=profileInput.parse({accountProfiles:[{id:'known-only'}]});
    assert(!('gifts' in knownOnly.accountProfiles[0]));
    const explicit=profileInput.parse({accountProfiles:[{id:'none',gifts:{}}]});
    assert.deepEqual(explicit.accountProfiles[0].gifts,{});
    assert.throws(()=>profileInput.parse({accountProfiles:[{id:'same'},{id:'same'}]}));
    assert.throws(()=>profileInput.parse({accountProfiles:[{id:'bad',gifts:{'2147483648':1}}]}));
    assert.throws(()=>profileInput.parse({slots:Array.from({length:4},()=>[{id:'bad',skills:{first:6}}])}));
});

import { seedCounts, seedExecutionCap } from '../src/scenario-builder/pvpSamples.ts';
test('Seed counts preserve the requested denominator and each outcome',()=>{
    const kinds=['success','failure','undetermined','policy_rejected','error','constraint_excluded'];
    const summary={kind:'seed_summary',sampleCount:6,unrunSeedCount:2,groups:kinds.map(status=>({status,count:1}))};
    assert.deepEqual(seedCounts(summary,8),{requested:8,executed:6,unrun:2,groups:Object.fromEntries(kinds.map(k=>[k,1]))});
    assert.equal(seedCounts(summary,7),undefined);
    assert.equal(seedCounts({...summary,groups:[{status:'success',count:2}]},8),undefined);
    assert.deepEqual(seedCounts({kind:'seed',samples:kinds.map(status=>({status})),unrunSeeds:['6','7']},8),seedCounts(summary,8));
    assert.equal(seedExecutionCap(64,5000,2,12),16);
    assert.equal(seedExecutionCap(64,3000,1,1),64);
});

test('paired Seed transitions never classify missing or unresolved samples as losses',async()=>{
    const {pairedTransitions}=await import('../src/scenario-builder/pvpSamples.ts');
    const sample=(entries)=>({kind:'seed',samples:entries.map(([seed,status])=>({seed,status}))});
    assert.deepEqual(pairedTransitions(sample([['1','failure'],['2','success'],['3','undetermined']]),
        sample([['4','success'],['2','failure'],['1','success'],['3','success']])),{lossToWin:['1'],winToLoss:['2']});
    assert.equal(pairedTransitions({kind:'seed_summary'},sample([])),undefined);
});

import {captureAllyCoverage,allyCoverageSchema,modelCoverageSummary,opponentCoverage} from '../src/scenario-builder/pvpCoverage.ts';
test('model omissions are candidate-specific, not threshold failures or explicit assumptions',()=>{
    const ally=captureAllyCoverage([
        {id:'private-instance-123456789012',imported:{unsupported:['equipment-passive/754'],diagnostics:[],complete:true,gear:[{itemId:'private'}]}},
        {id:'manual',equipment:[]}
    ]);
    assert.deepEqual(ally,[
        {position:1,source:'imported',unsupported:['equipment-passive/754'],diagnostics:[],incomplete:false,metadataIncomplete:false},
        {position:2,source:'manual'}
    ]);
    assert.deepEqual(allyCoverageSchema.parse(ally),ally);
    const rows=fixtureDecision([[100,100],[100,100]]);
    const slot=(unsupported,diagnostics=[])=>({unsupported,diagnostics,assumptions:['effective-level: profile','skill-1: profile']});
    rows[0].result.candidates[0]={id:'h0',status:'evaluated_unconfirmed',accountUncertainty:['archive: profile','geas: profile'],
        slots:[slot(['equipment-passive/754']),slot([]),slot([]),slot([])]};
    rows[0].result.candidates[1]={id:'h1',status:'evaluated_unconfirmed',accountUncertainty:['archive: unresolved'],
        slots:[slot([]),slot([]),slot([]),slot([])]};
    assert.equal(opponentCoverage(rows[0].result.candidates[0]).unknown,false);
    assert.equal(opponentCoverage(rows[0].result.candidates[1]).unknown,true);
    assert.deepEqual(modelCoverageSummary(ally,rows),{allyImported:1,allyUnsupported:1,allyUnknown:1,opponentUnsupported:1,opponentUnknown:1,evaluatedHypotheses:2});
    assert.equal(thresholdSummary(rows,90).decision,'met');
    assert.equal(modelCoverageSummary(undefined,rows).allyUnknown,undefined);
    const missing=captureAllyCoverage([{imported:{unsupported:['items/123456789012345'],diagnostics:[],complete:true}}]);
    assert.deepEqual(missing[0].unsupported,[]);assert.equal(missing[0].metadataIncomplete,true);
});


test('owned gear budget follows selection and explicit reorder rather than inventory order',()=>{
    const weak={itemId:'1'},strong={itemId:'2'},hidden={itemId:'3'};
    assert.deepEqual(planOwnedGearCandidates([weak,strong],['2','1','3','2'],1),
        {selected:[strong,weak],candidates:[strong],untested:[weak]});
    const reordered=moveOwnedGearCandidate(['2','1'],'1',-1);
    assert.deepEqual(planOwnedGearCandidates([weak,strong,hidden],reordered,1),
        {selected:[weak,strong],candidates:[weak],untested:[strong]});
    assert.deepEqual(moveOwnedGearCandidate(reordered,'1',-1),reordered);
    assert.deepEqual(planOwnedGearCandidates([weak,strong],[],1),{selected:[],candidates:[],untested:[]});
});

test('owned gear options preserve source IDs and unknown versus empty values',()=>{
    const stats=readGearOptionStats({files:[{file:'options.json',source:'{"16":{"st":"ST_ATK"}}'}]});
    assert.match(gearOptionDetails(stats,{stars:6,set:'spd',mainOptions:[16],subOptions:[{id:12,level:2,baseLevel:1}]}),
        /6성 · 주옵션 ST_ATK \(#16\) · 부옵션 12 단계 2 \(기본 1\)/);
    assert.match(gearOptionDetails(stats,{stars:null,set:null,mainOptions:[],subOptions:null}),/주옵션 없음 · 부옵션 미확인/);
});

import { opponentComparison, chooseOpponent } from '../src/scenario-builder/pvpDecision.ts';
const comparisonFixture=(bounds,options={})=>{
    const runs=fixtureDecision(bounds,options);
    Object.assign(runs[0].input,{mode:'exact',teamId:'blue',horizon:{maxDepth:4},budget:{maxNodes:100}});
    runs[0].input.teamSpec.firstLegal=true;runs[0].input.teamSpec.budget=bounds.length;
    return runs;
};
const comparison=(runs,mode='exact')=>opponentComparison(runs,mode,['r'],seedCounts);
const compareCells=(summaries,extra={})=>summaries.map((summary,i)=>({slot:i+1,summary,unsupported:false,...(extra[i]??{})}));
test('opponent choice: complete separated envelopes, no average, tie, missing, stale, unsupported',()=>{
    const strong=comparison(comparisonFixture([[100,100],[90,90]]));
    const weak=comparison(comparisonFixture([[0,0],[80,80]]));
    assert(strong.complete&&weak.complete);
    assert.deepEqual(strong.range.lower,rat(90));assert.equal(BigInt(strong.range.upper.numerator),BigInt(strong.range.upper.denominator));
    assert.deepEqual(chooseOpponent(compareCells([strong,weak]),false),{kind:'dominant',slot:1});
    const flip=comparison(comparisonFixture([[0,0],[0,0]]));
    assert.deepEqual(chooseOpponent(compareCells([flip,strong]),false),{kind:'dominant',slot:2});
    assert.equal(chooseOpponent(compareCells([strong,strong]),false).kind,'overlap');
    const mixed=comparison(comparisonFixture([[5,5],[95,95]]));
    assert.equal(chooseOpponent(compareCells([mixed,weak]),false).kind,'overlap');
    const missing=comparison(comparisonFixture([[100,100],[100,100]],{omit:1}));
    assert.equal(missing.missing,1);assert.equal(chooseOpponent(compareCells([strong,weak,missing]),false).kind,'incomplete');
    const rejected=comparison(comparisonFixture([[10,10],[10,10]],{rejected:90}));
    assert(!rejected.complete);assert.equal(rejected.incomplete,2);
    assert.equal(chooseOpponent(compareCells([strong,weak]),true).kind,'unavailable');
    assert.equal(chooseOpponent(compareCells([strong,weak],{1:{unsupported:true}}),false).kind,'unsupported');
    const unavailable=comparison([]);assert(!unavailable.complete);assert(!unavailable.range);
    assert.equal(chooseOpponent(compareCells([strong,weak,unavailable],{2:{error:'조립 불가'}}),false).kind,'incomplete');
    const changed=comparisonFixture([[0,0],[80,80]]);changed[0].input.horizon.maxDepth=5;
    assert.equal(chooseOpponent(compareCells([strong,comparison(changed)]),false).kind,'incomparable');
    const otherTeam=comparisonFixture([[0,0],[80,80]]);otherTeam[0].input.teamId='red';
    assert.equal(chooseOpponent(compareCells([strong,comparison(otherTeam)]),false).kind,'incomparable');
    const missedRival=opponentComparison(comparisonFixture([[100,100]]),'exact',['r','missing'],seedCounts);
    assert.equal(missedRival.expected,2);assert.equal(missedRival.missing,1);assert(!missedRival.complete);
});
test('Seed summaries retain explicit denominator, partial mass, and compare identical Seed sets only',()=>{
    const seedFixture=(statuses,seeds=['1','2','3'])=>{
        const runs=comparisonFixture([[0,0]]);
        const run=runs[0];Object.assign(run.input,{mode:'seed',seeds});
        const row=run.result.evaluation.policies[0].results[0];
        const groups=Object.entries(statuses).filter(([,count])=>count>0).map(([status,count])=>({status,count}));
        const sampleCount=groups.reduce((n,g)=>n+g.count,0);
        row.evidence={kind:'seed_summary',sampleCount,unrunSeedCount:seeds.length-sampleCount,complete:sampleCount===seeds.length,groups};
        return runs;
    };
    const a=comparison(seedFixture({success:3}),'seed'),b=comparison(seedFixture({failure:3}),'seed');
    assert(a.complete&&b.complete);assert.deepEqual(a.cases[0].seed.groups,{success:3,failure:0,undetermined:0,policy_rejected:0,error:0,constraint_excluded:0});
    assert.deepEqual(chooseOpponent(compareCells([a,b]),false),{kind:'dominant',slot:1});
    const partial=comparison(seedFixture({success:1,undetermined:1}),'seed');
    assert(!partial.complete);assert.equal(partial.cases[0].seed.requested,3);assert.equal(partial.cases[0].seed.unrun,1);
    assert.deepEqual(partial.range,{lower:{numerator:'1',denominator:'3'},upper:{numerator:'3',denominator:'3'}});
    assert.equal(chooseOpponent(compareCells([a,partial]),false).kind,'incomplete');
    const otherSeeds=comparison(seedFixture({failure:3},['4','5','6']),'seed');
    assert.equal(chooseOpponent(compareCells([a,otherSeeds]),false).kind,'incomparable');
    const invalid=seedFixture({success:3});invalid[0].result.evaluation.policies[0].results[0].evidence={kind:'seed',complete:true,
        samples:[{seed:'1',status:'success'},{seed:'2',status:'success'},{seed:'2',status:'success'}],unrunSeeds:[]};
    assert(!comparison(invalid,'seed').complete);
});
test('stratified comparisons use weighted 1/36 loss, never equal sample counts or drop unresolved mass',()=>{
    const part=n=>({numerator:String(n),denominator:'36'});
    const fixture=(win,loss,unresolved=0,unrun=0,error=0)=>{
        const runs=comparisonFixture([[0,0]]);
        Object.assign(runs[0].input,{mode:'stratified',seed:'1',maxSamples:64,maxDepth:4,maxNodes:100});
        runs[0].result.evaluation.policies[0].results[0].evidence={kind:'initial_gauge_analysis',complete:!unresolved&&!unrun&&!error,samples:2,
            mass:{win:part(win),loss:part(loss),draw:part(0),unresolved:part(unresolved),unrun:part(unrun),error:part(error)}};
        return runs;
    };
    const a=comparison(fixture(35,1),'stratified'),b=comparison(fixture(0,36),'stratified');
    assert(a.complete);assert.deepEqual(a.cases[0].strata.loss,part(1));assert.deepEqual(a.range.lower,part(35));
    assert.deepEqual(chooseOpponent(compareCells([a,b]),false),{kind:'dominant',slot:1});
    const limited=comparison(fixture(30,1,2,2,1),'stratified');
    assert(!limited.complete);assert.deepEqual(limited.cases[0].strata.unrun,part(2));
    assert.equal(chooseOpponent(compareCells([limited,b]),false).kind,'incomplete');
});

test('affinity and daily gift exclusions are mode- and resource-specific',()=>{
    const unsupported=['trust-combat-effects','daily-gift-activation-unverified','equipment-passive/767'];
    const actor={imported:{version:{schema:2,resource:'1.11.802',hash:'test'},unsupported,diagnostics:[],complete:true}};
    assert.deepEqual(captureAllyCoverage([actor],'pvp')[0].unsupported,['equipment-passive/767']);
    assert.deepEqual(captureAllyCoverage([actor])[0].unsupported,unsupported);
    const future={imported:{...actor.imported,version:{...actor.imported.version,resource:'1.11.999'}}};
    assert.deepEqual(captureAllyCoverage([future],'pvp')[0].unsupported,unsupported);
    assert.deepEqual(actor.imported.unsupported,unsupported);
});
