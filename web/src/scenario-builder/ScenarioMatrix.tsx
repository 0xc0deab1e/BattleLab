import { useMemo, useState } from 'react';
import { resolveScenario } from '../content-library/library';
import { analyzeConditionsSchema, type Catalog, type Document, type Rational } from '../contracts/protocol';
import { Button } from '../shared/ui';
import type { Run } from '../simulator/compare';
import { summarizeContributions } from '../simulator/contributions';
import type { Comparison } from '../workspace/model';
import type { Draft } from './draft';
import type { GoalRequest, GoalResult, GoalSheet } from './GoalAnalysis';
import type { ComparisonBattle } from './GrowthBattle';
import { pveOpenings } from './pveGoals';
import { PveStageSummary } from './PveStageSummary';
import { stageBattleStatus } from './stageBattleModel';
import { captureTeam, matrixConditionDetail, scenarioMetadata, validMatrixSeed, validTurns, withTeam, type Lineup } from './scenarioMatrixModel';

type BattleCase = { name: string; documents: Document[]; seed: string; turns: string; depth: string; mode: 'seed' | 'exact';
    goals: GoalSheet['goals']; constraints: GoalSheet['constraints'] };
type Cell = ComparisonBattle & { documents?: Document[]; goal?: GoalResult; request?: GoalRequest; goalError?: string };
type Report = { scenarios: BattleCase[]; candidates: Lineup[]; cells: Cell[][] };
const limit = 4;
const stringify = (value: Rational) => value.denominator === '1' ? value.numerator : `${value.numerator}/${value.denominator}`;

function goalState(cell: Cell) {
    const stats = cell.goal?.statistics;
    if (!stats) return cell.request || cell.goalError ? '목표 평가 실패' : '목표 없음';
    if ('successLowerBound' in stats) {
        const bounds = `성공 ${stringify(stats.successLowerBound)}~${stringify(stats.successUpperBound)}`;
        return `${bounds} · 제약 제외 ${stringify(stats.constraintExcluded)} · 미확정 ${stringify(stats.indeterminate)} · 미탐색 ${stringify(stats.unexplored)}${stats.complete ? '' : ' · 일부 평가'}`;
    }
    return `충족 ${stats.successPaths} · 실패 ${stats.failurePaths} · 제약 제외 ${stats.constraintExcludedPaths} · 미확정 ${stats.indeterminatePaths}${stats.complete ? '' : ' · 일부 평가'}`;
}
function fullyPasses(cell: Cell) {
    const stats = cell.goal?.statistics;
    if (!stats?.complete || !cell.run || cell.error || cell.goalError) return false;
    if ('successLowerBound' in stats) return stats.successLowerBound.numerator === stats.successLowerBound.denominator;
    return stats.successPaths > 0 && !stats.failurePaths && !stats.indeterminatePaths && !stats.constraintExcludedPaths &&
        !stats.incompletePaths && !stats.policyRejectedPaths && !stats.noValidActionPaths;
}

function battleState(run: Run, team: string) {
    const state = run.checkpoints.at(-1)?.state;
    const units = state?.units.filter(unit => unit.team === team) ?? [];
    const sums = summarizeContributions(run.events);
    const dealt = units.reduce((n, row) => n + (sums.totals.dealt[row.id] ?? 0), 0);
    const uncertain = sums.unmappedDamage || units.some(row => sums.unknown.dealt[row.id]);
    const outcome = stageBattleStatus(state) ?? (run.outcome?.kind === 'victory' ? (run.outcome.team === team ? '승리' : '패배')
        : run.outcome?.kind === 'draw' ? '무승부' : run.outcome?.kind === 'stage_turn_limit_failed'
            ? '스테이지 실패 · 콘텐츠 제한 도달' : '분석 턴 한도 · 미확정');
    return `정산 HP 피해 ${dealt.toLocaleString('ko-KR')}${uncertain ? ' + 미산정' : ''} · 아군 생존 ${units.filter(u => u.hp > 0).length}/${units.length} · ${outcome}`;
}

