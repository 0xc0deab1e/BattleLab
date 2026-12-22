import { useState, type ReactNode } from 'react';
import { Button } from '../shared/ui';
import { maxDslDocuments, outerplaneImportLimits, type Catalog, type Document, type ImportRequest, type OuterplaneImport } from '../contracts/protocol';
import { checkDefinitions, resolveLibrary } from '../content-library/library';
import { mergeDocuments } from '../content-library/manifest';
import { generateScenario, modeLibraryRoots, ownedParticipant, type Draft } from './draft';
import type { GearSession } from './GearAnalysis';
import type { GoalRequest, GoalResult } from './GoalAnalysis';
import { isLobbyStaticTable, lobbyImport, lobbyMaxBytes, lobbyStaticTables, parsePvpLobby, type LobbyTeam } from './pvpLobby';

type Props = { draft:Draft; catalog?:Catalog; busy:boolean; session?:GearSession; accountConsent?:ReactNode;
    account:(request:ImportRequest)=>Promise<OuterplaneImport|undefined>;
    catalogRequest:(documents:Document[])=>Promise<Catalog|undefined>;
    analyze:(request:GoalRequest)=>Promise<GoalResult|undefined>;
    open:(docs:Document[])=>void; save:(file:string,source:string)=>void };
type Row = { slot:number; result?:GoalResult; error?:string; input?:GoalRequest; units?:string[]; power?:number;
    assembledPower?:number; diagnostics?:string[] };
const percent=(r:{numerator:string;denominator:string}) => (100*Number(r.numerator)/Number(r.denominator)).toLocaleString('ko-KR',{maximumFractionDigits:3})+'%';

