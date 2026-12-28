import { useId, useMemo, useState, type ReactNode } from 'react';
import { Button } from '../shared/ui';
import { maxDslDocuments, outerplaneImportLimits, type Catalog, type Document, type ImportRequest, type LegalOpponentPolicy,
    type OpponentSidePolicy, type OpponentWitness, type OpponentTeamSpecRequest, type OpponentTeamSpecResult, type OuterplaneImport } from '../contracts/protocol';
import { checkDefinitions, resolveLibrary } from '../content-library/library';
import { mergeDocuments } from '../content-library/manifest';
import { emptyParticipant, generateScenario, modeLibraryRoots, ownedParticipant, type Draft, type Participant } from './draft';
import type { GearSession } from './GearAnalysis';
import { isLobbyStaticTable, lobbyImport, lobbyMaxBytes, lobbyStaticTables, parsePvpLobby, type LobbyTeam } from './pvpLobby';
import { LegalPolicyEditor } from './OpponentAnalysis';
import { integer, parseSeeds } from './partyModel';
import { captureTeam, type Lineup } from './scenarioMatrixModel';
import { eligibleLobbyLineup, replaceLobbyLineup } from './pvpLineupModel';
import { captureComparison, capturePvp, type LobbyRun as Run, type PvpArchive } from './pvpRecord';
import { chooseOpponent, opponentComparison, thresholdSummary, type OpponentChoice, type OpponentComparison } from './pvpDecision';
import { captureAllyCoverage, modelCoverageSummary, type AllyCoverage } from './pvpCoverage';
import { AllyModelCoverage, ModelCoverageSummary, OpponentModelCoverage } from './ModelCoveragePanel';
import { seedCounts, seedExecutionCap, seedLabels } from './pvpSamples';
import { profileInput } from './pvpProfiles';
import { PvpSpeedComparison } from './PvpSpeedComparison';
import { PvpProfileEditor } from './PvpProfileEditor';

type Request = OpponentTeamSpecRequest;
type PolicyChoice = 'first' | 'priority' | 'both';
type Props = { draft:Draft; catalog?:Catalog; busy:boolean; session?:GearSession; accountConsent?:ReactNode;
    account:(request:ImportRequest)=>Promise<OuterplaneImport|undefined>;
    catalogRequest:(documents:Document[])=>Promise<Catalog|undefined>;
    run:(request:Request)=>Promise<OpponentTeamSpecResult|undefined>;
    open:(docs:Document[])=>void; openWitness:(witness:OpponentWitness)=>void; recordEvaluation:(record:PvpArchive)=>void;
    save:(file:string,source:string)=>void; updateDraft:(draft:Draft)=>void };
type Row = { allyCoverage?:AllyCoverage; speedContext?:{battle:Draft;catalog:Catalog}; slot:number; evaluatedAllies?:Participant[]; evaluatedTeam?:string; lineup?:Lineup; lineupIndex?:number; capturedAt?:string; runs:Run[]; error?:string; start?:Document[]; units?:string[]; power?:number; diagnostics?:string[] };
const fraction = (r:{numerator:string;denominator:string}) => Number(r.numerator)/Number(r.denominator);
const percentage = (value: number) => (100 * value).toLocaleString('ko-KR', { maximumFractionDigits: 3 });
const policyName = { first: '첫 합법 행동', priority: '합법 행동 우선순위' };
function policies(choice: PolicyChoice, priority: LegalOpponentPolicy): { id: string; policy: OpponentSidePolicy }[] {
    const first = { id: policyName.first, policy: { firstLegal: true } as const };
    const ranked = { id: policyName.priority, policy: { legalPolicy: priority } };
    return choice === 'first' ? [first] : choice === 'priority' ? [ranked] : [first, ranked];
}

function PolicyControl({ side, choice, change, priority, setPriority, disabled }: {
    side: string; choice: PolicyChoice; change: (choice: PolicyChoice) => void; priority: LegalOpponentPolicy;
    setPriority: (priority: LegalOpponentPolicy) => void; disabled: boolean;
}) {
    return <fieldset aria-label={side + ' 정책 설정'} disabled={disabled}>
        <label>{side} 정책<select aria-label={side + ' 정책'} value={choice} onChange={e => change(e.target.value as PolicyChoice)}>
            <option value="first">{policyName.first}</option>
            <option value="priority">{policyName.priority}</option>
            <option value="both">두 정책 비교</option>
        </select></label>
        {choice !== 'first' && <LegalPolicyEditor value={priority} set={setPriority}/>}
    </fieldset>;
}

type Evaluation = NonNullable<OpponentTeamSpecResult['evaluation']>;
type Evidence = Evaluation['policies'][number]['results'][number];
function victoryInterval(row: Evidence) {
    const rejected = row.evidence.kind === 'exact' ? fraction(row.evidence.policyRejected)+fraction(row.evidence.constraintExcluded) : 0;
    return [fraction(row.success.lower), Math.min(1, fraction(row.success.upper) + rejected)] as const;
}

function StrataResult({row}:{row:Evidence}){
    const evidence=row.evidence;
    if(evidence.kind!=='initial_gauge_analysis')return <span>층화 증거 없음{evidence.kind==='error'?' · '+evidence.message:''}</span>;
    return <div>층화 추정 · {evidence.samples}개 표본 · {evidence.sampleBudgetRemaining}개 표본 예산 잔여 · {evidence.gridPoints}개 격자점 · {evidence.strata.length}개 층
        <p>{Object.entries({win:'승리',loss:'패배',draw:'무승부',unresolved:'미확정',unrun:'미실행',error:'오류'} as const).map(([key,label])=>label+' '+percentage(fraction(evidence.mass[key as keyof typeof evidence.mass]))+'% ('+evidence.mass[key as keyof typeof evidence.mass].numerator+'/'+evidence.mass[key as keyof typeof evidence.mass].denominator+')').join(' · ')}</p>
        <p>민감도 {evidence.sensitivity.length}개 · 미실행 {evidence.unrunSensitivity}개 · 표본 오차가 있는 모델 추정치, Exact 보장 아님</p>
        <details><summary>층별 질량과 표본</summary>{evidence.strata.map((layer,i)=><p key={i}>층 {i+1} · {layer.orders.map(order=>order.join(' → ')).join(' / ')} · 질량 {percentage(fraction(layer.mass))}% ({layer.mass.numerator}/{layer.mass.denominator}) · 표본 {layer.trials.length}개</p>)}</details>
    </div>;
}
function SampleResult({row,requested}:{row:Evidence;requested:number}){
    const sample=seedCounts(row.evidence,requested);
    if(!sample)return <span>Seed 요청 {requested}개 · 표본 정산 확인 불가{row.evidence.kind==='error'?' · 평가 오류 '+row.evidence.message:''}</span>;
    return <span>Seed 표본 {sample.executed}/{sample.requested}개 실행 · {sample.requested}개 요청 기준{' · '}
        {Object.entries(seedLabels).map(([status,label])=>label+' '+sample.groups[status as keyof typeof seedLabels]+'개').join(' · ')}
        {' · '}미실행 {sample.unrun}개 · 전체 확률 아님</span>;
}

