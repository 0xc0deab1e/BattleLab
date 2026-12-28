import type { LobbyRun } from './pvpRecord';
import type { SeedCounts, seedCounts } from './pvpSamples';
import type { OpponentTeamSpecRequest } from '../contracts/protocol';

type Rational = { numerator: string; denominator: string };
export type ThresholdDecision = 'met' | 'not_met' | 'uncertain';
export type ThresholdSummary = { decision: ThresholdDecision; expected: number; evaluated: number; missing: number; incomplete: number };

// Compare unrounded rational probabilities to a whole percentage threshold.
function comparePercent(r: Rational, threshold: number): bigint {
    return BigInt(r.numerator)*100n - BigInt(r.denominator)*BigInt(threshold);
}
function add(a: Rational, b: Rational): Rational {
    const n = BigInt(a.numerator)*BigInt(b.denominator)+BigInt(b.numerator)*BigInt(a.denominator);
    const d = BigInt(a.denominator)*BigInt(b.denominator);
    return {numerator:n.toString(),denominator:d.toString()};
}
// Each explicit policy × hypothesis is judged individually. No probability distribution
// over hypotheses is implied, and missing requested worlds cannot be treated as losses.
export function thresholdSummary(runs: readonly LobbyRun[], threshold: number): ThresholdSummary {
    let expected=0, evaluated=0, missing=0, incomplete=0, allMet=true, allMiss=true;
    for(const run of runs){
        const count=run.input.teamSpec.slots.reduce((n,slot)=>n*slot.profiles.length,run.input.teamSpec.accountProfiles.length);
        const policies=run.input.policies;
        expected += count*policies.length;
        const evaluation=run.result?.evaluation;
        if(run.error || !run.result || !evaluation){
            missing += count*policies.length;
            allMet=false;allMiss=false;
            continue;
        }
        let covered=0;
        for(const candidate of run.result.candidates){
            if(candidate.status==='unassemblable') continue;
            const column=evaluation.hypotheses.findIndex(h=>h.id===candidate.id);
            if(column<0) continue;
            for(const policy of policies){
                const row=evaluation.policies.find(p=>p.id===policy.id)?.results[column];
                if(!row) continue;
                covered++;evaluated++;
                const evidence=row.evidence;
                if(evidence.kind!=='exact'){
                    incomplete++;allMet=false;allMiss=false;continue;
                }
                const upper=add(add(row.success.upper,evidence.policyRejected),evidence.constraintExcluded);
                const complete=evidence.complete && [evidence.unexplored,evidence.indeterminate,evidence.policyRejected,evidence.error,evidence.constraintExcluded].every(r=>BigInt(r.numerator)===0n);
                if(!complete) incomplete++;
                allMet &&= complete && comparePercent(row.success.lower,threshold)>=0n;
                allMiss &&= comparePercent(upper,threshold)<0n;
            }
        }
        const absent=Math.max(0,count*policies.length-covered);
        missing+=absent;
        if(absent || run.result.coverage.unassemblable || run.result.coverage.unexplored || run.result.coverage.total!==count) {
            allMet=false;allMiss=false;
        }
    }
    return {decision:expected>0&&allMet?'met':expected>0&&allMiss?'not_met':'uncertain',expected,evaluated,missing,incomplete};
}

// Keep each explicit policy × hypothesis as a separate observation. The envelope
// across observations is not a distribution (or an average) over opponents.
type Mode = OpponentTeamSpecRequest['mode'];
type Range = { lower:Rational; upper:Rational };
type ComparisonCase = { range:Range; seed?:SeedCounts; strata?:{win:Rational; loss:Rational; draw:Rational; unresolved:Rational; unrun:Rational; error:Rational} };
const zero = {numerator:'0',denominator:'1'}, one={numerator:'1',denominator:'1'};
const compare = (a:Rational,b:Rational)=>BigInt(a.numerator)*BigInt(b.denominator)-BigInt(b.numerator)*BigInt(a.denominator);
const min = (a:Rational,b:Rational)=>compare(a,b)<0n?a:b;
const max = (a:Rational,b:Rational)=>compare(a,b)>0n?a:b;
const isZero = (a:Rational)=>compare(a,zero)===0n;
const validMass = (parts:Rational[])=>parts.every(p=>compare(p,zero)>=0n&&compare(p,one)<=0n)&&compare(parts.reduce(add,zero),one)===0n;
const ratio=(n:number,d:number):Rational=>({numerator:String(n),denominator:String(d)});

