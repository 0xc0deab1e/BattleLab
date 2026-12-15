import { BattleBoundaryReport, BoundaryAxisEditor, emptyBoundaryAxis, parseBoundaryAxis, type BoundaryAxis } from './BattleBoundaries';
import { DamageObjectiveEditor, DamageObjectiveSummary, emptyDamage, validDamage } from './DamageMetric';
import { useState, type FormEvent } from 'react';
import type { Catalog, Document, InverseSearchRequest as Request, InverseSearchResult as Result, BattleBoundaryRequest, BattleBoundaryResult, Rational } from '../contracts/protocol';
import { Button } from '../shared/ui';
import { AnalysisConditionSummary } from './GoalConditions';
import type { AnalysisLabels } from './analysisLabels';
import type { GoalActor, GoalRequest } from './GoalAnalysis';
import type { Draft, Participant } from './draft';
import { assembledStatBaseline, isVirtualStat, patchSkillLevels } from './training';
import type { ScopedSpec } from './SpecEvidence';

type Goal = Pick<GoalRequest, 'goals' | 'horizon' | 'constraints'>;
type Variable = Request['variables'][number];
type Field = Variable['field'];
type Choice = Extract<Request['policy'], { kind: 'priorities' }>['actors'][number]['choices'][number];
const fields = { speed: '속도', initial_gauge: '초기 게이지', initial_ap: '초기 AP',
    attack: '공격력', defense: '방어력', skill_level: '스킬 레벨' } satisfies Record<Field, string>;
const statKeys = { speed: 'speed', initial_gauge: 'gauge', initial_ap: 'ap', attack: 'attack', defense: 'defense' } as const;
const verdicts = { success: '성공', failure: '실패', undetermined: '미확정',
    constraint_excluded: '제약 제외', untested: '미탐색' } as const;
type Axis = { actorId: string; field: Field; skillId: string; input: 'values' | 'range';
    values: string; start: string; end: string; step: string };
type AxisChoice = Pick<Axis, 'actorId' | 'field' | 'skillId'>;
const axisKey = ({actorId, field, skillId}: AxisChoice) => JSON.stringify([actorId, field, field === 'skill_level' ? skillId : '']);
function makeAxis(choice: AxisChoice, draft: Draft, units: Catalog['units'], input: Axis['input'] = 'values'): Axis {
    const row = draft.participants.find(p => p.id === choice.actorId);
    const definition = units.find(u => u.id === row?.definition);
    const level = choice.field === 'skill_level';
    const maximum = level ? definition?.skills.find(s => s.id === choice.skillId)?.maxLevel : 2147483647;
    const stat = level ? undefined : statKeys[choice.field as keyof typeof statKeys];
    const raw = level ? (row?.levels[choice.skillId] || (maximum !== undefined ? '1' : undefined))
        : stat && (row?.stats[stat] || (stat === 'gauge' || stat === 'ap' ? '0' : definition?.defaults?.[stat]));
    const minimum = choice.field === 'speed' ? 0.000001 : level ? 1 : 0;
    const step = level ? 1 : 5;
    const empty = { ...choice, input, values: '', start: '', end: '', step: String(step) };
    if (!row || raw === undefined || maximum === undefined) return empty;
    // Do not round unrepresentable input values or use settled battle stats as a baseline.
    let current: number;
    try {
        current = finite(String(raw), minimum, maximum, level || !['speed', 'initial_gauge'].includes(choice.field));
    } catch { return empty; }
    const lower = current - step >= minimum ? current - step : current;
    const upper = current + step <= maximum ? current + step : current;
    const values = [...new Set([lower, current, upper])].map(n => String(Number(n.toFixed(6))));
    return { ...empty, values: values.join(', '), start: values[0], end: values[values.length - 1] };
}
type PriorityRow = Choice & { actorId: string };
export type InverseProps = { actors: GoalActor[]; display: AnalysisLabels; documents?: Document[]; goal?: Goal; busy: boolean;
    draft: Draft; units: Catalog['units']; run: (request: Request) => Promise<Result | undefined>;
    boundaryRun: (request: BattleBoundaryRequest) => Promise<BattleBoundaryResult | undefined>; equipment: Catalog['equipment'];
    spec?: ScopedSpec; save: (file: string, source: string) => void; updateDraft: (draft: Draft) => void; runBattle: () => void };
type Report = { display: AnalysisLabels; objectiveKey?: string; result: Result; original: Draft; units: Catalog['units'] };
const rational = ({ numerator, denominator }: Rational) => denominator === '1' ? numerator : numerator + '/' + denominator;
const tuple = (row: string[]) => row.join(' / ');
const key = (row: string[]) => JSON.stringify(row);
const tokens = (s: string) => s.trim().split(/[\s,]+/).filter(Boolean);
const canonicalSeed = (s: string) => {
    if (!/^\d{1,20}$/.test(s) || BigInt(s) > 18446744073709551615n) throw new Error('Seed는 uint64 정수입니다.');
    return BigInt(s).toString();
};
function finite(s: string, min: number, max: number, integral = false) {
    if (!/^\d+(?:\.\d{1,6})?$/.test(s.trim())) throw new Error('후보·한도에 유효한 수를 입력하세요 (소수 최대 6자리).');
    const n = Number(s);
    if (!Number.isFinite(n) || n < min || n > max || integral && !Number.isInteger(n))
        throw new Error('수치 범위 또는 정수 조건을 확인하세요.');
    return n;
}

function percentageThreshold(raw: string): Rational {
    finite(raw, 0.000001, 100);
    const [whole, fraction = ''] = raw.trim().split('.');
    return { numerator: BigInt(whole + fraction).toString(),
        denominator: (100n * 10n ** BigInt(fraction.length)).toString() };
}