export function LobbyResults({ runs, allyCoverage, witness }: { runs: Run[]; allyCoverage?:AllyCoverage; witness?: {
    disabled: boolean; run?: Props['run']; open: Props['openWitness']; remember?:(run:Run,policyId:string,hypothesisId:string,paths:{win:OpponentWitness|null;loss:OpponentWitness|null})=>void;
} }) {
    const [pending,setPending]=useState(false);
    const [trace,setTrace]=useState<{run:Run;policyId:string;hypothesisId:string;paths?:{win:OpponentWitness|null;loss:OpponentWitness|null};problem?:string}>();
    async function findPaths(run:Run,policyId:string,hypothesisId:string){
        if(!witness?.run||witness.disabled||pending)return;
        setPending(true);setTrace(undefined);
        try {
            const reply=await witness.run({...structuredClone(run.input),witness:{policyId,hypothesisId}});
            if(!reply?.evaluation)throw new Error('대표 경로를 불러오지 못했습니다.');
            if(reply.evaluation.engine!==run.result?.evaluation?.engine)throw new Error('평가와 같은 엔진 버전에서 대표 경로를 찾으세요.');
            const column=reply.evaluation.hypotheses.findIndex(h=>h.id===hypothesisId);
            const paths=reply.evaluation.policies.find(p=>p.id===policyId)?.results[column]?.witnesses;
            if(!paths)throw new Error('선택한 정책·가설의 대표 경로를 불러오지 못했습니다.');
            witness.remember?.(run,policyId,hypothesisId,paths);
            setTrace({run,policyId,hypothesisId,paths});
        }catch(error){setTrace({run,policyId,hypothesisId,problem:error instanceof Error?error.message:'대표 경로 오류'});}
        finally{setPending(false);}
    }
    const reference = runs.filter(row=>row.input.mode==='exact').flatMap(row => row.result?.evaluation?.policies[0].results.slice(0,1) ?? [])[0];
    return <><ModelCoverageSummary allies={allyCoverage} runs={runs}/><AllyModelCoverage allies={allyCoverage}/>{runs.map(run => { const { policy, input, result, error }=run; return <section key={policy} aria-label={'상대 정책 · '+policy}>
        <h4>상대 정책 · {policy}</h4>
        {input.mode==='stratified'?<p>층화 · root Seed {input.seed} · 표본 한도 {input.maxSamples} · 민감도 {input.maxSensitivity??0} · 행동 깊이 {input.maxDepth} · 실행별 노드 {input.maxNodes} · 가설 한도 {input.teamSpec.budget} · 조합별 시간 {input.maxMilliseconds??'제한 없음'} ms</p>:<p>행동 깊이 {input.horizon.maxDepth} · 실행별 노드 {input.budget?.maxNodes} · 가설 한도 {input.teamSpec.budget}
            {input.mode==='exact'?<> · Exact · 시도 {input.budget?.maxAttempts} · 확률 분기 {input.budget?.maxSplits}</>
                :<> · Seed 표본 {input.seeds.length}개 요청 · 실행 한도 {input.budget?.maxSeeds??input.seeds.length}개</>}</p>}
        {input.mode==='seed'&&<details><summary>평가 Seed 목록</summary><p className="break-all">{input.seeds.join(', ')}</p></details>}
        {error && <p role="alert">{error}</p>}
        {result && <>
            <p>가설 {result.coverage.total} · 시도 {result.coverage.attempted} · 조립 불가 {result.coverage.unassemblable}
                {' · '}조립 미탐색 {result.coverage.unexplored}</p>
            {result.candidates.map(candidate => {
                const column = result.evaluation?.hypotheses.findIndex(row => row.id === candidate.id) ?? -1;
                return <section key={candidate.id} aria-label={candidate.id}>
                    <h5>{candidate.id} · {candidate.accountProfileId} · {candidate.slotProfiles.map(row => row.profileId).join(' / ')}</h5>
                    <OpponentModelCoverage candidate={column>=0?candidate:undefined}/>
                    {candidate.status === 'unassemblable' ? <p>조립 불가 · {candidate.errors.map(row => row.actorId + ' ' + row.reason).join(' · ')}</p> :
                        <>{result.evaluation?.policies.map(ally => {
                            const row = ally.results[column];
                            if (!row) return null;
                            const [low, high] = victoryInterval(row);
                            const baseline = input.mode==='exact'&&reference && row !== reference ? victoryInterval(reference) : undefined;
                            const evidence = row.evidence;
                            const retained=row.witnesses??(trace?.run===run&&trace.policyId===ally.id&&trace.hypothesisId===candidate.id?trace.paths:undefined);
                            return <div key={ally.id}><div>아군 {ally.id} · {input.mode==='stratified'?<StrataResult row={row}/>:input.mode==='seed'?<SampleResult row={row} requested={input.seeds.length}/>:<>
                                조건부 승률 {percentage(low)}% ~ {percentage(high)}%
                                {baseline && <> · 첫 실행 대비 {percentage(low-baseline[1])} ~ {percentage(high-baseline[0])}%p</>}
                                {evidence.kind === 'exact' && <> · 미탐색 {percentage(fraction(evidence.unexplored))}%
                                    {' · '}미확정 {percentage(fraction(evidence.indeterminate))}%
                                    {' · '}정책 거부 {percentage(fraction(evidence.policyRejected))}% · 오류 {percentage(fraction(evidence.error))}%</>}
                                {evidence.kind === 'error' && <> · 평가 오류 {evidence.message}</>}
                                </>}
                            </div>
                            {witness&&<section aria-label={'아군 '+ally.id+' · '+candidate.id+' 대표 경로'}>
                                {witness.run&&<Button type="button" size="compact" disabled={witness.disabled||pending||evidence.kind==='error'}
                                    onClick={()=>void findPaths(run,ally.id,candidate.id)}>대표 승패 기보 찾기</Button>}
                                {input.mode==='stratified'&&<p>동결 입력 재실행으로 찾은 증인입니다. 시간 예산 사용 시 원 평가와 표본 범위가 다를 수 있습니다.</p>}
                                {trace?.run===run&&trace.policyId===ally.id&&trace.hypothesisId===candidate.id&&trace.problem&&<p role="alert">{trace.problem}</p>}
                                {retained&&(['win','loss'] as const).map(kind=>{
                                    const path=retained[kind],name=kind==='win'?'승리':'패배';
                                    return path?<div key={kind}>{path.replay.kind==='seed'&&'initialGaugeBonuses' in path.replay&&
                                        <p>{name} Seed {path.replay.seed} · 명시 초기 AG 보너스 {Object.entries(path.replay.initialGaugeBonuses).map(([actor,bonus])=>actor+' +'+bonus+'%p').join(' · ')}</p>}
                                        <Button type="button" size="compact" disabled={witness.disabled||pending} onClick={()=>witness.open(path)}>{name} 기보 열기</Button></div>
                                        :<p key={kind}>평가 범위에서 관측된 {name} 경로 없음 (불가능을 의미하지 않음)</p>;
                                })}
                            </section>}
                            </div>;
                        })}
                        <details><summary>성장·계정 가설 근거</summary>
                            {candidate.accountUncertainty.length > 0 && <p>{candidate.accountUncertainty.join(' · ')}</p>}
                            {candidate.slots.map(slot => <p key={slot.actorId}>{slot.actorId} · Lv.{slot.effectiveLevel}
                                {' · '}스킬 {slot.skillLevels.join('/')} · {slot.assumptions.concat(slot.diagnostics,slot.unsupported).join(' · ')}</p>)}
                        </details></>}
                </section>;
            })}
        </>}
    </section>;})}</>;
}

