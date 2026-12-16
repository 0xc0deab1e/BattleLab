import type { GearOptimizationRequest, InverseSearchRequest } from '../contracts/protocol';
import type { AnalysisLabels } from './analysisLabels';
import type { GoalActor } from './GoalAnalysis';
import { actionKinds, EndBoundaryChoice, formatMetric } from './GoalConditions';

export type DamageObjective = NonNullable<InverseSearchRequest['objective']>;
export type DamageMetric = DamageObjective['metric'];
type Range = NonNullable<DamageMetric['range']>;
type Anchor = Extract<Range, { kind: 'between' }>['first'];

type Props = { actors: GoalActor[]; teams: string[]; labels: AnalysisLabels };
const initialAnchor = (): Anchor => ({ event: { kind: 'skill_used', actorId: '', actionKind: 'selected' }, number: 1 });
export const emptyDamage = (): DamageObjective => ({ kind: 'damage', direction: 'maximize', metric: { kind: 'damage' } });

export function validDamage(metric: DamageMetric, actors: GoalActor[], teams: string[]) {
    const validSide = (side: DamageMetric['source']) => !side || ('actorId' in side
        ? actors.some(actor => actor.id === side.actorId) : teams.includes(side.teamId));
    const validAnchor = ({ event, number }: Anchor) => Number.isInteger(number) && number >= 1 && number <= 250 &&
        actors.some(actor => event.actorId === actor.id && (!event.skillId || actor.skills.some(skill => skill.id === event.skillId)));
    const range = metric.range;
    return validSide(metric.source) && validSide(metric.target) && (!range || range.kind === 'through_checkpoint' ||
        ('first' in range ? validAnchor(range.first) && validAnchor(range.last) : validAnchor(range.anchor)));
}

function AnchorEditor({ anchor, change, title, actors, labels }: Pick<Props, 'actors' | 'labels'> & {
    anchor: Anchor; change: (value: Anchor) => void; title: string;
}) {
    const actor = actors.find(row => row.id === anchor.event.actorId);
    return <div className="builder-fields">
        <label>{title} 참가자<select aria-label={title + " 참가자"} value={anchor.event.actorId ?? ''} onChange={e => change({
            ...anchor, event: { ...anchor.event, actorId: e.target.value, skillId: undefined },
        })}>
            <option value="">선택</option>
            {!actor && anchor.event.actorId && <option value={anchor.event.actorId}>현재 편성에 없는 참가자: {anchor.event.actorId}</option>}
            {actors.map(row => <option key={row.id} value={row.id}>{labels.actor(row.id)}</option>)}
        </select></label>
        <label>{title} 스킬<select aria-label={title + " 스킬"} value={anchor.event.skillId ?? ''} disabled={!actor}
            onChange={e => change({ ...anchor, event: { ...anchor.event, skillId: e.target.value || undefined } })}>
            <option value="">모든 스킬</option>
            {anchor.event.skillId && !actor?.skills.some(skill => skill.id === anchor.event.skillId) &&
                <option value={anchor.event.skillId}>현재 참가자에게 없는 스킬: {anchor.event.skillId}</option>}
            {actor?.skills.map(skill => <option key={skill.id} value={skill.id}>{labels.skill(actor.id, skill.id)}</option>)}
        </select></label>
        <label>{title} 행동 종류<select aria-label={title + " 행동 종류"} value={anchor.event.actionKind ?? 'all'}
            onChange={e => change({ ...anchor, event: { ...anchor.event, actionKind: e.target.value === 'all' ? undefined : e.target.value } })}>
            {Object.entries(actionKinds).map(([key, name]) => <option key={key} value={key}>{name}</option>)}
        </select></label>
        <label>{title} 순번<input aria-label={title + " 순번"} type="number" min="1" max="250" required value={anchor.number || ''}
            onChange={e => change({ ...anchor, number: Number(e.target.value) })}/></label>
    </div>;
}

