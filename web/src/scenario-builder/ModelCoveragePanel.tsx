import type { OpponentTeamSpecResult } from '../contracts/protocol';
import type { LobbyRun } from './pvpRecord';
import { modelCoverageSummary, opponentCoverage, type AllyCoverage } from './pvpCoverage';

export function ModelCoverageSummary({allies,runs}:{allies?:AllyCoverage;runs:readonly LobbyRun[]}){
    const value=modelCoverageSummary(allies,runs);
    return <div className="muted" aria-label="모델 적용 범위">
        <p>모델 미지원 효과 · 아군 {!value.allyImported?'확인 불가':value.allyUnsupported+'자리 (Import '+value.allyImported+'/'+allies!.length+'자리)'} · 상대 {value.evaluatedHypotheses?
            value.opponentUnsupported+'/'+value.evaluatedHypotheses+'가설':'평가 근거 없음'}</p>
        <p>모델 미확인 · 아군 {value.allyUnknown===undefined?'메타데이터 없음':value.allyUnknown+'자리'} · 상대 {value.evaluatedHypotheses?
            value.opponentUnknown+'/'+value.evaluatedHypotheses+'가설':'평가 근거 없음'}</p>
        {!!(value.allyUnsupported||value.opponentUnsupported)&&<p>미지원 효과를 제외한 모델 결과입니다.</p>}
        <small>실제 게임의 모든 효과가 검증되었다는 뜻이 아니며, 탐색 누락/불완전 수치와 별개입니다.</small>
    </div>;
}
export function AllyModelCoverage({allies}:{allies?:AllyCoverage}){
    return <details><summary>평가 당시 아군 모델 적용 근거</summary>
        {!allies?<p>저장된 아군 모델 메타데이터 없음 · 확인 불가</p>:allies.map(row=><div key={row.position}>
            <p>아군 {row.position}번 자리 · {row.source==='manual'?'수동 모델 입력 · 실제 장비 효과 확인 불가':'Import 근거'}</p>
            {row.source==='imported'&&<>
                <p>미지원 효과: {row.unsupported.length?row.unsupported.join(' · '):'보고된 항목 없음'}</p>
                {(row.incomplete||row.metadataIncomplete||row.diagnostics.length>0)&&<p>모델 미확인 · {row.incomplete?'부분 조립/스킬 입력 · ':''}{row.metadataIncomplete?'메타데이터 일부 확인 불가 · ':''}{row.diagnostics.join(' · ')}</p>}
            </>}
        </div>)}
    </details>;
}
export function OpponentModelCoverage({candidate}:{candidate:OpponentTeamSpecResult['candidates'][number]|undefined}){
    const evidence=opponentCoverage(candidate);
    return <div aria-label="상대 가설 모델 적용 근거">
        {!evidence?<p>상대 모델 적용 근거 확인 불가 (조립 또는 평가 없음)</p>:<>
            <p>상대 가설 미지원 효과 {evidence.slots.filter(slot=>slot.unsupported?.length).length}자리
                {evidence.unknown?' · 모델 미확인 있음':''}</p>
            {evidence.unresolved.length>0&&<p>미확인 계정 보정: {evidence.unresolved.join(' · ')}</p>}
            {evidence.slots.map(slot=><p key={slot.position}>상대 {slot.position}번 자리 · 미지원 효과: {slot.unsupported===undefined?'확인 불가':slot.unsupported.length?
                slot.unsupported.join(' · '):'보고된 항목 없음'}
                {slot.diagnostics===undefined?' · 진단 확인 불가':slot.diagnostics.length?' · 조립 진단 '+slot.diagnostics.join(' · '):''}</p>)}
        </>}
    </div>;
}
