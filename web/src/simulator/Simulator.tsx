import { useEffect, useState, type ChangeEvent } from 'react';
import { useStore } from 'zustand';
import {
    Activity, ArrowDownToLine, ArrowRight, Check, FileCode2, FolderOpen,
    Layers3, Moon, Pencil, Play, Plus, Square, Sun, Trash2, Unplug, Upload, Workflow
} from 'lucide-react';
import { Button, Badge } from '../shared/ui';
import { ExecutionSettings } from '../execution/ExecutionSettings';
import { executionNames } from '../execution/session';
import { documentListSchema, maxDslDocuments, type Catalog, type Document } from '../contracts/protocol';
import { z } from 'zod';
import { makeStore } from './store';
import { RecordedBattle } from './RecordedBattle';
import { DslEditor } from './editor';
import { Builder, download } from '../scenario-builder/Builder';
import { FailureToasts, notifyFailure } from '../shared/FailureToasts';
import { TurnOrder } from '../turn-analysis/TurnOrder';
import { WorkspacePanel, type WorkspacePlace } from '../workspace/WorkspacePanel';
import type { Comparison, Payload } from '../workspace/model';
import { openDraft, saveDraft, type Draft } from '../scenario-builder/draft';
import type { GoalSheet } from '../scenario-builder/GoalAnalysis';
import { fromBatch } from './compare';
import type { PvpArchive } from '../scenario-builder/pvpRecord';
import { newObservation } from '../manual-observation/model';

function sessionStorageOrNone() {
    try { return window.sessionStorage; } catch { return undefined; }
}
const store = makeStore(sessionStorageOrNone());
const fixturesSchema = z.record(z.string(), documentListSchema);
const workerLabels = { uninitialized: '초기화 전', loading: '초기화 중', ready: '실행 가능', failed: 'Worker 오류', terminated: 'Worker 종료' };
const errorLabels: Record<string, string> = {
    dsl_syntax: 'DSL 구문 오류', dsl_semantic: 'DSL 의미 오류', prepare_error: '전투 준비 실패', invalid_team_count: '전투에는 두 진영이 필요합니다',
    missing_action: '행동 계획 누락', action_order_mismatch: '행동 순서 불일치', unconsumed_action: '남은 행동 계획',
    unknown_skill: '미보유 스킬', unavailable_skill: '사용 불가 스킬', invalid_action: '잘못된 행동 또는 대상',
    input_target_evaluation_failed: '대상 선정 오류', pending_action_limit: '예약 행동 한도',
    unknown_handle: '실행 값 만료', store_limit: '실행 값 보관 한도', transport_error: 'Worker 통신 오류',
    recorded_plan_mismatch: '행동 계획 불일치', replay_error: '기보 복원 실패', incompatible_engine: '기보 엔진 버전 불일치',
    session_expired: '서버 세션 만료 또는 종료', server_unavailable: 'Native 연결 불가',
    server_network_error: '서버 네트워크 오류', server_response_error: '서버 응답 오류',
    server_http_error: '서버 요청 거부', account_transfer_required: '계정 전송 허용 필요',
    unavailable_burst: '버스트 사용 불가', document_limit: 'DSL 입력 한도 초과'
};

