import { useState } from 'react';
import { Button } from '../shared/ui';
import type { Catalog, OpponentTeamSpecRequest, OpponentTeamSpecResult, OpponentWitness } from '../contracts/protocol';
import { generateScenario, type Draft } from './draft';
import type { LobbyRun } from './pvpRecord';
import { seedCounts, seedLabels, pairedTransitions } from './pvpSamples';
import { PvpOwnedGearComparison } from './PvpOwnedGearComparison';
import type { GearSession } from './GearAnalysis';
import type { ImportRequest, OuterplaneImport } from '../contracts/protocol';
import type { Lineup } from './scenarioMatrixModel';

type Request=Extract<OpponentTeamSpecRequest,{mode:'seed'}>;
type Evidence=NonNullable<OpponentTeamSpecResult['evaluation']>['policies'][number]['results'][number]['evidence'];
type Trial={gauge:'on'|'off';speed:number;policy:string;input:Request;result?:OpponentTeamSpecResult;error?:string};
type Props={context:{battle:Draft;catalog:Catalog};runs:LobbyRun[];disabled:boolean;
    run:(request:Request)=>Promise<OpponentTeamSpecResult|undefined>;open:(witness:OpponentWitness)=>void;
    session?:GearSession;account:(request:ImportRequest)=>Promise<OuterplaneImport|undefined>;apply:(lineup:Lineup)=>void;applied:boolean};