// Present extrema, not pooled counts, across the selected policy/hypothesis cases.
function span(values:number[],format:(value:number)=>string=String){
    const low=Math.min(...values),high=Math.max(...values);
    return low===high?format(low):format(low)+' ~ '+format(high);
}
function ComparisonEvidence({summary,mode}:{summary:OpponentComparison;mode:Request['mode']}){
    if(!summary.range)return <p>비교할 결과 없음</p>;
    if(mode==='exact')return <p>조건부 범위 {percentage(fraction(summary.range.lower))}% ~ {percentage(fraction(summary.range.upper))}%</p>;
    if(mode==='seed'){
        const samples=summary.cases.flatMap(c=>c.seed?[c.seed]:[]);
        if(!samples.length)return <p>Seed 표본 없음</p>;
        return <p>가설·정책별 요청 {span(samples.map(s=>s.requested))}개 기준 · {Object.entries(seedLabels).map(([key,label])=>
            label+' '+span(samples.map(s=>s.groups[key as keyof typeof seedLabels]))+'개').join(' · ')} · 미실행 {span(samples.map(s=>s.unrun))}개</p>;
    }
    const strata=summary.cases.flatMap(c=>c.strata?[c.strata]:[]);
    if(!strata.length)return <p>층화 추정 없음</p>;
    const labels={win:'승리 추정',loss:'패배 추정',draw:'무승부',unresolved:'미확정',unrun:'미실행',error:'오류'} as const;
    return <p>{Object.entries(labels).map(([key,label])=>label+' '+span(strata.map(m=>fraction(m[key as keyof typeof labels])),v=>percentage(v)+'%')).join(' · ')}</p>;
}
function choiceText(choice:OpponentChoice,mode:Request['mode']){
    switch(choice.kind){
        case 'dominant': return '상대 '+choice.slot+' · '+(mode==='exact'?'모델 내 우세':mode==='seed'?'동일 Seed 표본 내 우세 (전체 확률 아님)':'층화 추정상 우세 (Exact 보장 아님)');
        case 'unavailable':return '비교 판단 보류 · 진행 중, 이전 평가 또는 비교 상대 부족';
        case 'incomplete':return '비교 판단 보류 · 조립 불가, 평가 누락 또는 미확정 결과';
        case 'unsupported':return '비교 판단 보류 · 미지원 효과 있음';
        case 'incomparable':return '비교 판단 보류 · 평가 조건이 서로 다름';
        case 'overlap':return '우세 후보 없음 · 가설·정책 범위 교차 또는 동률';
    }
}

