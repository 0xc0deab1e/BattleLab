import type { LobbyRun } from './pvpRecord';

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
