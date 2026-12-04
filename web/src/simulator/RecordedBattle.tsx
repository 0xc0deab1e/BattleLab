import { useEffect, useRef, useState } from 'react';
import { useStore } from 'zustand';
import { Badge, Button } from '../shared/ui';
import { Battlefield } from './battlefield';
import { Timeline, ActionSummary } from './timeline';
import { KifuPanel } from './KifuPanel';
import { chooseAutomatic, displayOptions } from './automatic';
import { effectiveMode, lineFrom, pathTo, root, type Kifu, type PlaybackFrame } from './kifu';
import { decimal, exact } from './model';
import { ExecutionSource } from './provenance';
import type { makeStore } from './store';

type Inspection = { id: string; index: number };
type Playback = 'paused' | 'continuous' | 'immediate';
const emptyEvents: [] = [];
const labels: Record<PlaybackFrame['kind'], string> = {
    entry: '전투 입장', decision: '행동 직전', action: '행동 완료', settled: '턴 정산', victory: '전투 종료', limit: '안전 한도 도달'
};
const unavailable = { cooldown: '쿨타임', locked: '초월 해금 전', ap: 'AP 부족', targets: '유효 대상 부족' };

function positions(record: Kifu, id: string) {
    if (id === root) return record.initial;
    const node = record.nodes[id];
    return node ? [...(record.transitions[node.parent]?.frames ?? []), ...node.frames] : [];
}

