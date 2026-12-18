import { useId, useState } from 'react';
import { Button } from '../shared/ui';
import { fromBatch, fromKifu } from '../simulator/compare';
import type { Kifu } from '../simulator/kifu';
import type { Document, State } from '../contracts/protocol';
import type { Snapshot } from '../simulator/model';
import { localWorkspace } from '../workspace/repository';
import { infoSchema, versionInfo } from '../workspace/model';
import { compareObservation, exportObservation, isActionMeasure, isStatusMeasure, measures, observationSchema, phases, projectRun,
    type Fact, type Measure, type Observation, type Verdict } from './model';

const measureLabels: Record<Measure, string> = { hp: '현재 HP', gauge: '행동 게이지 (%p)', ap: 'AP', cp: '팀 CP',
    wg: 'WG', damage: '이 행동의 실제 HP 피해 합계', status: '상태 있음 (1) / 없음 (0)', statusTurns: '상태 남은 턴',
    statusApplied: '상태 적용 확인 (1) / 없음 확인 (0)', statusRemoved: '상태 해제 확인 (1) / 없음 확인 (0)',
    maxHp: '최대 HP', speed: '속도', attack: '공격력', defense: '방어력' };
const verdictLabels: Record<Verdict, string> = { match: '일치', mismatch: '불일치', unknown: '미확정', unmapped: '대응 불가' };
const phaseLabels = { before: '행동 전', after: '행동 완료 직후', action: '행동 중' };
const kindLabels = { exact: '직접 확인', rounded: '표시값 · 오차 범위', estimate: '추정', unknown: '확인 불가' };
const sources = { screen: '게임 화면 수동 기록', recording: '녹화 수동 판독', synthetic: '합성 검증', other: '기타 수동 기록' };
const sides = { ally: '아군', enemy: '적군', other: '기타' };
const modes = { pvp: 'PvP', pve: 'PvE', other: '기타', unspecified: '미기록' };
const initialFact = (): Fact => ({ slot: 1, phase: 'before', metric: 'hp', reading: { kind: 'unknown' } });
const emptyAction = (): Observation['rows'][number] => ({ facts: [] });
const parseNumeric = (value: string) => value === '' ? undefined : Number(value);
function append<T>(items: T[], value: T) { return [...items, value]; }
function replace<T>(items: T[], index: number, value: T) { return items.map((item, i) => i === index ? value : item); }
function remove<T>(items: T[], index: number) { return items.filter((_, i) => i !== index); }