function parseVariables(axes: Axis[], actors: GoalActor[]): Variable[] {
    const variables = axes.map(axis => {
        const actor = actors.find(a => a.id === axis.actorId);
        if (!actor) throw new Error('변수의 참가자를 선택하세요.');
        const skill = actor.skills.find(s => s.id === axis.skillId);
        if (axis.field === 'skill_level' && !skill) throw new Error('변경할 스킬을 선택하세요.');
        const integral = axis.field !== 'speed' && axis.field !== 'initial_gauge';
        const minimum = axis.field === 'speed' ? 0.000001 : axis.field === 'skill_level' ? 1 : 0;
        const maximum = axis.field === 'skill_level' ? skill!.maxLevel : 2147483647;
        const spec = axis.field === 'skill_level' ? { field: axis.field, skillId: skill!.id } : { field: axis.field };
        const value = (raw: string) => finite(raw, minimum, maximum, integral);
        if (axis.input === 'values') {
            const values = tokens(axis.values).map(value);
            if (!values.length || values.length > 64) throw new Error('축마다 후보를 1~64개 입력하세요.');
            return { actorId: actor.id, ...spec, values };
        }
        const start = value(axis.start), end = value(axis.end), step = finite(axis.step, integral ? 1 : 0.000001, maximum, integral);
        if (end < start) throw new Error('범위의 최댓값은 최솟값 이상이어야 합니다.');
        return { actorId: actor.id, ...spec, range: { start, end, step } };
    });
    const unique = variables.map(v => JSON.stringify([v.actorId, v.field, 'skillId' in v ? v.skillId : '']));
    if (new Set(unique).size !== unique.length) throw new Error('같은 참가자의 동일 스탯 또는 스킬을 중복 지정할 수 없습니다.');
    return variables;
}

function decimalTicks(value: number) {
    // The input parser limits precision to 6 digits. Integer ticks avoid double
    // rounding at inclusive range boundaries (e.g. 0.1..0.3 at 0.1).
    return BigInt(value.toFixed(6).replace('.', ''));
}

function gridSize(variables: Variable[]) {
    const counts = variables.map(v => {
        const count = 'range' in v
            ? (decimalTicks(v.range.end) - decimalTicks(v.range.start)) / decimalTicks(v.range.step) + 1n
            : BigInt(new Set(v.values).size);
        if (count > 64n) throw new Error('축마다 후보가 최대 64개입니다. 해당 축의 범위를 줄이거나 간격을 늘리세요.');
        return count;
    });
    return { counts, total: counts.reduce((a, b) => a * b, 1n) };
}

function searchBudget(mode: 'seed' | 'exact', nodes: string, combinations: string, seedLimit: string,
    seedCount: number, attempts: string, total: bigint) {
    const maxNodes = finite(nodes, 1, 5000, true);
    const maxCombinations = finite(combinations, 1, 256, true);
    const planned = Number(total < BigInt(maxCombinations) ? total : BigInt(maxCombinations));
    const repetitions = mode === 'seed' ? Math.min(seedCount, finite(seedLimit, 1, 64, true)) : finite(attempts, 1, 5000, true);
    const maxWork = mode === 'seed' ? 2000000 : 20000000;
    return { maxNodes, maxCombinations, planned, maxWork, work: planned * repetitions * maxNodes,
        safeCombinations: Math.floor(maxWork / (Math.max(1, repetitions) * maxNodes)) };
}

function originalValue(row: Participant, variable: Pick<Axis, 'field' | 'skillId'> | Variable, units: Catalog['units']) {
    const defaults = units.find(u => u.id === row.definition)?.defaults;
    if (variable.field === 'skill_level' && 'skillId' in variable) return row.levels[variable.skillId] || '1 (기본)';
    if (variable.field === 'skill_level') return '미확인';
    const field = statKeys[variable.field];
    return row.stats[field] || (field === 'gauge' || field === 'ap' ? '0 (기본)' :
        defaults?.[field] === undefined ? '미표시 (정의 기본값)' : String(defaults[field]) + ' (기본)');
}

// Report values originate from the Runtime. Use the authored stat/level input,
// not a settled combat value, so entry effects and equipment run just once.
function patchDraft(draft: Draft, variables: Variable[], values: string[]): Draft {
    return { ...draft, participants: draft.participants.map(original => {
        const row = { ...original, stats: { ...original.stats }, levels: { ...original.levels } };
        if (original.imported && variables.some(v =>
            v.actorId === original.id && v.field !== 'skill_level' && isVirtualStat(statKeys[v.field]))) {
            row.assembledBaseline = assembledStatBaseline(original);
        }
        variables.forEach((v, i) => {
            if (v.actorId !== row.id) return;
            if (v.field === 'skill_level') Object.assign(row, patchSkillLevels(original, { ...row.levels, [v.skillId]: values[i] }));
            else row.stats[statKeys[v.field]] = values[i];
        });
        return row;
    }) };
}

const sameDocuments = (a: Document[], b?: Document[]) => a.length === b?.length &&
    a.every((d, i) => d.file === b[i].file && d.source === b[i].source);
function changedDraft(a: Draft, b: Draft) { return JSON.stringify(a) !== JSON.stringify(b); }