export function RecordedBattle({ store, active, start }: {
    store: ReturnType<typeof makeStore>; active: boolean; start: (op: 'prepare' | 'batch') => void;
}) {
    const s = useStore(store);
    const { record, live } = s;
    const [inspection, setInspection] = useState<Inspection>();
    const [selection, setSelection] = useState(root);
    const [playback, setPlayback] = useState<Playback>('paused');
    const [speed, setSpeed] = useState(1);
    const [queue, setQueue] = useState<PlaybackFrame[]>([]);
    const [shown, setShown] = useState<PlaybackFrame>();
    const generation = useRef(0);
    const inFlight = useRef(false);
    const examinedFrames = record && inspection ? positions(record, inspection.id) : [];
    const examined = inspection ? examinedFrames.at(inspection.index) : undefined;
    const saved = record && ((record.live.advances ? record.transitions[record.live.parent]?.frames.at(-1) : undefined)
        ?? (record.live.parent === root ? record.initial.at(-1) : record.nodes[record.live.parent]?.frames.at(-1)));
    const current = examined ?? (!inspection ? shown ?? saved ?? undefined : undefined);
    const snapshot = live?.snapshot ?? s.retired ?? s.last;
    const state = current?.state ?? (live ? snapshot?.state : saved?.state ?? snapshot?.state);
    const input = !inspection && !queue.length ? live?.input : undefined;
    const actor = state?.units.find(unit => unit.id === input?.choice.actorId);
    const mode = actor && record ? effectiveMode(record.settings, actor.id, actor.team) : 'manual';
    const option = input?.choice.options.find(row => row.skillId === s.skill && row.burstLevel === s.burstLevel && row.available);
    const ready = Boolean(option && (option.count === null || option.count === s.targets.length));
    const busy = Boolean(s.pending);
    const ended = record?.termination ?? (snapshot?.kind === 'turn_limit' ? 'limit' : snapshot?.kind === 'simulation_ended' ? 'victory' : undefined);
    const viewing = inspection?.id ?? (record?.live.parent === root ? undefined : record?.live.parent);
    const pathId = record?.nodes[selection] ? selection : root;

    function pause() { generation.current++; setPlayback('paused'); }
    function clearInspection() { setInspection(undefined); setShown(undefined); setQueue([]); }
    async function load(value: Kifu) {
        pause();
        const ticket = generation.current;
        await store.restore(value);
        if (store.getState().error || ticket !== generation.current) return;
        clearInspection(); setSelection(value.live.parent);
    }
    async function showNode(id: string, updateSelection = true) {
        const record = store.getState().record;
        if (!record) return;
        pause();
        if (updateSelection && id !== root) setSelection(id);
        setInspection({ id, index: -1 });
        if (!positions(record, id).length || (id !== root && !record.nodes[id]?.frames.length)) await store.hydrate(record, id);
    }
    function move(direction: -1 | 1) {
        if (!record) return;
        pause();
        const path = lineFrom(record, pathId);
        const id = inspection?.id ?? record.live.parent;
        const sequence = positions(record, id);
        const index = inspection?.index === undefined || inspection.index < 0 ? sequence.length - 1 : inspection.index;
        const next = index + direction;
        if (next >= 0 && next < sequence.length) { setInspection({ id, index: next }); return; }
        const ordinal = id === root ? -1 : path.findIndex(node => node.id === id);
        const target = path[ordinal + direction]?.id ?? (direction < 0 && ordinal === 0 ? root : undefined);
        if (!target) return;
        const targetFrames = positions(record, target);
        if (!targetFrames.length) { void showNode(target, false); return; }
        const first = targetFrames[0].kind === 'decision' && targetFrames.length > 1 ? 1 : 0;
        setInspection({ id: target, index: direction < 0 ? -1 : first });
    }
    useEffect(() => {
        if (live?.snapshot.kind === 'prepared') {
            pause(); clearInspection(); setSelection(root);
        }
    }, [live]);
    useEffect(() => {
        if (!active) { pause(); return; }
        const onKey = (event: KeyboardEvent) => {
            if (!record || event.defaultPrevented || event.altKey || event.ctrlKey || event.metaKey
                || (event.target instanceof HTMLElement && (event.target.isContentEditable || event.target.closest('input, textarea, select, [role="textbox"]')))) return;
            if (event.key === 'ArrowLeft' || event.key === 'ArrowRight') {
                event.preventDefault();
                move(event.key === 'ArrowLeft' ? -1 : 1);
            }
        };
        window.addEventListener('keydown', onKey);
        return () => window.removeEventListener('keydown', onKey);
    });

    function present(points: PlaybackFrame[], all: boolean) {
        if (!points.length) return;
        setShown(all ? points.at(-1) : points[0]);
        setQueue(all ? [] : points.slice(1));
    }
    async function tick(kind: Playback | 'step', manual = false) {
        if (inFlight.current || store.getState().pending || inspection) return;
        if (queue.length && !manual) { present(queue, kind === 'immediate'); return; }
        const before = store.getState();
        if (!before.record || !before.live) { pause(); return; }
        inFlight.current = true;
        const ticket = generation.current;
        try {
            if (before.live.input) {
                const decision = before.live.input.choice;
                const unit = before.live.snapshot.state.units.find(item => item.id === decision.actorId);
                const automatic = unit && effectiveMode(before.record.settings, unit.id, unit.team) === 'auto';
                const choice = !manual && automatic ? chooseAutomatic(decision, before.live.snapshot.state) : undefined;
                if (!manual && !choice) { pause(); return; }
                const id = await store.submit(choice);
                const after = store.getState();
                if (id) {
                    const reused = Boolean(before.record.nodes[id]);
                    setSelection(id);
                    present(after.record?.nodes[id].frames ?? [], reused || kind === 'immediate');
                }
            } else if (before.live.simulation && !before.record.termination) {
                await store.advance();
                const after = store.getState();
                const startIndex = before.live.prelude?.length ?? 0;
                present(after.live?.prelude?.slice(startIndex) ?? [], kind === 'immediate');
            } else pause();
            if (store.getState().error && ticket === generation.current) pause();
        } finally { inFlight.current = false; }
    }
    useEffect(() => {
        if (playback === 'paused' || busy || inspection || !active) return;
        const ticket = generation.current;
        const timer = window.setTimeout(() => {
            if (ticket === generation.current) void tick(playback);
        }, playback === 'immediate' ? 0 : 650 / speed);
        return () => window.clearTimeout(timer);
    });

    function actorName(id: string) {
        const unit = state?.units.find(row => row.id === id);
        const display = record?.library?.entries.find(row => row.kind === 'unit' && row.id === unit?.definitionId)?.name;
        return display ? `${display} · ${id}` : id;
    }
    const currentEvents = current?.events ?? snapshot?.events ?? emptyEvents;
    const positionFrames = inspection ? examinedFrames : record && viewing ? positions(record, viewing) : record?.initial ?? [];
    const positionIndex = current ? positionFrames.indexOf(current) : -1;
    const previous = positionIndex > 0 ? positionFrames[positionIndex - 1].state : undefined;
    const changes = current?.state.units.flatMap(unit => {
        const before = previous?.units.find(item => item.id === unit.id);
        if (!before || exact(before.gauge) === exact(unit.gauge)) return [];
        return [`${actorName(unit.id)} 게이지 ${exact(before.gauge)} → ${exact(unit.gauge)}`];
    }) ?? [];
    if (current?.state.extraTurn && previous?.extraTurn !== current.state.extraTurn)
        changes.push(`추가 턴 · ${actorName(current.state.extraTurn)}`);
    const finalOutcome = snapshot?.outcome ?? saved?.outcome;
    const status = inspection ? '기보 조회' : ended === 'victory' ? (finalOutcome?.kind === 'victory' ? finalOutcome.team + ' 승리' : '무승부')
        : ended === 'limit' ? '안전 한도 도달' : ended === 'stopped' ? '사용자 중단'
        : ended === 'error' || s.error ? '실행 오류' : playback !== 'paused' ? '재생 중'
        : input && mode === 'manual' ? '수동 선택 대기' : live ? '일시정지' : record ? '기보 복원 가능' : '대기';

    return <>
        <section className="panel battle-panel" aria-label="전투 현황">
            <div className="panel-head"><h2>전투 현황</h2><Badge>{status}</Badge></div>
            <div className="battle-meta">
                <span>소비 턴<strong>{state?.turnsConsumed ?? '–'}</strong></span>
                <span>시각<strong title={exact(state?.time)}>{state ? decimal(state.time) : '–'}</strong></span>
                <span>Seed<strong>{state?.seed ?? '–'}</strong></span>
            </div>
            {s.executed && s.executed !== s.documents && <p className="snapshot-note">현재 전투는 준비 당시의 입력을 사용합니다.</p>}
            {snapshot?.provenance && !record && <ExecutionSource snapshot={snapshot}/>}
            <Battlefield state={state} actor={actor?.id ?? (current?.kind === 'action' ? String(current.events.at(-1)?.data.actorId ?? '') : undefined)}
                eligible={option?.policy === 'none' || busy ? undefined : option?.eligibleTargets}
                targets={input ? s.targets : []} onTarget={store.toggleTarget} displayName={actorName}/>
            {record && <div className="action-panel">
                <div className="kifu-controls">
                    <Button size="compact" variant="outline" disabled={!viewing} onClick={() => move(-1)}>←</Button>
                    <Button size="compact" variant="outline" disabled={!viewing} onClick={() => move(1)}>→</Button>
                    <span data-testid="playback-position">{current ? labels[current.kind] : input ? '행동 직전' : '실행 위치'}
                        {current?.kind === 'action' && current.events.at(-1)?.kind === 'action_finished' &&
                            ` · ${String(current.events.at(-1)?.data.actionKind)} · ${String(current.events.at(-1)?.data.skillId)}`}</span>
                    <Button size="compact" variant="ghost" disabled={!inspection} onClick={() => setInspection(undefined)}>실행 위치로</Button>
                    {!live && <Button size="compact" disabled={busy} onClick={() => void load(record)}>실행 상태 복원</Button>}
                    {inspection && examined?.kind === 'decision' && inspection.id !== root && <Button size="compact" disabled={busy} onClick={async () => {
                        const parent = record.nodes[inspection.id].parent;
                        await store.restore(record, { parent, advances: record.transitions[parent].advances });
                        if (!store.getState().error) clearInspection();
                    }}>이 결정에서 행동 선택</Button>}
                </div>
                {!inspection && live && <div className="kifu-controls">
                    <Button size="compact" disabled={busy || (!queue.length && (ended !== undefined || (input && mode === 'manual')))} onClick={() => { pause(); void tick('step'); }}>다음 단계</Button>
                    <Button size="compact" variant="outline" disabled={Boolean(ended) && !queue.length} onClick={() => setPlayback('continuous')}>연속 재생</Button>
                    <Button size="compact" variant="outline" disabled={Boolean(ended) && !queue.length} onClick={() => setPlayback('immediate')}>즉시 진행</Button>
                    <Button size="compact" variant="outline" disabled={playback === 'paused'} onClick={pause}>일시정지</Button>
                    <Button size="compact" variant="ghost" disabled={Boolean(ended)} onClick={() => { pause(); store.stop(); }}>중단</Button>
                    {(ended === 'stopped' || ended === 'error') && <Button size="compact" variant="outline" disabled={busy} onClick={store.resume}>계속</Button>}
                    <label>재생 속도 <select value={speed} onChange={e => setSpeed(Number(e.target.value))}>
                        {[0.5, 1, 2, 4].map(value => <option key={value} value={value}>{value}배</option>)}</select></label>
                </div>}
                <details><summary>행동 선택 설정</summary>
                    <label>전투 전체 <select value={record.settings.battle} onChange={e => store.setSettings({ ...record.settings, battle: e.target.value as 'auto' | 'manual' })}>
                        <option value="manual">수동</option><option value="auto">자동</option></select></label>
                    {[...new Set(state?.units.map(unit => unit.team))].map(team => <label key={team}>팀 {team} <select
                        aria-label={`팀 ${team} 행동 선택`} value={record.settings.teams[team] ?? ''} onChange={e => {
                            const teams = { ...record.settings.teams };
                            if (e.target.value) teams[team] = e.target.value as 'auto' | 'manual'; else delete teams[team];
                            store.setSettings({ ...record.settings, teams });
                        }}><option value="">상속</option><option value="manual">수동</option><option value="auto">자동</option></select></label>)}
                    {state?.units.map(unit => <label key={unit.id}>{actorName(unit.id)} <select aria-label={`${unit.id} 행동 선택`}
                        value={record.settings.actors[unit.id] ?? ''} onChange={e => {
                            const actors = { ...record.settings.actors };
                            if (e.target.value) actors[unit.id] = e.target.value as 'auto' | 'manual'; else delete actors[unit.id];
                            store.setSettings({ ...record.settings, actors });
                        }}><option value="">상속</option><option value="manual">수동</option><option value="auto">자동</option></select>
                        <small> 적용 {effectiveMode(record.settings, unit.id, unit.team) === 'manual' ? '수동' : '자동'}</small></label>)}
                </details>
                {input && <><h3>{actorName(input.choice.actorId)} · {input.choice.turn}턴 · {mode === 'auto' ? '자동' : '수동'}</h3>
                    <fieldset className="skill-options" disabled={busy || mode === 'auto'}><legend>스킬 선택</legend>
                        {[...new Set(displayOptions(input.choice).map(row => row.skillId))].map(id => <div className="skill-group" key={id}>
                            {displayOptions(input.choice).filter(row => row.skillId === id).map(row => {
                                const label = row.name ?? row.skillId;
                                const name = row.burstLevel ? `${label} · 버스트 ${row.burstLevel} · AP ${row.apCost}` : label;
                                const selected = s.skill === row.skillId && s.burstLevel === row.burstLevel;
                                return <label key={row.burstLevel} data-active={selected}>
                                    <input type="radio" name="skill" aria-label={name} checked={selected} disabled={!row.available}
                                        onChange={() => store.selectSkill(row.skillId, row.burstLevel)}/>
                                    <span>{row.slot && <small>S{row.slot} </small>}{name}</span>
                                    <small>{row.reason ? unavailable[row.reason] : '사용 가능'}{row.cooldown > 0 ? ` · ${row.cooldown}턴` : ''}</small>
                                </label>;
                            })}
                        </div>)}
                    </fieldset>
                    {option?.policy !== 'none' && option && <fieldset className="target-options" disabled={busy || mode === 'auto'}>
                        <legend>대상 {s.targets.length} / {option.count ?? '자유'}</legend>
                        {option.eligibleTargets.map(id => <label key={id}><input type="checkbox" checked={s.targets.includes(id)}
                            aria-label={id} onChange={() => store.toggleTarget(id)}/>{actorName(id)}{s.targets.includes(id) ? ` · ${s.targets.indexOf(id) + 1}` : ''}</label>)}
                    </fieldset>}
                    <Button size="compact" disabled={!ready || busy || mode === 'auto' || Boolean(ended)} onClick={() => void tick('step', true)}>행동 제출</Button>
                </>}
            </div>}
            <ActionSummary events={currentEvents} changes={changes}/>
            <KifuPanel record={record} selection={pathId} viewing={viewing} busy={busy} onView={id => void showNode(id)}
                onLoad={value => void load(value)} onName={store.editBranch} onDelete={async id => {
                    pause(); const parent = record?.nodes[id]?.parent ?? root;
                    await store.deleteBranch(id);
                    if (store.getState().record?.nodes[id]) return;
                    setSelection(parent); clearInspection();
                }} onRevise={async (documents, actions) => {
                    if (!record) return;
                    pause(); await store.revise(record, documents, actions);
                    if (!store.getState().error) { clearInspection(); setSelection(store.getState().record?.live.parent ?? root); }
                }} onAnalyze={async (documents, prefix) => {
                    const reply = await store.query({ op: 'analyze_prefix', documents, prefix, depth: 1 });
                    return reply?.kind === 'prefix_analysis'
                        ? `접두부 ${prefix}개 · 다음 행동자 ${actorName(reply.actor)} · ${reply.paths}개 경로 · ${reply.visited}개 노드${reply.complete ? '' : ' · 한도 도달'}`
                        : undefined;
                }} actorName={actorName}/>
            {!record && !snapshot && <Button size="compact" variant="ghost" disabled={busy} onClick={() => start('prepare')}>DSL 문서로 전투 준비</Button>}
        </section>
        <aside className="panel timeline-panel" aria-label="사건 이력"><Timeline events={currentEvents}
            preview={!current ? snapshot?.preview ?? emptyEvents : emptyEvents}
            eventOffset={!current ? snapshot?.eventOffset : undefined} turnOffset={current ? Number(current.state.turnsConsumed) : snapshot?.turnOffset}/></aside>
    </>;
}
