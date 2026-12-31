import { useEffect, useMemo, useState, type ChangeEvent } from 'react';
import { analyzeConditionsSchema, type Data, type Event, type Request, type State } from '../contracts/protocol';
import { Button } from '../shared/ui';
import { compare, actionOf, fromBatch, fromKifu, near, stateDeltas, type Run, type Checkpoint } from './compare';
import { lineFrom, planDocuments, type Kifu } from './kifu';
import { exact, type Snapshot } from './model';
import { summarizeContributions } from './contributions';
import { combatNames, combatTeamName } from './presentation';
import './run-comparison.css';
import type { Comparison } from '../workspace/model';
import { ComparisonModelCoverage } from '../scenario-builder/ModelCoveragePanel';
import { PveStageSummary } from '../scenario-builder/PveStageSummary';
import { stageBattleStatus } from '../scenario-builder/stageBattleModel';

type GoalRequest = Extract<Request, { op: 'analyze_conditions' }>;
type GoalResult = Extract<Data, { kind: 'analysis_conditions' }>;
type Slots = [Run | undefined, Run | undefined];
type Props = {
    savedComparison?: Comparison; captureComparison?: (value: Comparison | undefined) => void;
    record: Kifu | null; path: string; snapshot: Snapshot | null; busy: boolean;
    entry: (documents: Run['documents']) => Promise<State | undefined>;
    analyze: (request: GoalRequest) => Promise<Data | undefined>;
    open: (run: Run) => Promise<void>;
};

function format(value: unknown): string {
    if (value === undefined) return '—';
    if (typeof value === 'boolean') return value ? '예' : '아니요';
    if (value && typeof value === 'object' && 'numerator' in value && 'denominator' in value
        && typeof value.numerator === 'string' && typeof value.denominator === 'string')
        return exact({ numerator: value.numerator, denominator: value.denominator });
    if (typeof value === 'object') return JSON.stringify(value);
    return String(value);
}
const labels: Record<string, string> = { entry: '입장', action: '행동 완료', settled: '턴 정산',
    decision: '행동 직전', victory: '전투 종료', limit: '한도 도달', final: '일괄 실행 종료' };
type Changed = ReturnType<typeof compare>['initial'];

function DeltaTable({ rows }: { rows: Changed['differences'] }) {
    if (!rows.length) return <p className="muted">비교 항목의 차이 없음</p>;
    return <table className="run-compare-table"><thead><tr><th scope="col">항목</th><th scope="col">실행 A</th><th scope="col">실행 B</th></tr></thead>
        <tbody>{rows.map(({ field, left, right }) => <tr key={field}>
            <th scope="row">{field}</th><td>{format(left)}</td><td>{format(right)}</td>
        </tr>)}</tbody></table>;
}
const formatHp = new Intl.NumberFormat('ko-KR');
function DamageTotals({ left, right }: { left: Run; right: Run }) {
    const sides = useMemo(() => [left, right].map(run => {
        const units = run.checkpoints.at(-1)?.state.units ?? [];
        const name = combatNames(units, run.kind === 'kifu' ? run.record.library : run.snapshot.provenance?.library);
        return { units, name, ...summarizeContributions(run.events) };
    }), [left, right]);
    const ids = [...new Set(sides.flatMap(side => side.units.map(unit => unit.id)))];
    return <details>
        <summary>가한 정산 피해 합계 비교</summary>
        <p className="muted">선택한 A/B 기록의 마지막 관측까지 실제로 감소한 HP를 공격 출처별로 합산합니다. 길이가 다른 기록은 동일 시간 비교가 아닙니다.</p>
        <table className="run-compare-table" aria-label="출처별 정산 피해">
            <thead><tr><th scope="col">참가자 ID</th><th scope="col">실행 A</th><th scope="col">실행 B</th></tr></thead>
            <tbody>{ids.map(id => <tr key={id}>
                <th scope="row">{id}</th>
                {sides.map((side, index) => {
                    const unit = side.units.find(row => row.id === id);
                    const unknown = side.unknown.dealt[id] ?? 0;
                    return <td key={index}>{unit ? <>
                        {side.name(id)} ({combatTeamName(unit.team)}) · {formatHp.format(side.totals.dealt[id] ?? 0)} HP
                        {unknown > 0 && ` · 미산정 ${unknown}건`}
                    </> : '미참가'}</td>;
                })}
            </tr>)}</tbody>
        </table>
        {sides.some(side => side.unquantified || side.unmappedDamage) && <p role="note">
            미산정 또는 출처·대상·수치를 확인할 수 없는 사건을 전체 피해량으로 환산하지 않았습니다. 표의 수치는 확인된 정산량입니다.
        </p>}
    </details>;
}

