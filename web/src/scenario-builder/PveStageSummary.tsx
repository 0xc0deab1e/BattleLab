import type { GoalResult } from './GoalAnalysis';
import { exact } from '../simulator/model';

export function PveStageSummary({ result }: { result?: GoalResult }) {
    const stage = result?.stage;
    if (!stage) return null;
    const stats = result.statistics;
    const amount = (value: typeof stage.success) => typeof value === 'number' ? value : exact(value);
    return <div aria-label="스테이지 격파 판정">
        <p>격파 성공 {amount(stage.success)} · 제한 실패 {amount(stage.turnLimit)} · 전투 패배 {amount(stage.defeated)} · 무승부로 실패 {amount(stage.draw)}</p>
        <p>정산 전 분석 종료 {amount(stage.unresolved)} · 미산정 피해 포함 {amount(stage.unquantified)}
            {'incompletePaths' in stats && <> · 미완료 {stats.incompletePaths} · 정책 제외 {stats.policyRejectedPaths}</>}
            {!stats.complete && ' · 미탐색 있음'}</p>
        <p>콘텐츠 제한 {stage.limit.turns}턴 · 정산 완료 턴 기준 · 근거 {stage.limit.evidence}</p>
    </div>;
}