export function InverseAnalysis({ actors, display, documents, goal, busy, draft, units, run, save, updateDraft, runBattle, spec, boundaryRun, equipment }: InverseProps) {
    const [axes, setAxes] = useState<Axis[]>([]);
    const [boundary, setBoundary] = useState(false);
    const [boundaryAxis, setBoundaryAxis] = useState<BoundaryAxis>(emptyBoundaryAxis);
    const [strategy, setStrategy] = useState<'uniform' | 'adaptive'>('uniform');
    const [boundaryReport, setBoundaryReport] = useState<{ result: BattleBoundaryResult; request: BattleBoundaryRequest }>();
    const activeBoundaryAxis = boundaryAxis.actorId || !actors.length ? boundaryAxis : { ...boundaryAxis, actorId: actors[0].id };

    const choices = actors.flatMap(actor => [
        ...(Object.keys(statKeys) as Exclude<Field, 'skill_level'>[]).map(field => ({ actorId: actor.id, field, skillId: '' })),
        ...actor.skills.map(skill => ({ actorId: actor.id, field: 'skill_level' as const, skillId: skill.id }))
    ]);
    const visibleAxes = axes.length ? axes : [makeAxis(choices[0] ?? { actorId: '', field: 'speed', skillId: '' }, draft, units)];
    const available = (index: number) => {
        const used = new Set(visibleAxes.filter((_, i) => i !== index).map(axisKey));
        return choices.filter(choice => !used.has(axisKey(choice)));
    };
    const nextChoice = available(-1)[0];
    const [useDamage, setUseDamage] = useState(false);
    const [damage, setDamage] = useState(emptyDamage);
    const [inverseMode, setMode] = useState<'seed' | 'exact'>('seed');
    const mode = boundary ? 'seed' : inverseMode;
    const [seeds, setSeeds] = useState('');
    const [policy, setPolicy] = useState<Request['policy']['kind']>('first_legal');
    const [priorities, setPriorities] = useState<PriorityRow[]>([]);
    const [extraConstraints, setConstraints] = useState<GoalRequest['goals']>([]);
    const sharedConstraints = goal?.constraints ?? [];
    const constraints = [...sharedConstraints, ...extraConstraints];
    const [minSuccess, setMinSuccess] = useState('100');
    const [nodes, setNodes] = useState('100');
    const [combinations, setCombinations] = useState('32');
    const [seedLimit, setSeedLimit] = useState('64');
    const [attempts, setAttempts] = useState('64');
    const [splits, setSplits] = useState('64');
    const [message, setMessage] = useState('');
    const [running, setRunning] = useState(false);
    const [report, setReport] = useState<Report>();
    const [selected, select] = useState<string[]>();
    const [applied, setApplied] = useState<{ before: Draft; after: Draft }>();
    const locked = busy || running;
    const grid = (() => {
        try {
            if (boundary) {
                const { count } = parseBoundaryAxis(activeBoundaryAxis, actors);
                return { data: { counts: [BigInt(count)], total: BigInt(count) } };
            }
            return { data: gridSize(parseVariables(visibleAxes, actors)) };
        } catch (error) { return { error: (error as Error).message }; }
    })();
    const budgetPreview = (() => {
        if (!grid.data) return undefined;
        try {
            return searchBudget(mode, nodes, combinations, seedLimit, tokens(seeds || draft.seed).length, attempts, grid.data.total);
        } catch { return undefined; }
    })();
    const overGrid = !!grid.data && grid.data.total > 256n;
    const boundaryTurns = boundary && budgetPreview && goal
        ? budgetPreview.planned * tokens(seeds || draft.seed).length * goal.horizon.maxDepth : 0;
    const overBudget = !!budgetPreview && (budgetPreview.work > budgetPreview.maxWork ||
        (boundary && (boundaryTurns > 8192 || budgetPreview.maxCombinations < 2)));
    const stale = !!report && (!sameDocuments(report.result.input.documents, documents) ||
        JSON.stringify(report.result.input.goals) !== JSON.stringify(goal?.goals) ||
        report.result.input.horizon.maxDepth !== goal?.horizon.maxDepth ||
        JSON.stringify(report.result.input.constraints ?? []) !== JSON.stringify(constraints) ||
        report.objectiveKey !== JSON.stringify(useDamage ? damage : undefined));
    const canRestore = !!applied && !changedDraft(applied.after, draft);
    const axisPatch = (index: number, patch: Partial<Axis>) => setAxes(visibleAxes.map((v, i) => i === index ? { ...v, ...patch } : v));
    const selectAxis = (index: number, choice?: AxisChoice) => {
        if (choice) axisPatch(index, makeAxis(choice, draft, units, visibleAxes[index].input));
    };
    const priorityPatch = (index: number, patch: Partial<PriorityRow>) => setPriorities(priorities.map((v, i) => i === index ? { ...v, ...patch } : v));
    const movePriority = (index: number, offset: number) => {
        const next = [...priorities];
        const target = index + offset;
        if (target < 0 || target >= next.length) return;
        [next[index], next[target]] = [next[target], next[index]];
        setPriorities(next);
    };
    const addConstraint = () => {
        const constraint = goal?.goals[0];
        if (constraint && constraints.length < 16) {
            const n = Array.from({length:17}, (_,i) => i+1).find(i => !constraints.some(c => c.name.startsWith('역탐색 추가 제약 ' + i + ' · ')));
            setConstraints([...extraConstraints, {...constraint, name: '역탐색 추가 제약 ' + n + ' · ' + constraint.name}]);
        }
    };

    async function submit(event: FormEvent) {
        event.preventDefault();
        if (!documents || !goal || locked) return;
        if (boundary) {
            let request: BattleBoundaryRequest;
            try {
                const { variable, count } = parseBoundaryAxis(activeBoundaryAxis, actors);
                const seedsForRun = tokens(seeds || draft.seed).map(canonicalSeed);
                const options = searchBudget('seed', nodes, combinations, seedLimit, seedsForRun.length, attempts, BigInt(count));
                if (options.maxCombinations < 2 || options.work > options.maxWork || boundaryTurns > 8192)
                    throw new Error('경계 탐색의 조합·노드·Seed·턴 예산을 확인하세요.');
                if (!seedsForRun.length || seedsForRun.length > 64 || new Set(seedsForRun).size !== seedsForRun.length)
                    throw new Error('서로 다른 Seed를 1~64개 입력하세요.');
                if (constraints.length > 16 || new Set([...goal.goals, ...constraints].map(row => row.name)).size !== goal.goals.length + constraints.length)
                    throw new Error('제약은 16개까지이며 이름을 중복할 수 없습니다.');
                request = { ...goal, op: 'find_battle_boundaries', mode: 'seed', documents, constraints, variable,
                    strategy, seeds: seedsForRun, minSuccess: percentageThreshold(minSuccess),
                    policy: policy === 'priorities' ? buildPriorities(priorities, actors) : { kind: policy },
                    budget: { maxNodes: options.maxNodes, maxCombinations: options.maxCombinations, maxSeeds: finite(seedLimit, 1, 64, true) } };
            } catch (error) {
                setMessage(error instanceof Error ? error.message : '입력을 확인하세요.');
                return;
            }
            setBoundaryReport(undefined); setMessage(''); setRunning(true);
            try {
                const result = await boundaryRun(request);
                if (result) setBoundaryReport({ request, result });
                else setMessage('변곡점 탐색에 실패했습니다. Runtime 오류를 확인하세요.');
            } finally { setRunning(false); }
            return;
        }
        let request: Request;
        try {
            const variables = parseVariables(visibleAxes, actors);
            const { total } = gridSize(variables);
            if (total > 256n) throw new Error('전체 후보는 256개까지입니다. 후보 목록이나 범위를 줄이세요.');
            const preview = searchBudget(mode, nodes, combinations, seedLimit, tokens(seeds || draft.seed).length, attempts, total);
            if (preview.work > preview.maxWork) throw new Error('실행 예산을 초과합니다. 조합·노드·Seed/시도 한도를 낮추세요.');
            const names = [...goal.goals,...constraints].map(row => row.name);
            if (constraints.length > 16 || new Set(names).size !== names.length)
                throw new Error('역탐색 제약은 공통 제약을 포함해 최대 16개이며 이름이 중복될 수 없습니다.');
            if (useDamage && !validDamage(damage.metric, actors, draft.teams))
                throw new Error('피해 목적함수의 출처·대상과 구간을 확인하세요.');
            const input = { op: 'inverse_search' as const, documents, variables, ...goal, constraints,
                minSuccess: percentageThreshold(minSuccess), ...(useDamage ? { objective: damage } : {}) };
            const budget = { maxNodes: preview.maxNodes, maxCombinations: preview.maxCombinations };
            const common = { ...input, policy: policy === 'priorities' ? buildPriorities(priorities, actors) : { kind: policy } };
            request = mode === 'seed'
                ? { ...common, mode, seeds: tokens(seeds || draft.seed).map(canonicalSeed),
                    budget: { ...budget, maxSeeds: finite(seedLimit, 1, 64, true) } }
                : { ...common, mode, budget: { ...budget, maxAttempts: finite(attempts, 1, 5000, true), maxSplits: finite(splits, 0, 1000, true) } };
            if (request.mode === 'seed' && (!request.seeds.length || request.seeds.length > 64 ||
                new Set(request.seeds).size !== request.seeds.length)) throw new Error('서로 다른 Seed를 1~64개 입력하세요.');
        } catch (error) {
            setMessage(error instanceof Error ? error.message : '입력을 확인하세요.'); return;
        }
        setReport(undefined); select(undefined); setMessage(''); setRunning(true);
        try {
            const result = await run(request);
            if (result) setReport({ result, objectiveKey: JSON.stringify(request.objective), original: draft, units, display });
            else setMessage('역탐색 실행에 실패했습니다. Runtime 오류 메시지를 확인하세요.');
        } finally { setRunning(false); }
    }

    function apply() {
        if (!report || !selected || stale || locked || applied) return;
        const after = patchDraft(draft, report.result.input.variables, selected);
        setApplied({ before: draft, after });
        updateDraft(after);
    }

    return <details className="mt-4">
        <summary>스탯 역탐색</summary>
        <section aria-label="스탯 역탐색" className="mt-3">
            <p>위 목표와 행동 깊이를 재사용합니다. 변수는 입장 효과 전 입력값이며, 실제 장비 조합으로 달성 가능한지는 별도로 확인해야 합니다.</p>
            <form onSubmit={submit}>
                <fieldset aria-label="역탐색 입력" disabled={locked || !documents || !goal}>
                    <label>분석 목적<select aria-label="분석 목적" value={boundary ? 'boundary' : 'inverse'} onChange={event => {
                        setBoundary(event.target.value === 'boundary'); setMessage('');
                    }}><option value="inverse">스탯 역탐색</option><option value="boundary">전투 결과 변곡점</option></select></label>
                    {boundary && <>
                        <BoundaryAxisEditor axis={activeBoundaryAxis} change={setBoundaryAxis} actors={actors} equipment={equipment} display={display}/>
                        <label>경계 탐색 방식<select aria-label="경계 탐색 방식" value={strategy} onChange={event => setStrategy(event.target.value as typeof strategy)}>
                            <option value="uniform">균등</option><option value="adaptive">적응형</option>
                        </select></label>
                    </>}
                    {!boundary && <><label><input type="checkbox" checked={useDamage} onChange={e => setUseDamage(e.target.checked)}/> 누적 정산 피해로도 순위 매기기</label>
                    {useDamage && <DamageObjectiveEditor value={damage} change={setDamage} actors={actors} teams={draft.teams} labels={display}/>}
                    {visibleAxes.map((axis, i) => {
                        const options = available(i);
                        const fieldsForActor = options.filter(choice => choice.actorId === axis.actorId);
                        const skills = fieldsForActor.filter(choice => choice.field === 'skill_level');
                        const current = draft.participants.find(row => row.id === axis.actorId);
                        const baseline = makeAxis(axis, draft, units, axis.input);
                        const axisAvailable = options.some(choice => axisKey(choice) === axisKey(axis));
                        const unit = axis.field === 'initial_gauge' ? ' (%p)' : '';
                        return <div className="builder-fields" key={i}>
                            <label>변수 {i + 1} 참가자<select aria-label={`변수 ${i + 1} 참가자`} value={axis.actorId} onChange={e => {
                                const rows = options.filter(choice => choice.actorId === e.target.value);
                                selectAxis(i, rows.find(choice => choice.field === axis.field) ?? rows[0]);
                            }}>
                                {!actors.some(actor => actor.id === axis.actorId) && <option value={axis.actorId} disabled>참가자 선택</option>}
                                {actors.map(a => <option key={a.id} value={a.id} disabled={!options.some(c => c.actorId === a.id)} title={a.id}>{display.actor(a.id)}</option>)}
                            </select></label>
                            <label>변수 {i + 1} 스탯<select aria-label={`변수 ${i + 1} 스탯`} value={axis.field} onChange={e => selectAxis(i, fieldsForActor.find(choice => choice.field === e.target.value))}>
                                {Object.entries(fields).map(([field, label]) => <option key={field} value={field}
                                    disabled={!fieldsForActor.some(choice => choice.field === field)}>{label}</option>)}
                            </select></label>
                            {axis.field === 'skill_level' && <label>변수 {i + 1} 스킬<select aria-label={`변수 ${i + 1} 스킬`} value={axis.skillId}
                                onChange={e => selectAxis(i, skills.find(choice => choice.skillId === e.target.value))}>
                                {!axisAvailable && <option value={axis.skillId} disabled>스킬 선택</option>}
                                {skills.map(s => <option key={s.skillId} value={s.skillId}>{display.skill(axis.actorId, s.skillId)}</option>)}
                            </select></label>}
                            <p className="muted">변수 {i + 1} 현재 입력: {current && axisAvailable
                                ? originalValue(current, axis, units) + unit : '확인되지 않음'}</p>
                            {baseline.values && axisAvailable && <Button type="button" variant="outline" size="compact"
                                onClick={() => axisPatch(i, baseline)}>변수 {i + 1} 현재값 기준으로 채우기</Button>}
                            <label>변수 {i + 1} 입력 방식<select aria-label={`변수 ${i + 1} 입력 방식`} value={axis.input} onChange={e => axisPatch(i, { input: e.target.value as Axis['input'] })}>
                                <option value="values">후보 목록</option><option value="range">최소·최대·간격</option>
                            </select></label>
                            {axis.input === 'values' ? <label>변수 {i + 1} 후보<input value={axis.values} placeholder="149, 150"
                                onChange={e => axisPatch(i, { values: e.target.value })}/></label> :
                                (['start', 'end', 'step'] as const).map((part, index) => <label key={part}>변수 {i + 1} {['최소', '최대', '간격'][index]}
                                    <input inputMode="decimal" value={axis[part]} onChange={e => axisPatch(i, { [part]: e.target.value })}/></label>)}
                            {visibleAxes.length > 1 && <Button type="button" variant="outline" size="compact"
                                onClick={() => setAxes(visibleAxes.filter((_, j) => i !== j))}>변수 {i + 1} 제거</Button>}
                        </div>;
                    })}</>}
                    <div className="builder-tools">
                        {!boundary && <Button type="button" variant="outline" size="compact" disabled={visibleAxes.length === 6 || !nextChoice}
                            onClick={() => nextChoice && setAxes([...visibleAxes, makeAxis(nextChoice, draft, units)])}>변수 추가</Button>}
                        <Button type="button" variant="outline" size="compact" disabled={!goal || constraints.length === 16}
                            onClick={addConstraint}>현재 목표를 제약으로 복사</Button>
                    </div>
                    {!!constraints.length && <ul>{constraints.map((c, i) => <li key={i}>{c.name}{' '}
                        <Button type="button" variant="ghost" size="compact" onClick={() => setConstraints(constraints.filter((_, j) => i !== j))}>제약 {i + 1} 제거</Button>
                    </li>)}</ul>}
                    <p className="muted">제약은 복사 시점 값을 유지합니다. 제약을 복사한 다음 위에서 실제 목표를 설정하세요.</p>
                    <div className="builder-fields">
                        {!boundary && <label>역탐색 방식<select aria-label="역탐색 방식" value={mode} onChange={e => setMode(e.target.value as typeof mode)}>
                            <option value="seed">Seed 표본</option><option value="exact">정확 확률</option>
                        </select></label>}
                        <label>행동 정책<select aria-label="행동 정책" value={policy} onChange={e => setPolicy(e.target.value as typeof policy)}>
                            <option value="first_legal">첫 유효 행동</option><option value="recorded">기존 행동 계획 우선</option>
                            <option value="priorities">참가자별 우선순위</option>
                        </select></label>
                        <label>성공 기준 (%)<input inputMode="decimal" value={minSuccess} onChange={e => setMinSuccess(e.target.value)}/></label>
                        <label>조합 한도<input inputMode="numeric" value={combinations} onChange={e => setCombinations(e.target.value)}/></label>
                        <label>노드 한도<input inputMode="numeric" value={nodes} onChange={e => setNodes(e.target.value)}/></label>
                        {mode === 'seed' ? <>
                            <label>{boundary ? '경계 Seed' : '역탐색 Seed'}<input value={seeds} placeholder={draft.seed} onChange={e => setSeeds(e.target.value)}/></label>
                            <label>Seed 실행 한도<input inputMode="numeric" value={seedLimit} onChange={e => setSeedLimit(e.target.value)}/></label>
                        </> : <>
                            <label>정확 시도 한도<input inputMode="numeric" value={attempts} onChange={e => setAttempts(e.target.value)}/></label>
                            <label>확률 분기 한도<input inputMode="numeric" value={splits} onChange={e => setSplits(e.target.value)}/></label>
                        </>}
                    </div>
                    <section aria-label="탐색 사전 확인" className="my-3">
                        <h4>탐색 사전 확인</h4>
                        {grid.data ? <p aria-live="polite">후보 {grid.data.counts.join(' × ')} = {String(grid.data.total)}개
                            {budgetPreview && <> · 평가 예산 {budgetPreview.maxCombinations}개 · 시작 가능 최대 {budgetPreview.planned}개
                                {' · 예산 밖 미탐색 최소 ' + String(grid.data.total - BigInt(budgetPreview.planned)) + '개'}</>}</p>
                            : <p role="status">{grid.error}</p>}
                        {grid.data && !budgetPreview &&
                            <p role="status">위 조합 한도(1~256), 노드 한도(1~5,000), {mode === 'seed' ? 'Seed 실행 한도(1~64)' : '정확 시도 한도(1~5,000)'}를 확인하세요.</p>}
                        {overGrid && <p role="alert">전체 후보는 최대 256개입니다. 위 후보 목록을 줄이거나 범위 간격을 늘리세요.
                            조합 한도만 줄여도 전체 후보 공간은 바뀌지 않습니다.</p>}
                        {boundary && (boundaryTurns > 8192 || (budgetPreview && budgetPreview.maxCombinations < 2))
                            && <p role="alert">경계 탐색은 최소 2점이며 후보 × Seed × 턴은 8,192 이하여야 합니다.</p>}
                        {overBudget && budgetPreview && budgetPreview.work > budgetPreview.maxWork && <div role="alert">
                            <p>실행 예산 {budgetPreview?.work.toLocaleString()} / {budgetPreview?.maxWork.toLocaleString()} 초과.
                                위 조합·노드·Seed/시도 한도를 낮추세요.</p>
                            {budgetPreview && budgetPreview.safeCombinations > 0 &&
                                <Button type="button" variant="outline" size="compact"
                                    onClick={() => setCombinations(String(budgetPreview.safeCombinations))}>
                                    조합 한도를 {budgetPreview.safeCombinations}개로 낮추기
                                </Button>}
                        </div>}
                    </section>
                    {policy === 'priorities' && <>
                        <p className="muted">참가자별로 위에서부터 첫 유효 행동을 선택합니다. 미등록 참가자는 엔진의 첫 유효 행동을 사용합니다.</p>
                        {priorities.map((row, i) => <div className="builder-fields" key={i}>
                            <label>우선순위 {i + 1} 참가자<select aria-label={`우선순위 ${i + 1} 참가자`} value={row.actorId} onChange={e => priorityPatch(i, { actorId: e.target.value, skillId: '' })}>
                                {actors.map(a => <option key={a.id} value={a.id}>{display.actor(a.id)}</option>)}</select></label>
                            <label>우선순위 {i + 1} 스킬<select aria-label={`우선순위 ${i + 1} 스킬`} value={row.skillId} onChange={e => priorityPatch(i, { skillId: e.target.value })}>
                                <option value="">스킬 선택</option>{actors.find(a => a.id === row.actorId)?.skills.map(s => <option key={s.id} value={s.id}>{display.skill(row.actorId, s.id)}</option>)}
                            </select></label>
                            <label>우선순위 {i + 1} 버스트<select aria-label={`우선순위 ${i + 1} 버스트`} value={row.burstLevel} onChange={e => priorityPatch(i, { burstLevel: +e.target.value })}>
                                {[0, 1, 2, 3].map(n => <option key={n} value={n}>{n}</option>)}</select></label>
                            <label>우선순위 {i + 1} 대상<select aria-label={`우선순위 ${i + 1} 대상`} multiple value={row.targets}
                                onChange={e => priorityPatch(i, { targets: Array.from(e.target.selectedOptions, o => o.value) })}>
                                {actors.map(a => <option key={a.id} value={a.id}>{display.actor(a.id)}</option>)}</select></label>
                            <Button type="button" variant="ghost" size="compact" disabled={i === 0}
                                onClick={() => movePriority(i, -1)}>우선 행동 {i + 1} 위로</Button>
                            <Button type="button" variant="ghost" size="compact" disabled={i === priorities.length - 1}
                                onClick={() => movePriority(i, 1)}>우선 행동 {i + 1} 아래로</Button>
                            <Button type="button" variant="ghost" size="compact" onClick={() => setPriorities(priorities.filter((_, j) => i !== j))}>우선 행동 {i + 1} 제거</Button>
                        </div>)}
                        <div className="builder-tools">
                            <Button type="button" variant="outline" size="compact" disabled={priorities.length >= 256}
                                onClick={() => setPriorities([...priorities, { actorId: actors[0]?.id ?? '', skillId: '', burstLevel: 0, targets: [] }])}>우선 행동 추가</Button>
                            <Button type="button" variant="outline" size="compact" disabled={!draft.actions.length}
                                onClick={() => setPriorities(draft.actions.map(a => ({ actorId: a.actor, skillId: a.skill,
                                    burstLevel: Number(a.burst), targets: tokens(a.targets) })))}>기존 행동 계획 복사</Button>
                        </div>
                    </>}
                    <Button type="submit" disabled={!grid.data || overGrid || overBudget || !budgetPreview}>{running ? '탐색 중' : boundary ? '변곡점 탐색 실행' : '역탐색 실행'}</Button>
                </fieldset>
            </form>
            {message && <p role="alert">{message}</p>}
            {!boundary && applied && <div className="builder-tools">
                <Button type="button" variant="outline" size="compact" disabled={locked || !canRestore} onClick={() => {
                    updateDraft(applied.before); setApplied(undefined);
                }}>기존 편성으로 복귀</Button>
                <Button type="button" variant="outline" size="compact" disabled={locked || !canRestore || !documents}
                    onClick={runBattle}>{draft.actions.length ? '적용 편성으로 계획 재실행' : '적용 편성으로 전투 시작'}</Button>
                {!canRestore && <Button type="button" variant="ghost" size="compact" disabled={locked} onClick={() => setApplied(undefined)}>복귀 지점 해제</Button>}
                <p className="muted">{canRestore ? '전투는 빌더 Seed와 행동 계획을 사용합니다. 역탐색 정책 및 확률 분기와 다를 수 있습니다.' :
                    '적용 후 편성이 다시 편집되었습니다. 편집을 덮어쓰지 않도록 자동 복귀를 막았습니다.'}</p>
            </div>}
            {boundary && boundaryReport && <BattleBoundaryReport report={boundaryReport.result} request={boundaryReport.request} display={display} save={save}/>}
            {!boundary && report && <Results report={report} stale={stale} selected={selected} select={select} spec={spec}
                canApply={!locked && !stale && !applied} apply={apply} save={save}/>}
        </section>
    </details>;
}