function Counts({evidence,requested}:{evidence:Evidence;requested:number}){
    const counts=seedCounts(evidence,requested);
    return <span>{counts?Object.entries(seedLabels).map(([k,label])=>label+' '+counts.groups[k as keyof typeof seedLabels]).join(' · ')+' · 미실행 '+counts.unrun+' / 요청 '+counts.requested:'표본 정산 없음'}</span>;
}
export function PvpSpeedComparison({context,runs,disabled,run,open,session,account,apply,applied}:Props){
    const {battle,catalog}=context;
    const allies=battle.participants.filter(p=>p.team===battle.teams[0]);
    const [actor,setActor]=useState(allies[0]?.id??'');
    const [speeds,setSpeeds]=useState(''),[control,setControl]=useState(false),[pending,setPending]=useState(false),[problem,setProblem]=useState('');
    const [trials,setTrials]=useState<Trial[]>([]);
    const [paths,setPaths]=useState<{key:string;before:OpponentWitness;after:OpponentWitness}>();
    const p=allies.find(a=>a.id===actor);
    const baseline=Number(p?.stats.speed||catalog.units.find(unit=>unit.id===p?.definition)?.defaults?.speed);
    const gauge=battle.initialGaugeRandom==='off'?'off':'on';
    async function evaluate(){
        if(disabled||pending||!p)return;
        setProblem('');setTrials([]);setPaths(undefined);setPending(true);
        try {
            const candidates=speeds.trim().split(/[\s,]+/).map(Number);
            if(!speeds.trim()||!Number.isFinite(baseline)||baseline<=0||candidates.length>3||candidates.some(n=>!Number.isFinite(n)||n<=0||n>100000||!/^\d+(?:\.\d+)?$/.test(String(n))))
                throw new Error('양수 속도 후보 1~3개를 입력하세요.');
            const values=[...new Set([baseline,...candidates])];
            if(values.length<2)throw new Error('기준과 다른 속도를 지정하세요.');
            for(const ag of (control?[gauge,gauge==='on'?'off':'on']:[gauge]) as ('on'|'off')[]){
                for(const speed of values){
                    const scenario=generateScenario({...battle,initialGaugeRandom:ag,participants:battle.participants.map(row=>
                        row.id===actor&&speed!==baseline?{...row,stats:{...row.stats,speed:String(speed)}}:row)},catalog);
                    for(const r of runs){
                        if(r.input.mode!=='seed')continue;
                        const input:Request={...structuredClone(r.input),documents:[...r.input.documents.slice(0,-1),scenario]};
                        delete input.evidenceDetail;delete input.witness;
                        const trial:Trial={gauge:ag,speed,policy:r.policy,input};
                        try{trial.result=await run(input);if(!trial.result)trial.error='평가 응답 없음';}
                        catch(error){trial.error=error instanceof Error?error.message:'평가 오류';}
                        setTrials(previous=>[...previous,trial]);
                    }
                }
            }
        }catch(error){setProblem(error instanceof Error?error.message:'속도 비교 오류');}
        finally{setPending(false);}
    }
    async function witnessPair(key:string,base:Trial,trial:Trial,policyId:string,hypothesisId:string,seed:string,kind:'lossToWin'|'winToLoss'){
        if(disabled||pending)return;
        setPending(true);setProblem('');setPaths(undefined);
        try{
            async function one(row:Trial,outcome:'win'|'loss'){
                const response=await run({...row.input,seeds:[seed],budget:{...row.input.budget,maxSeeds:1},witness:{policyId,hypothesisId}});
                if(!response?.evaluation||response.evaluation.engine!==row.result?.evaluation?.engine)throw new Error('동일 엔진의 증인을 찾지 못했습니다.');
                const column=response.evaluation.hypotheses.findIndex(h=>h.id===hypothesisId);
                const w=response.evaluation.policies.find(p=>p.id===policyId)?.results[column]?.witnesses?.[outcome];
                if(!w||w.replay.kind!=='seed'||w.replay.seed!==seed)throw new Error('선택한 Seed의 승패 경로가 재현되지 않았습니다.');
                return w;
            }
            const before=await one(base,kind==='lossToWin'?'loss':'win');
            const after=await one(trial,kind==='lossToWin'?'win':'loss');
            setPaths({key,before,after});
        }catch(error){setProblem(error instanceof Error?error.message:'전환 경로 오류');}
        finally{setPending(false);}
    }
    const reset=()=>{setTrials([]);setPaths(undefined);setProblem('');};
    return <details><summary>선택 상대 · 아군 속도 변화 비교</summary><fieldset disabled={disabled||pending}>
        <p>평가 당시 편성·상대 가설·양측 정책·Seed와 실행 한도를 고정한 가상 스탯 비교입니다. 실제 장비와 초안을 바꾸지 않습니다.</p>
        <label>속도 비교 아군<select value={actor} onChange={e=>{setActor(e.target.value);reset();}}>{allies.map(a=><option key={a.id} value={a.id}>{a.id} · {a.definition}</option>)}</select></label>
        <p>기준 설정 속도 {Number.isFinite(baseline)?baseline:'미확인'} · 초기 AG {gauge.toUpperCase()}</p>
        <label>속도 후보 (최대 3개)<input value={speeds} placeholder="233 235 240" onChange={e=>{setSpeeds(e.target.value);reset();}}/></label>
        <label><input type="checkbox" checked={control} onChange={e=>{setControl(e.target.checked);reset();}}/>초기 AG ON/OFF도 같은 Seed로 대조</label>
        <Button type="button" onClick={()=>void evaluate()}>동일 Seed 속도 비교 실행</Button>
        </fieldset>{pending&&<p>속도 비교 또는 경로 확인 중</p>}{problem&&<p role="alert">{problem}</p>}
        {trials.length>0&&<section aria-label="속도 비교 결과"><p>관측된 Seed의 전환입니다. AG가 원인이라고 단정할 수 없으며 분포, 실제 승률, 최소 속도 또는 단조성을 보장하지 않습니다.</p>
            {trials.map((t,i)=><section key={i} aria-label={'AG '+t.gauge.toUpperCase()+' · 속도 '+t.speed+' · '+t.policy}>
                <h5>AG {t.gauge.toUpperCase()} · 설정 속도 {t.speed}{t.speed===baseline?' (기준)':''} · 상대 {t.policy}</h5>
                {t.error&&<p role="alert">{t.error}</p>}
                {t.result&&<p>조립 불가 {t.result.coverage.unassemblable} · 조립 미탐색 {t.result.coverage.unexplored}</p>}
                {t.result?.evaluation?.policies.flatMap(policy=>policy.results.map((e,index)=>{
                    const hypothesis=t.result!.evaluation!.hypotheses[index].id;
                    const base=trials.find(row=>row.gauge===t.gauge&&row.policy===t.policy&&row.speed===baseline);
                    const baseIndex=base?.result?.evaluation?.hypotheses.findIndex(h=>h.id===hypothesis)??-1;
                    const baseRow=base?.result?.evaluation?.policies.find(p=>p.id===policy.id)?.results[baseIndex];
                    const pairs=baseRow&&pairedTransitions(baseRow.evidence,e.evidence);
                    return <div key={policy.id+':'+hypothesis}><p>아군 {policy.id} · {hypothesis} · <Counts evidence={e.evidence} requested={t.input.seeds.length}/></p>
                        {t.speed!==baseline&&(pairs&&base?<><p>동일 Seed 패→승 {pairs.lossToWin.length} · 승→패 {pairs.winToLoss.length}</p>
                            {(['lossToWin','winToLoss'] as const).map(kind=>{
                                const seed=pairs[kind][0],key=i+':'+policy.id+':'+hypothesis+':'+kind;
                                return seed===undefined?null:<div key={key}><Button type="button" size="compact" disabled={disabled||pending}
                                    onClick={()=>void witnessPair(key,base,t,policy.id,hypothesis,seed,kind)}>{kind==='lossToWin'?'패→승':'승→패'} Seed {seed} 대표 기보 찾기</Button>
                                    {paths?.key===key&&<div><p>기준 첫 행동 {paths.before.actions[0]?.actorId??'없음'} · 후보 첫 행동 {paths.after.actions[0]?.actorId??'없음'}</p>
                                        <Button type="button" size="compact" disabled={disabled||pending} onClick={()=>open(paths.before)}>기준 기보 열기</Button>
                                        <Button type="button" size="compact" disabled={disabled||pending} onClick={()=>open(paths.after)}>후보 기보 열기</Button></div>}
                                </div>;
                            })}</>:<p>같은 조립 가설의 전환을 확인하지 못했습니다.</p>)}
                    </div>;
                }))}
            </section>)}
        </section>}
        <PvpOwnedGearComparison key={actor} context={context} actor={actor} session={session}
            target={trials.length?Math.max(...trials.map(row=>row.speed)):undefined}
            runs={runs} disabled={disabled||pending} account={account} run={run} apply={apply} applied={applied}/>
    </details>;
}
