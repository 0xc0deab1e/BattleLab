import type { GoalRequest, GoalResult } from './GoalAnalysis';

type SeedStats = Extract<GoalResult['statistics'], { successPaths: number }>;
export function quantifiedVictoryGoal(teamId: 'blue' | 'red'): GoalRequest['goals'][number] {
    return { name: teamId === 'blue' ? '모델상 아군 격파 성공' : '모델상 상대 승리', condition: {
        kind: 'and', items: [{ kind: 'victory', teamId }, { kind: 'not', item: { kind: 'occurs', event: { kind: 'unquantified_contact' } } }]
    } };
}
// A failed victory predicate is not necessarily a defeat: a live battle at the
// turn/depth boundary also fails it. Evaluate the opposite victory predicate on
// precisely the same deterministic Seed tree and treat the remainder as unknown.
export function pveVictorySummary(ally?: GoalResult, enemy?: GoalResult) {
    if (ally?.stage || enemy?.stage) return undefined; // Actual stage outcomes have their own exhaustive classification.
    const a = ally?.statistics, b = enemy?.statistics;
    if (!a || !b || !('successPaths' in a) || !('successPaths' in b)) return undefined;
    const common: (keyof SeedStats)[] = ['complete', 'visited', 'completedPaths', 'incompletePaths',
        'policyRejectedPaths', 'pathsWithUnquantifiedDamage'];
    if (common.some(key => a[key] !== b[key]) || a.successPaths + b.successPaths > a.completedPaths) return undefined;
    return { wins: a.successPaths, losses: b.successPaths,
        unresolved: a.completedPaths - a.successPaths - b.successPaths,
        incomplete: a.incompletePaths, rejected: a.policyRejectedPaths, unquantified: a.pathsWithUnquantifiedDamage,
        complete: a.complete };
}