export function ManualObservationPanel({ value, onChange, record, path, snapshot, actorName, entry, busy }: {
    value: Observation; onChange: (value: Observation) => void; record: Kifu | null; path: string;
    snapshot?: Snapshot | null; actorName: (id: string) => string;
    entry: (documents: Document[]) => Promise<State | undefined>; busy: boolean;
}) {
    const token = useId();
    const [notice, setNotice] = useState('');
    const [name, setName] = useState('');
    const [pending, setPending] = useState(false);
    const slotCount = Math.max(8, value.model?.slotCount ?? 0, ...value.roster.map(item => item.slot));
    const skills = [...new Set(value.model?.actions.map(action => action.skill) ?? [])].sort();
    const modelStatuses = [...new Set(value.model?.actions.flatMap(action => action.values.flatMap(fact => fact.status ? [fact.status] : [])) ?? [])].sort();
    const checked = observationSchema.safeParse(value);
    const comparison = checked.success ? compareObservation(checked.data) : undefined;
    const patch = (fields: Partial<Observation>) => onChange({ ...value, ...fields });
    const labelSlot = (slot: number) => `참가자 ${slot}${value.roster.find(item => item.slot === slot)?.character
        ? ' · ' + value.roster.find(item => item.slot === slot)?.character : ''}`;
    const editSlot = (slot: number, change: Partial<Observation['roster'][number]>) => patch({
        roster: [...value.roster.filter(item => item.slot !== slot), {
            slot, character: '', ...value.roster.find(item => item.slot === slot), ...change
        }].sort((a, b) => a.slot - b.slot)
    });
    const slots = Array.from({ length: slotCount }, (_, i) => i + 1);
    async function bindRun() {
        if (busy || pending) return;
        try {
            const batch = !record && snapshot ? fromBatch(snapshot) : undefined;
            let run = record ? fromKifu(record, path) : batch;
            if (batch && snapshot) {
                setPending(true);
                run = fromBatch(snapshot, await entry(batch.documents));
            }
            if (!run) throw new Error('전체 사건이 있는 현재 기보 경로 또는 일괄 실행을 먼저 여세요.');
            const selected = projectRun(run);
            if (value.model && value.rows.length && !window.confirm('비교 경로를 교체합니다. 새 경로의 참가자 번호가 관측 편성과 같은지 확인하세요.')) return;
            patch({ model: selected.model, roster: value.roster.length ? value.roster :
                selected.slots.map((item, i) => ({ slot: i + 1, character: actorName(item.id),
                    side: item.team.toLowerCase() === 'blue' ? 'ally' : item.team.toLowerCase() === 'red' ? 'enemy' : 'other' })) });
            setNotice('비교 경로를 선택했습니다.');
        } catch (error) {
            setNotice(error instanceof Error ? error.message : '경로를 선택하지 못했습니다.');
        } finally { setPending(false); }
    }
    async function save() {
        if (!checked.success || pending) return;
        setPending(true); setNotice('');
        try {
            const payload = { kind: 'observation' as const, observation: checked.data };
            const info = infoSchema.parse({ id: crypto.randomUUID(), name: name.trim() || '수동 전투 관측', description: '',
                kind: payload.kind, updatedAt: new Date().toISOString(), versions: versionInfo(payload) });
            await localWorkspace.write({ info, payload });
            setNotice('이 브라우저 작업공간에 저장했습니다.');
        } catch (error) { setNotice(error instanceof Error ? error.message : '저장하지 못했습니다.'); }
        finally { setPending(false); }
    }
    function share() {
        if (!checked.success) return;
        const url = URL.createObjectURL(new Blob([JSON.stringify(exportObservation(checked.data), null, 2)], { type: 'application/json' }));
        const link = document.createElement('a'); link.href = url; link.download = 'battlelab-anonymous-observation.json'; link.click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    }
    function factEditor(items: Fact[], update: (facts: Fact[]) => void, entry = false) {
        return <div>
            {items.map((fact, i) => {
                const edit = (change: Partial<Fact>) => update(replace(items, i, { ...fact, ...change }));
                const status = isStatusMeasure(fact.metric);
                return <div className="builder-fields" key={i}>
                    <label>수치 대상<select aria-label="수치 대상" value={fact.slot} onChange={event => edit({ slot: Number(event.target.value) })}>
                        {slots.map(slot => <option key={slot} value={slot}>{labelSlot(slot)}</option>)}</select></label>
                    <label>측정 항목<select aria-label="측정 항목" value={fact.metric}
                        onChange={event => {
                            const metric = event.target.value as Measure;
                            edit({ metric, phase: isActionMeasure(metric) ? 'action' : fact.phase === 'action' ? 'after' : fact.phase,
                                status: undefined, reading: { kind: 'unknown' } });
                        }}>
                        {measures.filter(x => !entry || !isActionMeasure(x)).map(metric => <option key={metric} value={metric}>{measureLabels[metric]}</option>)}
                    </select></label>
                    {!entry && <label>측정 시점<select aria-label="측정 시점" value={fact.phase} disabled={isActionMeasure(fact.metric)}
                        onChange={event => edit({ phase: event.target.value as Fact['phase'] })}>
                        {phases.filter(p => p !== 'action' || isActionMeasure(fact.metric)).map(p => <option key={p} value={p}>{phaseLabels[p]}</option>)}
                    </select></label>}
                    {status && <label>상태 참조<input list={token + '-statuses'} value={fact.status ?? ''} onChange={event => edit({ status: event.target.value || undefined })}/></label>}
                    <label>수치 근거<select aria-label="수치 근거" value={fact.reading.kind} onChange={event => {
                        const kind = event.target.value as Fact['reading']['kind'];
                        edit({ reading: { kind, value: kind === 'unknown' ? undefined : fact.reading.value } });
                    }}>{Object.entries(kindLabels).map(([kind, label]) => <option key={kind} value={kind}>{label}</option>)}</select></label>
                    {fact.reading.kind !== 'unknown' && <label>관측 수치<input type="number" min="0" step="any" value={fact.reading.value ?? ''}
                        onChange={event => edit({ reading: { ...fact.reading, value: parseNumeric(event.target.value) } })}/></label>}
                    {fact.reading.kind === 'rounded' && <label>허용 오차 ±<input type="number" min="0" step="any" value={fact.reading.tolerance ?? ''}
                        onChange={event => edit({ reading: { ...fact.reading, tolerance: parseNumeric(event.target.value) } })}/></label>}
                    <Button variant="outline" size="compact" onClick={() => update(remove(items, i))}>수치 삭제</Button>
                </div>;
            })}
            <Button variant="outline" size="compact" disabled={items.length >= 48}
                onClick={() => update(append(items, initialFact()))}>{entry ? '시작 수치 추가' : '행동 수치 추가'}</Button>
        </div>;
    }
    const display = (result: NonNullable<typeof comparison>['initial'][number], i: number) => <li key={i}>
        {labelSlot(result.fact.slot)} · {measureLabels[result.fact.metric]}{result.fact.status ? ' · ' + result.fact.status : ''}
        {' · '}{phaseLabels[result.fact.phase]} · 관측 {result.fact.reading.value ?? '미확인'}
        {result.fact.reading.tolerance !== undefined ? ' ± ' + result.fact.reading.tolerance : ''}
        {' / 모델 '}{result.modelValue ?? '미확인'} · <strong>{verdictLabels[result.verdict]}</strong>
    </li>;

    return <details className="combat-contributions" data-testid="manual-observation">
        <summary><strong>실게임 수동 관측 비교</strong></summary>
        <p>현재 기보 분기나 일괄 실행을 선택하세요. 저장한 다른 실행은 작업공간에서 먼저 열 수 있습니다.
            관측하지 않은 사건은 생략해도 됩니다. 한 실행 경로와의 차이는 원인이나 게임 규칙을 확정하지 않습니다.</p>
        <div className="builder-fields">
            <Button variant="outline" size="compact" disabled={busy || pending} onClick={() => void bindRun()}>현재 실행을 비교 대상으로 선택</Button>
            {value.model && <span>선택된 경로 · Seed {value.model.seed} · 행동 {value.model.actions.length}건</span>}
            <label>게임 버전<input maxLength={80} value={value.gameVersion} onChange={event => patch({ gameVersion: event.target.value })}/></label>
            <label>콘텐츠<input maxLength={100} value={value.content} onChange={event => patch({ content: event.target.value })}/></label>
            <label>모드<select aria-label="모드" value={value.mode} onChange={event => patch({ mode: event.target.value as Observation['mode'] })}>
                {Object.entries(modes).map(([mode, label]) => <option key={mode} value={mode}>{label}</option>)}</select></label>
            <label>관측 출처<select aria-label="관측 출처" value={value.source} onChange={event => patch({ source: event.target.value as Observation['source'] })}>
                {Object.entries(sources).map(([source, label]) => <option key={source} value={source}>{label}</option>)}</select></label>
            <label>비고 (이 브라우저에만 저장)<textarea aria-label="비고 (이 브라우저에만 저장)" maxLength={1000} value={value.notes} onChange={event => patch({ notes: event.target.value })}/></label>
        </div>
        <details><summary>관측 편성과 시작 수치</summary>
            <p>참가자 번호는 선택한 모델의 편성 순서입니다. 비교 전에 관측 편성과 같은지 확인하세요. 별칭은 로컬에서만 유지합니다.</p>
            <div className="builder-fields">{slots.slice(0, value.model?.slotCount ?? 8).map(slot => <div key={slot}>
                <label>참가자 {slot} 별칭<input maxLength={100} value={value.roster.find(row => row.slot === slot)?.character ?? ''}
                    onChange={event => editSlot(slot, { character: event.target.value })}/></label>
                <label>진영<select aria-label={`참가자 ${slot} 진영`} value={value.roster.find(row => row.slot === slot)?.side ?? ''}
                    onChange={event => editSlot(slot, { side: (event.target.value || undefined) as Observation['roster'][number]['side'] })}>
                    <option value="">미확인</option>{Object.entries(sides).map(([id, label]) => <option value={id} key={id}>{label}</option>)}
                </select></label>
            </div>)}</div>
            {factEditor(value.initial, initial => patch({ initial }), true)}
        </details>
        <datalist id={token + '-skills'}>{skills.map(item => <option key={item} value={item}/>)}</datalist>
        <datalist id={token + '-statuses'}>{modelStatuses.map(item => <option key={item} value={item}/>)}</datalist>
        <label>기록 범위<select aria-label="기록 범위" value={value.scope} onChange={event => patch({ scope: event.target.value as Observation['scope'] })}>
            <option value="partial">일부 행동만 기록 (반응 행동 포함 가능)</option>
            <option value="selected_prefix">전투 시작부터 선택 행동 누락 없음 (반응 제외)</option>
        </select></label>
        {value.rows.map((row, i) => {
            const edit = (change: Partial<typeof row>) => patch({ rows: replace(value.rows, i, { ...row, ...change }) });
            return <fieldset key={i}><legend>관측 행동 {i + 1}</legend>
                <div className="builder-fields">
                    <label>행동자<select aria-label="행동자" value={row.actor ?? ''} onChange={event => edit({ actor: parseNumeric(event.target.value) })}>
                        <option value="">미확인</option>{slots.map(slot => <option key={slot} value={slot}>{labelSlot(slot)}</option>)}</select></label>
                    <label>스킬 참조<input list={token + '-skills'} maxLength={100} value={row.skill ?? ''} onChange={event => edit({ skill: event.target.value || undefined })}/></label>
                    <label>확인된 대상<select aria-label="확인된 대상" value={row.target ?? ''} onChange={event => edit({ target: parseNumeric(event.target.value) })}>
                        <option value="">미확인</option>{slots.map(slot => <option key={slot} value={slot}>{labelSlot(slot)}</option>)}</select></label>
                    <Button variant="outline" size="compact" onClick={() => patch({ rows: remove(value.rows, i) })}>행동 삭제</Button>
                </div>
                {factEditor(row.facts, facts => edit({ facts }))}
            </fieldset>;
        })}
        <Button variant="outline" size="compact" disabled={value.rows.length >= 200}
            onClick={() => patch({ rows: append(value.rows, emptyAction()) })}>관측 행동 추가</Button>
        <div className="builder-fields">
            <label>작업 이름<input maxLength={100} value={name} onChange={event => setName(event.target.value)}/></label>
            <Button size="compact" disabled={!checked.success || pending || !(value.initial.length || value.rows.length)} onClick={() => void save()}>
                수동 관측 저장</Button>
            <Button size="compact" variant="outline" disabled={!checked.success || !(value.initial.length || value.rows.length)} onClick={share}>비식별 관측 내보내기</Button>
        </div>
        {notice && <p role="status">{notice}</p>}
        {!checked.success && <p role="alert">수치를 입력하고, 상태 참조와 표시 수치의 허용 오차를 확인하세요.</p>}
        {comparison && (value.initial.length > 0 || value.rows.length > 0) && <section aria-label="수동 관측 비교 결과">
            <h3>관측과 시뮬레이션</h3>
            <p>{comparison.first === 0 ? '최초로 확인된 불일치: 시작 조건'
                : comparison.first !== undefined ? '최초로 확인된 불일치: 관측 행동 ' + comparison.first : '확인된 불일치 없음'}</p>
            <p>표시 정밀도 안의 값은 미확정입니다. 대응되는 중간 체크포인트 및 피해 정산값이 없으면 수치를 추정하지 않습니다.</p>
            {comparison.initial.length > 0 && <ul>{comparison.initial.map(display)}</ul>}
            <ol>{comparison.rows.map((row, i) => <li key={i}>
                <strong>{verdictLabels[row.verdict]}</strong> · 관측 {row.row.actor ? labelSlot(row.row.actor) : '미확인'} / {row.row.skill ?? '미확인'}
                {' · 모델 '}{row.matched ? labelSlot(row.matched.actor) + ' / ' + row.matched.skill + ' (#' + (row.modelIndex! + 1) + ')' : '미확인'}
                <ul>{row.comparisons.map(display)}</ul>
            </li>)}</ol>
        </section>}
    </details>;
}
