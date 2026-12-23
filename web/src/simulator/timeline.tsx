import { memo, useMemo, useState } from 'react';
import { ListFilter, Radio, Terminal } from 'lucide-react';
import type { Event } from '../contracts/protocol';
import { Badge, Button } from '../shared/ui';
import { rationalSchema } from '../contracts/protocol';
import { exact } from './model';

const filters = ['전체', '턴·행동', '피해·회복', '상태 변화', '사망·부활', '확률·판정', '상세 진단'] as const;
const names: Record<string, string> = {
    entered_battle: '전투 입장', initial_gauge_rolled: '초기 AG 난수', action_points_changed: 'AP 변경', unquantified_attack_hit: '공격 적중 · 피해 미산정',
    turn_acquired: '행동권 획득', turn_started: '턴 시작', turn_ending: '턴 마무리', turn_consumed: '턴 소비', turn_ended: '턴 종료',
    action_started: '행동 시작', action_finished: '행동 종료', action_skipped: '행동 건너뜀', action_cancelled: '행동 취소',
    skill_used: '스킬 사용', effect_activated: '효과 발동', damage_resolved: '피해 정산', healed: '회복', died: '사망', revived: '부활',
    attack_hit: '공격 적중', damage_applied: '피해 적용', hit: '적중 통지', damage_calculated: '피해 공식', damage_blocked: '피해 차단',
    damage_shared: '피해 분담', damage_consequence: '피해 후속 사건', shield_absorbed: '실드 흡수', hp_changed: 'HP 변경',
    random_decision: '난수 판정', effect_application_checked: '효과 사전 판정', status_applied: '상태 부여',
    defeated: '조건부 사망', attack_variant_declared: '공격 형태',
    revival_prohibited: '부활·소생 금지', revival_attempt_blocked: '부활 시도 차단',
    status_removed: '상태 제거', status_refreshed: '상태 갱신', status_duration_extended: '지속시간 연장',
    status_replaced: '상태 교체', status_stacks_changed: '중첩 변경'
};
const details = new Set(['hit','attack_hit','damage_applied','damage_calculated','damage_blocked','damage_shared',
    'damage_consequence','shield_absorbed','hp_changed','random_decision','effect_application_checked']);
