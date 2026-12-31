import type { State } from '../contracts/protocol';

/** Distinguish the stage objective's actual settlement from an analysis cutoff. */
export function stageBattleStatus(state?: State): string | undefined {
    const stage = state?.stage;
    if (!stage) return undefined;
    const status = stage.result?.kind === 'success' ? '스테이지 격파 성공'
        : stage.result?.kind === 'failure' ? {
            turn_limit: '스테이지 실패 · 콘텐츠 제한 도달',
            defeated: '스테이지 실패 · 전투 패배',
            draw: '스테이지 실패 · 무승부'
        }[stage.result.reason]
        : '분석 종료 · 스테이지 미확정';
    return `${status} · 콘텐츠 제한 ${stage.countedTurns}/${stage.limit.turns}턴 · 정산 완료 턴 기준 · 근거 ${stage.limit.evidence}`;
}