function buildPriorities(rows: PriorityRow[], actors: GoalActor[]): Request['policy'] {
    const map = new Map<string, Choice[]>();
    for (const { actorId, ...choice } of rows) {
        if (!actors.find(a => a.id === actorId)?.skills.some(s => s.id === choice.skillId) ||
            choice.targets.some(target => !actors.some(a => a.id === target))) throw new Error('우선 행동의 참가자·스킬·대상을 확인하세요.');
        const choices = map.get(actorId) ?? [];
        if (choices.length === 16) throw new Error('참가자별 우선 행동은 16개까지 입력할 수 있습니다.');
        map.set(actorId, [...choices, choice]);
    }
    if (!map.size) throw new Error('최소 하나의 우선 행동을 지정하세요.');
    return { kind: 'priorities', actors: [...map].map(([actorId, choices]) => ({ actorId, choices })) };
}

function Results({ report, stale, selected, select, canApply, apply, save, spec }: { report: Report; stale: boolean; spec?: ScopedSpec;
    selected?: string[]; select: (row: string[]) => void; canApply: boolean; apply: () => void; save: InverseProps['save'] }) {
    const { result, original, units, display } = report;
    const axes = result.input.variables;
    const names = axes.map(v => display.actor(v.actorId) + ' · ' + fields[v.field] + ('skillId' in v ? ' · ' + display.skill(v.actorId, v.skillId) : ''));
    const byValue = new Map(result.candidates.map(c => [key(c.values), c]));
    const rows = [...result.candidates.map(c => c.values), ...result.untested];
    const label = (v: string[]) => verdicts[byValue.get(key(v))?.verdict ?? 'untested'];
    const pick = (v: string[]) => <Button type="button" variant={key(v) === key(selected ?? []) ? 'default' : 'outline'}
        size="compact" aria-pressed={key(v) === key(selected ?? [])} onClick={() => select(v)}>{tuple(v)} · {label(v)}</Button>;
    return <section aria-label="역탐색 결과">
        <h3>역탐색 결과 · {result.input.goals[0]?.name}</h3>
        <AnalysisConditionSummary goals={result.input.goals} constraints={result.input.constraints} labels={display}/>
        {stale && <p role="note">현재 편성·목표·제약·목적함수 또는 행동 깊이가 이 결과의 입력과 다릅니다. 후보를 적용하려면 다시 실행하세요.</p>}
        <p>{result.complete ? '탐색 완료' : '탐색 미완료'} · 평가 시작 {result.candidates.length}개 · 미탐색 {result.untestedCount}개</p>
        <p>{result.minimumObserved ? '확인된 최소 후보: ' + tuple(result.minimumObserved) : '확인된 성공 후보 없음'}</p>
        {result.input.objective && <>
            <DamageObjectiveSummary objective={result.input.objective} labels={display}/>
            <p>{result.bestIndex == null ? '확정된 피해 최선 후보 없음' :
                '피해 최선 후보: ' + tuple(result.candidates[result.bestIndex].values)}
                {' · '}{result.isProvenOptimal ? '요청 격자 내 피해 최적성 증명' : '피해 최적성 미증명'}</p>
        </>}
        <p>{result.isProvenMinimumOnGrid ? '요청 격자 내 최소성 증명' : '요청 격자 내 최소성 미증명'}
            {' · 축 순서: ' + names.join(' → ')}. 최소성은 이 순서의 숫자 사전식 비교이며, 요청한 정책과 평가 모드에만 적용됩니다.</p>
        <p>{result.input.mode === 'seed' ? 'Seed 성공률은 제약 제외를 포함한 요청 전체 Seed 기준입니다.' :
            '확률 범위는 지정한 행동 정책 아래 모델의 정확 확률 하한·상한입니다.'}</p>
        {result.axes.length === 2 && <details>
            <summary>두 변수 후보 격자</summary>
            <div className="overflow-auto"><table aria-label="두 변수 후보 격자">
                <thead><tr><th scope="col">{names[0]} / {names[1]}</th>{result.axes[1].map(v => <th key={v} scope="col">{v}</th>)}</tr></thead>
                <tbody>{result.axes[0].map(a => <tr key={a}><th scope="row">{a}</th>
                    {result.axes[1].map(b => <td key={b}>{pick([a, b])}</td>)}</tr>)}</tbody>
            </table></div>
        </details>}
        <div className="overflow-auto"><table aria-label="역탐색 후보">
            <thead><tr><th scope="col">후보 · 판정</th><th scope="col">증거</th>{result.input.objective && <th scope="col">기대 정산 피해</th>}</tr></thead>
            <tbody>{rows.map(values => {
                const row = byValue.get(key(values));
                return <tr key={key(values)}><th scope="row">{pick(values)}</th>
                    <td>{row ? <Evidence row={row}/> : '평가를 시작하지 않음'}</td>
                    {result.input.objective && <td>{row?.objective ? (row.objective.denominator === '1' ? row.objective.numerator : row.objective.numerator + '/' + row.objective.denominator) : row ? '미확정/순위 없음' : '미탐색'}</td>}</tr>;
            })}</tbody>
        </table></div>
        {result.boundaries.length > 0 && <details><summary>인접 성공·실패 경계 {result.boundaries.length}개</summary>
            <ul>{result.boundaries.map((b, i) => <li key={i}>{names[b.axis]}: 성공 {tuple(b.passing)} ↔ 실패 {tuple(b.failing)}</li>)}</ul>
        </details>}
        {selected && <section aria-label="선택 후보의 스탯 변경">
            <InverseSpecEvidence spec={stale ? undefined : spec} draft={report.original}
                variables={result.input.variables} values={selected}/>
            <h4>입력값 비교 · {tuple(selected)}</h4>
            <ul>{axes.map((v, i) => {
                const row = original.participants.find(a => a.id === v.actorId);
                return <li key={i}>{names[i]}: {row ? originalValue(row, v, units) : '알 수 없음'} → {selected[i]}</li>;
            })}</ul>
            <Button type="button" variant="outline" size="compact" disabled={!canApply} onClick={apply}>선택 후보를 편성에 적용</Button>
        </section>}
        <Button type="button" variant="outline" size="compact" onClick={() => save('battlelab-inverse-search.json',
            JSON.stringify({ request: result.input, result }, null, 2))}>역탐색 요청과 결과 내보내기</Button>
    </section>;
}