const actionKinds = new Set(['skill_used','effect_activated', 'action_started', 'action_cancelled', 'action_finished', 'action_skipped']);
const field = (value: unknown): Record<string, unknown> => value !== null && typeof value === 'object' && !Array.isArray(value) ? value as Record<string, unknown> : {};
const str = (value: unknown) => typeof value === 'string' || typeof value === 'number' ? String(value) : '';
function identity(value: unknown) {
    return value !== null && typeof value === 'object' ? JSON.stringify(value) : '';
}
function links(event: Event) {
    const d = event.data, ctx = field(d.context), random = field(d.result);
    const related = field(random.relatedId);
    const damage = d.damageId ?? ctx.damageId ?? related.damageId ?? (related.index !== undefined ? related : undefined);
    const application = d.applicationId ?? (related.ordinal !== undefined ? related : undefined);
    const action = d.actionId ?? ctx.actionId ?? field(application).actionId;
    return [identity(damage), identity(application), identity(action)].filter(Boolean);
}
function belongs(kind: string, filter: typeof filters[number]) {
    switch (filter) {
        case '전체': return true;
        case '턴·행동': return kind.startsWith('turn_') || actionKinds.has(kind) || kind === 'entered_battle' || kind === 'initial_gauge_rolled' || kind === 'action_points_changed';
        case '피해·회복': return kind === 'damage_resolved' || kind === 'healed' || kind === 'unquantified_attack_hit';
        case '상태 변화': return kind.startsWith('status_');
        case '사망·부활': return ['died', 'revived', 'defeated', 'revival_prohibited', 'revival_attempt_blocked'].includes(kind);
        case '확률·판정': return kind === 'random_decision' || kind === 'effect_application_checked';
        case '상세 진단': return details.has(kind);
    }
}
const identityName = (id: string) => id;
function summary(event: Event, name = identityName) {
    const d = event.data, ctx = field(d.context);
    const unit = (value: unknown) => typeof value === 'string' && value ? name(value) : '';
    const action = field(d.action), actor = unit(d.actorId ?? action.actorId ?? d.sourceId);
    const target = unit(d.targetId ?? ctx.targetId);
    const skill = str(d.skillId ?? action.skillId);
    switch (event.kind) {
        case 'defeated': return [target, str(d.cause)].filter(Boolean).join(' · ');
        case 'attack_variant_declared': return [unit(field(field(d.trace).action).actorId), str(d.variant)].filter(Boolean).join(' · ');
        case 'entered_battle': return unit(d.unitId);
        case 'initial_gauge_rolled': return `${unit(d.unitId)} +${d.bonus}%p`;
        case 'action_points_changed': return `${unit(d.unitId)} · ${str(d.before)} → ${str(d.after)} AP`;
        case 'unquantified_attack_hit': return `${actor} → ${target} · ${skill}`;
        case 'skill_used': return [actor, skill, Number(action.burstLevel) > 0 ? `버스트 ${str(action.burstLevel)}` : ''].filter(Boolean).join(' · ');
        case 'damage_resolved': return `${unit(ctx.actorId)} → ${target} · HP −${str(d.hpLost)}`;
        case 'healed': return `${target} · ${str(d.before)} → ${str(d.after)}`;
        case 'effect_application_checked': {
            const outcome = str(d.outcome);
            return `${target} · ${outcome === 'PassedApplication' ? '사전 판정 통과' : outcome}`;
        }
        case 'random_decision': return [target || actor, str(field(d.result).kind)].filter(Boolean).join(' · ');
        default: return [actor || target || unit(field(d.turn).actorId), skill || str(d.statusId ?? d.reason)].filter(Boolean).join(' · ');
    }
}
function valueText(value: unknown) {
    const number = rationalSchema.safeParse(value);
    return number.success ? exact(number.data) : typeof value === 'boolean' ? (value ? '예' : '아니오') : str(value) || '–';
}
const damageFields = [
    ['requested','요청 피해'], ['modified','피해 보정 후'], ['blocked','차단'], ['shared','분담'],
    ['absorbed','실드 흡수'], ['hpFloor','HP 하한'], ['hpLost','실제 HP 감소'], ['overkill','오버킬'], ['critical','치명타']
];
const formulaFields = [
    ['formulaId','공식'], ['baseDamage','기본 피해'], ['damageMultiplier','피해 배율'], ['defenseMultiplier','방어 배율'],
    ['exactDamage','절삭 전 피해'], ['requested','요청 피해']
];
const clipFormulaFields = [
    ['formulaId','공식'], ['defense','적용 방어력'], ['piercePowerRate','비율 관통 (‰)'], ['flatPiercePower','고정 관통'],
    ['elementRate','속성 배율 (‰)'], ['finalDamageReduction','최종 피해 감소 (‰)'], ['finalDamageIncrease','최종 피해 증가 (‰)'],
    ['totalFactor','총 타격 계수 (‰)'], ['landedHits','적중 타격 수'], ['referenceDamage','총 계수 기준 피해'],
    ['lastHitCorrection','마지막 타격 보정'], ['requested','요청 피해']
];
const applicationFields = [
    ['effect','효과'], ['targetId','대상'], ['ignoresImmunity','면역 무시'], ['checksResistance','저항 검사'],
    ['activationRate','기본 발동률'], ['resistancePassRate','저항 통과율']
];
type Row = { event: Event; index: number; turn: number; preview: boolean; current: boolean; future: boolean };
const summaries = new Set(['damage_applied', 'unquantified_attack_hit', 'healed', 'died', 'revived', 'defeated', 'revival_prohibited', 'revival_attempt_blocked',
    'status_applied', 'status_removed', 'status_replaced', 'status_refreshed', 'status_stacks_changed',
    'action_points_changed', 'gauge_changed', 'extra_turn_granted', 'action_finished']);

