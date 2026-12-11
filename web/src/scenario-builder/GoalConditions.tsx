import { Button } from '../shared/ui';
import type { GoalRequest } from './GoalAnalysis';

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

function eventText(event: EventPattern) {
    const kind = event.actionKind as keyof typeof actionKinds | undefined;
    return [event.actorId, event.skillId, event.statusId, eventKinds[event.kind],
        event.kind === 'skill_used' ? actionKinds[kind ?? 'all'] ?? kind : undefined,
        event.sourceId && '부여자 ' + event.sourceId, event.instanceId && '인스턴스 ' + event.instanceId,
        (event.before !== undefined || event.after !== undefined) ? ((event.before ?? '*') + '→' + (event.after ?? '*')) : undefined
    ].filter(Boolean).join(' · ');
}
const occurrenceText = ({event, number}: Occurrence) => '[' + eventText(event) + '] ' + number + '번째';
function metricText(metric: Metric) {
    if (metric.kind === 'state') return [metric.actorId ?? metric.teamId, metric.skillId, metric.statusId, metric.stat,
        stateFields[metric.field] ?? metric.field, metric.sourceId && '부여자 ' + metric.sourceId,
        metric.instanceId && '인스턴스 ' + metric.instanceId].filter(Boolean).join(' · ');
    const range = metric.range;
    const when = !range || range.kind === 'through_checkpoint' ? '이 평가 시점까지'
        : range.kind === 'between' ? occurrenceText(range.first) + ' 이후 ~ ' + occurrenceText(range.last) + ' 이전'
        : occurrenceText(range.anchor) + (range.kind === 'before' ? ' 이전' : ' 이후');
    return when + ' [' + eventText(metric.event) + '] 횟수';
}
export function formatExpression(expr: Expression): string {
    switch (expr.kind) {
        case 'and': return '(' + expr.items.map(formatExpression).join(' 그리고(AND) ') + ')';
        case 'or': return '(' + expr.items.map(formatExpression).join(' 또는(OR) ') + ')';
        case 'not': return '아님(NOT) {' + formatExpression(expr.item) + '}';
        case 'occurs': return '[' + eventText(expr.event) + '] 발생';
        case 'precedes': return occurrenceText(expr.first) + '가 ' + occurrenceText(expr.last) + '보다 먼저';
        case 'compare': {
            const value = typeof expr.value === 'number' ? String(expr.value) :
                expr.value.denominator === '1' ? expr.value.numerator : expr.value.numerator + '/' + expr.value.denominator;
            return metricText(expr.metric) + ' ' + operators[expr.operator] + ' ' + value;
        }
    }
}
export function formatCondition(row: Named) {
    const boundary = row.checkpointAfter ? occurrenceText(row.checkpointAfter) + '를 처음 포함한 정산 이후'
        : scopeText[row.scope ?? 'final'];
    return boundary + ': ' + formatExpression(row.condition);
}

type Role = '목표' | '제약';
type GroupProps = { addLabel?: string; rows: Named[]; role: Role; current?: Named; update: (rows: Named[]) => void };
export function GoalConditions({ rows, role, current, update, addLabel }: GroupProps) {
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
            <p>{formatCondition(row)}</p>
            {current?.checkpointAfter && JSON.stringify(row.checkpointAfter) !== JSON.stringify(current.checkpointAfter) &&
                <p className="muted">다른 사건 정산 시점을 한 그룹 안에 섞을 수 없습니다. 새로운 {role}로 추가하세요.</p>}
            <ExpressionEditor expr={row.condition} current={!current?.checkpointAfter || JSON.stringify(row.checkpointAfter) === JSON.stringify(current.checkpointAfter) ? current?.condition : undefined} depth={0}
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

type EditorProps = { expr: Expression; current?: Expression; depth: number; set: (expr: Expression) => void };
function ExpressionEditor({ expr, current, depth, set }: EditorProps) {
    const grouped = expr.kind === 'and' || expr.kind === 'or';
    if (expr.kind === 'not') return <div className="my-1 border-l pl-2">
        <strong>NOT</strong>{' '}
        <Button type="button" size="compact" variant="ghost" onClick={() => set(expr.item)}>NOT 해제</Button>
        <ExpressionEditor expr={expr.item} current={current} depth={depth + 1} set={item => set({kind:'not',item})}/>
    </div>;
    return <div className="my-1 border-l pl-2">
        {grouped ? <>
            <label>그룹 연산<select value={expr.kind} onChange={e => set({kind: e.target.value as 'and' | 'or', items: expr.items})}>
                <option value="and">전부 충족 (AND)</option><option value="or">하나 이상 충족 (OR)</option>
            </select></label>
            <ol>{expr.items.map((item,i) => <li key={i}>
            <ExpressionEditor expr={item} current={current} depth={depth + 1} set={value => set({...expr, items: expr.items.map((old,j) => i === j ? value : old)})}/>
                {expr.items.length > 1 && <Button type="button" size="compact" variant="ghost"
                    onClick={() => set({...expr, items: expr.items.filter((_,j) => i !== j)})}>항 {i + 1} 제거</Button>}
            </li>)}</ol>
            <Button type="button" size="compact" variant="outline" disabled={!current || expr.items.length >= 32}
                onClick={() => current && set({...expr, items:[...expr.items,current]})}>현재 양식을 그룹에 추가</Button>
        </> : <p>{formatExpression(expr)}</p>}
        {!grouped && current && <Button type="button" size="compact" variant="ghost" onClick={() => set(current)}>현재 양식으로 교체</Button>}
        {depth < 4 && <>
            {!grouped && <Button type="button" size="compact" variant="outline" disabled={!current}
                onClick={() => current && set({kind:'and', items:[expr,current]})}>현재 양식과 묶기 (AND/OR)</Button>}
            <Button type="button" size="compact" variant="outline" onClick={() => set({kind:'not', item:expr})}>반전 (NOT)</Button>
        </>}
    </div>;
}