export type OpponentComparison = {
    expected:number; evaluated:number; missing:number; incomplete:number;
    unassemblable:number; unexplored:number; failed:boolean; complete:boolean;
    range?:Range; cases:ComparisonCase[]; signature?:string;
};

// Include the declared choices and budgets, not the particular opponent's
// stats or the captured lineup. Seed comparisons preserve explicit Seed order.
function comparisonContract(run:LobbyRun) {
    const {input}=run;
    return { rival:run.policy,team:input.teamId, engine:run.result?.evaluation?.engine, policies:input.policies,
        opponentPolicy:'firstLegal' in input.teamSpec?{firstLegal:input.teamSpec.firstLegal}:'legalPolicy' in input.teamSpec?{legalPolicy:input.teamSpec.legalPolicy}:{actors:input.teamSpec.actors},
        profiles:input.teamSpec.slots.map(s=>({position:s.position,profiles:s.profiles})),
        accounts:input.teamSpec.accountProfiles,hypothesisBudget:input.teamSpec.budget,
        mode:input.mode, budget:input.mode==='stratified'?{seed:input.seed,maxSamples:input.maxSamples,maxSensitivity:input.maxSensitivity,
            maxDepth:input.maxDepth,maxNodes:input.maxNodes,maxMilliseconds:input.maxMilliseconds}:
            {budget:input.budget,horizon:input.horizon,seeds:input.mode==='seed'?input.seeds:undefined} };
}

