import { useEffect, useState } from 'react';
import { type LibraryUse, resolveScenario } from '../content-library/library';
import type { Catalog, Document } from '../contracts/protocol';
import { Button } from '../shared/ui';
import type { Comparison } from '../workspace/model';
import type { GoalRequest, GoalResult } from './GoalAnalysis';
import type { ComparisonBattle } from './GrowthBattle';
import { captureTeam, publicPveTeam, validTurns, type Lineup } from './scenarioMatrixModel';
import type { Draft } from './draft';
import { quantifiedVictoryGoal, pveVictorySummary } from './pveVictoryModel';
import { captureComparisonCoverage, type ComparisonSideCoverage } from './pvpCoverage';
import { ComparisonModelCoverage } from './ModelCoveragePanel';
import { PveStageSummary } from './PveStageSummary';

type Goal = 'break' | 'order' | 'damage' | 'victory';
type Policy = 'free' | 'boss' | 'draft';
type Row = ComparisonBattle & {
    name: string; request?: GoalRequest; result?: GoalResult; library?: LibraryUse; boss?: string; goalError?: string; lossResult?: GoalResult; coverage?: ComparisonSideCoverage; victory?: boolean;
};
type Props = {
    id: string; depth: number; draft: Draft; catalog?: Catalog; busy: boolean;
    analyze: (request: GoalRequest) => Promise<GoalResult | undefined>;
    simulate: (docs: Document[]) => Promise<ComparisonBattle>;
    openEditor: (docs: Document[], library?: LibraryUse) => void;
    openComparison: (value: Comparison) => void;
    restore: (draft: Draft) => void;
    onRunning: (running: boolean) => void;
};
const event = (actorId: string) => ({ kind: 'skill_used' as const, actorId, actionKind: 'selected' as const });
function goalFor(kind: Goal, boss: string, first: string, threshold: number): GoalRequest['goals'][number] {
    if (kind === 'victory') return quantifiedVictoryGoal('blue');
    if (kind === 'order') return { name: '선택 아군이 보스보다 먼저 행동', condition: {
        kind: 'precedes', first: { event: event(first), number: 1 }, last: { event: event(boss), number: 1 }
    } };
    if (kind === 'damage') return { name: '보스에게 정산된 아군 피해 ' + threshold + ' 이상', condition: {
        kind: 'compare', metric: { kind: 'damage', source: { teamId: 'blue' }, target: { actorId: boss } }, operator: 'gte', value: threshold
    } };
    return { name: '보스 Break 진입', condition: { kind: 'occurs', event: { kind: 'break_entered', actorId: boss } } };
}

