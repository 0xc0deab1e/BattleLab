import { useEffect, useState, type ChangeEvent } from 'react';
import { useStore } from 'zustand';
import {
    Activity, ArrowDownToLine, ArrowRight, Check, ChevronRight, FileCode2, FolderOpen,
    GitBranch, Layers3, Moon, Pencil, Pin, Play, Plus, Square, Sun, Swords, Trash2, Unplug, Upload, Workflow
} from 'lucide-react';
import { Button, Badge } from '../shared/ui';
import { BattleLabClient } from '../wasm/client';
import { documentSchema, type Catalog, type Document } from '../contracts/protocol';
import { z } from 'zod';
import { makeStore } from './store';
import { Battlefield } from './battlefield';
import { DslEditor } from './editor';
import { Timeline } from './timeline';
import { decimal, exact } from './model';
import { Branches } from './branches';
import { ExecutionSource } from './provenance';
import { Builder } from '../scenario-builder/Builder';
import { TurnOrder } from '../turn-analysis/TurnOrder';

function sessionStorageOrNone() {
    try { return window.sessionStorage; } catch { return undefined; }
}
const store = makeStore(new BattleLabClient(), sessionStorageOrNone());
const noEvents: [] = [];
const noTargets: string[] = [];
const fixturesSchema = z.record(z.string(), z.array(documentSchema).min(1).max(32));
const workerLabels = { uninitialized: '초기화 전', loading: '초기화 중', ready: '실행 가능', failed: 'Worker 오류', terminated: 'Worker 종료' };
const errorLabels: Record<string, string> = {
    dsl_syntax: 'DSL 구문 오류', dsl_semantic: 'DSL 의미 오류', prepare_error: '전투 준비 실패',
    missing_action: '행동 계획 누락', action_order_mismatch: '행동 순서 불일치', unconsumed_action: '남은 행동 계획',
    unknown_skill: '미보유 스킬', unavailable_skill: '사용 불가 스킬', invalid_action: '잘못된 행동 또는 대상',
    input_target_evaluation_failed: '대상 선정 오류', pending_action_limit: '예약 행동 한도',
    unknown_handle: '실행 값 만료', store_limit: '실행 값 보관 한도', transport_error: 'Worker 통신 오류'
};

