import { Button } from '../shared/ui';
import type { GoalRequest } from './GoalAnalysis';
import { fallbackLabels, type AnalysisLabels } from './analysisLabels';

type Named = GoalRequest['goals'][number];
type Expression = Named['condition'];
type Compare = Extract<Expression, { kind: 'compare' }>;
type Metric = Compare['metric'];
type Occurrence = NonNullable<Named['checkpointAfter']>;
type EventPattern = Occurrence['event'];

export const actionKinds = {
    selected: '직접 선택', all: '모든 행동', invoked: '호출', follow_up: '추가 공격', counter: '반격',
    revenge: '복수', swift_response: '신속 대응', reaction: '반응', death_reaction: '사망 반응',
    assist: '협공', chain_member: '체인 참가'
} as const;
export const stateFields: Record<string, string> = {
    ap: 'AP', cp: 'CP', gauge: '행동 게이지', cooldown: '쿨타임', hp: 'HP', status_count: '인스턴스 수',
    status_stacks: '내부 스택 합계', status_value: '상태 내부 값', stat: '유효 스탯'
};
const eventKinds = { skill_used: '스킬 사용', status_applied: '상태 적용', status_removed: '상태 제거',
    status_stacks_changed: '상태 스택 변경', hp_changed: 'HP 변경', break_entered: '브레이크 진입',
    break_recovered: '브레이크 종료', unquantified_contact: '미산정 공격 접촉' } as const;
const operators: Record<Compare['operator'], string> = { eq: '=', lt: '<', lte: '≤', gt: '>', gte: '≥' };
const scopeText = { final: '마지막 체크포인트', ever: '관측한 체크포인트 중 한 번 이상', always: '모든 관측 체크포인트' };

