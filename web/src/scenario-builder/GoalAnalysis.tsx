import { DamageMetricEditor, validDamage, type DamageMetric } from './DamageMetric';
import type { ReactNode } from 'react';
import { useState, type FormEvent } from 'react';
import type { Catalog, Data, Document, Rational, Request } from '../contracts/protocol';
import { Button } from '../shared/ui';
import { matchesStatus, type AnalysisLabels, type StatusNames } from './analysisLabels';
import { actionKinds, EndBoundaryChoice, formatCondition, GoalConditions } from './GoalConditions';
import { InverseAnalysis, type InverseProps } from './InverseAnalysis';
import { AnalysisTextPanel } from './AnalysisTextPanel';

export type GoalRequest = Extract<Request, { op: 'analyze_conditions' }>;
export type GoalResult = Extract<Data, { kind: 'analysis_conditions' }>;
export type GoalActor = { id: string; team: string; name: string; skills: Catalog['units'][number]['skills']; skillNames?: Readonly<Record<string, string>> };
type Kind = 'count' | 'order' | 'before-opponent' | 'until-goal' | 'checkpoint' | 'status' | 'damage';
type Field = 'ap' | 'gauge' | 'cooldown';
const statusFields = { status_count: '인스턴스 수', status_stacks: '내부 스택 합계' } as const;
export type GearGoal = Pick<GoalRequest, 'goals' | 'constraints' | 'horizon'>;
export type AnalysisTool = 'goal' | 'inverse' | 'gear' | 'party';
export type GoalSheet = { goals: Named[]; constraints: Named[] };
type Props = { tool: AnalysisTool; sheet: GoalSheet; setSheet: React.Dispatch<React.SetStateAction<GoalSheet>>; afterAnalysis?: (goal: GearGoal | undefined, documents: Document[] | undefined, busy: boolean) => ReactNode; actors: GoalActor[]; statuses: Catalog['statuses']; statusNames: StatusNames; display: AnalysisLabels; documents?: Document[]; planned: boolean; busy: boolean;
    run: (request: GoalRequest) => Promise<GoalResult | undefined>; save: (file: string, source: string) => void; inverse: Omit<InverseProps, 'actors' | 'documents' | 'goal' | 'busy' | 'save' | 'display'> };
const labels: Record<Kind, string> = { count: '스킬 사용 횟수', order: '스킬 선후 관계', 'before-opponent': '지정 상대의 첫 직접 행동 이전',
    'until-goal': '목표 행동까지 상대가 행동하지 않음',
    checkpoint: '스킬 정산 후 AP·게이지·쿨타임', status: '상태 인스턴스·스택 수', damage: '누적 정산 피해' };
type Named = GoalRequest['goals'][number];
const reason = { condition_failed: '조건 불충족', no_valid_action: '유효 행동 없음', limit_reached: '탐색 제한',
    unquantified_damage: '미산정 피해', indeterminate: '미확정', constraint_excluded: '제약 제외', execution_error: '실행 오류' };
const action = (actorId: string, skillId?: string, scope: keyof typeof actionKinds = 'selected') => ({ kind: 'skill_used' as const, actorId,
    ...(skillId ? { skillId } : {}), ...(scope !== 'all' ? {actionKind: scope} : {}) });
const rational = (value: Rational) => value.denominator === '1' ? value.numerator : value.numerator + '/' + value.denominator;
const int = (value: string, lo: number, hi: number) => /^\d+$/.test(value) && +value >= lo && +value <= hi ? +value : undefined;
function decimal(value: string) {
    if (!/^-?\d{1,10}(\.\d{1,6})?$/.test(value)) return;
    const [whole, fraction = ''] = value.split('.');
    return { numerator: BigInt(whole + fraction).toString(), denominator: (10 ** fraction.length).toString() };
}