function download(doc: Document) {
    const url = URL.createObjectURL(new Blob([doc.source], { type: 'text/plain;charset=utf-8' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = doc.file.split(/[\\/]/).at(-1) || 'scenario.battle';
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
}

export function Simulator() {
    const s = useStore(store);
    const [notice, setNotice] = useState('');
    const [name, setName] = useState<string>();
    const [jump, setJump] = useState(0);
    const [sourcePreview, setSourcePreview] = useState<{ document: Document; line: string; column: string }>();
    const [view, setView] = useState<'battle' | 'builder' | 'analysis'>('battle');
    const [navigation, setNavigation] = useState<Catalog['units'][number]['location']>();
    const [smallPane, setSmallPane] = useState<'editor' | 'battle' | 'timeline'>('battle');
    const doc = s.documents[s.active];
    const snapshot = s.live?.snapshot ?? s.retired ?? s.last;
    const input = s.live?.input;
    const option = input?.choice.options.find(row => row.skillId === s.skill && row.burstLevel === s.burstLevel && row.available);
    const canSubmit = option && (option.count === null || option.count === s.targets.length);
    const busy = s.pending !== null;
    const workerLabel = s.worker === 'loading' ? workerLabels.loading : s.pending ?? workerLabels[s.worker];
    const canBranch = Boolean(input && s.pin?.input.id === input.id && s.branches.length < 4);
    const finished = snapshot?.kind === 'simulation_ended' || snapshot?.kind === 'turn_limit';
    const past = !s.live && !!snapshot;
    const diagnostic = s.error?.freshLocation && s.error.location?.file === doc.file
        ? { ...s.error, location: s.error.location } : undefined;
    const actor = input?.choice.actorId;

    useEffect(() => {
        const controller = new AbortController();
        fetch(import.meta.env.BASE_URL + 'fixtures.json', { signal: controller.signal }).then(async response => {
            if (!response.ok) throw new Error('예제 파일을 읽을 수 없습니다. npm run stage를 확인하세요.');
            store.setFixtures(fixturesSchema.parse(await response.json()));
        }).catch(error => { if (!controller.signal.aborted) setNotice(error.message); });
        return () => controller.abort();
    }, []);
    useEffect(() => {
        document.documentElement.classList.toggle('dark', s.theme === 'dark');
    }, [s.theme]);

    function workspace(fixture: string) {
        if (s.dirty && !window.confirm('현재 DSL 편집 내용을 바꾸시겠습니까? 필요한 문서는 먼저 내보낼 수 있습니다.')) return;
        setNotice('');
        setName(undefined);
        void store.loadWorkspace(fixture);
    }
    async function loadFiles(event: ChangeEvent<HTMLInputElement>) {
        const files = Array.from(event.target.files ?? []);
        event.target.value = '';
        if (!files.length) return;
        if (files.reduce((sum, file) => sum + file.size, 0) > 1_000_000) {
            setNotice('한 번에 가져올 수 있는 파일은 합계 1 MB까지입니다.'); return;
        }
        try {
            const docs = await Promise.all(files.map(async file => ({ file: file.name, source: await file.text() })));
            setNotice(store.addDocuments(docs));
            setName(undefined);
        } catch { setNotice('선택한 파일을 읽을 수 없습니다.'); }
    }
    function saveName() {
        if (name === undefined) return;
        const problem = store.renameDocument(s.active, name);
        setNotice(problem);
        if (!problem) setName(undefined);
    }
    const errorAction = s.error?.freshLocation && s.error.location ? s.documents.findIndex(d => d.file === s.error?.location?.file) : -1;
    const goToError = () => {
        if (errorAction < 0) return;
        setView('battle'); setNavigation(undefined);
        store.setActive(errorAction);
        setSmallPane('editor');
        setJump(jump + 1);
    };

    return <div className="application">
        <header className="topbar">
            <div className="brand"><span className="brand-icon"><Workflow size={20}/></span>Battle<span className="brand-accent">Lab</span></div>
            <div className="top-index"><ChevronRight size={15}/> 전투 시뮬레이터</div>
            <div className="top-controls">
                <span className="environment"><Activity size={13}/> .NET WASM</span>
                <Badge className="worker-badge" tone={s.worker === 'failed' ? 'danger' : busy ? 'warning' : s.worker === 'ready' ? 'success' : 'neutral'}>
                    <span className="worker-dot"/> <span id="status" role="status">{workerLabel}</span>
                </Badge>
                <Button variant="ghost" size="icon" aria-label={s.theme === 'dark' ? '라이트 테마' : '다크 테마'}
                    onClick={() => store.setTheme(s.theme === 'dark' ? 'light' : 'dark')}>{s.theme === 'dark' ? <Sun/> : <Moon/>}</Button>
            </div>
        </header>
        <main className="workspace">
            <div className="workspace-head">
                <div><h1>전투 시뮬레이터</h1><p>DSL 시나리오를 실행하고 행동별 전투 결과를 비교합니다.</p></div>
                <div className="runtime-actions">
                    <Button id="initialize" variant="outline" size="compact" disabled={busy || s.worker === 'ready'} onClick={() => void store.initialize()}><Unplug/>Worker 시작</Button>
                    <Button variant="destructive" size="compact" disabled={s.worker === 'uninitialized' || s.worker === 'terminated'} onClick={store.terminate}><Square/>Worker 종료</Button>
                </div>
            </div>
            <section className="toolbar" aria-label="실행 도구">
                <label className="fixture-wrap"><FolderOpen size={16}/><span>예제</span><select id="fixture" aria-label="DSL 예제" disabled={busy}
                    value={s.fixture} onChange={e => workspace(e.target.value)}>
                    <option value="">사용자 작업</option>
                    {Object.keys(s.fixtures).map(key => <option key={key} value={key}>{key}</option>)}
                </select></label>
                <Button variant="ghost" size="compact" disabled={busy} onClick={() => workspace('')}><Plus/>새 작업</Button>
                <div className="toolbar-actions">
                    <Button id="validate" variant="outline" size="compact" disabled={busy} onClick={() => void store.start('validate')}><Check/>DSL 검증</Button>
                    <Button id="prepare" variant="outline" size="compact" disabled={busy} onClick={() => { setSmallPane('battle'); void store.start('prepare'); }}><Layers3/>전투 준비</Button>
                    <Button id="batch" size="compact" disabled={busy} onClick={() => { setSmallPane('battle'); void store.start('batch'); }}><Play/>일괄 실행</Button>
                </div>
            </section>
            {s.error && <div className="alert" role="alert" data-testid="runtime-error">
                <div><strong>{errorLabels[s.error.code] ?? s.error.code}</strong>
                    <span className="alert-location">{s.error.location && `${s.error.location.file}:${s.error.location.line}:${s.error.location.column}`}</span>
                    <p>{s.error.message}</p>
                    {s.error.code === 'store_limit' && <p>분기나 고정 결정을 해제하거나 Worker를 다시 시작하세요.</p>}
                </div>
                {errorAction >= 0 ? <Button variant="outline" size="compact" onClick={goToError}>오류 위치 열기</Button> :
                    s.error.source && s.error.location && <Button variant="outline" size="compact" onClick={() => {
                        if (s.error?.source && s.error.location) setSourcePreview({ document: s.error.source, ...s.error.location });
                    }}>실행 입력 오류 위치 열기</Button>}
            </div>}
            {sourcePreview && <section className="panel source-preview" aria-label="실행 원본 문서">
                <div className="panel-head"><h2>{sourcePreview.document.file}:{sourcePreview.line}:{sourcePreview.column}</h2>
                    <Button size="compact" variant="ghost" onClick={() => setSourcePreview(undefined)}>닫기</Button></div>
                <pre>{sourcePreview.document.source.split(/\r?\n/).slice(Math.max(0, Number(sourcePreview.line) - 5), Number(sourcePreview.line) + 4)
                    .map((line, offset) => {
                        const n = Math.max(0, Number(sourcePreview.line) - 5) + offset + 1;
                        return <span key={n} className={n === Number(sourcePreview.line) ? 'source-selected' : undefined}>{n} │ {line}{'\n'}</span>;
                    })}</pre>
            </section>}
            <nav className="mode-tabs" aria-label="도구 선택">
                {([['battle','전투 시뮬레이터'], ['builder','시나리오 빌더'], ['analysis','행동 순서 분석']] as const).map(([key,label]) =>
                    <Button key={key} variant={view === key ? 'default' : 'outline'} size="compact" aria-pressed={view === key}
                        onClick={() => setView(key)}>{label}</Button>)}
            </nav>
            {(notice || s.storageWarning) && <p className="notice" role="status">{notice || s.storageWarning}</p>}
            {s.interrupted && <p className="notice"><strong>Worker 중단</strong> · 표시된 DTO를 조회할 수 있습니다. 새로 진행하려면 전투를 준비하세요.</p>}
            <div hidden={view !== 'builder'}>
                <Builder documents={s.documents} busy={busy} validation={s.validation} validated={s.validated}
                    catalogRequest={async documents => {
                        const result = await store.query({ op: 'catalog', documents });
                        return result?.kind === 'catalog' ? result : undefined;
                    }}
                    execute={(documents, op, library) => {
                        if (op !== 'validate') { setView('battle'); setSmallPane('battle'); }
                        void store.start(op, documents, library);
                    }}
                    importContent={store.addDocuments}
                    importGenerated={(documents, library) => {
                        if (documents.length > 32) { setNotice('콘텐츠와 시나리오를 합쳐 최대 32개 문서까지 열 수 있습니다.'); return; }
                        if (s.dirty && !window.confirm('현재 편집 작업을 생성한 DSL로 교체하시겠습니까?')) return;
                        void store.loadWorkspace('', documents, library);
                        setView('battle'); setSmallPane('editor');
                    }}
                    openSource={(location, source) => {
                        const index = s.documents.findIndex(doc => doc.file === location.file);
                        if (index < 0) {
                            if (source) setSourcePreview({ document: source, ...location });
                            return;
                        }
                        store.setActive(index);
                        setNavigation(location); setJump(jump + 1); setView('battle'); setSmallPane('editor');
                    }}/>
            </div>
            <div hidden={view !== 'analysis'}>
                <TurnOrder busy={busy} request={async (participants, actionCount) => {
                    const result = await store.query({ op: 'analyze_turn_order', participants, actionCount });
                    return result?.kind === 'turn_analysis' ? result : undefined;
                }}/>
            </div>
            <div hidden={view !== 'battle'}>
            <nav className="mobile-tabs" aria-label="작업 영역">
                {([['editor','DSL 문서'], ['battle','전투 현황'], ['timeline','사건 이력']] as const).map(([key, label]) =>
                    <Button key={key} variant={smallPane === key ? 'default' : 'ghost'} size="compact" onClick={() => setSmallPane(key)}>{label}</Button>)}
            </nav>
            <div className="workspace-grid" data-small-pane={smallPane}>
                <section className="panel editor-panel" aria-label="DSL 편집">
                    <div className="panel-head"><h2><FileCode2/>시나리오 문서</h2><Badge>{s.documents.length}개</Badge></div>
                    <div className="document-tabs" aria-label="열린 문서">
                        {s.documents.map((item, i) => <button type="button" key={item.file} data-active={i === s.active} title={item.file}
                            onClick={() => { setName(undefined); setJump(0); setNavigation(undefined); store.setActive(i); }}><FileCode2 size={13}/>{item.file}</button>)}
                    </div>
                    <div className="doc-actions">
                        <Button variant="ghost" size="icon" aria-label="새 문서" onClick={() => setNotice(store.addDocuments([{ file: 'scenario.battle', source: '' }]))}><Plus/></Button>
                        <Button variant="ghost" size="icon" aria-label="문서 이름 변경" onClick={() => setName(doc.file)}><Pencil/></Button>
                        <label className="file-button" aria-label="DSL 파일 가져오기"><Upload size={16}/><input type="file" multiple accept=".battle,.txt" onChange={e => void loadFiles(e)}/></label>
                        <Button variant="ghost" size="icon" aria-label="현재 문서 내보내기" onClick={() => download(doc)}><ArrowDownToLine/></Button>
                        <Button variant="ghost" size="icon" aria-label="현재 문서 제거" onClick={() => {
                            if (doc.source && !window.confirm(`${doc.file} 문서를 제거하시겠습니까?`)) return;
                            setName(undefined); store.removeDocument(s.active);
                        }}><Trash2/></Button>
                    </div>
                    {name !== undefined && <form className="rename" onSubmit={e => { e.preventDefault(); saveName(); }}>
                        <input autoFocus value={name} aria-label="새 문서 이름" onChange={e => setName(e.target.value)}/>
                        <Button size="compact" type="submit">저장</Button><Button size="compact" variant="ghost" onClick={() => setName(undefined)}>취소</Button>
                    </form>}
                    <DslEditor key={doc.file} source={doc.source} onEdit={source => {
                        setJump(0); setNavigation(undefined); store.editSource(s.active, source);
                    }} diagnostic={diagnostic} jump={jump} navigation={navigation?.file === doc.file ? navigation : undefined}/>
                    <div className="editor-footer">
                        {s.validation && s.validated === s.documents
                            ? <span className="text-primary" role="status">{s.validation}</span>
                            : <span>{doc.source.split('\n').length}줄 · {doc.source.length.toLocaleString()}자</span>}
                        <span title="이 탭에 DSL 작업을 임시 보존합니다.">DSL</span>
                    </div>
                </section>
                <section className="panel battle-panel" aria-label="전투 현황">
                    <div className="panel-head"><h2><Swords/>전투 현황</h2>
                        {past ? <Badge>조회용 결과</Badge> : finished ? <Badge tone="success">{snapshot.kind === 'turn_limit' ? '턴 한도 도달' :
                            snapshot.outcome?.kind === 'victory' ? snapshot.outcome.team + ' 승리' : '무승부'}</Badge> :
                            snapshot ? <Badge tone={input ? 'warning' : 'neutral'}>{input ? '행동 선택 중' : '진행 가능'}</Badge> : <Badge>대기</Badge>}
                    </div>
                    <div className="battle-meta">
                        <span>소비 턴 <strong>{snapshot ? `${snapshot.state.turnsConsumed} / ${snapshot.state.turnLimit}` : '–'}</strong></span>
                        <span>시각 <strong title={exact(snapshot?.state.time)}>{snapshot ? decimal(snapshot.state.time) : '–'}</strong></span>
                        <span>Seed <strong>{snapshot?.state.seed ?? '–'}</strong></span>
                    </div>
                    {s.live && s.executed && s.executed !== s.documents && <p className="snapshot-note">현재 전투는 시작 시점의 DSL을 사용합니다.</p>}
                    {snapshot && <ExecutionSource snapshot={snapshot}/>}
                    <Battlefield state={snapshot?.state} actor={actor} eligible={option?.policy === 'none' || busy ? undefined : option?.eligibleTargets}
                        targets={input ? s.targets : noTargets} onTarget={store.toggleTarget}/>
                    <div className="action-panel">
                        <div className="action-head"><h3><Activity size={16}/> 행동 선택</h3>
                            {input ? <Badge tone="success">{input.choice.actorId} · {input.choice.turn}턴{input.choice.turnSource === 'Extra' ? ' · 추가 턴' : ''}</Badge> :
                                <Button size="compact" variant="outline" disabled={busy || !s.live?.simulation} onClick={() => void store.advance()}>다음 결정<ArrowRight/></Button>}
                        </div>
                        {input && <>
                            <fieldset className="skill-options" disabled={busy}><legend>스킬</legend>
                                {input.choice.options.map(skill => {
                                    const selected = s.skill === skill.skillId && s.burstLevel === skill.burstLevel;
                                    return <label key={skill.skillId + '/' + skill.burstLevel} data-active={selected}>
                                        <input type="radio" name="skill" checked={selected} disabled={!skill.available}
                                            onChange={() => store.selectSkill(skill.skillId, skill.burstLevel)}/>
                                        {skill.skillId}{skill.burstLevel > 0 ? ` · 버스트 ${skill.burstLevel} · AP ${skill.apCost}` : ''}
                                    </label>;
                                })}
                            </fieldset>
                            {option && <fieldset className="target-options" disabled={busy}><legend>대상 <code>{option.policy === 'none' ? '입력 없음' :
                                option.policy === 'unrestricted' ? `${s.targets.length}명 선택 · 자유 선택` : `${s.targets.length} / ${option.count}`}</code></legend>
                                {option.policy !== 'none' && option.eligibleTargets.map(id => <label key={id}>
                                    <input type="checkbox" checked={s.targets.includes(id)} onChange={() => store.toggleTarget(id)}/>{id}
                                </label>)}
                            </fieldset>}
                            <div className="action-controls">
                                <Button size="compact" variant="outline" disabled={busy || !!s.pin} onClick={store.pinDecision}><Pin/>결정 고정</Button>
                                <Button size="compact" variant="outline" disabled={busy || !canSubmit || !canBranch} onClick={() => void store.submit(true)}><GitBranch/>분기 실행</Button>
                                <Button size="compact" disabled={busy || !canSubmit} onClick={() => void store.submit()}>행동 제출<ArrowRight/></Button>
                            </div>
                        </>}
                        {s.metrics && <p className="metrics" title={`Worker 초기화 ${s.metrics.workerInitMs.toFixed(1)} ms`}>
                            최근 요청 {s.metrics.roundTripMs.toFixed(1)} ms · 응답 {s.metrics.bytes.toLocaleString()} B
                        </p>}
                    </div>
                </section>
                <aside className="panel timeline-panel" aria-label="사건 이력"><Timeline events={snapshot?.events ?? noEvents} preview={snapshot?.preview ?? noEvents}
                    eventOffset={snapshot?.eventOffset} turnOffset={snapshot?.turnOffset}/></aside>
            </div>
            <Branches branches={s.branches} pinActor={s.pin?.input.choice.actorId}
                busy={busy} openPin={store.selectPinned} discard={store.discardPin} select={store.continueBranch}
                rename={store.renameBranch} remove={store.removeBranch}/>
            </div>
        </main>
    </div>;
}
