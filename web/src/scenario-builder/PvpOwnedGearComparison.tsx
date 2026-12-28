import { useMemo, useState } from 'react';
import { Button } from '../shared/ui';
import type { Catalog, ImportRequest, OuterplaneImport, OpponentTeamSpecRequest, OpponentTeamSpecResult } from '../contracts/protocol';
import type { GearSession } from './GearAnalysis';
import { generateScenario, type Draft, type Participant, statFields } from './draft';
import type { LobbyRun } from './pvpRecord';
import { captureTeam, type Lineup } from './scenarioMatrixModel';
import { seedCounts, seedLabels, pairedTransitions } from './pvpSamples';
import { captureAllyCoverage } from './pvpCoverage';
import { AllyModelCoverage, ModelCoverageSummary } from './ModelCoveragePanel';
import { ordinaryGearSlots, ownedGearContext, reassembleOwnedGear } from './pvpOwnedGear';
import { gearOptionDetails, readGearOptionStats } from './gearOptionLabels';
import { moveOwnedGearCandidate, planOwnedGearCandidates } from './ownedGearSelection';

type Request=Extract<OpponentTeamSpecRequest,{mode:'seed'}>;
type Trial={name:string;changes:0|1;actor?:Participant;lineup?:Lineup;runs:LobbyRun[];error?:string;belowTarget?:boolean};
type Props={ context:{battle:Draft;catalog:Catalog}; actor:string; target?:number; session?:GearSession; runs:LobbyRun[];
    account:(request:ImportRequest)=>Promise<OuterplaneImport|undefined>; run:(request:Request)=>Promise<OpponentTeamSpecResult|undefined>;
    apply:(lineup:Lineup)=>void; applied:boolean; disabled:boolean };