export function ActionSummary({ events, changes = [], actorName }: { events: Event[]; changes?: string[]; actorName?: (id: string) => string }) {
    const highlights = events.filter(event => summaries.has(event.kind));
    return <section className="action-summary" aria-label="행동 요약">
        <h3>행동 요약</h3>
        {highlights.length || changes.length ? <ul>{highlights.map((event, index) =>
            <li key={index}><strong>{names[event.kind] ?? event.kind}</strong> {summary(event, actorName)}</li>)}
            {changes.map(change => <li key={change}>{change}</li>)}</ul> : <p className="muted">주요 변화 없음</p>}
    </section>;
}
const PAGE = 60;
export type TimelineDisplay = { height: 'fixed' | 'auto'; diagnostics: boolean };
const displayKey = 'battlelab.timeline-display';
export function useTimelineDisplay() {
    const [display, setDisplay] = useState<TimelineDisplay>(() => {
        try {
            const value = JSON.parse(localStorage.getItem(displayKey) ?? '{}');
            return { height: value.height === 'auto' ? 'auto' : 'fixed', diagnostics: value.diagnostics !== false };
        } catch { return { height: 'fixed', diagnostics: true }; }
    });
    function update(value: TimelineDisplay) {
        setDisplay(value);
        try { localStorage.setItem(displayKey, JSON.stringify(value)); } catch { /* A blocked store still permits session settings. */ }
    }
    return { display, update };
}
export function TimelineDisplaySettings({ display, update }: ReturnType<typeof useTimelineDisplay>) {
    return <div className="timeline-settings">
        <label>타임라인 높이 <select value={display.height} onChange={event =>
            update({ ...display, height: event.target.value === 'auto' ? 'auto' : 'fixed' })}>
            <option value="fixed">고정 높이</option><option value="auto">자동 높이</option>
        </select></label>
        <label><input type="checkbox" checked={display.diagnostics} onChange={event =>
            update({ ...display, diagnostics: event.target.checked })}/> 상세 진단 사건</label>
    </div>;
}
export const Timeline = memo(function Timeline({ events, preview, eventOffset = 0, turnOffset = 0, range, display, actorName }: {
    events: Event[]; preview: Event[]; eventOffset?: number; turnOffset?: number;
    range?: { start: number; end: number };
    display: TimelineDisplay; actorName?: (id: string) => string;
}) {
    const [filter, choose] = useState<typeof filters[number]>('전체');
    const [page, setPage] = useState<{ index: number; start?: number; end?: number } | null>(null);
    const [selected, select] = useState<Row | null>(null);
    const rows = useMemo(() => {
        let turn = turnOffset;
        return [...events, ...preview].map((event, index) => {
            if (event.kind === 'turn_acquired') turn++;
            return { event, index, turn, preview: index >= events.length,
                current: !!range && index >= range.start && index < range.end, future: !!range && index >= range.end };
        });
    }, [events, preview, turnOffset, range]);
    const filtered = useMemo(() => rows.filter(row => (display.diagnostics || !details.has(row.event.kind)) &&
        belongs(row.event.kind, filter)), [rows, filter, display.diagnostics]);
    const max = Math.max(0, Math.ceil(filtered.length / PAGE) - 1);
    const focused = range ? filtered.findIndex(row => row.index >= range.start) : -1;
    const automaticPage = focused < 0 ? max : Math.floor(focused / PAGE);
    const actual = page && page.start === range?.start && page.end === range?.end ? Math.min(page.index, max) : automaticPage;
    const goTo = (index: number) => setPage({ index, start: range?.start, end: range?.end });
    const visible = filtered.slice(actual * PAGE, (actual + 1) * PAGE);
    const detail = selected && filtered.some(row => row.event === selected.event) ? selected.event : null;
    const linked = useMemo(() => {
        if (!detail) return [];
        const keys = links(detail);
        return keys.length ? rows.filter(row => row.event !== detail &&
            (display.diagnostics || !details.has(row.event.kind)) && links(row.event).some(key => keys.includes(key))) : [];
    }, [detail, rows, display.diagnostics]);
    const clipFormula = detail?.kind === 'damage_calculated' && detail.data.formulaId === 'stat-damage-v2';
    const hitRuns = clipFormula && Array.isArray(detail.data.hitRuns) ? detail.data.hitRuns.map(field) : [];
    const fieldList = detail?.kind === 'damage_resolved' ? damageFields : detail?.kind === 'damage_calculated'
        ? (clipFormula ? clipFormulaFields : formulaFields) : detail?.kind === 'effect_application_checked' ? applicationFields : [];
    return <>
        <label className="timeline-filter"><ListFilter size={15}/><select aria-label="사건 분류" value={filter} onChange={e => {
            choose(e.target.value as typeof filter); setPage(null);
        }}>{filters.map(item => <option key={item}>{item}</option>)}</select></label>
        <div className="timeline-list" data-testid="timeline" data-height={display.height}>
            {!visible.length && <div className="empty"><Radio size={20}/><strong>표시할 사건 없음</strong><p>전투를 실행하면 시간 순서대로 표시됩니다.</p></div>}
            {visible.map((row, i) => <div key={row.index}>
                {(i === 0 || visible[i - 1].turn !== row.turn) && <div className="turn-label">{row.turn ? `TURN ${String(row.turn).padStart(2,'0')}` : '준비'}</div>}
                <button type="button" className="event-row" data-active={selected?.event === row.event} onClick={() => select(row)}
                    data-kind={row.event.kind} data-current-observation={row.current} data-future={row.future}>
                    <code>{String(eventOffset + row.index + 1).padStart(3, '0')}</code><span><strong>{names[row.event.kind] ?? row.event.kind}</strong>
                        <small>{summary(row.event, actorName)}</small></span>
                    {row.future ? <Badge>이후</Badge> : row.preview ? <Badge tone="warning">선택 전</Badge>
                        : details.has(row.event.kind) && <span title="진단 기록" className="event-marker"/>}
                </button>
            </div>)}
        </div>
        {max > 0 && <div className="pagination"><Button variant="ghost" size="compact" disabled={actual === 0} onClick={() => goTo(actual - 1)}>이전</Button>
            <code>{actual + 1} / {max + 1}</code><Button variant="ghost" size="compact" disabled={actual === max} onClick={() => goTo(actual + 1)}>다음</Button></div>}
        <div className="event-details">
            <h3><Terminal size={15}/>사건 상세</h3>
            {!detail ? <p className="muted">사건을 선택하면 연결된 기록과 원본 DTO를 볼 수 있습니다.</p> : <>
                <div className="flex flex-wrap items-center gap-2"><strong>{names[detail.kind] ?? detail.kind}</strong>
                    {details.has(detail.kind) && <Badge>진단</Badge>}</div>
                <p>{summary(detail, actorName)}</p>
                {fieldList.length > 0 && <dl className="damage-grid">{fieldList.map(([key, label]) => <div key={key}>
                    <dt>{label}</dt><dd>{valueText(detail.data[key] ?? field(detail.data.context)[key])}</dd>
                </div>)}</dl>}
                {hitRuns.length > 0 && <details><summary>타격 그룹</summary><ol>{hitRuns.map((run, index) =>
                    <li key={index}>타격당 {valueText(run.damage)} 피해 × {valueText(run.count)}회</li>)}</ol></details>}
                {detail.kind === 'effect_application_checked' && <p className="muted">사전 판정과 실제 상태 부여는 별도 사건으로 표시합니다.</p>}
                {linked.length > 0 && <details><summary>연결 기록 {linked.length}건</summary><div className="linked-list">{linked.map(row =>
                    <Button key={row.index} variant="ghost" size="compact" onClick={() => select(row)}>#{eventOffset + row.index + 1} {names[row.event.kind] ?? row.event.kind}</Button>)}</div></details>}
                <details><summary>원본 DTO</summary><pre>{JSON.stringify(detail, null, 2)}</pre></details>
                {detail.kind.startsWith('damage_') && <p className="muted">전투 모델은 피해 공식에 구현 가설을 포함합니다.</p>}
            </>}
        </div>
    </>;
});