function InverseSpecEvidence({ spec, draft, variables, values }: {
    spec?: ScopedSpec; draft: Draft; variables: Variable[]; values: string[];
}) {
    if (!spec || !variables.length ||
        !draft.participants.some(actor => actor.id === spec.actorId && actor.definition === spec.definition) ||
        !variables.every(v => v.actorId === spec.actorId && ['speed', 'attack', 'defense'].includes(v.field)))
        return <p className="muted">이 수치에는 보유 구성 증인이 없습니다. 같은 참가자의 속도·공격·방어를 편성의 유효 스펙 비교에서 계정과 대조할 수 있습니다.</p>;
    const integerMatches = (requested: string, projected?: string) => {
        if (projected === undefined || !/^[0-9]+$/.test(projected)) return false;
        if (/^[0-9]+(?:[.]0+)?$/.test(requested)) return Number(requested) === Number(projected);
        const pair = requested.split('/');
        return pair.length === 2 && /^[0-9]+$/.test(pair[0]) && /^[1-9][0-9]*$/.test(pair[1]) &&
            BigInt(pair[0]) === BigInt(projected) * BigInt(pair[1]);
    };
    // Compare the tuple against a single concrete composition, not independent axes.
    const witness = spec.preview.rows.find(row => row.complete &&
        (row.status === 'SnapshotEquipped' || row.status === 'SnapshotInventory') &&
        variables.every((variable, i) => integerMatches(values[i], row.stats?.[variable.field])));
    const present = witness?.status === 'SnapshotEquipped' ? '현재 장착' : '보유 장비 재배정';
    return <p className="muted">{witness
        ? '같은 장비 구성으로 선택 축 모두 일치 · ' + present + ' (계정 순서 ' + spec.preview.position + '). 그 외 전투 조건이 같다는 뜻은 아닙니다.'
        : '비교한 장비 후보에서 선택 축을 함께 만족하는 보유 구성을 찾지 못했습니다. 계정에서 불가능하다는 뜻은 아닙니다.'}</p>;
}