export function PveOwnedLineups({ id, depth, draft, catalog, busy, analyze, simulate, openEditor, openComparison, restore, onRunning }: Props) {
    const [lineups, setLineups] = useState<Lineup[]>([]);
    const [team, setTeam] = useState('');
    const side = draft.teams.includes(team) ? team : draft.teams[0];
    const [name, setName] = useState('');
    const [goal, setGoal] = useState<Goal>('break');
    const [first, setFirst] = useState('');
    const [threshold, setThreshold] = useState('1');
    const [policy, setPolicy] = useState<Policy>('free');
    const [turns, setTurns] = useState(String(depth));
    const [rows, setRows] = useState<Row[]>([]);
    const [description, setDescription] = useState('');
    const [error, setError] = useState('');
    const [running, setRunning] = useState(false);
    const waiting = running || busy;
    useEffect(() => { setTurns(String(depth)); setRows([]); setError(''); setDescription(''); }, [id, depth]);
    const common = lineups[0]?.fighters.filter(actor => lineups.every(lineup => lineup.fighters.some(row => row.id === actor.id))) ?? [];
    const actorId = common.some(actor => actor.id === first) ? first : common[0]?.id;
    const validDamage = /^\d+$/.test(threshold) && Number.isSafeInteger(+threshold);
    const ready = !!lineups.length && validTurns(turns) && +turns >= 1 &&
        (goal !== 'damage' || validDamage) && (goal !== 'order' || !!actorId);
    const reset = () => { setRows([]); setError(''); };
    function capture() {
        if (!catalog || lineups.length >= 4) return;
        try {
            const snapshot = structuredClone(draft);
            const candidate = captureTeam(name.trim() || '편성 ' + (lineups.length + 1), side, snapshot, catalog);
            setLineups(old => [...old, candidate]); setName(''); reset();
        } catch (problem) { setError((problem as Error).message); }
    }
    async function run() {
        if (!ready || waiting) return;
        setRunning(true); onRunning(true); reset();
        try {
            const model = await resolveScenario('outerplane', id);
            setDescription(model.description);
            const next: Row[] = [];
            for (const lineup of lineups) {
                const row: Row = { name: lineup.name, library: model.library, victory: goal === 'victory',
                    coverage: captureComparisonCoverage(lineup.draft.participants, lineup.team, true) };
                try {
                    const { documents, boss } = publicPveTeam(model.documents, lineup, turns, policy);
                    row.boss = boss;
                    row.request = { op: 'analyze_conditions', mode: 'seed', documents,
                        horizon: { maxDepth: +turns }, goals: [goalFor(goal, boss, actorId ?? '', +threshold)],
                        budget: { maxNodes: 1200 } };
                    const result = await analyze(row.request);
                    row.result = result;
                    if (!result) row.goalError = '목표를 평가하지 못했습니다. 실행 오류를 확인하세요.';
                    else if (goal === 'victory' && !result.stage) {
                        row.lossResult = await analyze({ ...row.request, goals: [quantifiedVictoryGoal('red')] });
                        if (!pveVictorySummary(row.result, row.lossResult)) row.goalError = '동일 Seed 경로의 승리·패배 분류를 확인하지 못했습니다.';
                    }
                    if (policy !== 'free') Object.assign(row, await simulate(documents));
                } catch (problem) { row.goalError = (problem as Error).message; }
                next.push(row);
            }
            setRows(next);
        } catch (problem) { setError((problem as Error).message); }
        finally { setRunning(false); onRunning(false); }
    }

    return <fieldset aria-label="보유 편성 PvE 비교" disabled={waiting}>
        <legend>내 편성으로 비교</legend>
        <p className="muted">상대·Seed·턴 한도를 고정하고 현재 빌더 아군의 스탯·성장·장비를 가상 후보로 담습니다.
            공개 모델의 보스 수치·시작 조건·모드 규칙을 사용합니다. 보스 수치는 실측값이 아닙니다. 현재 모델의 격파 가능성만 비교하며 실제 전체 클리어와 점수는 판단하지 않습니다.</p>
        <div className="builder-tools">
            <label>아군 진영 <select aria-label="PvE 아군 진영" value={side} onChange={e => setTeam(e.target.value)}>
                {draft.teams.map(row => <option key={row}>{row}</option>)}
            </select></label>
            <label>후보 이름 <input aria-label="PvE 후보 이름" value={name} maxLength={60} onChange={e => setName(e.target.value)} /></label>
            <Button size="compact" disabled={!catalog || lineups.length >= 4} onClick={capture}>현재 PvE 아군 담기</Button>
        </div>
        {!catalog && <p className="muted">편성을 만든 뒤 콘텐츠를 검증하면 후보를 담을 수 있습니다.</p>}
        <ol>{lineups.map((row, i) => <li key={i}>{row.name} · {row.draft.participants.filter(actor => actor.team === row.team).map(actor =>
            actor.definition + (actor.imported ? actor.imported.complete ? ' (보유 조립)' : ' (보유 부분 조립)' : ' (수동/가상)')).join(', ')}{' '}
            <Button size="compact" variant="ghost" onClick={() => restore(structuredClone(row.draft))}>PvE 후보 초안 복원</Button>{' '}
            <Button size="compact" variant="ghost" onClick={() => { setLineups(old => old.filter((_, j) => j !== i)); reset(); }}>PvE 후보 제거</Button>
        </li>)}</ol>
        <div className="builder-tools">
            <label>행동 조건 <select aria-label="PvE 행동 조건" value={policy} onChange={e => { setPolicy(e.target.value as Policy); reset(); }}>
                <option value="free">기록 없이 유효 행동 탐색</option>
                <option value="draft">후보의 빌더 행동 계획</option>
                <option value="boss">공개 모델의 상대 행동만 고정</option>
            </select></label>
            <label>분석 턴 한도 <input aria-label="PvE 턴 한도" inputMode="numeric" value={turns} onChange={e => { setTurns(e.target.value); reset(); }}/></label>
            <label>목표 <select aria-label="PvE 비교 목표" value={goal} onChange={e => { setGoal(e.target.value as Goal); reset(); }}>
                <option value="break">보스 Break 진입</option><option value="order">아군이 보스보다 먼저 행동</option><option value="damage">보스에게 정산 피해</option><option value="victory">모델상 격파 (승리)</option>
            </select></label>
            {goal === 'damage' && <label>피해 기준 <input aria-label="PvE 피해 기준" inputMode="numeric" value={threshold}
                onChange={e => { setThreshold(e.target.value); reset(); }}/></label>}
            {goal === 'order' && <label>공통 아군 ID <select aria-label="PvE 선행 아군" value={actorId ?? ''} onChange={e => { setFirst(e.target.value); reset(); }}>
                {!common.length && <option value="">후보에 공통 ID 필요</option>}
                {common.map(row => <option key={row.id}>{row.id}</option>)}
            </select></label>}
            <Button size="compact" disabled={!ready} onClick={() => void run()}>보유 편성 PvE 비교 실행</Button>
        </div>
        {policy === 'draft' && <p className="muted">기존 상대 ID는 공개 모델 상대의 왼쪽 자리부터 대응합니다. 사라진 자리·호환되지 않는 행동은 자동 대체하지 않습니다.</p>}
        {error && <p role="alert">{error}</p>}
        {running && <p role="status">보유 편성 PvE 비교 실행 중</p>}
        {!!rows.length && <section aria-label="보유 편성 PvE 결과">
            {description && <p className="muted">{description}</p>}
            <p className="muted">유효 경로의 목표 판정과 고정 행동 기보는 별개입니다. 보고된 WG는 기록 행동을 실행했을 때의 최종 체크포인트입니다.</p>
            {rows.map((row, i) => {
                const stats = row.result?.statistics;
                const victory = row.victory && pveVictorySummary(row.result, row.lossResult);
                const state = row.run?.checkpoints.at(-1)?.state;
                const bossState = state?.units.find(unit => unit.id === row.boss);
                const wg = bossState?.weaknessGauge;
                return <div key={i}><h4>{row.name}</h4>
                    {row.victory && <PveStageSummary result={row.result}/>}
                    {victory && <div aria-label="모델상 격파 판정">
                        <p>승리 경로 {victory.wins} · 패배 경로 {victory.losses} · 미확정/무승부 경로 {victory.unresolved}</p>
                        <p>미산정 피해 포함 {victory.unquantified} · 미완료 {victory.incomplete} · 정책 제외 {victory.rejected}{victory.complete ? '' : ' · 미탐색 있음'}</p>
                        <small>미확정에는 분석 턴·행동 한도 내 미종료 및 미산정 피해가 포함됩니다. 분석 턴 한도는 실제 스테이지의 실패 제한과 다릅니다. 경로 수는 승률이 아닙니다.</small>
                    </div>}
                    {!row.victory && stats && 'successPaths' in stats && <p>목표 충족 {stats.successPaths} · 불충족 {stats.failurePaths} · 미확정 {stats.indeterminatePaths}
                        {stats.complete ? '' : ' · 일부 평가'} · 미산정 피해 경로 {stats.pathsWithUnquantifiedDamage}</p>}
                    {row.request && <ComparisonModelCoverage coverage={row.coverage}/>}
                    {wg && <p>보스 WG {wg.current}/{wg.maximum}{bossState.isBreakActive ? ' · Break 진행 중' : ''}</p>}
                    {row.goalError && <p>{row.goalError}</p>}
                    {row.error && <p>기록 행동 실행 실패 · {row.error}</p>}
                    {row.request && <Button size="compact" variant="outline" onClick={() => openEditor(row.request!.documents, row.library)}>가상 PvE 전투 입력 열기</Button>}
                    {i > 0 && row.run && rows[0].run && <Button size="compact" variant="outline" onClick={() =>
                        openComparison({ kind: 'comparison', runs: [rows[0].run!, row.run!],
                            goal: rows[0].request, verdicts: [rows[0].result, row.result],
                            modelCoverage: [rows[0].coverage, row.coverage] })}>첫 PvE 후보와 기보 A/B</Button>}
                </div>;
            })}
        </section>}
    </fieldset>;
}