export function PvpOwnedGearComparison({context,actor,target,session,runs,account,run,apply,applied,disabled}:Props){
    const {battle,catalog}=context;
    const allies=battle.participants.filter(p=>p.team===battle.teams[0]);
    const participant=allies.find(p=>p.id===actor);
    const [slot,setSlot]=useState('');
    const [goal,setGoal]=useState('');
    const [limit,setLimit]=useState('4');
    const [selection,setSelection]=useState<{session?:GearSession; ids:string[]}>({ids:[]});
    const chosen=selection.session===session ? selection.ids : [];
    const setChosen=(ids:string[])=>setSelection({session,ids});
    const optionStats=useMemo(()=>readGearOptionStats(session?.input),[session]);
    const [pending,setPending]=useState(false);
    const [problem,setProblem]=useState('');
    const [report,setReport]=useState<{session:GearSession;trials:Trial[];untested:string[];outside:number;excluded:number;threshold:number}>();
    let compatible:ReturnType<typeof ownedGearContext>|undefined,reason='';
    try{ if(session)compatible=ownedGearContext(allies,actor,session); }
    catch(e){reason=(e as Error).message;}
    const visible=compatible?.items.filter(row=>!slot||row.slot===slot)??[];
    // No item ID is displayed, exported or stored outside component memory.
    const itemName=(item:typeof visible[number])=>{
        const sequence=session?.result.inventory?.items.indexOf(item)??-1;
        return '장비 '+(sequence+1)+' · '+item.slot+' · 정의 '+item.definitionId+' · +'+(item.enhancement??'?');
    };
    const defaultTarget=target??Number(participant?.stats.speed);
    const threshold=goal.trim()?Number(goal):defaultTarget;
    const max=/^[1-8]$/.test(limit)?Number(limit):0;
    const {selected,candidates,untested}=planOwnedGearCandidates(visible,chosen,max);
    const frozen=report?.session===session ? report:undefined;
    function reset(){setReport(undefined);setProblem('');}
    async function evaluate(){
        if(disabled||pending||!session||!compatible||!max||!Number.isFinite(threshold)||threshold<=0)return;
        setPending(true);reset();
        const trials:Trial[]=[];
        const snapshot=session;
        const evaluated=async(name:string,next:Participant,changes:0|1)=>{
            const candidateBattle={...battle,participants:battle.participants.map(p=>p.id===actor?next:p)};
            const trial:Trial={name,changes,actor:next,runs:[],belowTarget:Number(next.stats.speed)<threshold};
            try{
                trial.lineup=captureTeam(name,battle.teams[0],candidateBattle,catalog);
                // Include frozen scenario inputs; replace only the selected
                // fighter's computed stats/effects, not any opponent assumptions.
                const docs=generateScenario(candidateBattle,catalog);
                for(const row of runs) {
                    if(row.input.mode!=='seed')continue;
                    const input:Request={...structuredClone(row.input),documents:[...row.input.documents.slice(0,-1),docs]};
                    delete input.evidenceDetail;delete input.witness;
                    const attempt:LobbyRun={policy:row.policy,input};
                    try {attempt.result=await run(input);if(!attempt.result)attempt.error='평가 응답 없음';}
                    catch(e){attempt.error='평가 오류';}
                    trial.runs.push(attempt);
                }
            }catch(e){ trial.error=(e as Error).message; }
            return trial;
        };
        try{
            trials.push(await evaluated('기준 장비',compatible.actor,0));
            for(const item of candidates){
                const name=itemName(item);
                try{trials.push(await evaluated(name,await reassembleOwnedGear(compatible,item,snapshot,account),1));}
                catch(e){
                    const message=(e as Error).message;
                    // Do not expose account transport/runtime error strings, which
                    // may contain private IDs. Locally generated validation text is safe.
                    trials.push({name,changes:1,runs:[],error:message.startsWith('장착 가능성')||message.startsWith('재조립한 장비')||message.startsWith('미장착 일반')?message:'장비 검증 또는 조립을 완료하지 못했습니다.'});
                }
            }
            setReport({session:snapshot,trials,untested:untested.map(itemName),outside:compatible.items.length-selected.length,
                excluded:compatible.excluded,threshold});
        }catch(e){setProblem('장비 비교를 완료하지 못했습니다.');}
        finally{setPending(false);}
    }
    return <details aria-label="실제 보유 장비 속도 비교"><summary>실제 보유 장비 한 슬롯 교체 비교</summary>
        <p>가상 속도 비교와 별개입니다. 평가 당시 실제 계정 편성과 동일한 기준에서 한 번에 한 슬롯만 바꾸고, 상대 가설·양측 정책·Seed·초기 AG·평가 한도를 유지합니다. 실제 게임 승률 및 전체 인벤토리의 최적해를 보장하지 않습니다. 서버 실행은 위 계정 전송 동의를 따릅니다.</p>
        {!session?.result.inventory?<p>내 계정에서 인벤토리를 포함해 가져오세요.</p>:!compatible?<p role="status">{reason}</p>:<>
            <fieldset disabled={disabled||pending}>
                <p>대상 {participant?.definition} · 기준 속도 {participant?.stats.speed}</p>
                <label>목표 조립 속도<input type="number" min="1" max="100000" step="any" value={goal} placeholder={String(defaultTarget)}
                    aria-label="실제 장비 목표 속도" onChange={e=>{setGoal(e.target.value);reset();}}/></label>
                <label>일반 슬롯<select aria-label="실제 장비 교체 슬롯" value={slot} onChange={e=>{setSlot(e.target.value);setChosen([]);reset();}}>
                    <option value="">전체 일반 슬롯</option>{ordinaryGearSlots.map(s=><option key={s} value={s}>{s}</option>)}
                </select></label>
                <label>후보 평가 한도 (1~8, 기준 제외)<input type="number" min="1" max="8" aria-label="실제 장비 후보 한도" value={limit}
                    onChange={e=>{setLimit(e.target.value);reset();}}/></label>
                <p>미장착 일반 장비 {compatible.items.length}개 · 표시 {visible.length}개 · 장착 중 또는 일반 슬롯 아님 {compatible.excluded}개 제외</p>
                <Button type="button" size="compact" onClick={()=>{setChosen([...new Set([...chosen,...visible.map(row=>row.itemId)])]);reset();}}>표시 후보 모두 선택</Button>
                <Button type="button" size="compact" variant="outline" onClick={()=>{setChosen([]);reset();}}>선택 해제</Button>
                <div style={{maxHeight:'18rem',overflowY:'auto'}}>{visible.map(item=><label key={item.itemId} style={{display:'block'}}>
                    <input type="checkbox" aria-label={itemName(item)} checked={chosen.includes(item.itemId)} onChange={e=>{
                        setChosen(e.target.checked?[...new Set([...chosen,item.itemId])]:chosen.filter(id=>id!==item.itemId));reset();
                    }}/>{itemName(item)} · {gearOptionDetails(optionStats,item)}</label>)}</div>
                <p>선택 {selected.length}개 · 한도 내 {candidates.length}개 · 기준 0슬롯도 평가 · 목표 미달 후보도 관측</p>
                <section aria-label="실제 장비 평가 순서 미리보기">
                    <p>기준 장비를 먼저 평가한 뒤 선택 순서대로 시도합니다. 한도 밖 장비는 미평가이며 조립 불가와 다릅니다.</p>
                    {!max&&<p>후보 한도 1~8을 확인하세요.</p>}
                    {!!selected.length&&<ol>{selected.map((item,index)=><li key={item.itemId}>
                        {itemName(item)} · {index<candidates.length?'평가 예정':'한도 밖 미평가'}
                        {' '}<Button type="button" size="compact" variant="outline" disabled={index===0}
                            aria-label={itemName(item)+' 순서 앞당기기'} onClick={()=>{setChosen(moveOwnedGearCandidate(selected.map(row=>row.itemId),item.itemId,-1));reset();}}>위로</Button>
                        {' '}<Button type="button" size="compact" variant="outline" disabled={index===selected.length-1}
                            aria-label={itemName(item)+' 순서 뒤로'} onClick={()=>{setChosen(moveOwnedGearCandidate(selected.map(row=>row.itemId),item.itemId,1));reset();}}>아래로</Button>
                    </li>)}</ol>}
                </section>
                <Button type="button" disabled={!max||!Number.isFinite(threshold)||threshold<=0||threshold>100000}
                    onClick={()=>void evaluate()}>실제 보유 장비 동일 Seed 비교 실행</Button>
            </fieldset>
            {pending&&<p>실제 장비 확인·스탯 조립 및 Seed 비교 중</p>}
            {problem&&<p role="alert">{problem}</p>}
            {report&&!frozen&&<p>계정 자료가 변경되었습니다. 다시 평가하세요.</p>}
            {frozen&&<section aria-label="실제 보유 장비 비교 결과">
                <p>목표 속도 {frozen.threshold} · 미평가 {frozen.untested.length}개 (후보 한도) · 선택 범위 밖 {frozen.outside}개 · 장착/슬롯 제외 {frozen.excluded}개</p>
                {!!frozen.untested.length&&<ul aria-label="한도 밖 미평가 장비">{frozen.untested.map(name=><li key={name}>{name}</li>)}</ul>}
                {frozen.trials.map((trial,index)=>{
                    const base=frozen.trials[0];
                    const coverage=trial.actor?captureAllyCoverage(allies.map(a=>a.id===actor?trial.actor!:a),'pvp'):undefined;
                    return <section key={index} aria-label={trial.name}>
                        <h5>{trial.name} · {trial.changes}슬롯 교체</h5>
                        {trial.actor&&<>
                            <p>조립 속도 {trial.actor.stats.speed} · 목표 {trial.belowTarget?'미달':'충족'}</p>
                            <details><summary>전체 조립 스탯·장비 효과</summary>
                                <p>{statFields.filter(([key])=>trial.actor!.stats[key]!==undefined).map(([key,label])=>label+' '+trial.actor!.stats[key]).join(' · ')}</p>
                                {trial.actor.stats.team_talisman&&<p>팀 탈리스만 {trial.actor.stats.team_talisman}</p>}
                                <p>{trial.actor.equipment.map(id=>{const rank=trial.actor!.equipmentRanks?.[id];return id+(rank?' ('+Object.entries(rank).map(([k,v])=>k+' '+v).join(', ')+')':'');}).join(' · ')||'실행 장착 효과 없음'}</p>
                                <p>{trial.actor.imported?.gear.map(gear=>(gear.name??gear.definitionId)+' +'+(gear.enhancement??'?')+' / 돌파 '+(gear.breakthrough??'?')).join(' · ')}</p>
                            </details>
                            <ModelCoverageSummary allies={coverage} runs={trial.runs}/><AllyModelCoverage allies={coverage}/>
                        </>}
                        {trial.error&&<p role="alert">교체 조립 또는 평가 불가 · {trial.error}</p>}
                        {trial.runs.map(row=><div key={row.policy}>
                            <p>상대 {row.policy} · 조립 불가 {row.result?.coverage.unassemblable??'미확인'} · 조립 미탐색 {row.result?.coverage.unexplored??'미확인'}</p>
                            {row.error&&<p role="alert">{row.error}</p>}
                            {row.result?.evaluation?.policies.flatMap(policy=>policy.results.map((e,i)=>{
                                if(row.input.mode!=='seed') return null;
                                const hypothesis=row.result!.evaluation!.hypotheses[i].id, counts=seedCounts(e.evidence,row.input.seeds.length);
                                const baseline=base.runs.find(r=>r.policy===row.policy)?.result?.evaluation;
                                const bi=baseline?.hypotheses.findIndex(h=>h.id===hypothesis)??-1;
                                const b=baseline?.policies.find(p=>p.id===policy.id)?.results[bi];
                                const pairs=b&&baseline?.engine===row.result!.evaluation!.engine?pairedTransitions(b.evidence,e.evidence):undefined;
                                return <p key={policy.id+':'+hypothesis}>아군 {policy.id} · {hypothesis} · {counts?
                                    Object.entries(seedLabels).map(([key,label])=>label+' '+counts.groups[key as keyof typeof seedLabels]).join(' · ')+' · 미실행 '+counts.unrun+' / 요청 '+counts.requested:'표본 정산 확인 불가'}
                                    {!!index&&(pairs?' · 동일 Seed 패→승 '+pairs.lossToWin.length+' · 승→패 '+pairs.winToLoss.length:' · 동일 Seed 전환 확인 불가')}</p>;
                            }))}
                        </div>)}
                        {trial.changes===1&&trial.lineup&&<Button type="button" size="compact" disabled={disabled||pending||applied||!!trial.error}
                            onClick={()=>apply(trial.lineup!)}>이 실제 장비 편성 적용</Button>}
                    </section>;
                })}
            </section>}
        </>}
    </details>;
}
