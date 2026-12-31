import { useEffect, useMemo, useRef, useState } from 'react';
import { useStore } from 'zustand';
import { Badge, Button } from '../shared/ui';
import { Battlefield } from './battlefield';
import { Timeline, ActionSummary, TimelineDisplaySettings, useTimelineDisplay } from './timeline';
import { notifyFailure } from '../shared/FailureToasts';
import { PathTimeline } from './PathTimeline';
import { PolicySelect, type SetPolicy, type PolicyScope } from './PolicySelect';
import { ManualObservationPanel } from '../manual-observation/ManualObservationPanel';
import type { Observation as ManualObservation } from '../manual-observation/model';
import { RunComparison } from './RunComparison';
import type { Comparison } from '../workspace/model';
import { KifuPanel } from './KifuPanel';
import { chooseAutomatic } from './automatic';
import { CombatContributions } from './CombatContributions';
import { ActionChoices } from './ActionChoices';
import { DecisionPolicy } from './DecisionPolicy';
import { adjacentObservation, effectiveMode, lineFrom, observationsAt, root, validChoice, type Choice, type PlaybackFrame } from './kifu';
import { decimal, exact } from './model';
import { ExecutionSource } from './provenance';
import { combatNames, combatTeamName, combatTeams } from './presentation';
import type { makeStore } from './store';

type Playback = 'paused' | 'continuous' | 'immediate';
const emptyEvents: [] = [];
const labels: Record<PlaybackFrame['kind'], string> = {
    entry: '전투 입장', decision: '행동 직전', action: '행동 완료', settled: '턴 정산', victory: '전투 종료', limit: '안전 한도 도달'
};