export function Simulator() {
    const s = useStore(store);
    const [notice, setNotice] = useState('');
    const [name, setName] = useState<string>();
    const [jump, setJump] = useState(0);
    const [sourcePreview, setSourcePreview] = useState<{ document: Document; line: string; column: string }>();
    const [view, setView] = useState<'battle' | 'builder' | 'analysis' | 'workspace' | 'account' | 'catalog' | 'settings'>('builder');
    const [initial] = useState(openDraft);
    const [draft, setDraft] = useState(initial.draft);
    const [draftWarning, setDraftWarning] = useState(initial.warning);
    const [sheet, setSheet] = useState<GoalSheet>({ goals: [], constraints: [] });
    useEffect(() => { const problem = saveDraft(draft); if (problem) setDraftWarning(problem); }, [draft]);
    const [workDraft, setWorkDraft] = useState<{ draft: Draft }>();
    const [currentGoal, setCurrentGoal] = useState<Extract<Payload, { kind: 'goal' }>>();
    const [currentAnalysis, setCurrentAnalysis] = useState<Extract<Payload, { kind: 'analysis' }>>();
    const [workspacePlace, setWorkspacePlace] = useState<WorkspacePlace>('local');
    const [pvpSave, setPvpSave] = useState<PvpArchive>();
    const [currentParty, setCurrentParty] = useState<Extract<Payload, { kind: 'party' }>>();
    const [currentGear, setCurrentGear] = useState<Extract<Payload, { kind: 'gear' }>>();
    const [currentInverse, setCurrentInverse] = useState<Extract<Payload, { kind: 'inverse' }>>();
    const [comparison, setComparison] = useState<Comparison>();
    const [savedComparison, setSavedComparison] = useState<Comparison>();
    const [manualObservation, setManualObservation] = useState(newObservation);
    function openComparison(value: Comparison) {
        setSavedComparison({ ...value }); setView('battle'); setSmallPane('battle');
    }
    const currentSnapshot = s.live?.snapshot ?? s.retired ?? s.last;
    const batch = currentSnapshot && fromBatch(currentSnapshot);
    async function openSaved(value: Payload) {
        if (value.kind === 'comparison') return openComparison(value);
        if (value.kind === 'observation') {
            setManualObservation(value.observation); setView('battle'); setSmallPane('battle'); return;
        }
        if (value.kind === 'kifu') {
            setView('battle'); setSmallPane('battle'); await store.restore(value.record); return;
        }
        if (value.kind === 'batch') {
            setView('battle'); setSmallPane('battle');
            await store.openArchivedBatch(value.run.snapshot); return;
        }
        if (value.kind === 'gear' || value.kind === 'party' || value.kind === 'pvp') return;
        const documents = value.kind === 'lineup' ? value.documents : value.kind === 'goal' ? value.request.documents : value.result.input.documents;
        if (!window.confirm('현재 탭의 편집 문서를 저장된 작업의 문서로 바꾸시겠습니까? 저장 목록은 변경하지 않습니다.')) return;
        await store.loadWorkspace('', documents);
        if (value.kind === 'lineup' && value.draft) {
            setDraft(value.draft); setWorkDraft({ draft: value.draft }); setView('builder');
        } else { setView('battle'); setEditorOpen(true); setSmallPane('editor'); }
    }
    const [navigation, setNavigation] = useState<Catalog['units'][number]['location']>();
    const [smallPane, setSmallPane] = useState<'editor' | 'battle' | 'timeline'>('battle');
    const [editorOpen, setEditorOpen] = useState(false);
    const doc = s.documents[s.active];
    const busy = s.pending !== null;
    const browser = s.location === 'wasm';
    const workerLabel = s.pending ?? (browser ? workerLabels[s.worker] :
        ({ ...workerLabels, failed: '서버 연결 오류', terminated: '서버 세션 종료' })[s.worker]);
    const diagnostic = s.error?.freshLocation && s.error.location?.file === doc.file
        ? { ...s.error, location: s.error.location } : undefined;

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
    useEffect(() => {
        if (!s.pending && s.error) notifyFailure(`${errorLabels[s.error.code] ?? '실행하지 못했습니다'} · ${s.error.message}`);
    }, [s.pending, s.error]);

    function fileFailure(problem: string) {
        setNotice(problem);
        if (problem) notifyFailure(problem);
    }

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
            fileFailure('한 번에 가져올 수 있는 파일은 합계 1 MB까지입니다.'); return;
        }
        try {
            const docs = await Promise.all(files.map(async file => ({ file: file.name, source: await file.text() })));
            fileFailure(store.addDocuments(docs));
            setName(undefined);
        } catch { fileFailure('선택한 파일을 읽을 수 없습니다.'); }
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
        setEditorOpen(true);
        store.setActive(errorAction);
        setSmallPane('editor');
        setJump(jump + 1);
    };

    return <div className="application">
        <FailureToasts/>
        <header className="topbar">
            <div className="brand"><span className="brand-icon"><Workflow size={20}/></span>Battle<span className="brand-accent">Lab</span></div>
            <nav className="mode-tabs" aria-label="도구 선택">
                {([['builder','편성','시나리오 빌더'], ['battle','전투','전투 시뮬레이터'], ['analysis','분석','분석'],
                    ['workspace','작업공간','작업공간'], ['account','내 계정','내 계정'], ['catalog','도감','콘텐츠 도감'], ['settings','설정','설정']] as const)
                    .map(([key,label,accessible]) => <Button key={key} variant={view === key ? 'default' : 'outline'} size="compact"
                        aria-label={accessible} aria-pressed={view === key} onClick={() => setView(key)}>{label}</Button>)}
            </nav>
            <div className="top-controls">
                <span className="environment"><Activity size={13}/> {executionNames[s.location]}</span>
                <Badge className="worker-badge" tone={s.worker === 'failed' ? 'danger' : busy ? 'warning' : s.worker === 'ready' ? 'success' : 'neutral'}>
                    <span className="worker-dot"/> <span id="status" role="status">{workerLabel}</span>
                </Badge>
                <Button variant="ghost" size="icon" aria-label={s.theme === 'dark' ? '라이트 테마' : '다크 테마'}
                    onClick={() => store.setTheme(s.theme === 'dark' ? 'light' : 'dark')}>{s.theme === 'dark' ? <Sun/> : <Moon/>}</Button>
            </div>
        </header>
        <main className="workspace" data-screen={view}>
            <div className="workspace-head">
                <h1>{({"battle":"전투 시뮬레이터","builder":"시나리오 빌더","analysis":"분석","workspace":"작업공간","account":"내 계정","catalog":"콘텐츠 도감","settings":"설정"})[view]}</h1>
                <div className="runtime-actions" hidden={view !== 'settings' && view !== 'battle'}>
                    <Button id="initialize" variant="outline" size="compact" disabled={busy || s.worker === 'ready'} onClick={() => void store.initialize()}><Unplug/>{browser ? 'Worker 시작' : '서버 연결 확인'}</Button>
                    <Button variant="destructive" size="compact" disabled={busy || s.worker === 'uninitialized' || s.worker === 'terminated'} onClick={store.terminate}><Square/>{browser ? 'Worker 종료' : '서버 세션 종료'}</Button>
                </div>
            </div>

            <div hidden={view !== 'settings'}><ExecutionSettings store={store} state={s}/>
                <p className="muted">저장 위치는 작업공간에서 선택합니다. 실행 위치를 바꿔도 저장 장소는 바뀌지 않습니다.</p>
            </div>

            {s.error && <div className="alert" role="alert" data-testid="runtime-error">
                <div><strong>{errorLabels[s.error.code] ?? '실행하지 못했습니다'}</strong>
                    <span className="alert-location">{s.error.location && `${s.error.location.file}:${s.error.location.line}:${s.error.location.column}`}</span>
                    <p>{s.error.message}</p>
                    <details><summary>개발자용 진단</summary><code>{s.error.code}</code></details>
                    {s.error.code === 'store_limit' && <p>실행 세션을 종료한 뒤 기보에서 실행 상태를 복원하세요.</p>}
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

            {(notice || s.storageWarning) && <p className="notice" role="status">{notice || s.storageWarning}</p>}
            {s.interrupted && <div className="notice"><strong>실행 세션이 분리되었습니다.</strong> 마지막으로 확인된 기보를 유지합니다.{' '}
                {s.record && <Button size="compact" variant="outline" disabled={busy} onClick={() => void store.resumeRecording()}>기보 실행 상태 복원</Button>}
                {s.record?.engine && s.error?.code === 'incompatible_engine' && <Button size="compact" variant="outline" disabled={busy}
                    onClick={() => void store.resumeRecording(true)}>다른 빌드에서 모든 분기 검증 후 복원</Button>}
            </div>}
            <div hidden={!['builder','analysis','account','catalog'].includes(view)}>
                <Builder loadedWorkspace={workDraft} draft={draft} setDraft={setDraft} draftWarning={draftWarning}
                    sheet={sheet} setSheet={setSheet} enterAnalysis={() => setView('analysis')}
                    accountConsent={!browser && <label className="model-check"><input type="checkbox" checked={s.allowAccountTransfer}
                        disabled={busy} onChange={event => store.setAccountTransfer(event.target.checked)}/>
                        계정 원본 및 인벤토리를 실행 서버로 보내기 허용</label>}
                    screen={view === 'builder' || view === 'analysis' || view === 'account' || view === 'catalog' ? view : 'none'} documents={s.documents} busy={busy} validation={s.validation} validated={s.validated}
                    analyze={async request => {
                        setCurrentGoal({ kind: 'goal', request });
                        const result = await store.query(request);
                        if (result?.kind === 'analysis_conditions') { setCurrentAnalysis({ kind: 'analysis', result }); return result; }
                    }}
                    evaluateOpponents={async request => {
                        const result = await store.query(request);
                        return result?.kind === 'opponent_hypothesis_evaluation' ? result : undefined;
                    }}
                    evaluateLobby={async request => {
                        const result = await store.query(request);
                        return result?.kind === 'opponent_team_spec_evaluation' ? result : undefined;
                    }}
                    recordLobby={record => { setPvpSave(record); setView('workspace'); }}
                    openOpponentWitness={witness => {
                        setView('battle'); setSmallPane('battle');
                        void store.openArchivedBatch({ kind: 'simulation_ended', state: witness.state,
                            outcome: witness.outcome, events: witness.events, preview: [] });
                    }}
                    compareBatch={documents => store.comparisonBatch(documents)}
                    compareGoal={async request => {
                        const result = await store.query(request);
                        if (result?.kind === 'analysis_conditions') return result;
                    }}
                    openComparison={openComparison}
                    battleBoundaries={async request => {
                        const result = await store.query(request);
                        return result?.kind === 'battle_boundaries' ? result : undefined;
                    }}
                    invert={async request => {
                        const result = await store.query(request);
                        if (result?.kind === 'inverse_search') { setCurrentInverse({ kind: 'inverse', result }); return result; }
                    }}
                    optimizeParty={async request => {
                        const result = await store.query(request);
                        if (result?.kind === 'party_optimization') { setCurrentParty({ kind: 'party', result }); return result; }
                    }}
                    optimizeMultiParty={async request => {
                        const result = await store.query(request);
                        return result?.kind === 'multi_party_optimization' ? result : undefined;
                    }}
                    optimizeJoint={async request => {
                        const result = await store.query(request);
                        return result?.kind === 'joint_optimization' ? result : undefined;
                    }}
                    optimizeGear={async request => {
                        const result = await store.query(request);
                        if (result?.kind === 'gear_optimization') { setCurrentGear({ kind: 'gear', result }); return result; }
                    }}
                    accountRequest={async request => {
                        const result = await store.query(request);
                        return result?.kind === 'outerplane_import' ? result : undefined;
                    }}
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
                        if (documents.length > maxDslDocuments) {
                            fileFailure(`콘텐츠와 시나리오를 합쳐 최대 ${maxDslDocuments}개 문서까지 열 수 있습니다.`); return;
                        }
                        if (s.dirty && !window.confirm('현재 편집 작업을 생성한 DSL로 교체하시겠습니까?')) return;
                        void store.loadWorkspace('', documents, library);
                        setEditorOpen(true);
                        setView('battle'); setSmallPane('editor');
                    }}
                    openSource={(location, source) => {
                        const index = s.documents.findIndex(doc => doc.file === location.file);
                        if (index < 0) {
                            if (source) setSourcePreview({ document: source, ...location });
                            return;
                        }
                        store.setActive(index);
                        setEditorOpen(true);
                        setNavigation(location); setJump(jump + 1); setView('battle'); setSmallPane('editor');
                    }}/>
            </div>
            {view === 'workspace' && <WorkspacePanel documents={s.documents} busy={busy} place={workspacePlace} setPlace={setWorkspacePlace}
                pvpSave={pvpSave}
                openPvpWitness={witness=>{
                    setView('battle');setSmallPane('battle');
                    void store.openArchivedBatch({kind:'simulation_ended',state:witness.state,outcome:witness.outcome,events:witness.events,preview:[]});
                }}
                pvpConsent={browser ? undefined : { allowed: s.allowAccountTransfer, change: value => store.setAccountTransfer(value) }}
                evaluatePvp={async request => {
                    const result = await store.query(request);
                    return result?.kind === 'opponent_team_spec_evaluation' ? result : undefined;
                }}
                active={{
                    pvp: pvpSave ? { kind: 'pvp', record: pvpSave } : undefined,
                    lineup: { kind: 'lineup', draft, documents: s.documents },
                    goal: currentGoal, analysis: currentAnalysis, inverse: currentInverse, gear: currentGear, party: currentParty, comparison,
                    kifu: s.record ? { kind: 'kifu', record: s.record } : undefined,
                    batch: batch?.kind === 'batch' ? { kind: 'batch', run: batch } : undefined
                }}
                open={openSaved} compare={openComparison} captureBatchEntry={async value => {
                    const entry = await store.comparisonEntry(value.run.documents);
                    const run = fromBatch(value.run.snapshot, entry);
                    return run?.kind === 'batch' ? { kind: 'batch', run } : value;
                }} replay={async value => {
                    setView('battle'); setSmallPane('battle');
                    await store.start('batch', value.run.documents, value.run.snapshot.provenance?.library);
                }} analyze={async request => {
                    const result = await store.query(request);
                    if (result?.kind === 'analysis_conditions') { const value = { kind: 'analysis', result } as const; setCurrentAnalysis(value); return value; }
                    if (result?.kind === 'party_optimization') { const value = { kind: 'party', result } as const; setCurrentParty(value); return value; }
                    if (result?.kind === 'inverse_search') { const value = { kind: 'inverse', result } as const; setCurrentInverse(value); return value; }
                }}/>}
            <details hidden={view !== 'analysis'} className="panel"><summary>행동 순서 분석</summary>
                <TurnOrder busy={busy} request={async (participants, actionCount) => {
                    const result = await store.query({ op: 'analyze_turn_order', participants, actionCount });
                    return result?.kind === 'turn_analysis' ? result : undefined;
                }}/>
            </details>
            <div hidden={view !== 'battle'}>
            <div className="kifu-controls">
                <Button size="compact" variant="outline" aria-pressed={editorOpen} onClick={() => {
                    setEditorOpen(!editorOpen);
                    setSmallPane(editorOpen ? 'battle' : 'editor');
                }}>고급 DSL 편집</Button>
            </div>
            <nav className="mobile-tabs" aria-label="작업 영역">
                {([['editor','DSL 문서'], ['battle','전투 현황'], ['timeline','사건 이력']] as const).map(([key, label]) =>
                    <Button key={key} variant={smallPane === key ? 'default' : 'ghost'} size="compact" onClick={() => setSmallPane(key)}>{label}</Button>)}
            </nav>
            <div className="workspace-grid" data-small-pane={smallPane} data-editor-open={editorOpen}>
                <section className="panel editor-panel" aria-label="DSL 편집" hidden={!editorOpen}>
                    <div className="panel-head"><h2><FileCode2/>시나리오 문서</h2><Badge>{s.documents.length}개</Badge></div>
                    <section className="toolbar" aria-label="DSL 실행 도구">
                        <label className="fixture-wrap"><FolderOpen size={16}/> 예제<select id="fixture" aria-label="DSL 예제" disabled={busy}
                            value={s.fixture} onChange={e => workspace(e.target.value)}>
                            <option value="">사용자 작업</option>
                            {Object.keys(s.fixtures).map(key => <option key={key} value={key}>{key}</option>)}
                        </select></label>
                        <Button variant="ghost" size="compact" disabled={busy} onClick={() => workspace('')}><Plus/>새 문서 작업</Button>
                        <Button id="validate" variant="outline" size="compact" disabled={busy} onClick={() => void store.start('validate')}><Check/>DSL 검증</Button>
                        <Button id="prepare" variant="outline" size="compact" disabled={busy} onClick={() => { setSmallPane('battle'); void store.start('prepare'); }}><Layers3/>전투 준비</Button>
                        <Button id="batch" size="compact" disabled={busy} onClick={() => { setSmallPane('battle'); void store.start('batch'); }}><Play/>일괄 실행</Button>
                    </section>
                    <div className="document-tabs" aria-label="열린 문서">
                        {s.documents.map((item, i) => <button type="button" key={item.file} data-active={i === s.active} title={item.file}
                            onClick={() => { setName(undefined); setJump(0); setNavigation(undefined); store.setActive(i); }}><FileCode2 size={13}/>{item.file}</button>)}
                    </div>
                    <div className="doc-actions">
                        <Button variant="ghost" size="icon" aria-label="새 문서" onClick={() => setNotice(store.addDocuments([{ file: 'scenario.battle', source: '' }]))}><Plus/></Button>
                        <Button variant="ghost" size="icon" aria-label="문서 이름 변경" onClick={() => setName(doc.file)}><Pencil/></Button>
                        <label className="file-button" aria-label="DSL 파일 가져오기"><Upload size={16}/><input type="file" multiple accept=".battle,.txt" onChange={e => void loadFiles(e)}/></label>
                        <Button variant="ghost" size="icon" aria-label="현재 문서 내보내기"
                            onClick={() => setNotice(download(doc.file.split(/[\\/]/).at(-1) || 'scenario.battle', doc.source))}><ArrowDownToLine/></Button>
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
                <RecordedBattle manualObservation={manualObservation} onManualObservation={setManualObservation} savedComparison={savedComparison} captureComparison={setComparison} store={store} active={view === "battle"} start={op => void store.start(op)}/>
            </div>
            </div>
        </main>
    </div>;
}