export function DamageMetricEditor({ actors, teams, labels, metric, change }: Props & {
    metric: DamageMetric; change: (metric: DamageMetric) => void;
}) {
    const range = metric.range;
    const selectSide = (key: 'source' | 'target', title: string) => {
        const side = metric[key];
        const value = side ? ('actorId' in side ? 'a:' + side.actorId : 't:' + side.teamId) : '';
        return <label>{title}<select aria-label={title} value={value} onChange={e => {
            const id = e.target.value.slice(2);
            change({ ...metric, [key]: !e.target.value ? undefined :
                e.target.value.startsWith('a:') ? { actorId: id } : { teamId: id } });
        }}>
            <option value="">전체</option>
            {side && !('actorId' in side ? actors.some(actor => actor.id === side.actorId) : teams.includes(side.teamId)) &&
                <option value={value}>현재 편성에 없는 선택: {'actorId' in side ? side.actorId : side.teamId}</option>}
            <optgroup label="참가자">{actors.map(actor => <option key={actor.id} value={'a:' + actor.id}>{labels.actor(actor.id)}</option>)}</optgroup>
            <optgroup label="팀">{teams.map(team => <option key={team} value={'t:' + team}>{labels.team(team)}</option>)}</optgroup>
        </select></label>;
    };
    return <div>
        <div className="builder-fields">
            {selectSide('source', '피해 출처')}
            {selectSide('target', '피해 대상')}
            <label>피해 집계 구간<select aria-label="피해 집계 구간" value={range?.kind ?? 'through_checkpoint'} onChange={e => {
                const kind = e.target.value;
                const fallback = range && 'fallback' in range ? range.fallback : undefined;
                const first = (range && ('anchor' in range ? range.anchor : 'first' in range ? range.first : undefined)) ?? initialAnchor();
                change({ ...metric, range: kind === 'between' ? { kind, first, last: { ...first, number: 2 }, fallback }
                    : kind === 'before' ? { kind, anchor: first, fallback } : kind === 'after' ? { kind, anchor: first } : undefined });
            }}>
                <option value="through_checkpoint">평가 시점까지</option>
                <option value="before">지정 사건 이전</option><option value="after">지정 사건 이후</option>
                <option value="between">지정 사건 사이</option>
            </select></label>
        </div>
        {range && 'anchor' in range && <AnchorEditor actors={actors} labels={labels} title="피해 경계" anchor={range.anchor}
            change={anchor => change({ ...metric, range: { ...range, anchor } })}/>}
        {range?.kind === 'between' && <>
            <AnchorEditor actors={actors} labels={labels} title="피해 시작 경계" anchor={range.first}
                change={first => change({ ...metric, range: { ...range, first } })}/>
            <AnchorEditor actors={actors} labels={labels} title="피해 끝 경계" anchor={range.last}
                change={last => change({ ...metric, range: { ...range, last } })}/>
        </>}
        {(range?.kind === 'before' || range?.kind === 'between') && <EndBoundaryChoice fallback={range.fallback}
            change={fallback => change({ ...metric, range: { ...range, fallback } })}/>}
        <p className="muted">실제 HP 감소만 합산합니다. 보호막 흡수·초과 피해는 제외합니다. 경계 사건 자체는 제외하며, 필요한 경계를 관측하지 못했거나 해당 구간에 미산정 피해가 있으면 값은 미확정입니다.</p>
        {!validDamage(metric, actors, teams) && <p className="muted">현재 편성의 출처·대상과 구간 경계를 지정하세요.</p>}
    </div>;
}

export function DamageObjectiveEditor({ value, change, ...props }: Props & {
    value: DamageObjective; change: (objective: DamageObjective) => void;
}) {
    return <div>
        <label>누적 피해 최적화 방향<select aria-label="누적 피해 최적화 방향" value={value.direction}
            onChange={e => change({ ...value, direction: e.target.value === 'minimize' ? 'minimize' : 'maximize' })}>
            <option value="maximize">최대화</option><option value="minimize">최소화</option>
        </select></label>
        <DamageMetricEditor {...props} metric={value.metric} change={metric => change({ ...value, metric })}/>
        <p className="muted">성공 기준을 충족한 후보를 전체 Seed 또는 정확 확률 경로의 기대 피해로 비교합니다. 전체 값을 확정하지 못한 후보는 피해 순위가 미확정입니다.</p>
    </div>;
}

export function DamageObjectiveSummary({ objective, labels }: { objective?: GearOptimizationRequest['objective']; labels: AnalysisLabels }) {
    if (objective?.kind !== 'damage') return null;
    const { metric, direction } = objective;
    return <p>실행한 목적함수: {formatMetric(metric, labels)} 기대값 {direction === 'minimize' ? '최소화' : '최대화'}</p>;
}