export function ScenarioMatrix({ draft, catalog, documents, editorDocuments, sheet, busy, simulate, analyze, open, restore, openEditor, replay }: {
    draft: Draft; catalog?: Catalog; documents?: Document[]; editorDocuments: Document[]; sheet: GoalSheet; busy: boolean;
    simulate: (docs: Document[]) => Promise<ComparisonBattle>;
    analyze: (request: GoalRequest) => Promise<GoalResult | undefined>;
    open: (comparison: Comparison) => void;
    restore: (lineup: Draft) => void;
    openEditor: (docs: Document[]) => void;
    replay: (docs: Document[]) => void;
}) {
    const [team, setTeam] = useState('');
    const side = draft.teams.includes(team) ? team : draft.teams[0];
    const [retainPolicy, setRetainPolicy] = useState(false);
    const [name, setName] = useState('');
    const [caseName, setCaseName] = useState('');
    const [candidates, setCandidates] = useState<Lineup[]>([]);
    const [scenarios, setScenarios] = useState<BattleCase[]>([]);
    const [preset, setPreset] = useState(pveOpenings[0].id);
    const [seedType, setSeedType] = useState<'shared' | 'individual'>('individual');
    const [commonSeed, setCommonSeed] = useState('12');
    const [report, setReport] = useState<Report>();
    const [running, setRunning] = useState(false);
    const [error, setError] = useState('');
    const locked = busy || running;
    const editorHasScenario = useMemo(() => {
        try { return Boolean(scenarioMetadata(editorDocuments)); }
        catch { return false; }
    }, [editorDocuments]);
    function fromCurrent(input?: Document[]) {
        if (!input || scenarios.length >= limit) return;
        try { addCase(input, caseName.trim() || `전투 ${scenarios.length + 1}`, sheet.goals, sheet.constraints); }
        catch (problem) { setError((problem as Error).message); }
    }
    function addCandidate() {
        if (!catalog || candidates.length >= limit) return;
        try {
            if (candidates.some(row => row.team !== side)) throw new Error('모든 편성 후보가 같은 진영이어야 합니다.');
            const candidate = captureTeam(name.trim() || `편성 ${candidates.length + 1}`, side, draft, catalog, retainPolicy ? documents : undefined);
            setCandidates(list => [...list, candidate]); setName(''); setError(''); setReport(undefined);
        } catch (problem) { setError((problem as Error).message); }
    }
    function addCase(input: Document[], title: string, goals: GoalSheet['goals'], constraints: GoalSheet['constraints'], depth?: number) {
        const { seed, turns } = scenarioMetadata(input);
        setScenarios(old => [...old, { name: title, documents: input, seed, turns, depth: depth === undefined ? turns : String(depth),
            goals, constraints, mode: 'seed' }]);
        setCaseName(''); setError(''); setReport(undefined);
    }
    async function fromLibrary() {
        const active = pveOpenings.find(row => row.id === preset);
        if (!active || scenarios.length >= limit) return;
        setRunning(true);
        try {
            const resolved = await resolveScenario('outerplane', active.id);
            addCase(resolved.documents, active.name, active.goals, [], active.depth);
        } catch (problem) { setError((problem as Error).message); }
        finally { setRunning(false); }
    }
    function patch(i: number, update: Partial<BattleCase>) {
        setScenarios(list => list.map((row, j) => i === j ? { ...row, ...update } : row));
        setReport(undefined);
    }
    async function evaluate() {
        setRunning(true); setError(''); setReport(undefined);
        const cells: Cell[][] = scenarios.map(() => []);
        const next = { scenarios, candidates, cells };
        try {
            for (let index = 0; index < scenarios.length; index++) {
                const scenario = scenarios[index];
                for (const candidate of candidates) {
                    const row: Cell = {};
                    cells[index].push(row);
                    try {
                        row.documents = withTeam(scenario.documents, candidate, seedType === 'shared' ? commonSeed : scenario.seed, scenario.turns);
                    } catch (problem) {
                        row.error = (problem as Error).message;
                        continue;
                    }
                    try { Object.assign(row, await simulate(row.documents)); }
                    catch (problem) { row.error = (problem as Error).message; }
                    if (scenario.goals.length) {
                        try {
                            row.request = analyzeConditionsSchema.parse({
                                op: 'analyze_conditions', mode: scenario.mode, documents: row.documents,
                                ...matrixConditionDetail(scenario.mode, row.documents),
                                horizon: { maxDepth: Number(scenario.depth) }, goals: scenario.goals,
                                constraints: scenario.constraints, budget: { maxNodes: 1200,
                                    ...(scenario.mode === 'exact' ? { maxAttempts: 1000, maxSplits: 64 } : {}) }
                            });
                            row.goal = await analyze(row.request);
                            if (!row.goal) row.goalError = '이 조건에 대한 Runtime 목표 결과가 없습니다.';
                        } catch (problem) { row.goalError = (problem as Error).message; }
                    }
                }
            }
        } finally { setReport(next); setRunning(false); }
    }
    function comparison(i: number, j: number) {
        const first = report?.cells[i]?.[0], other = report?.cells[i]?.[j];
        if (first?.run && other?.run)
            open({ kind: 'comparison', runs: [first.run, other.run], goal: first.request,
                verdicts: first.request ? [first.goal, other.goal] : undefined });
    }
    const ready = candidates.length > 0 && scenarios.length > 1 && scenarios.every(row =>
        validTurns(row.turns) && (!row.goals.length || validTurns(row.depth)) &&
        (seedType === 'shared' ? validMatrixSeed(commonSeed) : validMatrixSeed(row.seed)));
    return <details className="panel" aria-label="복수 시나리오 비교">
        <summary>복수 시나리오 비교</summary>
        <div className="builder-body">
            <p className="muted">아군의 스탯·성장·장비를 고정합니다. 기본값은 전투별 상대, 시작 자원과 기록 행동을 유지합니다.
                아군 진영과 참가자 ID가 일치해야 합니다.</p>
            <fieldset disabled={locked}>
                <legend>아군 편성 후보</legend>
                <label>공통 진영 <select aria-label="공통 진영" value={side} onChange={event => setTeam(event.target.value)}>
                    {draft.teams.map(id => <option key={id}>{id}</option>)}
                </select></label>
                <label>편성 후보 이름 <input aria-label="편성 후보 이름" maxLength={60} value={name} onChange={event => setName(event.target.value)}/></label>
                <label><input type="checkbox" checked={retainPolicy} onChange={event => setRetainPolicy(event.target.checked)}/>
                    기록된 아군 행동도 고정</label>
                <Button type="button" size="compact" disabled={!catalog || candidates.length >= limit || retainPolicy && !documents}
                    onClick={addCandidate}>현재 아군 담기</Button>
                <ol>{candidates.map((row, i) => <li key={i}>{row.name} · {row.team} · {row.fighters.map(fighter => fighter.id).join(', ')}{row.actions && ` · 행동 ${row.actions.length}개 고정`}{' '}
                    <Button type="button" size="compact" variant="ghost" disabled={!catalog ||
                        !row.definitions.every(doc => catalog.documents.some(current => current.file === doc.file && current.source === doc.source))}
                        onClick={() => restore(row.draft)}>초안 복원</Button>{' '}
                    <Button type="button" size="compact" variant="ghost" aria-label={row.name + ' 편성 제거'} onClick={() => {
                        setCandidates(rows => rows.filter((_, j) => i !== j)); setReport(undefined);
                    }}>제거</Button>
                </li>)}</ol>
            </fieldset>
            <fieldset disabled={locked}>
                <legend>비교할 전투 조건</legend>
                <label>전투 조건 이름 <input aria-label="전투 조건 이름" maxLength={60} value={caseName} onChange={event => setCaseName(event.target.value)}/></label>
                <Button type="button" size="compact" disabled={!documents || scenarios.length >= limit} onClick={() => fromCurrent(documents)}>현재 전투 조건 담기</Button>
                {editorHasScenario && <Button type="button" size="compact" variant="outline" disabled={scenarios.length >= limit}
                    onClick={() => fromCurrent(editorDocuments)}>열어 둔 DSL 전투 담기</Button>}
                <label>공개 PvE 조건 <select aria-label="공개 PvE 조건" value={preset} onChange={event => setPreset(event.target.value)}>
                    {pveOpenings.map(row => <option key={row.id} value={row.id}>{row.name}</option>)}
                </select></label>
                <Button type="button" size="compact" disabled={scenarios.length >= limit} onClick={() => void fromLibrary()}>공개 전투 조건 담기</Button>
                <div className="builder-tools">
                    <label>Seed 설정 <select aria-label="Seed 설정" value={seedType}
                        onChange={event => { setSeedType(event.target.value === 'shared' ? 'shared' : 'individual'); setReport(undefined); }}>
                        <option value="individual">전투별 Seed</option><option value="shared">공통 Seed</option>
                    </select></label>
                    {seedType === 'shared' && <label>공통 Seed <input aria-label="공통 Seed" inputMode="numeric" value={commonSeed}
                        onChange={event => { setCommonSeed(event.target.value); setReport(undefined); }}/></label>}
                </div>
                {scenarios.map((row, i) => <details key={i}>
                    <summary>{row.name} · {row.goals.length}목표 · {row.constraints.length}제약</summary>
                    <p>{row.goals.map(goal => goal.name).join(' · ') || '설정한 목표 없음'}
                        {row.constraints.length > 0 && ` / 제약: ${row.constraints.map(goal => goal.name).join(' · ')}`}</p>
                    <div className="builder-tools">
                        {seedType === 'individual' && <label>Seed <input aria-label={row.name + ' Seed'} inputMode="numeric"
                            value={row.seed} onChange={event => patch(i, { seed: event.target.value })}/></label>}
                        <label>분석 턴 한도 <input aria-label={row.name + ' 턴 한도'} inputMode="numeric"
                            value={row.turns} onChange={event => patch(i, { turns: event.target.value })}/></label>
                        {row.goals.length > 0 && <>
                            <label>평가 깊이 <input aria-label={row.name + ' 평가 깊이'} inputMode="numeric"
                                value={row.depth} onChange={event => patch(i, { depth: event.target.value })}/></label>
                            <label>목표 평가 <select aria-label={row.name + ' 목표 평가'} value={row.mode}
                                onChange={event => patch(i, { mode: event.target.value === 'exact' ? 'exact' : 'seed' })}>
                                <option value="seed">Seed 경로 탐색</option><option value="exact">Exact 첫 유효 행동</option>
                            </select></label>
                        </>}
                        <Button type="button" size="compact" variant="outline" onClick={() => patch(i, {
                            goals: sheet.goals, constraints: sheet.constraints
                        })}>현재 목표·제약 가져오기</Button>
                        <Button type="button" size="compact" variant="ghost" onClick={() => {
                            setScenarios(rows => rows.filter((_, j) => j !== i)); setReport(undefined);
                        }}>조건 제거</Button>
                    </div>
                </details>)}
                <p className="muted">시나리오 2~4개, 후보 1~4개 · 목표와 제약은 현재 분석 화면에서 편집 후 가져올 수 있습니다.</p>
                <Button type="button" size="compact" disabled={!ready} onClick={() => void evaluate()}>전투 조건 비교 실행</Button>
            </fieldset>
            {error && <p role="alert">{error}</p>}
            {running && <p role="status">전투 조건을 처리하는 중입니다.</p>}
            {report && <section aria-label="복수 시나리오 결과">
                <div style={{ overflowX: 'auto' }}><table className="run-compare-table">
                    <thead><tr><th>전투 조건</th>{report.candidates.map((row, j) => <th key={j}>{row.name}</th>)}</tr></thead>
                    <tbody>{report.scenarios.map((scenario, i) => <tr key={i}><th>{scenario.name}</th>
                        {report.cells[i].map((cell, j) => <td key={j}>
                            <div>
                                <strong>기록 행동 일괄 실행</strong>
                                {!!cell.run && <p>{battleState(cell.run, report.candidates[j].team)}</p>}
                                {cell.error && <p>일괄 실행 실패 · {cell.error}</p>}
                            </div>
                            <div>
                                <strong>{!scenario.goals.length ? '별도 목표 평가' : scenario.mode === 'seed'
                                    ? '별도 목표 평가 · Seed 경로 탐색' : '별도 목표 평가 · Exact 첫 유효 행동'}</strong>
                                <p>{goalState(cell)}</p>
                                <PveStageSummary result={cell.goal}/>
                                {cell.goalError && <p>{cell.goalError}</p>}
                            </div>
                            {cell.documents && <Button type="button" size="compact" variant="outline" disabled={locked}
                                onClick={() => openEditor(cell.documents!)}>전투 입력 열기</Button>}
                            {cell.run && cell.documents && <Button type="button" size="compact" variant="outline" disabled={locked}
                                onClick={() => replay(cell.documents!)}>같은 입력으로 기보 재생</Button>}
                            {j > 0 && report.cells[i][0]?.run && cell.run && <Button type="button" size="compact" variant="outline" disabled={locked}
                                onClick={() => comparison(i, j)}>첫 후보와 기보 A/B</Button>}
                        </td>)}</tr>)}</tbody>
                </table></div>
                {report.candidates.map((row, j) => {
                    const count = report.cells.filter(cells => cells[j] && fullyPasses(cells[j])).length;
                    return <p key={j}>{row.name} · {count === report.scenarios.length ? '모든 전투' : `${count}/${report.scenarios.length} 전투`}에서 목표 충족 확인</p>;
                })}
                <p className="muted">정산 피해·생존은 기록된 행동 계획의 한 실행입니다. 별도 목표 평가는 기록 행동 이후 Seed에서 유효 경로를 탐색하거나, Exact에서 첫 유효 행동을 선택합니다. 목표 결과는 위 기보 한 편의 판정이 아니며 종합 점수로 합산하지 않습니다.</p>
            </section>}
        </div>
    </details>;
}