export function PvpLobbyAnalysis({draft,catalog,busy,session,accountConsent,account,catalogRequest,run,open,openWitness,recordEvaluation,save,updateDraft}:Props) {
    const [teams,setTeams]=useState<LobbyTeam[]>([]);
    const [uploadedTables,setTables]=useState<Document[]>([]);
    const [side,setSide]=useState('');
    const [mode,setMode]=useState<'exact'|'seed'|'stratified'>('exact');
    const [rootSeed,setRootSeed]=useState('17'),[samples,setSamples]=useState('64'),[sensitivity,setSensitivity]=useState('0'),[milliseconds,setMilliseconds]=useState('');
    const [seedText,setSeedText]=useState(Array.from({length:64},(_,i)=>String(i)).join(' '));
    const [initialGaugeRandom,setInitialGaugeRandom]=useState<'on'|'off'>('on');
    const [opponentGauges,setOpponentGauges]=useState(['','','','']);
    const [skill,setSkill]=useState('');
    const [profiles,setProfiles]=useState('');
    const [profileBudget,setProfileBudget]=useState('4');
    const [allyChoice,setAllyChoice]=useState<PolicyChoice>('first');
    const [rivalChoice,setRivalChoice]=useState<PolicyChoice>('first');
    const [allyPriority,setAllyPriority]=useState<LegalOpponentPolicy>({});
    const [rivalPriority,setRivalPriority]=useState<LegalOpponentPolicy>({});
    const [consent,setConsent]=useState(false);
    const [depth,setDepth]=useState('60');
    const [nodes,setNodes]=useState('3000');
    const [running,setRunning]=useState(false);
    const [error,setError]=useState('');
    const [rows,setRows]=useState<Row[]>([]);
    const [threshold,setThreshold]=useState('50');
    const [singleSnapshot,setSingleSnapshot]=useState<string>();
    const [tablesSnapshot,setTablesSnapshot]=useState<string>();
    const [definitionsSnapshot,setDefinitionsSnapshot]=useState<string>();
    const rowId=useId();
    const definitionsSignature=useMemo(()=>JSON.stringify(catalog?.documents),[catalog?.documents]);
    // Multi-lineup comparisons remain tied to their captured lineups rather
    // than the current draft. A changed or no-longer-valid content catalog
    // makes the previous comparison unsuitable for a new recommendation.
    const staleDefinitions=definitionsSnapshot!==undefined&&definitionsSnapshot!==definitionsSignature;
    const currentSignature=JSON.stringify({ team:side||draft.teams[0]||'blue', participants:draft.participants.filter(p=>p.team===(side||draft.teams[0]||'blue')) });
    const staleSingle=!!singleSnapshot&&singleSnapshot!==currentSignature;
    const [lineups,setLineups]=useState<Lineup[]>([]);
    const [lineupName,setLineupName]=useState('');
    const [applied,setApplied]=useState<{ before:Draft; after:Draft }>();
    const [lineupError,setLineupError]=useState('');
    const currentLineups=lineups.filter(row=>row.team===(side||draft.teams[0]||'blue'));
    const evaluatedLineups=[...new Map(rows.flatMap(row=>row.lineup&&row.lineupIndex!==undefined?[[row.lineupIndex,row.lineup] as const]:[])).entries()]
        .sort(([a],[b])=>a-b);
    const teamId=side||draft.teams[0]||'blue';
    const allies=draft.participants.filter(p=>p.team===teamId);
    const tables=useMemo(()=>uploadedTables.length?uploadedTables:lobbyStaticTables(session?.input.files??[]),[uploadedTables,session?.input.files]);
    const tablesSignature=useMemo(()=>JSON.stringify(tables),[tables]);
    const staleTables=tablesSnapshot!==undefined&&tablesSnapshot!==tablesSignature;
    const comparisonLineups=evaluatedLineups.length?evaluatedLineups.map(([index,lineup])=>({index,name:lineup.name})):[{index:undefined,name:'평가 당시 편성'}];
    const expectedRivals=policies(rivalChoice,rivalPriority).map(r=>r.id);
    const rowLink=(slot:number,index?:number)=>rowId+'-pvp-'+slot+'-'+(index??'single');
    const disabled=busy||running;
    function captureLineup(){
        if(!catalog||disabled||currentLineups.length>=4)return;
        setLineupError('');
        try{
            const name=lineupName.trim()||'편성 '+(currentLineups.length+1);
            if(currentLineups.some(row=>row.name===name))throw new Error('편성마다 다른 이름을 지정하세요.');
            const lineup=structuredClone(captureTeam(name,teamId,draft,catalog));
            eligibleLobbyLineup(lineup.draft.participants.filter(p=>p.team===teamId),session?.result);
            setLineups(prev=>[...prev,lineup]);setLineupName('');setRows([]);
        }catch(error){setLineupError((error as Error).message);}
    }
    function applyLineup(lineup:Lineup){
        if(!catalog||disabled||applied)return;
        setLineupError('');
        try {
            mergeDocuments(catalog.documents,lineup.definitions);
            const after=replaceLobbyLineup(draft,lineup,session?.result);
            setApplied({before:draft,after});updateDraft(after);
        } catch(error){setLineupError((error as Error).message);}
    }
    const canUndo=!!applied&&JSON.stringify(draft)===JSON.stringify(applied.after);
    async function evaluate(compare=false){
        if(disabled||!catalog||(!compare&&!allies.length)||(compare&&currentLineups.length<2)||!teams.length||!consent||!tables.length)return;
        setError('');setRows([]);setSingleSnapshot(compare?undefined:currentSignature);setTablesSnapshot(tablesSignature);setDefinitionsSnapshot(definitionsSignature);setRunning(true);
        try {
            const maxDepth=integer(depth,1,250), maxNodes=integer(nodes,1,5000), budget=integer(profileBudget,1,12);
            const config = profiles.trim() ? profileInput.parse(JSON.parse(profiles)) : {};
            if (!config.slots && !skill) throw new Error('스킬 강화 가정을 선택하거나 네 자리 후보를 입력하세요.');
            const level = Number(skill);
            const slotProfiles = config.slots ?? Array.from({ length: 4 }, () => [
                { id: '스킬 Lv.' + level, skills: { first: level, second: level, ultimate: level } }
            ]);
            const accountProfiles = config.accountProfiles ?? [{ id: '공개 입력만 사용' }];
            const allyPolicies = policies(allyChoice, allyPriority).map(({ id, policy }) => ({ id, ...policy }));
            const rivals = policies(rivalChoice, rivalPriority);
            const seeds=mode==='seed'?parseSeeds(seedText):[];
            const maxSeeds=mode==='seed'?seedExecutionCap(seeds.length,maxNodes,allyPolicies.length,budget):0;
            const strata=mode==='stratified'?{seed:parseSeeds(rootSeed)[0],maxSamples:integer(samples,1,4096),maxSensitivity:integer(sensitivity,0,256),
                maxDepth,maxNodes,...(milliseconds.trim()?{maxMilliseconds:integer(milliseconds,1,60000)}:{})}:undefined;
            if(strata&&(parseSeeds(rootSeed).length!==1||initialGaugeRandom!=='on'))throw new Error('층화 평가에는 초기 AG ON 및 root Seed 하나가 필요합니다.');
            if(strata&&(strata.maxSamples+strata.maxSensitivity)*maxNodes*allyPolicies.length*budget>2_000_000)
                throw new Error('조합 × (표본 + 민감도) × 노드는 2,000,000 이하여야 합니다.');
            const maxAttempts = Math.min(maxNodes, Math.floor(20_000_000 / (maxNodes * allyPolicies.length * budget)));
            if(!compare&&allies.length>4)throw new Error('아군은 네 자리 이하로 잡아주세요.');
            const entries=compare?currentLineups.map((lineup,lineupIndex)=>({
                lineup,lineupIndex,participants:lineup.draft.participants.filter(p=>p.team===teamId),definitions:lineup.definitions
            })):[{lineup:undefined,lineupIndex:undefined,participants:structuredClone(allies),definitions:catalog.documents}];
            const sharedDefinitions=entries.reduce<Document[]>((docs,entry)=>mergeDocuments(docs,entry.definitions),[]);
            const occupied=new Set(entries.flatMap(entry=>entry.participants.map(p=>p.id)));
            let opponentTeam='pvp-lobby-red';while(draft.teams.includes(opponentTeam))opponentTeam+='-x';
            for(const match of teams){
                const answers=entries.map(entry=>({slot:match.slot,power:match.displayedPower??undefined,runs:[],
                    lineup:entry.lineup,lineupIndex:entry.lineupIndex,allyCoverage:captureAllyCoverage(entry.participants,'pvp'),evaluatedAllies:structuredClone(entry.participants),evaluatedTeam:teamId}) as Row);
                try{
                    if(match.problem)throw new Error(match.problem);
                    const normalized=lobbyImport(match,tables);
                    const assembly=await account(normalized);
                    if(!assembly||assembly.characters.length!==4)throw new Error('상대 네 자리의 스탯 조립을 완료하지 못했습니다.');
                    const characters=assembly.characters.slice().sort((a,b)=>a.position-b.position);
                    const participants=characters.map((row,i)=>{
                        const original=match.characters[i];
                        if(row.position!==i+1||row.definitionId!==original.CharID)throw new Error('조립 결과의 자리 매핑이 일치하지 않습니다.');
                        if (!row.contentId) throw new Error('상대 전투 콘텐츠의 정의를 찾지 못했습니다.');
                        let id='pvp-lobby-slot-'+(i+1);while(occupied.has(id))id+='-x';
                        const participant = emptyParticipant(id,row.contentId,opponentTeam);
                        return { ...participant, stats: { ...participant.stats, gauge: opponentGauges[i] } };
                    });
                    const units=participants.map(p=>p.definition);
                    const diagnostics=[...new Set(assembly.characters.flatMap(row=>[
                        ...row.diagnostics.map(d=>d.code),...row.assumptions,...row.unsupported]))];
                    const roots=modeLibraryRoots('pvp',participants.flatMap((p,i)=>[
                        'outerplane/'+p.definition,...(characters[i].sharedEquipment??[]).map(id=>'outerplane/'+id)]));
                    const resolved=await resolveLibrary(roots);
                    const current=await catalogRequest(mergeDocuments(sharedDefinitions,resolved.documents));
                    if(!current)throw new Error('상대 콘텐츠를 불러오지 못했습니다.');
                    checkDefinitions(current,resolved.entries);
                    for(const [i,entry] of entries.entries()){
                        const answer=answers[i],original=entry.participants;
                        answer.units=units;answer.diagnostics=diagnostics;
                        try{
                            if(compare)eligibleLobbyLineup(original,session?.result);
                            const battle:Draft={...draft,mode:'pvp',limit:'250',initialGaugeRandom,teams:[teamId,opponentTeam],
                                participants:[...original,...participants],actions:[]};
                            const scenario=generateScenario(battle,current);
                            answer.speedContext={battle,catalog:current};
                            if(current.documents.length+1>maxDslDocuments)throw new Error('전투 문서 한도를 초과했습니다.');
                            const { files, version } = normalized;
                            for (const rival of rivals) {
                                const base = {op:'evaluate_opponent_team_specs' as const,documents:[...current.documents,scenario],
                                    teamId, policies: allyPolicies, requireBattleEnd:true as const, minSuccess:1,
                                    teamSpec:{...rival.policy, inventory:{files,version}, budget, accountProfiles,
                                        slots:participants.map((p,i)=>({actorId:p.id,position:i+1,profiles:slotProfiles[i]}))}};
                                const legacy={...base,evidenceDetail:'summary' as const,horizon:{maxDepth},goals:[{name:'내 편성 승리',condition:{kind:'victory' as const,teamId}}]};
                                const input:Request=mode==='stratified'?{...base,mode,...strata!}:mode==='seed'?{...legacy,mode,seeds,budget:{maxNodes,maxSeeds}}:
                                    {...legacy,mode,budget:{maxNodes,maxAttempts,maxSplits:256}};
                                const attempt:Run = { policy:rival.id,input };
                                try {
                                    attempt.result = await run(input);
                                    if (!attempt.result) attempt.error = '정책 평가를 완료하지 못했습니다.';
                                } catch (error) { attempt.error = error instanceof Error ? error.message : '정책 평가 오류'; }
                                answer.runs.push(attempt);
                            }
                            const first = answer.runs.flatMap(run => run.result?.candidates ?? []).find(row => row.status !== 'unassemblable');
                            if (first) {
                                try {
                                    const preview = participants.map((p,i) => {
                                        const slot = first.slots.find(slot => slot.actorId === p.id)!;
                                        if (!slot.levels) throw new Error('조립된 스킬 강화가 없습니다.');
                                        const actor = ownedParticipant({ ...characters[i], stats:slot.stats, levels:slot.levels, skillLevels:slot.skillLevels },
                                            assembly.version, opponentTeam, true);
                                        return { ...actor, id:p.id, stats: { ...actor.stats, gauge: p.stats.gauge } };
                                    });
                                    answer.start = [...current.documents, generateScenario({ ...battle, participants:[...original,...preview] },current)];
                                } catch { /* The evaluation remains available if the optional start preview cannot be assembled. */ }
                            }
                        }catch(e){answer.error=e instanceof Error?e.message:'편성 평가 오류';}
                    }
                } catch(e){for(const answer of answers)answer.error=e instanceof Error?e.message:'상대 평가 오류';}
                for (const answer of answers) answer.capturedAt = new Date().toISOString();
                setRows(prev=>[...prev,...answers]);
            }
        }catch(e){setError(e instanceof Error?e.message:'PvP 평가 오류');}
        finally{setRunning(false);}
    }
    return <details className="panel" aria-label="PvP 상대 목록 승률">
        <summary>PvP 상대 목록 JSON · 승률 비교</summary>
        <div className="builder-body">
            <p>내 편성을 준비하고 로비의 pvp_info.json을 가져오세요. 상대는 별도 익명 팀으로 조립되며 내 계정·편성을 변경하지 않습니다.</p>
            {accountConsent}
            <label>로비 JSON <input aria-label="PvP 로비 JSON" type="file" accept=".json,application/json" disabled={disabled}
                onChange={async e=>{const file=e.currentTarget.files?.[0];e.currentTarget.value='';if(!file)return;
                    setRows([]);setTeams([]);setError('');
                    try{setTeams(parsePvpLobby(file.size>lobbyMaxBytes?'':await file.text()));}
                    catch(err){setError(file.size>lobbyMaxBytes?'PvP JSON은 4 MiB까지 지원합니다.':err instanceof Error?err.message:'파일 오류');}}}/></label>
            <label>별도 정적 테이블 (선택) <input aria-label="PvP 정적 테이블" type="file" accept=".json" multiple disabled={disabled}
                onChange={async e=>{const files=Array.from(e.currentTarget.files??[]).filter(f=>isLobbyStaticTable(f.name));e.currentTarget.value='';if(!files.length)return;
                    setRows([]);setError('');
                    try{
                        if(files.length>outerplaneImportLimits.maxFiles-2||files.some(f=>f.size>outerplaneImportLimits.maxFileBytes)||files.reduce((n,f)=>n+f.size,0)>outerplaneImportLimits.maxTotalBytes)
                            throw new Error('정적 테이블 가져오기 한도를 확인하세요.');
                        setTables(lobbyStaticTables(await Promise.all(files.map(async f=>({file:f.name,source:await f.text()})))));
                    }catch(err){setError(err instanceof Error?err.message:'정적 테이블 오류');}}}/></label>
            <p className="muted">{tables.length?'정적 테이블 '+tables.length+'개 사용':'내 계정에서 인벤토리를 함께 불러오거나 정적 테이블을 직접 선택하세요.'}</p>
            <label>초기 행동 게이지 난수<select aria-label="초기 행동 게이지 난수" value={initialGaugeRandom} disabled={disabled}
                onChange={e=>{setInitialGaugeRandom(e.target.value === 'on' ? 'on' : 'off');if(e.target.value==='off'&&mode==='stratified')setMode('seed');setRows([]);}}>
                <option value="on">ON · 0~5%p 균등 격자 (잠정 모델)</option>
                <option value="off">OFF · 설정된 초기 AG 사용</option>
            </select></label>
            <details><summary>상대 초기 AG 설정</summary>
                {opponentGauges.map((gauge, index) => <label key={index}>상대 {index + 1}번 초기 AG (%)
                    <input type="number" min="0" step="any" placeholder="0" value={gauge} disabled={disabled}
                        onChange={e=>{
                            const value = e.target.value;
                            setOpponentGauges(previous => previous.map((entry, slot) => slot === index ? value : entry));
                            setRows([]);
                        }}/>
                </label>)}
            </details>
            <label>아군 진영<select aria-label="PvP 아군 진영" value={teamId} disabled={disabled}
                onChange={e=>{setSide(e.target.value);setRows([]);}}>
                {draft.teams.map(t=><option key={t}>{t}</option>)}</select></label>
            <label>미확인 상대 슬롯 스킬 강화 가정<select aria-label="PvP 상대 스킬 가정" value={skill} disabled={disabled}
                onChange={e=>{setSkill(e.target.value);setRows([]);}}>
                <option value="">선택</option>
                <option value="5">슬롯 S1–S3 Lv.5 가정</option><option value="1">슬롯 S1–S3 Lv.1 가정</option></select></label>
            <PvpProfileEditor value={profiles} change={value=>{setProfiles(value);setRows([]);}} skill={skill} teams={teams} disabled={disabled}/>
            <PolicyControl side="아군" choice={allyChoice} priority={allyPriority} disabled={disabled}
                change={value=>{setAllyChoice(value);setRows([]);}} setPriority={value=>{setAllyPriority(value);setRows([]);}}/>
            <PolicyControl side="상대" choice={rivalChoice} priority={rivalPriority} disabled={disabled}
                change={value=>{setRivalChoice(value);setRows([]);}} setPriority={value=>{setRivalPriority(value);setRows([]);}}/>
            <label>로비 평가 방식<select aria-label="로비 평가 방식" value={mode} disabled={disabled} onChange={e=>{setMode(e.target.value as typeof mode);setRows([]);}}>
                <option value="exact">Exact 조건부 확률</option><option value="seed">Seed 표본 비교</option><option value="stratified" disabled={initialGaugeRandom!=='on'}>초기 AG 층화 추정 (ON)</option>
            </select></label>
            {mode==='exact'&&initialGaugeRandom==='on'&&<p className="muted">초기 AG 난수를 켠 Exact는 시작 조합이 많아 미탐색이 커질 수 있습니다. 동일 Seed 표본 비교도 선택할 수 있습니다.</p>}
            {mode==='seed'&&<><label>로비 Seed 목록<textarea aria-label="로비 Seed 목록" value={seedText} disabled={disabled}
                onChange={e=>{setSeedText(e.target.value);setRows([]);}}/></label>
                <p className="muted">서로 다른 정수 Seed 1~64개를 모든 상대·편성·정책·가설에 그대로 사용합니다. 실행 한도를 넘는 표본은 미실행으로 남습니다.</p></>}
            {mode==='stratified'&&<fieldset disabled={disabled}><legend>층화 예산</legend>
                <label>층화 root Seed<input value={rootSeed} onChange={e=>{setRootSeed(e.target.value);setRows([]);}}/></label>
                <label>층화 표본 한도<input type="number" min="1" max="4096" value={samples} onChange={e=>{setSamples(e.target.value);setRows([]);}}/></label>
                <label>층화 민감도 한도<input type="number" min="0" max="256" value={sensitivity} onChange={e=>{setSensitivity(e.target.value);setRows([]);}}/></label>
                <label>층화 조합별 시간 한도 (ms)<input type="number" min="1" max="60000" placeholder="제한 없음" value={milliseconds} onChange={e=>{setMilliseconds(e.target.value);setRows([]);}}/></label>
                <p>조합 × (표본 + 민감도) × 노드 ≤ 2,000,000. 각 상대 정책 실행의 조합 상한으로 검사합니다.</p>
            </fieldset>}
            <p className="muted">로비에 없는 성장·계정 보정은 선택한 가설만 적용합니다. {mode==='exact'?'승률 범위는 제공된 가설과 행동 정책을 적용한 Exact 모델의 결과입니다.':mode==='stratified'?'층화 결과는 표본 기반 추정치이며 실제 확률·공격 기준을 보장하지 않습니다.':'Seed 결과는 지정한 표본의 비교이며 전체 확률이나 실게임 승률이 아닙니다. 패배 표본은 승리 목표의 확정 실패를 뜻합니다.'}</p>
            <label className="model-check"><input type="checkbox" checked={consent} disabled={disabled}
                onChange={e=>{setConsent(e.target.checked);setRows([]);}}/>{mode==='exact'?'부분 조립 및 위 정책 가정으로 조건부 승률 계산':mode==='stratified'?'부분 조립 및 위 정책 가정으로 층화 평가':'부분 조립 및 위 정책 가정으로 Seed 표본 평가'}</label>
            <label>최대 행동 깊이<input aria-label="PvP 최대 행동 깊이" type="number" min="1" max="250" value={depth} disabled={disabled} onChange={e=>{setDepth(e.target.value);setRows([]);}}/></label>
            <label>탐색 노드 한도<input aria-label="PvP 탐색 노드 한도" type="number" min="1" max="5000" value={nodes} disabled={disabled} onChange={e=>{setNodes(e.target.value);setRows([]);}}/></label>
            <label>상대 정책별 가설 한도<input type="number" min="1" max="12" value={profileBudget} disabled={disabled}
                onChange={e=>{setProfileBudget(e.target.value);setRows([]);}}/></label>
            {teams.length>0&&<ul>{teams.map(t=><li key={t.slot}>상대 {t.slot} · {t.problem??('4자리, 장비 '+t.items.length+'개')}</li>)}</ul>}
            <fieldset disabled={disabled}>
                <legend>동일 로비의 아군 편성 대안</legend>
                <p className="muted">빌더에서 준비한 편성을 하나씩 담으세요. 첫 후보가 기준입니다. 각 편성은 같은 상대·정책·가설·탐색 한도로 독립 평가합니다.</p>
                <label>로비 편성 이름 <input value={lineupName} maxLength={60} onChange={e=>setLineupName(e.target.value)}/></label>
                <Button type="button" size="compact" disabled={!catalog||!allies.length||currentLineups.length>=4}
                    onClick={captureLineup}>현재 로비 편성 담기</Button>
                <ol>{currentLineups.map((row,i)=><li key={row.name}>{i===0?'기준 · ':''}{row.name}{' '}
                    <Button type="button" size="compact" variant="ghost" aria-label={row.name+' 로비 편성 제거'}
                        onClick={()=>{setLineups(prev=>prev.filter(value=>value!==row));setRows([]);}}>제거</Button>
                </li>)}</ol>
                {applied&&<Button type="button" size="compact" variant="outline" disabled={!canUndo}
                    onClick={()=>{updateDraft(applied.before);setApplied(undefined);}}>로비 편성 원복</Button>}
                {applied&&!canUndo&&<><p>초안이 변경되어 원복으로 덮어쓰지 않습니다.</p>
                    <Button type="button" size="compact" variant="ghost" onClick={()=>setApplied(undefined)}>이전 원복 지점 버리기</Button></>}
                <Button type="button" size="compact" disabled={!teams.length||!catalog||currentLineups.length<2||!tables.length||!consent}
                    onClick={()=>void evaluate(true)}>같은 로비 편성 비교</Button>
                {lineupError&&<p role="alert">{lineupError}</p>}
            </fieldset>
            <Button type="button" disabled={disabled||!teams.length||!catalog||!allies.length||!tables.length||!consent}
                onClick={()=>void evaluate()}>{running?'평가 중':mode==='exact'?'상대 목록 승률 평가':mode==='stratified'?'상대 목록 층화 평가':'상대 목록 Seed 표본 평가'}</Button>
            {error&&<p role="alert">{error}</p>}
            {rows.length>0&&<section aria-label={mode==='exact'?'PvP 조건부 승률 결과':mode==='stratified'?'PvP 층화 추정 결과':'PvP Seed 표본 결과'}>
                <p>{mode==='exact'?'가설 간 차이는 각 상대의 첫 조립 성공 실행과 비교합니다. 확률 상한에는 미확정 경로, 정책 거부 및 미탐색 질량이 포함됩니다.':mode==='stratified'?'층별 질량과 표본으로 추정한 결과입니다. 조립 누락 및 미실행은 패배가 아니며 공격 기준을 보장하지 않습니다.':'동일 Seed 집합의 표본 결과입니다. 미확정·미실행·정책 거부·오류는 패배가 아니며, Exact 확률 판정을 하지 않습니다.'}</p>
                {staleSingle&&<p role="alert">평가 당시 아군과 현재 편성이 다릅니다. 아래는 이전 편성의 결과입니다. 현재 편성으로 다시 평가하세요.</p>}
                {staleTables&&<p role="alert">평가 당시 정적 테이블과 현재 자료가 다릅니다. 다시 평가하세요.</p>}
                {staleDefinitions&&<p role="alert">평가 당시 전투 콘텐츠와 현재 검증 콘텐츠가 다릅니다. 다시 평가하세요.</p>}
                {rows.some(row=>row.lineup)&&<p>동일 로비 편성 비교 · 기준과 대안을 각각 표시합니다. 평가 불가나 미탐색을 패배로 해석하지 않습니다.</p>}
                {rows.some(row=>row.lineup)&&rows.length===evaluatedLineups.length*teams.length&&!running&&
                    <Button type="button" size="compact" variant="outline" disabled={disabled} onClick={()=>{
                        try{
                            recordEvaluation(captureComparison(evaluatedLineups.map(([,l])=>l.name),teams.map(t=>t.slot),rows.map(row=>({
                                lineupIndex:row.lineupIndex!,slot:row.slot,error:row.error,
                                record:row.runs.length&&row.units?capturePvp(row.slot,row.units,row.runs,row.capturedAt!,row.allyCoverage):undefined
                            })),new Date().toISOString()));
                        }catch(error){setError(error instanceof Error?error.message:'비교 보관 준비 오류');}
                    }}>전체 비교 작업공간에 보관</Button>}
                <section aria-label="공격 기준 비교">
                    <h3>상대 선택 요약</h3>
                    {mode!=='exact'?<p>표본·추정 결과는 Exact 공격 기준을 적용하지 않습니다.</p>:<label>최소 조건부 승률 (%)<input type="number" min="0" max="100" step="1" value={threshold} onChange={e=>setThreshold(e.target.value)}/></label>}
                    {mode!=='exact'||(threshold.trim()&&Number.isInteger(Number(threshold))&&Number(threshold)>=0&&Number(threshold)<=100)
                        ? <><p>각 가설·정책의 범위를 비교합니다. 요약의 최소~최대는 평균이나 전체 승률이 아닙니다. 모든 상대·가설·정책을 비교할 수 있고 한 후보의 최저 하한이 나머지 최고 상한을 넘을 때만 우세로 표시합니다. 미지원 효과와 모델 미확인은 별도이며 실제 공격·리롤 권고가 아닙니다.</p>
                        <div style={{overflowX:'auto'}}><table className="run-compare-table" style={{minWidth:150+200*teams.length}}><thead><tr><th>아군 편성</th>{teams.map(t=><th key={t.slot}>상대 {t.slot}</th>)}</tr></thead>
                            <tbody>{comparisonLineups.map(({index,name})=>{
                                const cells=teams.map(t=>{
                                    const row=rows.find(r=>r.slot===t.slot&&r.lineupIndex===index);
                                    const summary=opponentComparison(row?.runs??[],mode,expectedRivals,seedCounts);
                                    const coverage=modelCoverageSummary(row?.allyCoverage,row?.runs??[]);
                                    return {slot:t.slot,row,summary,unsupported:coverage.allyUnsupported>0||coverage.opponentUnsupported>0,error:row?.error};
                                });
                                const choice=chooseOpponent(cells,running||staleSingle||staleTables||staleDefinitions||!!error);
                                return <tr key={index??'single'}><th>{name}<p>{choiceText(choice,mode)}</p></th>{cells.map(({slot,row,summary})=>{
                                    const score=thresholdSummary(row?.runs??[],Number(threshold));
                                    return <td key={slot} aria-label={name+' 상대 '+slot}>
                                        {mode==='exact'?(score.decision==='met'?'기준 충족':score.decision==='not_met'?'기준 미충족':'불확정'):
                                            row?.runs.length?(mode==='seed'?'Seed 표본 비교 · Exact 판정 없음':'층화 추정 · Exact 판정 없음'):'표본 없음'}
                                        <ComparisonEvidence summary={summary} mode={mode}/>
                                        <small>가설/정책 평가 {summary.evaluated}/{summary.expected||'미확인'} · 누락 {summary.missing} · 불완전 {summary.incomplete}
                                            {row?.error?' · 조립 불가':!row?' · 평가 대기':''}{summary.failed?' · 평가 오류':''} · 조립 불가 가설 {summary.unassemblable} · 조립 미탐색 {summary.unexplored}</small>
                                        <ModelCoverageSummary allies={row?.allyCoverage} runs={row?.runs??[]}/>
                                        {row&&<a href={'#'+rowLink(slot,index)}>상세 결과·기보 보기</a>}
                                        {row?.runs.length?<details><summary>정책·가설별 범위</summary>{row.runs.map(run=><div key={run.policy}>
                                            <p>상대 {run.policy} · 조립 불가 {run.result?.coverage.unassemblable??'미확인'} · 미탐색 {run.result?.coverage.unexplored??'미확인'}{run.error?' · '+run.error:''}</p>
                                            {run.result?.evaluation?.policies.flatMap(policy=>policy.results.map((evidence,i)=>{
                                                const [low,high]=victoryInterval(evidence);
                                                const candidate=run.result?.candidates.find(c=>c.id===run.result?.evaluation?.hypotheses[i]?.id);
                                                return <div key={policy.id+':'+i}>아군 {policy.id} · {run.result?.evaluation?.hypotheses[i]?.id} · {run.input.mode==='seed'
                                                    ?<SampleResult row={evidence} requested={run.input.seeds.length}/>:run.input.mode==='stratified'?<StrataResult row={evidence}/>:<>{percentage(low)}% ~ {percentage(high)}%</>}<OpponentModelCoverage candidate={candidate}/></div>;
                                            }))}
                                        </div>)}</details>:null}
                                    </td>;
                                })}</tr>;
                            })}</tbody>
                        </table></div></> : <p>0~100 정수 기준을 지정하세요.</p>}
                </section>
                {rows.map(row=><section id={rowLink(row.slot,row.lineupIndex)} key={row.slot+':'+(row.lineupIndex??'single')} aria-label={'상대 '+row.slot+(row.lineup?' · '+row.lineup.name:'')}>
                    <h3>상대 {row.slot}{row.lineup&&' · '+(row.lineupIndex===0?'기준: ':'대안: ')+row.lineup.name}</h3>
                    {!row.lineup&&staleSingle&&<p>이전 편성의 평가 (현재 편성과 다름)</p>}
                    {row.evaluatedAllies&&<details><summary>평가한 아군과 장비 · {row.evaluatedTeam}</summary>
                        {row.evaluatedAllies.map(p=><p key={p.id}>
                            {p.definition} · {Object.entries(p.stats).map(([k,v])=>k+': '+v).join(', ')} · {p.imported?.gear.length?p.imported.gear.map(g=>(g.name??g.definitionId)+(g.enhancement!==null?' +'+g.enhancement:'')).join(', '):
                                p.equipment.map(id=>id+(p.equipmentRanks?.[id]?.enhancement!==undefined?' +'+p.equipmentRanks[id].enhancement:'')).join(', ')||'장착 효과 없음'}
                        </p>)}
                    </details>}
                    {row.lineup&&<>{!!row.runs.length&&<Button type="button" size="compact" variant="outline" disabled={disabled||!catalog||!!applied}
                        onClick={()=>applyLineup(row.lineup!)}>이 로비 편성 적용</Button>}</>}
                    {row.units&&<p>{row.units.join(' · ')}</p>}
                    {row.power!==undefined&&<p>표시 전투력 {row.power.toLocaleString('ko-KR')} (참고)</p>}
                    {row.error&&<p role="alert">조립 불가 · {row.error}</p>}
                    <LobbyResults runs={row.runs} allyCoverage={row.allyCoverage} witness={{disabled,run,open:openWitness,remember:(attempt,policyId,hypothesisId,paths)=>{
                        if(attempt.input.mode!=='stratified'||!attempt.result?.evaluation)return;
                        const result=structuredClone(attempt.result),evaluation=result.evaluation!;
                        const column=evaluation.hypotheses.findIndex(h=>h.id===hypothesisId);
                        const evidence=evaluation.policies.find(p=>p.id===policyId)?.results[column];
                        if(evidence){evidence.witnesses=paths;setRows(previous=>previous.map(entry=>entry.runs.includes(attempt)?
                            {...entry,runs:entry.runs.map(r=>r===attempt?{...r,result}:r)}:entry));}
                    }}}/>
                    {row.speedContext&&row.runs.some(r=>r.input.mode==='seed')&&<PvpSpeedComparison key={row.capturedAt} context={row.speedContext} runs={row.runs} disabled={disabled} run={run} open={openWitness} session={session} account={account} apply={applyLineup} applied={!!applied||!catalog}/>}
                    {!!row.diagnostics?.length&&<details><summary>조립 제약</summary>{row.diagnostics.map(d=><p key={d}>{d}</p>)}</details>}
                    {row.start&&<Button size="compact" type="button" variant="outline" disabled={disabled}
                        onClick={()=>open(row.start!)}>첫 조립 후보 시작 상태 열기</Button>}
                    {!row.lineup && !!row.runs.length && row.units && <Button size="compact" type="button" variant="outline" disabled={disabled}
                        onClick={() => {
                            try { recordEvaluation(capturePvp(row.slot, row.units!, row.runs, row.capturedAt!,row.allyCoverage)); }
                            catch (err) { setError(err instanceof Error ? err.message : '저장할 평가를 준비하지 못했습니다.'); }
                        }}>작업공간에 보관</Button>}
                    <Button size="compact" type="button" variant="ghost" disabled={disabled}
                        onClick={()=>save('pvp-lobby-'+row.slot+(row.lineupIndex===undefined?'':'-lineup-'+(row.lineupIndex+1))+'-analysis.json',JSON.stringify({
                            slot:row.slot, allyCoverage:row.allyCoverage, lineup:row.lineupIndex===undefined?undefined:row.lineupIndex+1, error:row.error, runs:row.runs.map(({input,...data})=>{
                                const { inventory, ...teamSpec }=input.teamSpec;
                                return {...data, input:{...input,teamSpec:{...teamSpec,inventory:{version:inventory.version}}}};
                            })},null,2))}>분석 내보내기</Button>
                </section>)}
            </section>}
        </div>
    </details>;
}