export function opponentComparison(runs:readonly LobbyRun[],mode:Mode,expectedRivals:readonly string[],countSeed:typeof seedCounts):OpponentComparison {
    const cases:ComparisonCase[]=[];
    let expected=0,evaluated=0,missing=0,incomplete=0,unassemblable=0,unexplored=0,failed=false;
    const seenRivals=new Set(runs.map(r=>r.policy));
    const allRivals=seenRivals.size===runs.length&&runs.length===expectedRivals.length&&expectedRivals.every(id=>seenRivals.has(id));
    let consistent=allRivals;
    const absentRivals=expectedRivals.filter(id=>!seenRivals.has(id)).length;
    if(runs.length&&absentRivals){
        const {input}=runs[0];
        const perRival=input.teamSpec.slots.reduce((n,slot)=>n*slot.profiles.length,input.teamSpec.accountProfiles.length)*input.policies.length;
        expected+=perRival*absentRivals;missing+=perRival*absentRivals;
    }
    for(const run of runs){
        const {input,result}=run;
        const count=input.teamSpec.slots.reduce((n,slot)=>n*slot.profiles.length,input.teamSpec.accountProfiles.length);
        const requested=count*input.policies.length;
        expected+=requested;
        const evaluation=result?.evaluation;
        if(run.error||!result||!evaluation||input.mode!==mode){
            failed ||= !!run.error||!result||input.mode!==mode;
            unassemblable+=result?.coverage.unassemblable??0;
            unexplored+=result?.coverage.unexplored??0;
            missing+=requested;continue;
        }
        unassemblable+=result.coverage.unassemblable;
        unexplored+=result.coverage.unexplored;
        consistent &&= result.coverage.total===count&&result.coverage.attempted===count&&
            result.candidates.length===count&&new Set(result.candidates.map(c=>c.id)).size===count&&
            evaluation.hypotheses.length===count&&new Set(evaluation.hypotheses.map(h=>h.id)).size===evaluation.hypotheses.length&&
            evaluation.policies.length===input.policies.length&&new Set(evaluation.policies.map(p=>p.id)).size===input.policies.length;
        let covered=0;
        for(const candidate of result.candidates){
            if(candidate.status==='unassemblable')continue;
            const column=evaluation.hypotheses.findIndex(h=>h.id===candidate.id);
            if(column<0)continue;
            for(const policy of input.policies){
                const row=evaluation.policies.find(p=>p.id===policy.id)?.results[column];
                if(!row)continue;
                covered++;evaluated++;
                const evidence=row.evidence;
                if(mode==='exact'&&evidence.kind==='exact'){
                    const upper=min(one,add(add(row.success.upper,evidence.policyRejected),evidence.constraintExcluded));
                    if(compare(row.success.lower,zero)<0n||compare(row.success.lower,upper)>0n){incomplete++;continue;}
                    cases.push({range:{lower:row.success.lower,upper}});
                    if(!evidence.complete||![evidence.unexplored,evidence.indeterminate,evidence.policyRejected,evidence.error,evidence.constraintExcluded].every(isZero))incomplete++;
                }else if(mode==='seed'&&input.mode==='seed'){
                    const sample=countSeed(evidence,input.seeds.length);
                    if(!sample||sample.requested===0){incomplete++;continue;}
                    // For full evidence, also validate exact Seed identities.
                    if(evidence.kind==='seed'){
                        const actual=[...evidence.samples.map(s=>BigInt(s.seed).toString()),...evidence.unrunSeeds.map(s=>BigInt(s).toString())];
                        const declared=new Set(input.seeds.map(s=>BigInt(s).toString()));
                        if(actual.length!==declared.size||new Set(actual).size!==declared.size||actual.some(s=>!declared.has(s))){incomplete++;continue;}
                    }
                    const {groups,requested:denominator}=sample;
                    cases.push({seed:sample,range:{lower:ratio(groups.success,denominator),upper:ratio(denominator-groups.failure,denominator)}});
                    if(!evidence.complete||groups.success+groups.failure!==denominator)incomplete++;
                }else if(mode==='stratified'&&evidence.kind==='initial_gauge_analysis'){
                    const mass=evidence.mass;
                    const unknown=add(add(mass.unresolved,mass.unrun),mass.error);
                    if(!validMass(Object.values(mass))){incomplete++;continue;}
                    cases.push({strata:mass,range:{lower:mass.win,upper:add(mass.win,unknown)}});
                    if(!evidence.complete||evidence.samples===0||!isZero(unknown))incomplete++;
                }else{failed ||= evidence.kind==='error';incomplete++;}
            }
        }
        missing+=Math.max(0,requested-covered);
        consistent &&= covered<=requested;
    }
    const range=cases.length?{lower:cases.map(c=>c.range.lower).reduce(min),upper:cases.map(c=>c.range.upper).reduce(max)}:undefined;
    const complete=consistent&&expected>0&&expected===evaluated&&cases.length===expected&&!missing&&!incomplete&&!unassemblable&&!unexplored&&!failed;
    return {expected,evaluated,missing,incomplete,unassemblable,unexplored,failed,complete,range,cases,
        signature:allRivals?JSON.stringify(runs.slice().sort((a,b)=>a.policy.localeCompare(b.policy)).map(comparisonContract)):undefined};
}

export type ComparisonCell = { slot:number; summary:OpponentComparison; unsupported:boolean; error?:string };
export type OpponentChoice = { kind:'dominant'; slot:number } | { kind:'unavailable'|'incomplete'|'unsupported'|'incomparable'|'overlap' };
export function chooseOpponent(cells:readonly ComparisonCell[],staleOrRunning:boolean):OpponentChoice {
    if(staleOrRunning||cells.length<2)return {kind:'unavailable'};
    if(cells.some(c=>c.error||!c.summary.complete||!c.summary.range))return {kind:'incomplete'};
    if(cells.some(c=>c.unsupported))return {kind:'unsupported'};
    if(cells.some(c=>!c.summary.signature||c.summary.signature!==cells[0].summary.signature))return {kind:'incomparable'};
    const winner=cells.find(c=>cells.every(other=>c===other||compare(c.summary.range!.lower,other.summary.range!.upper)>0n));
    return winner?{kind:'dominant',slot:winner.slot}:{kind:'overlap'};
}