export function StateComparison({ title, points }: { title: string; points: Changed }) {
    function boundary(point?: Checkpoint) {
        return point ? `${labels[point.kind] ?? point.kind} · 사건 ${Math.max(0, point.after)}건 이후` : '관측 없음';
    }
    return <details>
        <summary>{title}</summary>
        <p>A: {boundary(points.left)} / B: {boundary(points.right)}</p>
        {points.left && points.right ? <DeltaTable rows={points.differences}/> :
            <p className="muted">양쪽의 상태가 없으므로 차이를 판정하지 않습니다.</p>}
    </details>;
}
export function EventView({ item, brief = false }: { item?: { index: number; value: Event }; brief?: boolean }) {
    if (!item) return <span className="muted">—</span>;
    const action = actionOf(item.value);
    return <><span>#{item.index + 1} · {action
        ? `${action.actor} · ${action.skill} · ${action.kind}${action.burstLevel ? ' B'+action.burstLevel : ''}${action.targets.length ? ' → '+action.targets.join(', ') : ''}` : item.value.kind}</span>
        {!brief && <details><summary>사건 값</summary><code>{JSON.stringify(item.value.data)}</code></details>}</>;
}

function goalInput(run: Run, request: GoalRequest): GoalRequest {
    const selected = run.events.filter(event => event.kind === 'action_started').flatMap(event => {
        const action = actionOf(event);
        return action?.kind === 'Selected' ? [{ ...action, turn: '0', selectedBy: 'manual' as const }] : [];
    });
    if (selected.length > 250) throw new Error('기록된 직접 행동이 목표 재평가 한도(250개)를 넘습니다.');
    return { ...request, mode: 'seed', documents: planDocuments(run.documents, selected, run.seed),
        horizon: { maxDepth: selected.length }, budget: { maxNodes: 1200 } };
}
function goalLabel(result?: GoalResult) {
    const value = result?.statistics;
    if (!value || !('successPaths' in value)) return '판정 없음';
    if (!value.complete || value.incompletePaths) return '탐색 / 실행 불완전';
    if (value.indeterminatePaths) return '미확정';
    if (value.constraintExcludedPaths) return '제약 제외';
    if (value.successPaths && !value.failurePaths) return '충족';
    if (value.failurePaths && !value.successPaths) return '불충족';
    if (value.noValidActionPaths || value.policyRejectedPaths) return '실행 가능한 경로 없음';
    return '판정 없음';
}

