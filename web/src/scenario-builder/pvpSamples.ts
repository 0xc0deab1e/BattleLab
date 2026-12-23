import type { OpponentTeamSpecResult } from '../contracts/protocol';

type Evidence = NonNullable<OpponentTeamSpecResult['evaluation']>['policies'][number]['results'][number]['evidence'];
export const seedLabels = { success:'승리', failure:'패배', undetermined:'미확정', policy_rejected:'정책 거부',
    error:'오류', constraint_excluded:'제약 제외' } as const;
type Status = keyof typeof seedLabels;
export type SeedCounts = { requested:number; executed:number; unrun:number; groups:Record<Status,number> };

// Preserve the requested denominator, not just the completed subset.
// No distributional inference is made from these explicit, reproducible seeds.
export function seedCounts(evidence:Evidence,requested:number):SeedCounts|undefined {
    const groups:SeedCounts['groups']={success:0,failure:0,undetermined:0,policy_rejected:0,error:0,constraint_excluded:0};
    if(evidence.kind!=='seed'&&evidence.kind!=='seed_summary')return undefined;
    const executed=evidence.kind==='seed'?evidence.samples.length:evidence.sampleCount;
    const unrun=evidence.kind==='seed'?evidence.unrunSeeds.length:evidence.unrunSeedCount;
    if(evidence.kind==='seed')for(const sample of evidence.samples)groups[sample.status]++;
    else for(const group of evidence.groups)groups[group.status]+=group.count;
    if(executed+unrun!==requested||Object.values(groups).reduce((a,b)=>a+b,0)!==executed)return undefined;
    return {requested,executed,unrun,groups};
}
// The Runtime limits candidate-Seed nodes across policies × hypotheses. Use
// one common execution cap based on the declared hypothesis budget, even when
// a particular opponent has fewer assembled hypotheses.
export function seedExecutionCap(requested:number,maxNodes:number,policies:number,hypotheses:number){
    return Math.min(requested,Math.floor(2_000_000/(maxNodes*policies*hypotheses)));
}

// Align by explicit Seed, never by result array position or successful subset.
export function pairedTransitions(before:Evidence,after:Evidence){
    if(before.kind!=='seed'||after.kind!=='seed')return undefined;
    const index=new Map(before.samples.map(s=>[s.seed,s.status]));
    return {lossToWin:after.samples.filter(s=>s.status==='success'&&index.get(s.seed)==='failure').map(s=>s.seed),
        winToLoss:after.samples.filter(s=>s.status==='failure'&&index.get(s.seed)==='success').map(s=>s.seed)};
}