export function GoalAnalysis({ actors, statuses, statusNames, display, documents, planned, busy, run, save, inverse, afterAnalysis, sheet, setSheet, tool }: Props) {
    const teams = inverse.draft.teams;
    const [damage, setDamage] = useState<DamageMetric>({kind:'damage'});
    const [kind, setKind] = useState<Kind>('count');
    const [selectedActor, setActor] = useState('');
    const actor = actors.find(a => a.id === selectedActor) ?? actors[0];
    const [selectedSkill, setSkill] = useState('');
    const skill = actor?.skills.find(s => s.id === selectedSkill) ?? actor?.skills[0];
    const [selectedOther, setOther] = useState('');
    const opponentGoal = kind === 'before-opponent' || kind === 'until-goal';
    const eligible = opponentGoal ? actors.filter(a => a.team !== actor?.team) : actors;
    const other = eligible.find(a => a.id === selectedOther) ?? eligible[0];
    const [selectedOtherSkill, setOtherSkill] = useState('');
    const otherSkill = other?.skills.find(s => s.id === selectedOtherSkill) ?? other?.skills[0];
    const [selectedStatus, setStatus] = useState('');
    const [statusQuery, setStatusQuery] = useState('');
    const [statusField, setStatusField] = useState<keyof typeof statusFields>('status_count');
    const matchingStatuses = statuses.filter(s => matchesStatus(s.id, statusNames, statusQuery));
    const status = matchingStatuses.find(s => s.id === selectedStatus) ?? matchingStatuses[0];
    const [scope, setScope] = useState<keyof typeof actionKinds>('selected');
    const [anySkill, setAnySkill] = useState(false);
    const { goals, constraints } = sheet;
    const [ordinal, setOrdinal] = useState('1');
    const [lastOrdinal, setLastOrdinal] = useState('1');
    const [range, setRange] = useState<'through_checkpoint' | 'before' | 'after' | 'between'>('through_checkpoint');
    const [fallback, setFallback] = useState<'battle_end'>();
    const [firstActorId, setFirstActor] = useState('');
    const [firstSkillId, setFirstSkill] = useState('');
    const firstActor = actors.find(a => a.id === firstActorId) ?? actors[0];
    const firstSkill = firstActor?.skills.find(s => s.id === firstSkillId) ?? firstActor?.skills[0];
    const fallbackOption = fallback ? { fallback } : {};
    const [field, setField] = useState<Field>('ap');
    const [op, setOp] = useState<'eq' | 'gte' | 'lte' | 'lt' | 'gt'>('gte');
    const [threshold, setThreshold] = useState('1');
    const [mode, setMode] = useState<GoalRequest['mode']>('seed');
    const [depth, setDepth] = useState('4');
    const [answer, setAnswer] = useState<GoalResult>();
    const [resultLabels, setResultLabels] = useState<AnalysisLabels>(display);
    const [nodes, setNodes] = useState('1200');
    const [attempts, setAttempts] = useState('1000');
    const [splits, setSplits] = useState('64');
    const [validation, setValidation] = useState('');
    const [running, setRunning] = useState(false);
    const changed = answer && (!documents || answer.input.documents.length !== documents.length ||
        answer.input.documents.some((doc, i) => doc.file !== documents[i].file || doc.source !== documents[i].source));
    const actorSelect = (label: string, rows: GoalActor[], value: string, setter: (value: string) => void) => <label>{label}
        <select aria-label={label} value={value} onChange={e => setter(e.target.value)}>
            {!rows.length && <option value="">없음</option>}
            {rows.map(a => <option key={a.id} value={a.id}>{display.actor(a.id)}</option>)}
        </select></label>;
    const skillSelect = (label: string, forActor: GoalActor | undefined, value: string, setter: (value: string) => void) => <label>{label}
        <select aria-label={label} value={value} onChange={e => setter(e.target.value)}>
            {!forActor?.skills.length && <option value="">없음</option>}
            {forActor?.skills.map(s => <option key={s.id} value={s.id}>{forActor ? display.skill(forActor.id, s.id) : s.id}</option>)}
        </select></label>;
    function goalForForm() {
        if (kind === 'damage') {
            const value = int(threshold, 0, Number.MAX_SAFE_INTEGER);
            return value === undefined || !validDamage(damage, actors, teams) ? undefined :
                { name: labels.damage, condition: { kind: 'compare' as const, metric: damage, operator: op, value } };
        }
        if (!actor) return;
        const n = int(ordinal, 1, 250);
        const m = int(lastOrdinal, 1, 250);
        const value = kind === 'checkpoint' && field === 'gauge' ? decimal(threshold) : int(threshold, 0, 1_000_000);
        let goal: GoalRequest['goals'][number] | undefined;
        const name = [labels[kind], display.actor(actor.id), kind === 'status' ? status && display.status(status.id) : kind === 'count' && anySkill ? '모든 스킬' : skill && display.skill(actor.id, skill.id)].filter(Boolean).join(' · ');
        if (kind === 'status' && status && value !== undefined) {
            goal = { name: [statusFields[statusField], display.actor(actor.id), display.status(status.id)].join(' · '), condition: { kind: 'compare',
                metric: { kind: 'state', field: statusField, actorId: actor.id, statusId: status.id }, operator: op, value } };
        } else if (skill || anySkill && kind === 'count') {
            const event = action(actor.id, anySkill && kind === 'count' ? undefined : skill?.id, scope);
            if (kind === 'count' && value !== undefined) {
                const anchor = other && otherSkill && m !== undefined ? { event: action(other.id, otherSkill.id), number: m } : undefined;
                const interval = !anchor ? undefined : range === 'before' ? { kind: range, anchor, ...fallbackOption }
                    : range === 'after' ? { kind: range, anchor }
                    : range === 'between' && firstActor && firstSkill && n !== undefined
                        ? { kind: range, first: { event: action(firstActor.id, firstSkill.id), number: n }, last: anchor, ...fallbackOption }
                        : undefined;
                if (range === 'through_checkpoint' || interval) {
                    goal = { name, condition: { kind: 'compare', metric: { kind: 'count', event, ...(interval ? {range:interval} : {}) }, operator: op, value } };
                }
            } else if (kind === 'order' && n !== undefined && m !== undefined && other && otherSkill) {
                goal = { name, condition: { kind: 'precedes', first: {event, number: n}, last: {event: action(other.id, otherSkill.id, scope), number: m} } };
            } else if (kind === 'before-opponent' && n !== undefined && other) {
                goal = { name, condition: { kind: 'compare', metric: { kind: 'count', event, range: { kind: 'before', ...fallbackOption, anchor: {
                    event: action(other.id), number: 1 } } }, operator: 'gte', value: n } };
            } else if (kind === 'until-goal' && n !== undefined && other) {
                goal = { name, condition: { kind: 'compare', metric: { kind: 'count', event: action(other.id), range: {
                    kind: 'before', ...fallbackOption, anchor: {event, number: n} } }, operator: 'eq', value: 0 } };
            } else if (kind === 'checkpoint' && n !== undefined && value !== undefined && other && (field !== 'cooldown' || otherSkill)) {
                goal = { name, checkpointAfter: {event, number: n}, condition: { kind: 'compare',
                    metric: { kind: 'state', field, actorId: other.id, ...(field === 'cooldown' ? {skillId: otherSkill?.id} : {}) },
                    operator: op, value } };
            }
        }
        return goal;
    }
    const current = goalForForm();
    const activeGoals = goals.length ? goals : current ? [current] : [];
    const names = [...activeGoals, ...constraints].map(row => row.name.trim());
    const maxDepth = int(depth, 0, 250);
    const namingError = names.some(name => !name) || new Set(names).size !== names.length;
    const goal = activeGoals.length && !namingError && maxDepth !== undefined ? {
        goals: activeGoals.map(row => ({...row, name:row.name.trim()})),
        ...(constraints.length ? {constraints: constraints.map(row => ({...row,name:row.name.trim()}))} : {}),
        horizon: {maxDepth}
    } : undefined;
    const updateGoals = (rows: Named[]) => { setSheet(old => ({ ...old, goals: rows })); setAnswer(undefined); };
    const updateConstraints = (rows: Named[]) => { setSheet(old => ({ ...old, constraints: rows })); setAnswer(undefined); };
    async function submit(event: FormEvent) {
        event.preventDefault();
        if (tool !== 'goal' || busy || running || !documents) return;
        if (!goal) { setValidation('목표에 필요한 참가자, 스킬, 상태 또는 수치 범위를 확인하세요.'); return; }
        const maxNodes = int(nodes, 1, 50000), maxAttempts = int(attempts, 1, 50000), maxSplits = int(splits, 0, 5000);
        if (maxNodes === undefined || mode === 'exact' && (maxAttempts === undefined || maxSplits === undefined)) {
            setValidation('실행 한도를 확인하세요.'); return;
        }
        setValidation(''); setAnswer(undefined); setRunning(true);
        try {
            const result = await run({ op: 'analyze_conditions', mode, documents, ...goal,
                budget: mode === 'seed' ? {maxNodes} : {maxNodes, maxAttempts, maxSplits} });
            if (result) { setAnswer(result); setResultLabels(display); }
            else setValidation('분석에 실패했습니다. 실행 오류 메시지를 확인하세요.');
        } finally { setRunning(false); }
    }
    return <section className="panel builder-output" aria-label="편성 목표 분석">
        <div className="panel-head"><h2>이 전투가 성공하려면 무엇이 필요한가요?</h2></div>
        <div className="builder-body">
            <p>현재 편성의 {planned ? '작성된 행동 계획을 우선 실행한 뒤' : '가능한 행동을 대상으로'} 목표를 평가합니다. 시드는 고정된 한 시드의 경로 탐색이고, 정확 모드는 계획 밖에서 첫 유효 행동의 확률 분기를 평가합니다.</p>
            {!documents && <p className="muted">콘텐츠 검증 후 유효한 양쪽 편성과 행동 계획을 준비하세요.</p>}
            <form onSubmit={submit} onChange={() => setAnswer(undefined)}>
                <fieldset disabled={busy || running || !documents} className="builder-fields">
                    <label>분석 목표<select aria-label="분석 목표" value={kind} onChange={e => setKind(e.target.value as Kind)}>
                        {Object.entries(labels).map(([key,label]) => <option value={key} key={key}>{label}</option>)}
                    </select></label>
                    {kind === 'damage' ? <DamageMetricEditor actors={actors} teams={teams} labels={display} metric={damage} change={setDamage}/> :
                        actorSelect('목표 참가자', actors, actor?.id ?? '', setActor)}
                    {kind !== 'status' && kind !== 'damage' && !(kind === 'count' && anySkill) && skillSelect('목표 스킬', actor, skill?.id ?? '', setSkill)}
                    {kind !== 'status' && kind !== 'damage' && <label>스킬 집계 범위<select aria-label="스킬 집계 범위" value={scope} onChange={e => setScope(e.target.value as typeof scope)}>
                        {Object.entries(actionKinds).map(([value,label]) => <option key={value} value={value}>{label}</option>)}
                    </select></label>}
                    {kind === 'count' && <>
                        <label><input type="checkbox" checked={anySkill} onChange={e => setAnySkill(e.target.checked)}/> 스킬 무관</label>
                        <label>사건 집계 구간<select aria-label="사건 집계 구간" value={range} onChange={e => setRange(e.target.value as typeof range)}>
                            <option value="through_checkpoint">평가 시점까지</option><option value="before">지정 사건 이전</option><option value="after">지정 사건 이후</option><option value="between">지정 사건 사이</option>
                        </select></label>
                        {range === 'between' && <>
                            {actorSelect('시작 경계 참가자', actors, firstActor?.id ?? '', setFirstActor)}
                            {skillSelect('시작 경계 스킬', firstActor, firstSkill?.id ?? '', setFirstSkill)}
                            <label>시작 경계 스킬 순번<input type="number" min="1" max="250" value={ordinal} onChange={e => setOrdinal(e.target.value)}/></label>
                        </>}
                        {range !== 'through_checkpoint' && <>
                            {actorSelect('경계 참가자', actors, other?.id ?? '', setOther)}
                            {skillSelect('경계 스킬', other, otherSkill?.id ?? '', setOtherSkill)}
                            <label>경계 스킬 순번<input type="number" min="1" max="250" value={lastOrdinal} onChange={e => setLastOrdinal(e.target.value)}/></label>
                        </>}
                    </>}
                    {(opponentGoal || kind === 'count' && (range === 'before' || range === 'between')) &&
                        <EndBoundaryChoice fallback={fallback} change={setFallback}/>}
                    {kind === 'status' && <>
                        <label>목표 상태 검색<input type="search" placeholder="상태 이름 또는 ID" value={statusQuery}
                            onChange={e => setStatusQuery(e.target.value)}/></label>
                        <label>상태<select aria-label="상태" value={status?.id ?? ''} onChange={e => setStatus(e.target.value)}>
                            {!matchingStatuses.length && <option value="">일치하는 상태 없음</option>}
                            {matchingStatuses.map(s => <option key={s.id} value={s.id}>{display.status(s.id)}</option>)}
                        </select></label>
                    </>}
                    {kind === 'status' && <label>상태 집계 방식<select aria-label="상태 집계 방식" value={statusField}
                        onChange={e => setStatusField(e.target.value as keyof typeof statusFields)}>
                        {Object.entries(statusFields).map(([field, label]) => <option key={field} value={field}>{label}</option>)}
                    </select></label>}
                    {(kind === 'order' || opponentGoal || kind === 'checkpoint') && <label>{kind === 'before-opponent' ? '최소 사용 횟수' : '목표 스킬 순번'}
                        <input type="number" min="1" max="250" required value={ordinal} onChange={e => setOrdinal(e.target.value)}/></label>}
                    {kind === 'checkpoint' && <label>비교 수치<select aria-label="비교 수치" value={field} onChange={e => setField(e.target.value as Field)}>
                        <option value="ap">AP</option><option value="gauge">게이지</option><option value="cooldown">쿨타임</option>
                    </select></label>}
                    {(kind === 'order' || opponentGoal || kind === 'checkpoint') && actorSelect(opponentGoal ? '비교할 상대 참가자' : '비교 참가자', eligible, other?.id ?? '', setOther)}
                    {(kind === 'order' || kind === 'checkpoint' && field === 'cooldown') && skillSelect('비교 스킬', other, otherSkill?.id ?? '', setOtherSkill)}
                    {kind === 'order' && <label>비교 스킬 순번<input type="number" min="1" max="250" required value={lastOrdinal}
                        onChange={e => setLastOrdinal(e.target.value)}/></label>}
                    {['count','checkpoint','status','damage'].includes(kind) && <>
                        <label>비교 조건<select aria-label="비교 조건" value={op} onChange={e => setOp(e.target.value as typeof op)}>
                            <option value="gte">이상</option><option value="eq">같음</option><option value="lte">이하</option><option value="gt">초과</option><option value="lt">미만</option>
                        </select></label>
                        <label>기준값<input required inputMode={field === 'gauge' && kind === 'checkpoint' ? 'decimal' : 'numeric'}
                            value={threshold} onChange={e => setThreshold(e.target.value)}/></label></>}
                    <label>분석 방식<select aria-label="분석 방식" value={mode} onChange={e => setMode(e.target.value as typeof mode)}>
                        <option value="seed">고정 Seed 경로</option><option value="exact">정확 확률</option>
                    </select></label>
                    <label>직접 행동 깊이<input type="number" min="0" max="250" required value={depth} onChange={e => setDepth(e.target.value)}/></label>
                </fieldset>
                {kind === 'before-opponent' && <p className="muted">지정한 상대의 첫 직접 행동을 관측하지 못하면 미확정입니다. 적 행동이 없었다는 이유만으로 성공 처리하지 않습니다.</p>}
                {kind === 'until-goal' && <p className="muted">목표 스킬의 지정 순번을 관측한 뒤, 그 사건 이전의 상대 행동이 0회인지 확인합니다. 목표 사건 자체가 없으면 미확정입니다.</p>}
                {kind === 'status' && <p className="muted">검색은 현재 검증된 콘텐츠의 상태 이름과 내부 ID에 한합니다. 인스턴스 수는 대상이 가진 같은 상태의 개수입니다. 내부 스택 합계는 이 인스턴스들의 스택을 더합니다. 예를 들어 선물 상자 하나에 스택이 2개라면 두 값은 각각 1과 2입니다.</p>}
                {kind === 'checkpoint' && <p className="muted">지정 스킬을 처음 포함한 정산 상태입니다. 사건 직전/직후의 내부 상태나 추가 턴 여부 자체는 이 분석 계약의 지표가 아닙니다. 사건 전후의 반응·협공 횟수는 집계 구간과 행동 종류로 비교할 수 있습니다.</p>}
                <div aria-label="현재 조건 미리 보기">{current && formatCondition(current, display)}</div>
                <fieldset disabled={busy || running || !documents}>
                    <legend>성공 조건</legend>
                    <p className="muted">성공에 필요한 조건을 모두 추가하세요. 별도로 추가하지 않으면 위 양식 한 가지를 사용합니다.</p>
                    <GoalConditions labels={display} rows={goals} role="목표" addLabel="성공 조건 추가" current={current} update={updateGoals}/>
                    <details><summary>고급: 경로 제외 제약 및 분석 텍스트</summary>
                    <p className="muted">경로 제외는 실패와 별도로 표시합니다. 역탐색에서 성공 60건, 실패 20건, 제약 제외 20건이면 성공률은 전체 100개 Seed 기준 60%입니다.</p>
                    <GoalConditions labels={display} rows={constraints} role="제약" current={current} update={updateConstraints}/>
                    <AnalysisTextPanel goals={activeGoals} constraints={constraints} actors={actors} statuses={statuses}
                        apply={conditions => {
                            updateGoals(conditions.goals);
                            updateConstraints(conditions.constraints);
                            setValidation('');
                        }}/></details>
                    {namingError && <p role="alert">목표와 제약의 이름을 비워 두거나 중복할 수 없습니다.</p>}
                </fieldset>
                <div hidden={tool !== 'goal'}>
                <details><summary>실행 한도</summary>
                    <label>최대 노드<input aria-label="최대 노드" value={nodes} onChange={e => setNodes(e.target.value)}/></label>
                    {mode === 'exact' && <>
                        <label>최대 시도<input value={attempts} onChange={e => setAttempts(e.target.value)}/></label>
                        <label>최대 확률 분기<input value={splits} onChange={e => setSplits(e.target.value)}/></label>
                    </>}
                </details>
                <Button type="submit" disabled={busy || running || !documents}>{running ? '목표 분석 중' : '목표 분석 실행'}</Button>
                {validation && <p role="alert">{validation}</p>}</div>
            </form>
            <div hidden={tool !== 'goal'}>{answer && <Results labels={resultLabels} result={answer} changed={!!changed} save={save}/>}</div>
            <div hidden={tool !== 'inverse'}><InverseAnalysis {...inverse} display={display} actors={actors} documents={documents} goal={goal} busy={busy || running} save={save}/></div>
            {afterAnalysis?.(goal, documents, busy || running)}
        </div>
    </section>;
}

