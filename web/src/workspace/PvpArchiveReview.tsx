import { useState } from 'react';
import { Button } from '../shared/ui';
import { outcomes, matchConditions, actorLabel } from '../scenario-builder/pvpRecord';
import { seedLabels } from '../scenario-builder/pvpSamples';
import { readReview, type ArchiveReview, type ReviewStatus } from './pvpArchiveReviewModel';
import type { WorkspaceRepository, WorkspaceRow } from './repository';

const statusLabels:Record<ReviewStatus,string>={
    contradiction:'확정 저장 모델과 모순',possible:'저장 모델에서 가능한 결과 (실게임 검증 아님)',
    mixed:'가설·정책마다 가능 여부가 다름',unresolved:'판단 보류 (표본·미확정·모델 공백)',
    missing_prediction:'선택한 조합의 평가 없음',unknown:'실제 결과 미확인',
    not_played:'실제 경기 미실행',missing_outcome:'실제 결과 미입력',
    condition_unknown:'비교 조건 미확인으로 판단 보류',condition_different:'비교 조건 상이로 판단 제외'
};
type World=ArchiveReview['rows'][number]['worlds'][number];
const percent=(r:{numerator:string;denominator:string})=>{
    const value=Number(r.numerator)/Number(r.denominator)*100;
    return (Number.isFinite(value)?value.toLocaleString('ko-KR',{maximumFractionDigits:4}):'미확인')+'% ('+r.numerator+'/'+r.denominator+')';
};
function EvidenceSummary({world}:{world:World}){
    const evidence=world.evidence;
    if(evidence.kind==='missing') return <span>{evidence.reason}</span>;
    if(evidence.kind==='exact') return <>
        <p>Exact 조건부 승률 {percent(evidence.lower)} ~ {percent(evidence.upper)} · {evidence.complete?'정산 완료':'정산 미완료'}</p>
        <p>{Object.entries({unexplored:'미탐색',indeterminate:'미확정',policyRejected:'정책 거부',
            constraintExcluded:'제약 제외',error:'오류'} as const).map(([key,label])=>
                label+' '+percent(evidence.masses[key as keyof typeof evidence.masses])).join(' · ')}</p>
    </>;
    if(evidence.kind==='seed'){
        const sample=evidence.counts;
        return <p>Seed 요청 {evidence.requested}개 · {sample?
            sample.executed+'/'+sample.requested+'개 실행 · '+Object.entries(seedLabels).map(([key,label])=>
                label+' '+sample.groups[key as keyof typeof seedLabels]+'개').join(' · ')+' · 미실행 '+sample.unrun+'개'
            :'표본 정산 확인 불가'} · 전체 확률 아님</p>;
    }
    return <p>층화 추정 · 표본 {evidence.samples}개 · {Object.entries({win:'승리',loss:'패배',draw:'무승부',
        unresolved:'미확정',unrun:'미실행',error:'오류'} as const).map(([key,label])=>
            label+' '+percent(evidence.mass[key as keyof typeof evidence.mass])).join(' · ')} · Exact 보장 아님</p>;
}