export function RunComparison({ record, path, snapshot, busy, entry, analyze, open, savedComparison, captureComparison }: Props) {
    const [runs, setRuns] = useState<Slots>([undefined, undefined]);
    const [group, setGroup] = useState<number>();
    const [limit, setLimit] = useState(20);
    const [show, setShow] = useState(false);
    const [problem, setProblem] = useState('');
    const [pending, setPending] = useState(false);
    const [modelCoverage, setModelCoverage] = useState<Comparison['modelCoverage']>();
    const [basis, setBasis] = useState<Comparison['basis']>();
    const [goal, setGoal] = useState<GoalRequest>();
    const [verdicts, setVerdicts] = useState<[GoalResult | undefined, GoalResult | undefined]>();
    const [left, right] = runs;
    const result = useMemo(() => left && right ? compare(left, right) : undefined, [left, right]);
    useEffect(() => {
        if (!savedComparison) return;
        setRuns(savedComparison.runs);
        setGoal(savedComparison.goal);
        setBasis(savedComparison.basis);
        setModelCoverage(savedComparison.modelCoverage);
        setVerdicts(savedComparison.verdicts?.map(item => item ?? undefined) as typeof verdicts);
        setGroup(undefined); setLimit(20); setShow(true); setProblem('');
    }, [savedComparison]);
    useEffect(() => {
        captureComparison?.(left && right ? { kind: 'comparison', runs: [left, right], basis, goal, verdicts, modelCoverage } : undefined);
    }, [left, right, basis, goal, verdicts, modelCoverage, captureComparison]);
    const active = group !== undefined ? result?.groups[group] : undefined;
    const boundary = active?.events.find(row => row.changed) ?? active?.events[0];
    const aBoundary = left && near(left, boundary?.left?.index);
    const bBoundary = right && near(right, boundary?.right?.index);
    const editing = busy || pending;
    const canCapture = record || snapshot?.provenance?.mode === 'batch';

    async function capture(slot: 0 | 1) {
        if (editing) return;
        setProblem('');
        setPending(true);
        try {
            const run = record ? fromKifu(record, path) : snapshot && fromBatch(snapshot);
            if (!run) {
                setProblem(record ? '경로에 저장된 관측이 없습니다. 먼저 상세 기보에서 경로를 복원하세요.'
                    : '비교할 전체 일괄 결과가 없습니다. 같은 입력으로 다시 실행하세요.');
                return;
            }
            if (run.kind === 'batch') {
                const prepared = await entry(run.documents);
                if (prepared) run.checkpoints.unshift({ after: -1, kind: 'entry', state: prepared });
                else setProblem('입장 상태를 다시 계산하지 못했습니다. 사건과 종료 상태만 비교합니다.');
            }
            setRuns(previous => slot === 0 ? [run, previous[1]] : [previous[0], run]);
            setGroup(undefined); setLimit(20); setBasis(undefined); setVerdicts(undefined);
            setModelCoverage(previous => previous && (slot === 0 ? [null,previous[1]] : [previous[0],null]));
        } finally { setPending(false); }
    }
    async function importGoal(event: ChangeEvent<HTMLInputElement>) {
        const file = event.target.files?.[0];
        event.target.value = '';
        if (!file) return;
        setProblem('');
        if (file.size > 3_000_000) { setProblem('3 MB 이하의 목표 분석 JSON을 사용하세요.'); return; }
        try {
            const raw = JSON.parse(await file.text());
            const parsed = analyzeConditionsSchema.parse(raw.request ?? raw);
            setGoal(parsed); setVerdicts(undefined);
        } catch { setProblem('목표 분석에서 내보낸 JSON을 읽지 못했습니다.'); }
    }
    async function evaluate() {
        if (!left || !right || !goal || editing) return;
        setPending(true); setVerdicts(undefined); setProblem('');
        try {
            const l = await analyze(goalInput(left, goal));
            const r = await analyze(goalInput(right, goal));
            setVerdicts([l?.kind === 'analysis_conditions' ? l : undefined, r?.kind === 'analysis_conditions' ? r : undefined]);
            if (!l || !r) setProblem('한쪽 실행의 목표를 다시 평가하지 못했습니다. 참가자 ID와 Runtime 오류를 확인하세요.');
        } catch (error) { setProblem(error instanceof Error ? error.message : '선택한 기보의 목표 재현 입력을 구성하지 못했습니다.'); }
        finally { setPending(false); }
    }
    function save() {
        if (!result) return;
        const blob = new Blob([JSON.stringify({ format: 'battlelab-run-comparison', version: 1, runs, comparison: result, basis, modelCoverage,
            goal: goal ? { goals: goal.goals, constraints: goal.constraints, verdicts } : undefined }, null, 2)], { type: 'application/json' });
        const url = URL.createObjectURL(blob);
        const link = document.createElement('a');
        link.href = url; link.download = 'battlelab-run-comparison.json'; link.click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    }

    return <section className="run-compare" aria-label="전투 실행 비교">
        <div className="kifu-controls">
            <Button size="compact" variant="outline" onClick={() => setShow(!show)} aria-expanded={show}>전투 실행 비교</Button>
        </div>
        {show && <>
            <p>기보에서 경로를 선택하거나 일괄 실행을 완료한 뒤 A/B에 담으세요. 다른 입력이나 Seed로 다시 실행해도 선택은 이 탭에서 유지됩니다.</p>
            <div className="run-compare-panes">{runs.map((run, index) => {
                const slot = index === 0 ? 'A' : 'B';
                const last = run?.kind === 'kifu' ? lineFrom(run.record, run.record.live.parent).at(-1) : undefined;
                return <section aria-label={`실행 ${slot}`} key={slot}>
                    <h3>실행 {slot}</h3>
                    <p>{run ? `Seed ${run.seed} · ${run.events.length}개 사건 · ${run.kind === 'batch' ? '일괄' : '기보'}${last ? ' · ' + (last.name || last.action.skill) : ''}` : '아직 선택하지 않음'}</p>
                    <div className="kifu-controls">
                        <Button size="compact" variant="outline" disabled={editing || !canCapture}
                            onClick={() => void capture(index === 0 ? 0 : 1)}>현재 실행을 {slot}에 담기</Button>
                        {run && <Button size="compact" variant="outline" disabled={editing} onClick={() => void open(run)}>상세 기보 {slot} 열기</Button>}
                    </div>
                </section>;
            })}</div>
            {problem && <p role="alert">{problem}</p>}
            {result && left && right && <>
                {basis === 'growth_and_plan' && <p role="note">성장·장비와 행동 계획을 함께 바꾼 비교입니다.</p>}
                <p>표시된 차이는 기록에서 관찰한 분기이며 실패 원인을 확정하지 않습니다. 기보의 쿨타임·스택·게이지 등은 양쪽에서 확보한 체크포인트로 비교합니다.
                    일괄 실행에는 중간 상태 스냅샷이 없으므로 중간 수치는 사건 값이 있는 만큼만 확인할 수 있습니다.</p>
                {result.approximate && <p role="note">긴 기록은 근거리에서 같은 사건을 맞췄습니다. 여러 최적 정렬 중 하나를 증명하지 않습니다.</p>}
                {!!result.coverage.some(Boolean) && <p role="note">미산정 공격 접촉: A {result.coverage[0]}건 / B {result.coverage[1]}건. 기록된 HP 차이가 실제 피해량 전체를 뜻하지 않습니다.</p>}
                <details><summary>편성 및 입력 차이 ({result.inputs.length}개)</summary>
                    <DeltaTable rows={result.inputs}/>
                    <p>A 참가자: {left.checkpoints[0]?.state.units.map(unit => `${unit.id} (${unit.definitionId})`).join(', ')} /
                        B 참가자: {right.checkpoints[0]?.state.units.map(unit => `${unit.id} (${unit.definitionId})`).join(', ')}</p>
                </details>
                <StateComparison title="입장 상태 및 스탯 차이" points={result.initial}/>
                <p>최초 행동 순서 차이: {result.firstOrder ? `${result.firstOrder.ordinal}번째 실행 행동` : '관측한 범위에서 없음'}</p>
                {result.firstOrder && <div className="run-compare-panes"><EventView brief item={result.firstOrder.left}/><EventView brief item={result.firstOrder.right}/></div>}
                <p>최초 행동 내용 차이: {result.firstAction >= 0 ? '있음' : '관측한 범위에서 없음'} ·
                    최초 사건 차이: {result.firstEvent >= 0 ? '있음' : '관측한 범위에서 없음'}</p>
                {result.firstEvent >= 0 && <Button size="compact" variant="outline" onClick={() => setGroup(result.firstEvent)}>최초 사건 차이 열기</Button>}
                {result.firstState ? <StateComparison title="입장 이후 최초 대응 상태 차이" points={result.firstState}/> :
                    <p className="muted">입장 이후 같은 사건 경계에서 확인한 상태 차이 없음 (관측 없는 지점은 판정하지 않음)</p>}
                <DamageTotals left={left} right={right}/>
                {modelCoverage ? <section aria-label="저장된 비교 모델 적용 범위">
                    <h4>실행 A</h4><ComparisonModelCoverage coverage={modelCoverage[0] ?? undefined}/>
                    <h4>실행 B</h4><ComparisonModelCoverage coverage={modelCoverage[1] ?? undefined}/>
                </section> : <p className="muted">평가 당시 모델 메타데이터 없음 · 확인 불가</p>}
                <StateComparison title="마지막으로 관측된 상태 비교" points={result.final}/>
                <p>전투 결과: A {stageBattleStatus(left.checkpoints.at(-1)?.state) ?? format(result.outcomes.left)} / B {stageBattleStatus(right.checkpoints.at(-1)?.state) ?? format(result.outcomes.right)}</p>
                <div className="kifu-controls">
                    <label>목표 분석 JSON <input type="file" accept=".json,application/json" disabled={editing} onChange={event => void importGoal(event)}/></label>
                    <Button size="compact" variant="outline" disabled={editing || !goal} onClick={() => void evaluate()}>두 실행의 목표 다시 평가</Button>
                    <Button size="compact" variant="outline" onClick={save}>실행 비교 JSON 내보내기</Button>
                </div>
                <p className="muted">목표는 가져온 조건을 양쪽의 기록된 직접 행동과 Seed로 다시 평가합니다. 정확 모드의 확률 분기를 강제로 복원하는 기능은 아닙니다.</p>
                {goal && <p>목표: {goal.goals.map(item => item.name).join(', ')}</p>}
                {verdicts && <p>목표 재평가: A {goalLabel(verdicts[0])} / B {goalLabel(verdicts[1])}</p>}
                {verdicts?.map((verdict, i) => verdict?.stage && <section key={i} aria-label={i ? '실행 B 스테이지' : '실행 A 스테이지'}>
                    <h4>{i ? '실행 B' : '실행 A'}</h4><PveStageSummary result={verdict}/>
                </section>)}
                <details open={group !== undefined ? true : undefined}><summary>행동 연쇄 나란히 보기</summary>
                    <table className="run-compare-table"><thead><tr><th scope="col">구간</th><th scope="col">실행 A</th><th scope="col">실행 B</th></tr></thead>
                        <tbody>{result.groups.slice(0, limit).map((row, index) => <tr key={index} data-different={row.events.some(event => event.changed)}>
                            <th scope="row"><button type="button" onClick={() => setGroup(index)}>{row.kind === 'entry' ? '첫 행동 전' : `행동 ${index}`}</button></th>
                            <td><EventView brief item={row.action?.left}/></td><td><EventView brief item={row.action?.right}/></td>
                        </tr>)}</tbody></table>
                    {limit < result.groups.length && <Button size="compact" variant="outline" onClick={() => setLimit(limit + 20)}>행동 더 보기</Button>}
                </details>
                {active && <section aria-label="분기 사건">
                    <h3>선택한 구간의 사건 비교</h3>
                    {aBoundary && bBoundary && <>
                        <StateComparison title="사건 전 가장 가까운 상태" points={{ left: aBoundary.before, right: bBoundary.before,
                            differences: stateDeltas(aBoundary.before?.state, bBoundary.before?.state) }}/>
                        <StateComparison title="사건 후 가장 가까운 상태" points={{ left: aBoundary.after, right: bBoundary.after,
                            differences: stateDeltas(aBoundary.after?.state, bBoundary.after?.state) }}/>
                    </>}
                    <table className="run-compare-table"><thead><tr><th scope="col">실행 A</th><th scope="col">실행 B</th></tr></thead>
                        <tbody>{active.events.map((row, index) => <tr key={index} data-different={row.changed}>
                            <td><EventView item={row.left}/></td><td><EventView item={row.right}/></td>
                        </tr>)}</tbody></table>
                    <p className="muted">행동과 사건의 종류·참가자·스킬 등으로 정렬합니다. 기록마다 다른 내부 ID는 차이 판정에서 제외합니다.</p>
                </section>}
            </>}
        </>}
    </section>;
}