function Results({result, changed, save, labels: display}: {labels: AnalysisLabels; result: GoalResult; changed: boolean; save: Props['save']}) {
    const s = result.statistics;
    return <section aria-label="목표 분석 결과">
        <h3>목표 분석 결과 · {result.input.goals.length === 1 ? result.input.goals[0].name : result.input.goals.length + '개 목표'}</h3>
        <ul aria-label="조건별 확인된 판정">
            {[...result.input.goals, ...(result.input.constraints ?? [])].map((row, index) => {
                const reported = new Set(result.counterexamples.flatMap(example => example.conditions)
                    .filter(e => e.name === row.name).map(e => e.verdict));
                const success = 'successPaths' in s ? s.successPaths > 0 : s.success.numerator !== '0';
                const labels = [success && '충족 (성공 경로)', reported.has('No') && '불충족 (대표 경로)',
                    reported.has('Unknown') && '미확정 (대표 경로)'].filter(Boolean);
                return <li key={row.name}>{index < result.input.goals.length ? '목표' : '제약'} · {row.name} · {labels.join(' / ') || '경로별 판정 증거 없음'}
                    <div className="muted">{formatCondition(row, display)}</div></li>;
            })}
        </ul>
        <p className="muted">조건별 표시는 성공 경로와 Runtime이 반환한 대표 반례의 증거입니다. 조건별 전체 경로 수는 아닙니다.</p>
        {changed && <p role="note">아래 결과는 변경 전 편성에서 실행했습니다.</p>}
        <p>{result.input.mode === 'seed' ? '고정 Seed' : '정확 확률'} · 직접 행동 깊이 {result.input.horizon.maxDepth}</p>
        <p>{s.complete ? '지정한 범위를 평가했습니다.' : '탐색을 완료하지 못했습니다.'}</p>
        <ul aria-label="분석 집계">
            {'successPaths' in s ? <>
                <li>성공 {s.successPaths} 경로</li><li>실패 {s.failurePaths} 경로</li>
                <li>미확정 {s.indeterminatePaths} 경로</li><li>제약 제외 {s.constraintExcludedPaths} 경로</li>
                <li>미완료 {s.incompletePaths} 경로</li><li>유효 행동 없음 {s.noValidActionPaths} 경로</li>
                <li>정책 제외 {s.policyRejectedPaths} 경로</li><li>미산정 피해 포함 {s.pathsWithUnquantifiedDamage} 경로</li>
            </> : <>
                <li>성공 확률 범위 {rational(s.successLowerBound)} ~ {rational(s.successUpperBound)}</li>
                <li>성공 {rational(s.success)} · 실패 {rational(s.failure)}</li>
                <li>미확정 {rational(s.indeterminate)} · 제약 제외 {rational(s.constraintExcluded)}</li>
                <li>미탐색 {rational(s.unexplored)} · 실행 오류 {rational(s.error)} · 정책 제외 {rational(s.policyRejected)}</li>
                <li>전체 확률 질량 {rational(s.total)}</li>
            </>}
        </ul>
        {result.counterexamples.map((example,i) => <details key={i} open={i === 0}>
            <summary>대표 사례 {i+1} · {reason[example.reason]}</summary>
            {example.detail && <p>{example.detail}</p>}
            {example.replay.kind === 'seed' ? <p>재현 Seed {example.replay.seed}</p> :
                <><p>대표 정확 분기 질량 {rational(example.replay.weight)} · Exact 분기를 강제로 재실행할 수는 없습니다.</p>
                <details><summary>확률 분기 경로</summary><ol>{example.replay.route.map((step,j) => <li key={j}>
                    {step.kind === 'action' ? display.actor(step.action.actorId) + ' · ' + display.skill(step.action.actorId, step.action.skillId) :
                        step.request.site.kind + ' · ' + step.request.site.sourceId + ' → ' + String(step.outcome) + ' (조건부 ' + rational(step.conditionalWeight) + ')'}
                </li>)}</ol></details></>}
            {!!example.actions.length && <ol aria-label="선택 행동">{example.actions.map((a,j) => <li key={j}>
                {display.actor(a.actorId)} · {display.skill(a.actorId, a.skillId)}{a.burstLevel > 0 && ' B'+a.burstLevel}{a.targets.length ? ' → '+a.targets.map(display.actor).join(', ') : ''}
            </li>)}</ol>}
            {example.conditions.map(condition => <div key={condition.name}>
                <p>{condition.name} · {condition.verdict === 'Unknown' ? '미확정 (Unknown)' : '충족하지 않음 (No)'}</p>
                {!!condition.events.length && <ul aria-label="관련 사건">{condition.events.map(({index,event}) => <li key={index}>
                    #{index} · {event.kind} <code className="break-all">{JSON.stringify(event.data)}</code>
                </li>)}</ul>}
            </div>)}
        </details>)}
        <p className="muted">같은 목표로 두 실행을 비교하려면 분석 JSON을 내보내고 시뮬레이터의 전투 실행 비교에서 기보 A/B에 담은 뒤 목표 분석 JSON을 가져오세요.</p>
        <Button variant="outline" size="compact" onClick={() => save('battlelab-analysis.json',
            JSON.stringify({request: result.input, result}, null, 2))}>분석 요청과 결과 내보내기</Button>
    </section>;
}