type Props={
    rows:WorkspaceRow[]; repository:WorkspaceRepository; locked:boolean;
    operation:(work:()=>Promise<void>)=>Promise<void>; openRecord:(id:string)=>void;
};
export function PvpArchiveReview({rows,repository,locked,operation,openRecord}:Props){
    const candidates=rows.filter(row=>row.kind==='pvp'||row.kind==='archive');
    const [selected,setSelected]=useState<string[]>([]);
    const [snapshot,setSnapshot]=useState<{signature:string; review:ArchiveReview}>();
    const [contradictionsOnly,setContradictionsOnly]=useState(false);
    const selection=candidates.filter(row=>selected.includes(row.id));
    const signature=JSON.stringify(selection.map(row=>[row.id,row.updatedAt,row.name]));
    const review=snapshot?.signature===signature?snapshot.review:undefined;
    if(!candidates.length) return null;
    return <details aria-label="PvP 저장 예측 대조">
        <summary>PvP 저장 예측 · 실제 승패 대조</summary>
        <p>현재 표시된 저장 기록에서 대조할 자료를 선택하세요. 복수 편성 비교는 실제로 선택한 한 조합만 사용합니다.
            저장 당시 예측을 읽기만 하며 현재 편성·재실행 결과로 바꾸지 않습니다.</p>
        {candidates.some(row=>row.kind==='archive')&&<p>서버의 저장 자료에는 다른 종류의 기록도 있어 PvP 기록만 대조합니다.</p>}
        <fieldset>
            <legend>대조할 저장 기록</legend>
            <Button type="button" size="compact" variant="outline" disabled={locked}
                onClick={()=>{setSelected(candidates.map(row=>row.id));setSnapshot(undefined);}}>표시된 자료 모두 선택</Button>
            <Button type="button" size="compact" variant="outline" disabled={locked||!selection.length}
                onClick={()=>{setSelected([]);setSnapshot(undefined);}}>선택 해제</Button>
            <ul>{candidates.map(row=><li key={row.id}>
                <label><input type="checkbox" disabled={locked} checked={selected.includes(row.id)} onChange={event=>{
                    setSelected(previous=>event.target.checked?[...previous,row.id]:previous.filter(id=>id!==row.id));
                    setSnapshot(undefined);
                }}/> {row.name} · {new Date(row.updatedAt).toLocaleString('ko-KR')}</label>
            </li>)}</ul>
        </fieldset>
        <p>선택 {selection.length}건</p>
        <Button type="button" size="compact" disabled={locked||!selection.length} onClick={()=>void operation(async()=>{
            setSnapshot({signature,review:await readReview(repository,selection)});
        })}>선택 기록 대조</Button>
        {snapshot&&!review&&<p>선택 또는 저장 내용이 바뀌었습니다. 다시 대조하세요.</p>}
        {review&&<section aria-label="PvP 저장 대조 결과">
            <p>선택 기록 {review.selected}건 · 읽은 PvP 기록 {review.rows.length}건 · 실제 승/패 입력 기록 {review.outcomeMarked}건
                {' · '}서로 다른 저장 내용 {review.distinctPayloads}건 · 동일 내용 복제 {review.exactCopies}건</p>
            <p>서로 다른 승/패 입력 저장 내용 {review.distinctOutcomeMarked}건. 실제 승/패 입력 수는 저장 기록 기준이며 고유한 실게임 경기 수가 아닙니다.
                동일 내용의 복제와 같은 입력으로 따로 저장한 기록을 구분합니다.</p>
            <p>확정 저장 모델과 모순 {review.rows.filter(row=>row.status==='contradiction'&&!row.duplicateOf).length}건 (동일 내용 복제 제외)
                {' · '}비교 조건 또는 지원 공백으로 보류된 조건부 Exact 반대 {review.rows.filter(row=>row.conditionalMismatch&&row.status!=='contradiction'&&!row.duplicateOf).length}건
                {' · '}실제 결과 미입력 {review.rows.filter(row=>row.actual===undefined).length}건
                {' · '}미확인 {review.rows.filter(row=>row.actual==='unknown').length}건
                {' · '}미실행 {review.rows.filter(row=>row.actual==='not_played').length}건
                {' · '}다른 종류 {review.other.length}건 · 읽기 실패 {review.unread.length}건</p>
            <p>모순은 실제 경기 비교 조건을 동일로 직접 확인했고 모든 선택 가설·정책의 완전한 Exact 결과가 실제 승/패를 허용하지 않으며 저장된 모델 지원 공백이 없을 때만 분류합니다.
                모델 내 판단이지 실게임 오류나 자동 보정 근거가 아닙니다.</p>
            <label><input type="checkbox" checked={contradictionsOnly}
                onChange={event=>setContradictionsOnly(event.target.checked)}/>확정 저장 모델과 모순만 표시</label>
            {[...review.rows].filter(row=>!contradictionsOnly||row.status==='contradiction'&&!row.duplicateOf)
                .sort((a,b)=>Number(b.status==='contradiction')-Number(a.status==='contradiction')).map(row=><details key={row.id}
                    aria-label={'저장 대조 '+row.name}>
                <summary>{row.name} · {row.selected} · 실제 {row.actual?outcomes[row.actual]:'미입력'} · {statusLabels[row.status]}
                    {row.conditionalMismatch&&row.status!=='contradiction'?' · 조건부 Exact 반대':''}
                    {row.duplicateOf?' · 동일 내용 복제':''}</summary>
                <p>예측 시점 {new Date(row.capture).toLocaleString('ko-KR')} · {matchConditions[row.matchCondition]} · 실제 메모 {row.note||'없음'}</p>
                <Button type="button" variant="outline" size="compact" disabled={locked}
                    onClick={()=>openRecord(row.id)}>원본 기록 열기</Button>
                {row.duplicateOf&&<p>동일 저장 내용: {review.rows.find(r=>r.id===row.duplicateOf)?.name??'다른 선택 기록'}</p>}
                {row.sameInputRecords>1&&<p>같은 동결 입력의 서로 다른 저장 내용 {row.sameInputRecords}건 · 같은 경기인지는 알 수 없음 (자동 합침 없음)</p>}
                {row.conditionalMismatch&&row.status!=='contradiction'&&<p>완전한 조건부 Exact 결과는 실제와 반대이지만 비교 조건이 확인된 동일 조건이 아니거나 모델 지원 공백이 있어 확정 모순으로 분류하지 않습니다.</p>}
                {(row.firstActor||row.firstSkill)&&<p>실제 첫 선택 행동: {row.firstActor?actorLabel(row.firstActor):'행동자 미확인'} · {row.firstSkill?'S'+row.firstSkill:'스킬 미확인'}.
                    저장된 대표 승/패 기보의 첫 선택 행동만 대조합니다. 불일치가 모든 가능한 경로의 불일치를 뜻하지 않으며 재실행하지 않습니다.</p>}
                {row.coverage&&<p>모델 지원 공백 · 아군 미지원 {row.coverage.allyUnsupported} · 아군 미확인 {row.coverage.allyUnknown??'기록 없음'}
                    {' · '}상대 미지원 가설 {row.coverage.opponentUnsupported} · 상대 미확인 가설 {row.coverage.opponentUnknown}</p>}
                <p>요청 정책·가설 조합 {row.expected}개 · 누락/조립 불가/정합성 미확인 {row.missing}개</p>
                {row.worlds.map((world,index)=><section key={index}>
                    <h5>상대 정책 {world.opponentPolicy} · 아군 정책 {world.allyPolicy} · 가설 {world.hypothesis}</h5>
                    <p>후보 {world.profile}{world.modelGap?' · 상대 모델 지원 공백':''} · 엔진 {world.engine??'미기록'}</p>
                    {!!world.omissions.length&&<p>상대 미지원 효과 {world.omissions.join(' · ')}</p>}
                    <EvidenceSummary world={world}/>
                    {(row.firstActor||row.firstSkill)&&(world.firstActions.length?world.firstActions.map(action=><p key={action.path}>
                        대표 {action.path==='win'?'승리':'패배'} 기보 첫 선택 행동: {action.actor?actorLabel(action.actor):'행동자 미확인'} · {action.skill?'S'+action.skill:'스킬 미확인'}
                        {action.actorMatch&&' · 행동자 '+({match:'일치',different:'불일치',unknown:'대조 불가'}[action.actorMatch])}
                        {action.skillMatch&&' · 스킬 슬롯 '+({match:'일치',different:'불일치',unknown:'대조 불가'}[action.skillMatch])}
                    </p>):<p>저장된 대표 기보 없음 · 첫 행동 대조 불가</p>)}
                </section>)}
            </details>)}
            {!review.rows.length&&<p>선택한 자료에 읽을 수 있는 PvP 기록이 없습니다.</p>}
            {contradictionsOnly&&!review.rows.some(row=>row.status==='contradiction'&&!row.duplicateOf)&&<p>확정 저장 모델과 모순되는 기록이 없습니다.</p>}
            {[...review.other,...review.unread].map(row=><p key={row.id}>{row.name} · {row.reason}</p>)}
        </section>}
    </details>;
}
