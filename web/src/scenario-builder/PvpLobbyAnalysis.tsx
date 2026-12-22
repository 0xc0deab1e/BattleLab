import { useState, type ReactNode } from 'react';
import { z } from 'zod';
import { Button } from '../shared/ui';
import { maxDslDocuments, outerplaneImportLimits, type Catalog, type Document, type ImportRequest, type LegalOpponentPolicy,
    type OpponentSidePolicy, type OpponentTeamSpecRequest, type OpponentTeamSpecResult, type OuterplaneImport } from '../contracts/protocol';
import { checkDefinitions, resolveLibrary } from '../content-library/library';
import { mergeDocuments } from '../content-library/manifest';
import { emptyParticipant, generateScenario, modeLibraryRoots, ownedParticipant, type Draft } from './draft';
import type { GearSession } from './GearAnalysis';
import { isLobbyStaticTable, lobbyImport, lobbyMaxBytes, lobbyStaticTables, parsePvpLobby, type LobbyTeam } from './pvpLobby';
import { LegalPolicyEditor } from './OpponentAnalysis';
import { integer } from './partyModel';
import { capturePvp, type LobbyRun as Run, type PvpRecord } from './pvpRecord';

type Request = Extract<OpponentTeamSpecRequest, { mode: 'exact' }>;
type PolicyChoice = 'first' | 'priority' | 'both';
type Props = { draft:Draft; catalog?:Catalog; busy:boolean; session?:GearSession; accountConsent?:ReactNode;
    account:(request:ImportRequest)=>Promise<OuterplaneImport|undefined>;
    catalogRequest:(documents:Document[])=>Promise<Catalog|undefined>;
    run:(request:Request)=>Promise<OpponentTeamSpecResult|undefined>;
    open:(docs:Document[])=>void; recordEvaluation:(record:PvpRecord)=>void; save:(file:string,source:string)=>void };
type Row = { slot:number; capturedAt?:string; runs:Run[]; error?:string; start?:Document[]; units?:string[]; power?:number; diagnostics?:string[] };
const fraction = (r:{numerator:string;denominator:string}) => Number(r.numerator)/Number(r.denominator);
const percentage = (value: number) => (100 * value).toLocaleString('ko-KR', { maximumFractionDigits: 3 });
const skillLevel = z.int().min(1).max(5);
const slotProfile = z.strictObject({
    id: z.string().trim().min(1).max(64), effectiveLevel: z.int().min(1).max(120).optional(),
    transcendence: z.int().min(0).max(100).optional(),
    skills: z.strictObject({ first: skillLevel.optional(), second: skillLevel.optional(), ultimate: skillLevel.optional() }).optional()
});
const profileInput = z.strictObject({
    slots: z.array(z.array(slotProfile).min(1).max(12)).length(4).optional(),
    accountProfiles: z.array(z.strictObject({
        id: z.string().trim().min(1).max(64), archiveLevel: z.int().min(0).max(10000).optional(),
        gifts: z.record(z.string().regex(/^[1-9]\d*$/), z.int().min(1).max(100)).optional()
    })).min(1).max(12).optional()
});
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
    const rejected = row.evidence.kind === 'exact' ? fraction(row.evidence.policyRejected) : 0;
    return [fraction(row.success.lower), Math.min(1, fraction(row.success.upper) + rejected)] as const;
}