function eventText(event: EventPattern, labels: AnalysisLabels) {
    const kind = event.actionKind as keyof typeof actionKinds | undefined;
    return [event.actorId && labels.actor(event.actorId), event.skillId && labels.skill(event.actorId ?? '', event.skillId),
        event.statusId && labels.status(event.statusId), eventKinds[event.kind],
        event.kind === 'skill_used' ? actionKinds[kind ?? 'all'] ?? kind : undefined,
        event.sourceId && '부여자 ' + labels.actor(event.sourceId), event.instanceId && '인스턴스 ' + event.instanceId,
        (event.before !== undefined || event.after !== undefined) ? ((event.before ?? '*') + '→' + (event.after ?? '*')) : undefined
    ].filter(Boolean).join(' · ');
}
const occurrenceText = ({event, number}: Occurrence, labels: AnalysisLabels) => '[' + eventText(event, labels) + '] ' + number + '번째';
export function EndBoundaryChoice({ fallback, change }: {
    fallback?: 'battle_end'; change: (value: 'battle_end' | undefined) => void;
}) {
    return <label>종료 사건이 없을 때<select aria-label="종료 사건이 없을 때" value={fallback ?? 'strict'}
        onChange={e => change(e.target.value === 'battle_end' ? 'battle_end' : undefined)}>
        <option value="strict">지정 종료 사건 필요</option>
        <option value="battle_end">정상 전투 종료까지 평가</option>
    </select></label>;
}
export function formatMetric(metric: Metric, labels: AnalysisLabels) {
    if (metric.kind === 'state') return [metric.actorId ? labels.actor(metric.actorId) : metric.teamId && labels.team(metric.teamId),
        metric.skillId && labels.skill(metric.actorId ?? '', metric.skillId), metric.statusId && labels.status(metric.statusId), metric.stat,
        stateFields[metric.field] ?? metric.field, metric.sourceId && '부여자 ' + labels.actor(metric.sourceId),
        metric.instanceId && '인스턴스 ' + metric.instanceId].filter(Boolean).join(' · ');
    const range = metric.range;
    const interval = !range || range.kind === 'through_checkpoint' ? '이 평가 시점까지'
        : range.kind === 'between' ? occurrenceText(range.first, labels) + ' 이후 ~ ' + occurrenceText(range.last, labels) + ' 이전'
        : occurrenceText(range.anchor, labels) + (range.kind === 'before' ? ' 이전' : ' 이후');
    const when = interval + (range && 'fallback' in range && range.fallback ? ' (종료 사건이 없으면 정상 전투 종료까지)' : '');
    if (metric.kind === 'damage') {
        const participant = (value: typeof metric.source) =>
            value ? ('actorId' in value ? labels.actor(value.actorId) : labels.team(value.teamId)) : '전체';
        return when + ' ' + participant(metric.source) + ' → ' + participant(metric.target) + ' 누적 HP 피해';
    }
    return when + ' [' + eventText(metric.event, labels) + '] 횟수';
}
export function formatExpression(expr: Expression, labels: AnalysisLabels = fallbackLabels): string {
    switch (expr.kind) {
        case 'victory': return labels.team(expr.teamId) + ' 승리';
        case 'and': return '(' + expr.items.map(item => formatExpression(item, labels)).join(' 그리고(AND) ') + ')';
        case 'or': return '(' + expr.items.map(item => formatExpression(item, labels)).join(' 또는(OR) ') + ')';
        case 'not': return '아님(NOT) {' + formatExpression(expr.item, labels) + '}';
        case 'occurs': return '[' + eventText(expr.event, labels) + '] 발생';
        case 'action_prefix': return '첫 선택 순서 ' + expr.actions.map(action =>
            labels.actor(action.actorId) + ' · ' + labels.skill(action.actorId, action.skillId)).join(' → ');
        case 'precedes': return occurrenceText(expr.first, labels) + '가 ' + occurrenceText(expr.last, labels) + '보다 먼저';
        case 'compare': {
            const value = typeof expr.value === 'number' ? String(expr.value) :
                expr.value.denominator === '1' ? expr.value.numerator : expr.value.numerator + '/' + expr.value.denominator;
            return formatMetric(expr.metric, labels) + ' ' + operators[expr.operator] + ' ' + value;
        }
    }
}
export function formatCondition(row: Named, labels: AnalysisLabels = fallbackLabels) {
    const boundary = row.checkpointAfter ? occurrenceText(row.checkpointAfter, labels) + '를 처음 포함한 정산 이후'
        : scopeText[row.scope ?? 'final'];
    return boundary + ': ' + formatExpression(row.condition, labels);
}

type Role = '목표' | '제약';