export function PvpLobbyAnalysis({draft,catalog,busy,session,accountConsent,account,catalogRequest,analyze,open,save}:Props) {
    const [teams,setTeams]=useState<LobbyTeam[]>([]);
    const [uploadedTables,setTables]=useState<Document[]>([]);
    const [side,setSide]=useState('');
    const [skill,setSkill]=useState<'1'|'5'>('5');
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
            const maxDepth=Number(depth), maxNodes=Number(nodes);
            if(!Number.isInteger(maxDepth)||maxDepth<1||maxDepth>250||!Number.isInteger(maxNodes)||maxNodes<1||maxNodes>50000)
                throw new Error('실행 범위를 확인하세요.');
            if(allies.length>4)throw new Error('아군은 네 자리 이하로 잡아주세요.');
            const original=structuredClone(allies);
            let opponentTeam='pvp-lobby-red';while(draft.teams.includes(opponentTeam))opponentTeam+='-x';
            for(const match of teams){
                const answer:Row={slot:match.slot,power:match.displayedPower??undefined};
                try{
                    if(match.problem)throw new Error(match.problem);
                    const normalized=lobbyImport(match,tables,Number(skill) as 1|5);
                    const assembly=await account(normalized);
                    if(!assembly||assembly.characters.length!==4)throw new Error('상대 네 자리의 스탯 조립을 완료하지 못했습니다.');
                    const participants=assembly.characters.slice().sort((a,b)=>a.position-b.position).map((row,i)=>{
                        const original=match.characters[i];
                        if(row.position!==i+1||row.definitionId!==original.CharID)throw new Error('조립 결과의 자리 매핑이 일치하지 않습니다.');
                        const actor=ownedParticipant(row,assembly.version,opponentTeam,true);
                        let id='pvp-lobby-slot-'+(i+1);while(allies.some(a=>a.id===id))id+='-x';
                        return {...actor,id};
                    });
                    answer.units=participants.map(p=>p.definition);
                    answer.diagnostics=[...new Set(assembly.characters.flatMap(row=>[
                        ...row.diagnostics.map(d=>d.code),...row.assumptions,...row.unsupported]))];
                    if(assembly.characters.every(row=>row.displayPower?.value!==undefined))
                        answer.assembledPower=assembly.characters.reduce((sum,row)=>sum+row.displayPower!.value,0);
                    const roots=modeLibraryRoots('pvp',participants.flatMap(p=>[
                        'outerplane/'+p.definition,...(p.sharedEquipment??[]).map(id=>'outerplane/'+id)]));
                    const resolved=await resolveLibrary(roots);
                    const documents=mergeDocuments(catalog.documents,resolved.documents);
                    const current=await catalogRequest(documents);
                    if(!current)throw new Error('상대 콘텐츠를 불러오지 못했습니다.');
                    checkDefinitions(current,resolved.entries);
                    // Do not reuse old recorded actions addressed to a different enemy.
                    // This MVP uses the existing first-legal Exact policy for both teams.
                    const battle:Draft={...draft,mode:'pvp',seed:draft.seed,limit:String(maxDepth),teams:[teamId,opponentTeam],
                        participants:[...original,...participants],actions:[]};
                    const scenario=generateScenario(battle,current);
                    if(current.documents.length+1>maxDslDocuments)throw new Error('전투 문서 한도를 초과했습니다.');
                    const request:GoalRequest={op:'analyze_conditions',mode:'exact',documents:[...current.documents,scenario],
                        horizon:{maxDepth},budget:{maxNodes,maxAttempts:maxNodes,maxSplits:256},conditionResult:'goal_only',
                        goals:[{name:'내 편성 승리',condition:{kind:'victory',teamId}}]};
                    answer.input=request;
                    const result=await analyze(request);
                    if(!result||!('successLowerBound' in result.statistics))throw new Error('대표 정책의 승률을 계산하지 못했습니다.');
                    answer.result=result;
                } catch(e){answer.error=e instanceof Error?e.message:'상대 평가 오류';}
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
                onChange={e=>{setSkill(e.target.value as '1'|'5');setRows([]);}}>
                <option value="5">슬롯 S1–S3 Lv.5 가정</option><option value="1">슬롯 S1–S3 Lv.1 가정</option></select></label>
            <p className="muted">호감도·기아스·도감·싱크로 등 로비에 없는 정보는 조립에서 미확인/제외됩니다. 양 팀의 첫 합법 행동을 사용하는 Exact 모델이며 실제 방어 AI, 작성된 행동 계획, 실제 승률을 재현하지 않습니다.</p>
            <label className="model-check"><input type="checkbox" checked={consent} disabled={disabled}
                onChange={e=>{setConsent(e.target.checked);setRows([]);}}/>부분 조립 및 위 정책 가정으로 조건부 승률 계산</label>
            <label>최대 행동 깊이<input aria-label="PvP 최대 행동 깊이" type="number" min="1" max="250" value={depth} disabled={disabled} onChange={e=>{setDepth(e.target.value);setRows([]);}}/></label>
            <label>탐색 노드 한도<input aria-label="PvP 탐색 노드 한도" type="number" min="1" max="50000" value={nodes} disabled={disabled} onChange={e=>{setNodes(e.target.value);setRows([]);}}/></label>
            {teams.length>0&&<ul>{teams.map(t=><li key={t.slot}>상대 {t.slot} · {t.problem??('4자리, 장비 '+t.items.length+'개')}</li>)}</ul>}
            <Button type="button" disabled={disabled||!teams.length||!catalog||!allies.length||!tables.length||!consent}
                onClick={()=>void evaluate()}>{running?'승률 평가 중':'상대 목록 승률 평가'}</Button>
            {error&&<p role="alert">{error}</p>}
            {rows.length>0&&<section aria-label="PvP 조건부 승률 결과">
                <p>평가는 실행 당시 편성과 가정에 한정됩니다. 미탐색 질량은 성공률 상·하한에 남습니다.</p>
                {rows.map(row=><div key={row.slot}>
                    <strong>상대 {row.slot}</strong>
                    {row.units&&<p>{row.units.join(' · ')}</p>}
                    {row.power!==undefined&&<p>표시 전투력 {row.power.toLocaleString('ko-KR')}{row.assembledPower!==undefined?' · 현재 가정 조립 전투력 '+row.assembledPower.toLocaleString('ko-KR'):''} (참고)</p>}
                    {row.error?<p role="alert">{row.error}</p>:row.result&&'successLowerBound'in row.result.statistics?
                        <p>조건부 승률 {percent(row.result.statistics.successLowerBound)} ~ {percent(row.result.statistics.successUpperBound)}
                            {!row.result.statistics.complete&&' · 탐색 미완료'}
                            {' · 미확정 '+percent(row.result.statistics.indeterminate)}</p>:null}
                    {!!row.diagnostics?.length&&<details><summary>조립 제약</summary>{row.diagnostics.map(d=><p key={d}>{d}</p>)}</details>}
                    {row.input&&<><Button size="compact" type="button" variant="outline" disabled={disabled}
                        onClick={()=>open(row.input!.documents)}>시작 상태 열기</Button>
                        <Button size="compact" type="button" variant="ghost" disabled={disabled}
                        onClick={()=>save('pvp-lobby-'+row.slot+'-analysis.json',JSON.stringify({input:row.input,result:row.result},null,2))}>분석 내보내기</Button></>}
                </div>)}
            </section>}
        </div>
    </details>;
}