export function LobbyResults({ runs }: { runs: Run[] }) {
    const reference = runs.flatMap(row => row.result?.evaluation?.policies[0].results.slice(0,1) ?? [])[0];
    return <>{runs.map(({ policy, input, result, error }) => <section key={policy} aria-label={'상대 정책 · '+policy}>
        <h4>상대 정책 · {policy}</h4>
        <p>행동 깊이 {input.horizon.maxDepth} · 실행별 노드 {input.budget?.maxNodes} · 시도 {input.budget?.maxAttempts}
            {' · '}확률 분기 {input.budget?.maxSplits} · 가설 한도 {input.teamSpec.budget}</p>
        {error && <p role="alert">{error}</p>}
        {result && <>
            <p>가설 {result.coverage.total} · 시도 {result.coverage.attempted} · 조립 불가 {result.coverage.unassemblable}
                {' · '}조립 미탐색 {result.coverage.unexplored}</p>
            {result.candidates.map(candidate => {
                const column = result.evaluation?.hypotheses.findIndex(row => row.id === candidate.id) ?? -1;
                return <section key={candidate.id} aria-label={candidate.id}>
                    <h5>{candidate.id} · {candidate.accountProfileId} · {candidate.slotProfiles.map(row => row.profileId).join(' / ')}</h5>
                    {candidate.status === 'unassemblable' ? <p>조립 불가 · {candidate.errors.map(row => row.actorId + ' ' + row.reason).join(' · ')}</p> :
                        <>{result.evaluation?.policies.map(ally => {
                            const row = ally.results[column];
                            if (!row) return null;
                            const [low, high] = victoryInterval(row);
                            const baseline = reference && row !== reference ? victoryInterval(reference) : undefined;
                            const evidence = row.evidence;
                            return <p key={ally.id}>아군 {ally.id} · 조건부 승률 {percentage(low)}% ~ {percentage(high)}%
                                {baseline && <> · 첫 실행 대비 {percentage(low-baseline[1])} ~ {percentage(high-baseline[0])}%p</>}
                                {evidence.kind === 'exact' && <> · 미탐색 {percentage(fraction(evidence.unexplored))}%
                                    {' · '}미확정 {percentage(fraction(evidence.indeterminate))}%
                                    {' · '}정책 거부 {percentage(fraction(evidence.policyRejected))}% · 오류 {percentage(fraction(evidence.error))}%</>}
                                {evidence.kind === 'error' && <> · 평가 오류 {evidence.message}</>}
                            </p>;
                        })}
                        <details><summary>성장·계정 가설 근거</summary>
                            {candidate.accountUncertainty.length > 0 && <p>{candidate.accountUncertainty.join(' · ')}</p>}
                            {candidate.slots.map(slot => <p key={slot.actorId}>{slot.actorId} · Lv.{slot.effectiveLevel}
                                {' · '}스킬 {slot.skillLevels.join('/')} · {slot.assumptions.concat(slot.diagnostics,slot.unsupported).join(' · ')}</p>)}
                        </details></>}
                </section>;
            })}
        </>}
    </section>)}</>;
}