export function AnalysisConditionSummary({ goals, constraints = [], labels }: {
    goals: Named[]; constraints?: Named[]; labels: AnalysisLabels;
}) {
    return <details><summary>실행한 목표와 제약</summary>
        <ul aria-label="실행한 분석 조건">
            {[...goals, ...constraints].map((row, i) => <li key={i + ':' + row.name}>
                {i < goals.length ? '목표' : '제약'} · {row.name}<div className="muted">{formatCondition(row, labels)}</div>
            </li>)}
        </ul>
    </details>;
}
type GroupProps = { labels: AnalysisLabels; addLabel?: string; rows: Named[]; role: Role; current?: Named; update: (rows: Named[]) => void };
export function GoalConditions({ rows, role, current, update, addLabel, labels }: GroupProps) {
    const list = role === '목표' ? 'goals' : 'constraints';
    const replace = (i: number, row: Named) => update(rows.map((old,j) => i === j ? row : old));
    return <div aria-label={'추가된 ' + role}>
        <h4>{role} {rows.length}/16</h4>
        {rows.map((row,i) => <div className="my-2 border-l-2 pl-3" key={list + i}>
            <label>{role} {i + 1} 이름<input aria-label={role + ' ' + (i + 1) + ' 이름'} maxLength={100}
                value={row.name} onChange={e => replace(i, {...row, name: e.target.value})}/></label>
            {!row.checkpointAfter ? <label>판정 범위<select aria-label={role + ' ' + (i + 1) + ' 범위'}
                value={row.scope ?? 'final'} onChange={e => replace(i, {...row, scope: e.target.value as Named['scope']})}>
                {Object.entries(scopeText).map(([v,label]) => <option key={v} value={v}>{label}</option>)}
            </select></label> : <p className="muted">같은 그룹의 하위 조건은 모두 이 사건 정산 시점에서 평가합니다.</p>}
            <p>{formatCondition(row, labels)}</p>
            {current?.checkpointAfter && JSON.stringify(row.checkpointAfter) !== JSON.stringify(current.checkpointAfter) &&
                <p className="muted">다른 사건 정산 시점을 한 그룹 안에 섞을 수 없습니다. 새로운 {role}로 추가하세요.</p>}
            <ExpressionEditor labels={labels} expr={row.condition} current={!current?.checkpointAfter || JSON.stringify(row.checkpointAfter) === JSON.stringify(current.checkpointAfter) ? current?.condition : undefined} depth={0}
                set={condition => replace(i, {...row,condition})}/>
            <Button type="button" size="compact" variant="ghost" onClick={() => update(rows.filter((_, n) => n !== i))}>{role} {i + 1} 제거</Button>
        </div>)}
        <Button type="button" size="compact" variant="outline" disabled={!current || rows.length >= 16}
            aria-label={`현재 양식을 ${role === '목표' ? '목표로' : '제약으로'} 추가`} onClick={() => {
                if (!current) return;
                const n = Array.from({length:17}, (_,i) => i+1).find(i => !rows.some(x => x.name.startsWith(role + ' ' + i + ' · ')));
                update([...rows, {...current, name: role + ' ' + n + ' · ' + current.name}]);
            }}>{addLabel ?? `현재 양식을 ${role === '목표' ? '목표로' : '제약으로'} 추가`}</Button>
    </div>;
}

type EditorProps = { labels: AnalysisLabels; expr: Expression; current?: Expression; depth: number; set: (expr: Expression) => void };
function ExpressionEditor({ expr, current, depth, set, labels }: EditorProps) {
    const grouped = expr.kind === 'and' || expr.kind === 'or';
    if (expr.kind === 'not') return <div className="my-1 border-l pl-2">
        <strong>NOT</strong>{' '}
        <Button type="button" size="compact" variant="ghost" onClick={() => set(expr.item)}>NOT 해제</Button>
        <ExpressionEditor labels={labels} expr={expr.item} current={current} depth={depth + 1} set={item => set({kind:'not',item})}/>
    </div>;
    return <div className="my-1 border-l pl-2">
        {grouped ? <>
            <label>그룹 연산<select value={expr.kind} onChange={e => set({kind: e.target.value as 'and' | 'or', items: expr.items})}>
                <option value="and">전부 충족 (AND)</option><option value="or">하나 이상 충족 (OR)</option>
            </select></label>
            <ol>{expr.items.map((item,i) => <li key={i}>
            <ExpressionEditor labels={labels} expr={item} current={current} depth={depth + 1} set={value => set({...expr, items: expr.items.map((old,j) => i === j ? value : old)})}/>
                {expr.items.length > 1 && <Button type="button" size="compact" variant="ghost"
                    onClick={() => set({...expr, items: expr.items.filter((_,j) => i !== j)})}>항 {i + 1} 제거</Button>}
            </li>)}</ol>
            <Button type="button" size="compact" variant="outline" disabled={!current || expr.items.length >= 32}
                onClick={() => current && set({...expr, items:[...expr.items,current]})}>현재 양식을 그룹에 추가</Button>
        </> : <p>{formatExpression(expr, labels)}</p>}
        {!grouped && current && <Button type="button" size="compact" variant="ghost" onClick={() => set(current)}>현재 양식으로 교체</Button>}
        {depth < 4 && <>
            {!grouped && <Button type="button" size="compact" variant="outline" disabled={!current}
                onClick={() => current && set({kind:'and', items:[expr,current]})}>현재 양식과 묶기 (AND/OR)</Button>}
            <Button type="button" size="compact" variant="outline" onClick={() => set({kind:'not', item:expr})}>반전 (NOT)</Button>
        </>}
    </div>;
}