export function RecordedBattle({ store, active, start, savedComparison, captureComparison, manualObservation, onManualObservation }: {
    store: ReturnType<typeof makeStore>; active: boolean; start: (op: 'prepare' | 'batch') => void;
    manualObservation: ManualObservation; onManualObservation: (value: ManualObservation) => void;
    savedComparison?: Comparison; captureComparison?: (value: Comparison | undefined) => void;
}) {
    const s = useStore(store);
    const { record, live } = s;
    const timeline = useTimelineDisplay();

    const [playback, setPlayback] = useState<Playback>('paused');
    const [speed, setSpeed] = useState(1);
    const [selection, setSelection] = useState<{ frame: PlaybackFrame; choice: Choice }>();
    const generation = useRef(0);
    const position = record ? store.position(record) : undefined;
    const cursor = position?.cursor;
    const positionFrames = record && cursor ? observationsAt(record, cursor.owner) : [];
    const current = cursor ? positionFrames.at(cursor.index) : undefined;
    const snapshot = live?.snapshot ?? s.retired ?? s.last;
    const state = record ? current?.state : snapshot?.state;
    const input = current?.decision;
    const actor = state?.units.find(unit => unit.id === input?.actorId);
    const mode = actor && record ? effectiveMode(record.settings, actor.id, actor.team) : 'manual';
    const first = input?.options.find(row => row.available);
    const choice = current && selection?.frame === current ? selection.choice
        : { skillId: first?.skillId ?? '', burstLevel: first?.burstLevel ?? 0, targets: [] };
    const option = input?.options.find(row => row.skillId === choice.skillId && row.burstLevel === choice.burstLevel && row.available);
    const ready = Boolean(input && validChoice(input, choice));
    const policyDecision = input && store.livePolicyDecision();
    const busy = Boolean(s.pending);
    const ended = current?.kind === 'limit' ? 'limit' : current?.kind === 'victory' ||
        (current?.outcome && current.outcome.kind !== 'ongoing') ? 'victory'
        : !record && snapshot?.kind === 'turn_limit' ? 'limit' : !record && snapshot?.kind === 'simulation_ended' ? 'victory' : undefined;
    const viewing = cursor?.owner;
    const pathId = position?.path ?? root;
    const next = record && cursor && cursor.index >= 0 && (
        adjacentObservation(record, pathId, cursor, 1) ||
        current?.kind === 'decision' && lineFrom(record, pathId).some(node => node.parent === cursor.owner));
    const resolving = Boolean(record && cursor && (cursor.index < 0 || !current || current.kind === 'decision' && !input));

    function pause() { generation.current++; setPlayback('paused'); }
    const setPolicy: SetPolicy = (scope, id, value) => {
        const settings = store.getState().record?.settings;
        if (!settings) return;
        const overrides = { ...settings[scope] };
        if (value) Object.defineProperty(overrides, id, { value, enumerable: true, configurable: true, writable: true });
        else delete overrides[id];
        store.setSettings({ ...settings, [scope]: overrides });
    };
    const automaticChoice = input && state ? chooseAutomatic(input, state) : undefined;
    function selectAutomatically(scope?: PolicyScope) {
        if (busy || !actor) return;
        if (!automaticChoice) { notifyFailure('현재 결정에 자동으로 선택할 수 있는 행동이 없습니다.'); return; }
        pause();
        if (scope) setPolicy(scope, scope === 'actors' ? actor.id : actor.team, 'auto');
        void store.submit(automaticChoice, 'auto-once', true);
    }
    function changeChoice(value: Choice) {
        if (current) setSelection({ frame: current, choice: value });
    }
    function toggleTarget(id: string) {
        if (!option || !option.eligibleTargets.includes(id)) return;
        const targets = choice.targets.includes(id) ? choice.targets.filter(target => target !== id)
            : option.count === 1 ? [id]
            : option.count === null || choice.targets.length < option.count ? [...choice.targets, id] : choice.targets;
        changeChoice({ ...choice, targets });
    }
    function move(direction: -1 | 1) { pause(); store.move(direction); }
    useEffect(() => {
        if (!active) { if (playback !== 'paused') pause(); return; }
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
    useEffect(() => {
        if (!active || busy || !resolving || s.error || s.interrupted) return;
        if (!s.view && viewing) store.viewAt(viewing, pathId);
        else void store.completeView();
    });
    useEffect(() => { generation.current++; setPlayback('paused'); }, [s.location, s.interrupted, s.error]);
    async function tick() {
        if (!current || busy || resolving || !record) return;
        if (next) { store.move(1); return; }
        if (ended || s.error) { pause(); return; }
        if (!input) { await store.advance(); return; }
        const automatic = mode === 'auto' ? chooseAutomatic(input, current.state) : undefined;
        if (automatic) await store.submit(automatic, 'auto');
        else {
            pause();
            if (mode === 'auto') notifyFailure('현재 결정에 자동으로 선택할 수 있는 행동이 없습니다.');
        }
    }
    useEffect(() => {
        if (playback === 'paused' || busy || resolving || !active) return;
        const ticket = generation.current;
        const timer = window.setTimeout(() => {
            if (ticket === generation.current) void tick();
        }, playback === 'immediate' ? 0 : 650 / speed);
        return () => window.clearTimeout(timer);
    });

    const libr = record?.library ?? snapshot?.provenance?.library;
    const units = state?.units;
    const actorName = useMemo(() => combatNames(units ?? [], libr), [units, libr]);
    const currentEvents = current?.events ?? snapshot?.events ?? emptyEvents;
    const positionIndex = current ? positionFrames.indexOf(current) : -1;
    const previous = positionIndex > 0 ? positionFrames[positionIndex - 1].state : undefined;
    const changes = current?.state.units.flatMap(unit => {
        const before = previous?.units.find(item => item.id === unit.id);
        if (!before || exact(before.gauge) === exact(unit.gauge)) return [];
        return [`${actorName(unit.id)} 게이지 ${exact(before.gauge)} → ${exact(unit.gauge)}`];
    }) ?? [];
    if (current?.state.extraTurn && previous?.extraTurn !== current.state.extraTurn)
        changes.push(`추가 턴 · ${actorName(current.state.extraTurn)}`);

    const finalOutcome = record ? current?.outcome : snapshot?.outcome;
    const stage = state?.stage;
    const stageStatus = stage?.result?.kind === 'success' ? '스테이지 격파 성공'
        : stage?.result?.kind === 'failure' && {
            turn_limit: '스테이지 실패 · 콘텐츠 제한 도달',
            defeated: '스테이지 실패 · 전투 패배',
            draw: '스테이지 실패 · 무승부'
        }[stage.result.reason];
    const status = stageStatus || (ended === 'victory' ? (finalOutcome?.kind === 'victory' ? combatTeamName(finalOutcome.team) + ' 승리' : '무승부')
        : ended === 'limit' ? '안전 한도 도달'
        : s.error ? '실행 오류' : playback !== 'paused' ? '재생 중'
        : input ? '행동 선택 대기' : record ? '일시정지' : '대기');

    return <>
        <section className="panel battle-panel" aria-label="전투 현황">
            <div className="panel-head"><h2>전투 현황</h2><Badge>{status}</Badge></div>
            <div className="battle-meta">
                <span>소비 턴<strong>{state?.turnsConsumed ?? '–'}</strong></span>
                <span>시각<strong title={exact(state?.time)}>{state ? decimal(state.time) : '–'}</strong></span>
                <span>Seed<strong>{state?.seed ?? '–'}</strong></span>
            </div>
            {stage && <p>콘텐츠 제한 {stage.countedTurns}/{stage.limit.turns}턴 · 정산 완료 턴 기준 · 근거 {stage.limit.evidence}</p>}
            {s.executed && s.executed !== s.documents && <p className="snapshot-note">현재 전투는 준비 당시의 입력을 사용합니다.</p>}
            {snapshot?.provenance && !record && <ExecutionSource snapshot={snapshot}/>}
            <Battlefield state={state} actor={actor?.id ?? (current?.kind === 'action' ? String(current.events.at(-1)?.data.actorId ?? '') : undefined)}
                eligible={option?.policy === 'none' || busy ? undefined : option?.eligibleTargets}
                targets={input ? choice.targets : []} onTarget={toggleTarget} displayName={actorName}
                settings={record?.settings} setPolicy={setPolicy}/>
            {record && <div className="action-panel">
                <div className="kifu-controls">
                    <Button size="compact" variant="outline" disabled={!viewing} onClick={() => move(-1)}>←</Button>
                    <Button size="compact" variant="outline" disabled={!viewing} onClick={() => move(1)}>→</Button>
                    <span data-testid="playback-position" data-owner={viewing} data-index={cursor?.index}>{current ? labels[current.kind] : '관측 대기'}
                        {current?.kind === 'action' && current.events.at(-1)?.kind === 'action_finished' &&
                            ` · ${String(current.events.at(-1)?.data.actionKind)} · ${String(current.events.at(-1)?.data.skillId)}`}</span>

                </div>
                <div className="kifu-controls">
                    <Button size="compact" disabled={busy || resolving || !next && Boolean(ended || input && mode === 'manual')}
                        onClick={() => { pause(); void tick(); }}>다음 단계</Button>
                    <Button size="compact" variant="outline" disabled={Boolean(ended)} onClick={() => setPlayback('continuous')}>연속 재생</Button>
                    <Button size="compact" variant="outline" disabled={Boolean(ended)} onClick={() => setPlayback('immediate')}>즉시 진행</Button>
                    <Button size="compact" variant="outline" disabled={playback === 'paused'} onClick={pause}>일시정지</Button>
                    <label>재생 속도 <select value={speed} onChange={e => setSpeed(Number(e.target.value))}>
                        {[0.5, 1, 2, 4].map(value => <option key={value} value={value}>{value}배</option>)}</select></label>
                </div>
                <details><summary>행동 선택 설정</summary>
                    <label>전투 전체 <select value={record.settings.battle} onChange={e => store.setSettings({ ...record.settings, battle: e.target.value as 'auto' | 'manual' })}>
                        <option value="manual">수동</option><option value="auto">자동</option></select></label>
                    {combatTeams(state?.units ?? []).map(team => <label key={team}>{combatTeamName(team)} <PolicySelect
                        scope="teams" id={team} team={team} settings={record.settings} setPolicy={setPolicy} label={`상세 팀 ${combatTeamName(team)} 행동 선택`}/></label>)}
                    {state?.units.map(unit => <label key={unit.id}>{actorName(unit.id)} <PolicySelect
                        scope="actors" id={unit.id} team={unit.team} settings={record.settings} setPolicy={setPolicy} label={`상세 ${unit.id} 행동 선택`}/></label>)}
                </details>
                <h3 className="decision-heading" data-actor-id={input?.actorId}>{input ? `${actorName(input.actorId)} · ${input.turn}턴 · ${mode === 'auto' ? '자동' : '수동'}` : '이 관측 위치에서는 행동을 선택할 수 없습니다.'}</h3>
                    <div className="kifu-controls quick-actions">
                        <Button variant="outline" size="compact" disabled={busy || !automaticChoice} onClick={() => selectAutomatically()}>이번 행동만 자동 선택</Button>
                        <Button variant="outline" size="compact" disabled={busy || !automaticChoice} onClick={() => selectAutomatically('actors')}>이 캐릭터 자동 선택</Button>
                        <Button variant="outline" size="compact" disabled={busy || !automaticChoice} onClick={() => selectAutomatically('teams')}>이 팀 자동 선택</Button>
                    </div>
                    <ActionChoices input={input} option={option} choice={choice} busy={busy}
                        onChoose={changeChoice} onTarget={toggleTarget} actorDisplayName={actorName}
                        pvpResources={state?.teamChainPointLimits && combatTeams(state.units)
                            .every(team => state.teamChainPointLimits?.[team] === 0)}/>
                    <Button size="compact" disabled={!ready || busy || Boolean(ended)} onClick={() => { pause(); void store.submit(choice, 'manual', true); }}>행동 제출</Button>
                    {policyDecision && !ended && <DecisionPolicy key={`${s.location}:${policyDecision.id}:${pathId}`}
                        decision={policyDecision.choice} actorName={actorName} busy={busy || !active}
                        recommend={depth => { pause(); return store.recommendPolicy(depth); }}/>}
            </div>}
            <ActionSummary events={currentEvents} changes={changes} actorName={actorName}/>
            <KifuPanel record={record} selection={pathId} viewing={viewing} busy={busy} incompatibleStored={s.error?.code === 'incompatible_engine'}
                onView={(id, path) => { pause(); store.viewAt(id, path); }}
                onLoad={async value => { pause(); await store.restore(value); return store.getState().error?.code; }} onName={store.editBranch}
                onFullExport={value => { pause(); return store.fullRecording(value); }}
                onDelete={id => { pause(); void store.deleteBranch(id); }}
                onRevise={(documents, actions, source = record ?? undefined) => { if (source) { pause(); void store.revise(source, documents, actions); } }} onAnalyze={async (documents, prefix) => {
                    const reply = await store.query({ op: 'analyze_prefix', documents, prefix, depth: 1 });
                    return reply?.kind === 'prefix_analysis'
                        ? `접두부 ${prefix}개 · 다음 행동자 ${actorName(reply.actor)} · ${reply.paths}개 경로 · ${reply.visited}개 노드${reply.complete ? '' : ' · 한도 도달'}`
                        : undefined;
                }} actorName={actorName}/>
            {state && <CombatContributions state={state} record={record} cursor={cursor} path={pathId} snapshot={snapshot}
                busy={busy} name={actorName} onSeek={observation => { pause(); store.seekObservation(observation); }}/>}
            <ManualObservationPanel value={manualObservation} onChange={onManualObservation} record={record} path={pathId}
                snapshot={snapshot} actorName={actorName} entry={store.comparisonEntry} busy={busy}/>
            <RunComparison savedComparison={savedComparison} captureComparison={captureComparison} record={record} path={pathId} snapshot={snapshot} busy={busy}
                entry={store.comparisonEntry} analyze={store.query} open={async run => {
                    pause();
                    if (run.kind === 'kifu') await store.restore(run.record);
                    else await store.start('batch', run.documents, run.snapshot.provenance?.library);
                }}/>
            {!record && !snapshot && <Button size="compact" variant="ghost" disabled={busy} onClick={() => start('prepare')}>DSL 문서로 전투 준비</Button>}
        </section>
        <aside className="panel timeline-panel" aria-label="사건 이력">
            <div className="panel-head"><h2>전투 타임라인</h2></div>
            <TimelineDisplaySettings {...timeline}/>
            {record && cursor
            ? <PathTimeline record={record} path={pathId} cursor={cursor} actorName={actorName} onView={id => { pause(); store.viewAt(id); }} onCurrent={() => { pause(); store.viewAt(record.live.parent, record.live.parent); }} display={timeline.display}/>
            : <Timeline events={currentEvents} preview={snapshot?.preview ?? emptyEvents}
                eventOffset={snapshot?.eventOffset} turnOffset={snapshot?.turnOffset} actorName={actorName} display={timeline.display}/>}</aside>
    </>;
}