export function PvpLobbyAnalysis({draft,catalog,busy,session,accountConsent,account,catalogRequest,run,open,recordEvaluation,save}:Props) {
    const [teams,setTeams]=useState<LobbyTeam[]>([]);
    const [uploadedTables,setTables]=useState<Document[]>([]);
    const [side,setSide]=useState('');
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
    const teamId=side||draft.teams[0]||'blue';
    const allies=draft.participants.filter(p=>p.team===teamId);
    const tables=uploadedTables.length?uploadedTables:lobbyStaticTables(session?.input.files??[]);
    const disabled=busy||running;
    async function evaluate(){
        if(disabled||!catalog||!allies.length||!teams.length||!consent||!tables.length)return;
        setError('');setRows([]);setRunning(true);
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
            const maxAttempts = Math.min(maxNodes, Math.floor(20_000_000 / (maxNodes * allyPolicies.length * budget)));
            if(allies.length>4)throw new Error('아군은 네 자리 이하로 잡아주세요.');
            const original=structuredClone(allies);
            let opponentTeam='pvp-lobby-red';while(draft.teams.includes(opponentTeam))opponentTeam+='-x';
            for(const match of teams){
                const answer:Row={slot:match.slot,power:match.displayedPower??undefined,runs:[]};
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
                        let id='pvp-lobby-slot-'+(i+1);while(allies.some(a=>a.id===id))id+='-x';
                        return emptyParticipant(id,row.contentId,opponentTeam);
                    });
                    answer.units=participants.map(p=>p.definition);
                    answer.diagnostics=[...new Set(assembly.characters.flatMap(row=>[
                        ...row.diagnostics.map(d=>d.code),...row.assumptions,...row.unsupported]))];
                    const roots=modeLibraryRoots('pvp',participants.flatMap((p,i)=>[
                        'outerplane/'+p.definition,...(characters[i].sharedEquipment??[]).map(id=>'outerplane/'+id)]));
                    const resolved=await resolveLibrary(roots);
                    const documents=mergeDocuments(catalog.documents,resolved.documents);
                    const current=await catalogRequest(documents);
                    if(!current)throw new Error('상대 콘텐츠를 불러오지 못했습니다.');
                    checkDefinitions(current,resolved.entries);
                    const battle:Draft={...draft,mode:'pvp',limit:'250',teams:[teamId,opponentTeam],
                        participants:[...original,...participants],actions:[]};
                    const scenario=generateScenario(battle,current);
                    if(current.documents.length+1>maxDslDocuments)throw new Error('전투 문서 한도를 초과했습니다.');
                    const { files, version } = normalized;
                    for (const rival of rivals) {
                        const input:Request={op:'evaluate_opponent_team_specs',mode:'exact',documents:[...current.documents,scenario],
                            teamId, policies: allyPolicies, requireBattleEnd:true, minSuccess:1, evidenceDetail:'summary',
                            horizon:{maxDepth},budget:{maxNodes,maxAttempts,maxSplits:256},
                            goals:[{name:'내 편성 승리',condition:{kind:'victory',teamId}}],
                            teamSpec:{...rival.policy, inventory:{files,version}, budget, accountProfiles,
                                slots:participants.map((p,i)=>({actorId:p.id,position:i+1,profiles:slotProfiles[i]}))}};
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
                                return { ...actor, id:p.id };
                            });
                            answer.start = [...current.documents, generateScenario({ ...battle, participants:[...original,...preview] },current)];
                        } catch { /* The evaluation remains available if the optional start preview cannot be assembled. */ }
                    }
                } catch(e){answer.error=e instanceof Error?e.message:'상대 평가 오류';}
                answer.capturedAt = new Date().toISOString();
                setRows(prev=>[...prev,answer]);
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
            <label>아군 진영<select aria-label="PvP 아군 진영" value={teamId} disabled={disabled}
                onChange={e=>{setSide(e.target.value);setRows([]);}}>
                {draft.teams.map(t=><option key={t}>{t}</option>)}</select></label>
            <label>미확인 상대 슬롯 스킬 강화 가정<select aria-label="PvP 상대 스킬 가정" value={skill} disabled={disabled}
                onChange={e=>{setSkill(e.target.value);setRows([]);}}>
                <option value="">선택</option>
                <option value="5">슬롯 S1–S3 Lv.5 가정</option><option value="1">슬롯 S1–S3 Lv.1 가정</option></select></label>
            <details><summary>자리별 성장·계정 후보</summary>
                <p>JSON의 slots에 자리 순서대로 후보 배열 네 개를 입력하세요. accountProfiles의 각 후보는 네 자리에 함께 적용됩니다.</p>
                <label>가설 후보 JSON<textarea value={profiles} disabled={disabled} onChange={e=>{setProfiles(e.target.value);setRows([]);}}
                    placeholder={'{"accountProfiles":[{"id":"도감 1","archiveLevel":1}]}'}/></label>
            </details>
            <PolicyControl side="아군" choice={allyChoice} priority={allyPriority} disabled={disabled}
                change={value=>{setAllyChoice(value);setRows([]);}} setPriority={value=>{setAllyPriority(value);setRows([]);}}/>
            <PolicyControl side="상대" choice={rivalChoice} priority={rivalPriority} disabled={disabled}
                change={value=>{setRivalChoice(value);setRows([]);}} setPriority={value=>{setRivalPriority(value);setRows([]);}}/>
            <p className="muted">로비에 없는 성장·계정 보정은 선택한 가설만 적용합니다. 승률 범위는 제공된 가설과 행동 정책을 적용한 Exact 전투 모델의 결과입니다.</p>
            <label className="model-check"><input type="checkbox" checked={consent} disabled={disabled}
                onChange={e=>{setConsent(e.target.checked);setRows([]);}}/>부분 조립 및 위 정책 가정으로 조건부 승률 계산</label>
            <label>최대 행동 깊이<input aria-label="PvP 최대 행동 깊이" type="number" min="1" max="250" value={depth} disabled={disabled} onChange={e=>{setDepth(e.target.value);setRows([]);}}/></label>
            <label>탐색 노드 한도<input aria-label="PvP 탐색 노드 한도" type="number" min="1" max="5000" value={nodes} disabled={disabled} onChange={e=>{setNodes(e.target.value);setRows([]);}}/></label>
            <label>상대 정책별 가설 한도<input type="number" min="1" max="12" value={profileBudget} disabled={disabled}
                onChange={e=>{setProfileBudget(e.target.value);setRows([]);}}/></label>
            {teams.length>0&&<ul>{teams.map(t=><li key={t.slot}>상대 {t.slot} · {t.problem??('4자리, 장비 '+t.items.length+'개')}</li>)}</ul>}
            <Button type="button" disabled={disabled||!teams.length||!catalog||!allies.length||!tables.length||!consent}
                onClick={()=>void evaluate()}>{running?'승률 평가 중':'상대 목록 승률 평가'}</Button>
            {error&&<p role="alert">{error}</p>}
            {rows.length>0&&<section aria-label="PvP 조건부 승률 결과">
                <p>가설 간 차이는 각 상대의 첫 조립 성공 실행과 비교합니다. 확률 상한에는 미확정 경로, 정책 거부 및 미탐색 질량이 포함됩니다.</p>
                {rows.map(row=><section key={row.slot} aria-label={'상대 '+row.slot}>
                    <h3>상대 {row.slot}</h3>
                    {row.units&&<p>{row.units.join(' · ')}</p>}
                    {row.power!==undefined&&<p>표시 전투력 {row.power.toLocaleString('ko-KR')} (참고)</p>}
                    {row.error&&<p role="alert">조립 불가 · {row.error}</p>}
                    <LobbyResults runs={row.runs}/>
                    {!!row.diagnostics?.length&&<details><summary>조립 제약</summary>{row.diagnostics.map(d=><p key={d}>{d}</p>)}</details>}
                    {row.start&&<Button size="compact" type="button" variant="outline" disabled={disabled}
                        onClick={()=>open(row.start!)}>첫 조립 후보 시작 상태 열기</Button>}
                    {!!row.runs.length && row.units && <Button size="compact" type="button" variant="outline" disabled={disabled}
                        onClick={() => {
                            try { recordEvaluation(capturePvp(row.slot, row.units!, row.runs, row.capturedAt!)); }
                            catch (err) { setError(err instanceof Error ? err.message : '저장할 평가를 준비하지 못했습니다.'); }
                        }}>작업공간에 보관</Button>}
                    <Button size="compact" type="button" variant="ghost" disabled={disabled}
                        onClick={()=>save('pvp-lobby-'+row.slot+'-analysis.json',JSON.stringify({
                            slot:row.slot, error:row.error, runs:row.runs.map(({input,...data})=>{
                                const { inventory, ...teamSpec }=input.teamSpec;
                                return {...data, input:{...input,teamSpec:{...teamSpec,inventory:{version:inventory.version}}}};
                            })},null,2))}>분석 내보내기</Button>
                </section>)}
            </section>}
        </div>
    </details>;
}