function Evidence({ row }: { row: Result['candidates'][number] }) {
    const { evidence: e } = row;
    if (e.kind === 'error') return <>실행 오류: {e.message}</>;
    const bounds = rational(e.successLowerBound) + ' ~ ' + rational(e.successUpperBound);
    if (e.kind === 'seed_summary') {
        const passed = e.groups.find(group => group.status === 'success')?.count ?? 0;
        return <details><summary>표본 성공 {passed}/{e.sampleCount + e.unrunSeedCount} · 범위 {bounds} (요약)</summary>
            <ul>{e.groups.map(group => <li key={group.status}>
                {group.status === 'policy_rejected' ? '정책 거부' : group.status === 'error' ? '실행 오류' : verdicts[group.status]}
                {' '}{group.count}건 · 대표 Seed {group.representativeSeed}</li>)}</ul>
            {e.unrunSeedCount > 0 && <p>미실행 Seed {e.unrunSeedCount}건 · 첫 Seed {e.firstUnrunSeed}</p>}
        </details>;
    }
    if (e.kind === 'seed') {
        const passed = e.samples.filter(s => s.status === 'success').length;
        return <details><summary>표본 성공 {passed}/{e.samples.length + e.unrunSeeds.length} · 범위 {bounds}</summary>
            <ul>{e.samples.map(s => <li key={s.seed}>Seed {s.seed}: {s.status === 'policy_rejected' ? '정책 거부' :
                s.status === 'error' ? '실행 오류' : verdicts[s.status]}{s.error && ' · ' + s.error}</li>)}</ul>
            {!!e.unrunSeeds.length && <p>미실행 Seed: {e.unrunSeeds.join(', ')}</p>}
        </details>;
    }
    return <details><summary>{e.complete ? '정확 평가' : '부분 평가'} · 성공 확률 {bounds}</summary>
        <p>성공 {rational(e.success)} · 실패 {rational(e.failure)} · 미확정 {rational(e.indeterminate)}
            {' · 제약 제외 ' + rational(e.constraintExcluded)} · 미탐색 {rational(e.unexplored)}
            {' · 오류 ' + rational(e.error)} · 정책 거부 {rational(e.policyRejected)} · 전체 {rational(e.total)}</p>
        <p>시도 {e.attempts} · 선택 노드 {e.choiceNodes} · 확률 분기 {e.splits}
            {e.attemptLimitReached && ' · 시도 한도 도달'}{e.nodeLimitReached && ' · 노드 한도 도달'}
            {e.splitLimitReached && ' · 확률 분기 한도 도달'}</p>
        {!!e.errors.length && <ul>{e.errors.map((error, i) => <li key={i}>{error}</li>)}</ul>}
    </details>;
}
