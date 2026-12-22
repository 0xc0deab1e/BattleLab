import { createStore } from 'zustand/vanilla';
import { fromBatch, type Run } from './compare';
import type { LibraryUse } from '../content-library/library';
import { maxDslDocuments, type Data, type Decision, type Document, type Handle, type Request, type RuntimeError } from '../contracts/protocol';
import type { WorkerState } from '../wasm/client';
import { compareExecution, type ExecutionLocation, type ExecutionReply, type ExecutionTiming } from '../execution/client';
import { defaultExecutionClient, ExecutionFailure, executionFailure } from '../execution/session';
import { type Provenance, type Snapshot, restore, save } from './model';
import { adjacentObservation, children, defaultSettings, effectiveMode, fingerprint, frames, lastObservation, lineFrom,
    missingObservationOwners, observationComplete, observationsAt, pathTo, restoreKifu, root, sameAction, saveKifu, validChoice,
    type Choice, type Cursor, type Kifu, type KifuNode, type Observation, type PlaybackFrame, type RecordedAction, type Settings } from './kifu';

type Metrics = { operation: Request['op']; engine?: string; timing: ExecutionTiming };
type Comparison = {
    operation: 'validate' | 'batch';
    equal: boolean | null;
    outcomes: { location: ExecutionLocation; engine?: string; timing?: ExecutionTiming; ok: boolean; detail?: string }[];
};
type Factory = typeof defaultExecutionClient;
type Input = { id: Handle; choice: Decision };
type Live = { snapshot: Snapshot; simulation?: Handle; input?: Input; prelude?: PlaybackFrame[] };
type SourceFrame = { live: Live; frames: PlaybackFrame[]; engine?: string };
type Fixtures = Record<string, Document[]>;
type Problem = RuntimeError & { freshLocation?: boolean; source?: Document };
class IncompatibleEngine extends Error {}
class InvalidChoice extends Error {}
type Session = {
    documents: Document[]; active: number; fixtures: Fixtures; fixture: string; dirty: boolean;
    theme: 'light' | 'dark'; storageWarning: string;
    worker: WorkerState; pending: string | null; error: Problem | null;
    location: ExecutionLocation; metrics: Metrics | null; comparison: Comparison | null;
    allowAccountTransfer: boolean; closeWarning: string;
    validation: string; validated: Document[] | null; executed: Document[] | null;
    live: Live | null; last: Snapshot | null; retired: Snapshot | null; record: Kifu | null;
    view: { cursor: Observation; path: string } | null; interrupted: boolean;
};
const emptyDoc = { file: 'scenario.battle', source: '' };
const message = (error: unknown) => error instanceof Error ? error.message : String(error);
const ids = (state: Session) => new Set([
    state.live?.simulation, state.live?.input?.id
].filter((id): id is Handle => id !== undefined));
function frame(data: Data, base?: Snapshot): Live {
    if (!('state' in data) || data.kind === 'simulation' || data.kind === 'decision') {
        throw new Error('예상한 실행 프레임을 받지 못했습니다.');
    }
    const open = data.kind === 'input_required';
    const running = data.kind === 'prepared' || data.kind === 'turn_advanced';
    const snapshot: Snapshot = {
        provenance: base?.provenance,
        kind: data.kind, state: data.state, outcome: 'outcome' in data ? data.outcome : undefined,
        events: [...(base?.events ?? []), ...(data.events ?? [])],
        preview: open && 'decisionEvents' in data ? data.decisionEvents : []
    };
    return {
        snapshot, simulation: running && 'simulationId' in data ? data.simulationId : undefined,
        input: open && 'decision' in data ? { id: data.decisionId, choice: data.decision } : undefined
    };
}
export function makeStore(storage?: Storage, factory: Factory = defaultExecutionClient) {
    let client: ReturnType<Factory> | undefined;
    let abandonHandles = false;
    // The outer operation remains busy, but long replays should not render the
    // entire battle UI for each internal Runtime request and retained handle.
    let replayMetrics: { last?: Metrics } | undefined;
    const saved = restore(storage);
    const recorded = restoreKifu(storage);
    let epoch = 0;
    const store = createStore<Session>(() => ({
        documents: saved.data?.documents ?? [emptyDoc], active: saved.data?.active ?? 0,
        fixture: saved.data?.fixture ?? '', fixtures: {}, dirty: Boolean(saved.data),
        theme: saved.data?.theme ?? 'dark', storageWarning: recorded.warning || saved.warning, worker: 'uninitialized',
        pending: null, error: null, location: 'wasm', metrics: null, comparison: null,
        allowAccountTransfer: false, closeWarning: '', validation: '', validated: null,
        executed: null, live: null, last: saved.data?.last ?? null, retired: null, record: recorded.record,
        view: null, interrupted: false
    }));
    let workspaceLibrary: LibraryUse | undefined;
    let workspaceBasis: Document[] | undefined;
    const current = store.getState;
    const set = store.setState;

    function persist() {
        const { active, documents, fixture, theme, last } = current();
        const warning = save(storage, { version: 1, active, documents, fixture, theme, last, branches: [] });
        if (warning) set({ storageWarning: warning });
    }
    function edit(documents: Document[], active: number) {
        set({ documents, active, dirty: true, validation: '', validated: null, error: null });
        persist();
    }
    function clearRuntime(interrupted: boolean) {
        const { live, retired } = current();
        set({ live: null, retired: live?.snapshot ?? retired,
            interrupted });
        persist();
    }
    function detach() {
        const previous = client;
        client = undefined;
        if (!previous) return;
        const token = epoch;
        void previous.close().catch(() => {
            if (token === epoch) set({ closeWarning: '이전 실행 세션의 종료를 확인하지 못했습니다. 유휴 서버 세션은 만료됩니다.' });
        });
    }
    async function requestOnHost(request: Request, token: number): Promise<ExecutionReply> {
        const host = client ??= factory(current().location);
        if (current().worker !== 'ready') set({ worker: 'loading' });
        try {
            const reply = await host.request(request);
            if (token === epoch && current().worker !== 'ready') set({ worker: 'ready' });
            return reply;
        } catch (error) {
            const failure = executionFailure(host.location, request, error);
            if (token === epoch) {
                set({ worker: failure.code === 'server_http_error' ? 'ready' : 'failed' });
                if (failure.retire) {
                    abandonHandles = true;
                    const { live, record, interrupted } = current();
                    clearRuntime(Boolean(live?.simulation || live?.input || record || interrupted));
                    detach();
                }
            }
            throw failure;
        }
    }
    async function release(owned: Set<Handle>, token: number, retain?: Live) {
        for (const id of owned) {
            if (token !== epoch || abandonHandles || ids(current()).has(id) || retain?.simulation === id || retain?.input?.id === id) continue;
            const { response } = await requestOnHost({ op: 'release', id }, token);
            if (!response.ok && response.error.code !== 'unknown_handle') throw new Error(response.error.message);
            owned.delete(id);
        }
    }
    async function perform(label: string, work: (token: number) => Promise<void>) {
        if (current().pending) return;
        const token = epoch;
        abandonHandles = false;
        set({ pending: label, error: null });
        try {
            await work(token);
        } catch (error) {
            if (token === epoch) {
                const previous = current().error;
                const code = error instanceof ExecutionFailure ? error.code : previous?.code ?? (error instanceof IncompatibleEngine ? 'incompatible_engine'
                    : error instanceof InvalidChoice ? 'invalid_action' : 'replay_error');
                set({ error: { code, message: message(error), location: previous?.location ?? null,
                    freshLocation: previous?.freshLocation, source: previous?.source } });
                const record = current().record;
                if (record && !(error instanceof ExecutionFailure) && !['invalid_action', 'incompatible_engine', 'unknown_handle'].includes(code) &&
                    (label === '다음 턴' || label === '행동 제출' || label === '자동 행동 선택'))
                    updateRecord({ ...record, termination: 'error' });
            }
        } finally {
            if (token === epoch) set({ pending: null });
        }
    }
    async function send(request: Request, token: number) {
        if (current().location === 'server' && !current().allowAccountTransfer &&
            (request.op === 'import_outerplane' || request.op === 'optimize_gear' || request.op === 'optimize_joint' ||
                request.op === 'optimize_multi_party' || request.op === 'evaluate_opponent_team_specs'))
            throw new ExecutionFailure('account_transfer_required', '서버로 계정 파일과 인벤토리를 보내려면 실행 위치 설정에서 전송을 허용하거나 브라우저 WASM을 선택하세요.', false);
        const reply = await requestOnHost(request, token);
        if (token !== epoch) return;
        const metrics = { operation: request.op, engine: reply.engine, timing: reply.timing };
        if (replayMetrics) replayMetrics.last = metrics;
        else set({ metrics });
        if (reply.response.ok) return reply.response.data;
        const error = reply.response.error;
        if (error.code === 'unknown_handle' && (request.op === 'advance' || request.op === 'submit' || request.op === 'inspect' ||
            request.op === 'search_policy_from_decision')) {
            abandonHandles = true;
            clearRuntime(Boolean(current().record));
            detach();
        }
        set({ error: { ...error, freshLocation: 'documents' in request && current().documents === request.documents,
            source: 'documents' in request ? request.documents.find(doc => doc.file === error.location?.file) : undefined } });
    }
    function updateLive(live: Live) {
        const completed = ['simulation_ended', 'turn_limit', 'turn_advanced'].includes(live.snapshot.kind);
        set({ live, retired: null, ...(completed ? { last: live.snapshot } : {}), interrupted: false });
        if (completed) persist();
    }
    function updateRecord(record: Kifu | null, view = current().view) {
        set({ record, view });
        set({ storageWarning: saveKifu(storage, record) });
    }
    async function prepareRecord(documents: Document[], token: number): Promise<SourceFrame> {
        const data = await send({ op: 'prepare', documents, observe: true }, token);
        if (!data || data.kind !== 'prepared') throw new Error('전투를 준비할 수 없습니다.');
        return { live: frame(data), frames: frames(data, data.events ?? []), engine: data.engine };
    }
    async function stepRecord(live: Live, token: number): Promise<SourceFrame> {
        if (!live.simulation) throw new Error('이 지점에서 턴을 획득할 수 없습니다.');
        const data = await send({ op: 'advance', simulationId: live.simulation, observe: true }, token);
        if (!data || !('state' in data)) throw new Error('다음 턴을 진행할 수 없습니다.');
        const events = data.kind === 'input_required' ? data.decisionEvents : ('events' in data ? data.events ?? [] : []);
        if ((data.kind === 'simulation_ended' || data.kind === 'turn_limit') && data.simulationId)
            await release(new Set([data.simulationId]), token);
        const points = frames(data, events);
        return { live: { ...frame(data, live.snapshot), prelude: [...(live.prelude ?? []), ...points] }, frames: points };
    }
    async function performAction(live: Live, action: RecordedAction, token: number): Promise<SourceFrame> {
        const input = live.input;
        const label = `${action.turn}턴 · ${action.actor} / ${action.skill} B${action.burstLevel} → ${action.targets.join(', ') || '입력 없음'}`;
        if (!input) throw new Error(`[${label}] 행동권이 없습니다. 전투가 끝났거나 안전 한도에 도달했습니다.`);
        if (input.choice.actorId !== action.actor) throw new Error(`[${label}] 실제 행동 주체는 ${input.choice.actorId}입니다.`);
        const data = await send({ op: 'submit', decisionId: input.id, skillId: action.skill,
            burstLevel: action.burstLevel, targets: action.targets, observe: true }, token);
        if (!data || data.kind !== 'turn_advanced') throw new Error(`[${label}] ${current().error?.message ?? '행동을 제출할 수 없습니다.'}`);
        const offset = live.snapshot.preview.length;
        return { live: frame(data, live.snapshot), frames: frames(data, (data.events ?? []).slice(offset), offset) };
    }
    const endReason = (live: Live) => live.snapshot.kind === 'turn_limit' ? 'limit'
        : live.snapshot.kind === 'simulation_ended' || (live.snapshot.outcome && live.snapshot.outcome.kind !== 'ongoing') ? 'victory' : undefined;
    async function restoreAt(record: Kifu, cursor: Cursor, token: number, revised?: Document[], planned?: RecordedAction[],
        viewOnly = false, accept = () => true, compatibility?: { engine?: string; verifyOnly?: boolean },
        capture?: (value: Kifu) => void) {
        const coalesced: { last?: Metrics } = {};
        const previousMetrics = replayMetrics;
        replayMetrics = coalesced;
        const owned = ids(current());
        const track = ({ live }: SourceFrame) => {
            if (live.simulation) owned.add(live.simulation);
            if (live.input) owned.add(live.input.id);
        };
        try {
            const initial = await prepareRecord(revised ?? record.documents, token);
            track(initial);
            const engine = initial.engine;
            if (!revised && (!engine || !record.engine || (compatibility
                ? compatibility.engine !== undefined && compatibility.engine !== engine
                : record.engine !== engine)))
                throw new IncompatibleEngine('저장된 기보의 엔진 버전이 없거나 현재 실행 환경과 다릅니다.');
            if (compatibility && !compatibility.engine) compatibility.engine = engine;
            const initialCheck = await fingerprint(initial.frames);
            if (!revised && initialCheck !== record.initialCheck) throw new Error('초기 상태와 사건이 기보와 일치하지 않습니다.');
            let restored: Kifu = revised
                ? { ...record, documents: revised, engine, seed: initial.live.snapshot.state.seed, initial: initial.frames, initialCheck,
                    nodes: {}, main: {}, transitions: {}, live: { parent: root, advances: 0 }, termination: undefined }
                : { ...record, engine, initial: initial.frames, transitions: { ...record.transitions }, nodes: { ...record.nodes } };
            let live = initial.live;
            let parent = root;
            async function advanceUntil(count: number, untilInput: boolean) {
                const before: PlaybackFrame[] = [];
                let advances = 0;
                while (advances < count && live.simulation) {
                    const next = await stepRecord(live, token);
                    track(next);
                    live = next.live;
                    advances++;
                    before.push(...next.frames);
                    await release(owned, token, live);
                    if (untilInput && live.input) break;
                }
                const check = await fingerprint(before);
                const expected = revised ? undefined : record.transitions[parent];
                if (!revised && advances !== count) throw new Error('저장된 실행 경계까지 진행하지 못했습니다.');
                if (expected?.advances === advances && expected.check !== check) throw new Error('결정에 도달하기까지의 상태와 사건이 기보와 일치하지 않습니다.');
                if (advances >= (expected?.advances ?? 0) && (!capture || expected))
                    restored.transitions[parent] = { advances, frames: before, check };
                return advances;
            }
            const path = pathTo(record, cursor.parent);
            const actions = planned ?? path.map(node => node.action);
            for (const [index, action] of actions.entries()) {
                const previous = path[index];
                await advanceUntil(revised ? 251 : record.transitions[parent].advances, true);
                const option = live.input?.choice.presentation?.find(row => row.skillId === action.skill && row.burstLevel === action.burstLevel);
                const actual = live.input && revised ? { ...action, turn: live.input.choice.turn,
                    displayName: option?.name ?? undefined, slot: option?.slot ?? undefined } : action;
                if (!revised && live.input?.choice.turn !== actual.turn) throw new Error(`${index + 1}번째 행동의 턴이 기보와 일치하지 않습니다.`);
                const next = await performAction(live, actual, token);
                track(next);
                const check = await fingerprint(next.frames);
                if (!revised && previous.check !== check) throw new Error(`${index + 1}번째 행동 ${actual.skill}의 상태와 사건이 기보와 일치하지 않습니다.`);
                const id = revised ? crypto.randomUUID() : previous.id;
                restored.nodes[id] = { id, parent, action: actual, name: revised ? '' : previous.name,
                    frames: next.frames, check, termination: endReason(next.live) };
                if (revised) restored.main[parent] = id;
                parent = id;
                live = next.live;
                await release(owned, token, live);
            }
            const advances = await advanceUntil(revised ? 0 : cursor.advances, false);
            if (token !== epoch || !accept()) return false;
            if (compatibility?.verifyOnly) return true;
            if (capture) {
                capture(restored);
                return true;
            }
            if (!viewOnly) {
                restored = { ...restored, live: { parent, advances }, termination: endReason(live) };
                set({ executed: restored.documents, last: null });
                updateLive(live);
            }
            // Opening a different recording can replace its node IDs before the
            // caller positions the cursor. Never publish a cursor into that old tree.
            const view = current().view;
            const exists = (id: string) => id === root || Object.hasOwn(restored.nodes, id);
            updateRecord({ ...restored, settings: current().record?.documents === record.documents ? current().record!.settings : restored.settings },
                view && exists(view.path) && exists(view.cursor.owner) ? view : null);
            return true;
        } finally {
            try { await release(owned, token); }
            finally {
                replayMetrics = previousMetrics;
                if (token === epoch && coalesced.last) {
                    if (previousMetrics) previousMetrics.last = coalesced.last;
                    else set({ metrics: coalesced.last });
                }
            }
        }
    }
    function readView(record: Kifu) {
        return current().view ?? { cursor: lastObservation(record, record.live.parent), path: record.live.parent };
    }
    function livePolicyDecision() {
        const { live, record } = current();
        const input = live?.input;
        if (!input || !record || record.termination) return;
        const { cursor } = readView(record);
        const latest = lastObservation(record, record.live.parent);
        if (cursor.owner !== latest.owner || cursor.index !== latest.index) return;
        const decision = observationsAt(record, cursor.owner)[cursor.index]?.decision;
        if (decision?.actorId === input.choice.actorId && decision.turn === input.choice.turn) return input;
    }
    async function hydrateOwner(record: Kifu, owner: string, token: number) {
        const transition = record.transitions[owner];
        const points = owner === root ? record.initial : record.nodes[owner]?.frames;
        const end = transition?.frames.at(-1);
        if (!points?.length || (transition?.advances && (!end || end.kind === 'decision' && !end.decision)))
            await restoreAt(record, { parent: owner, advances: transition?.advances ?? 0 }, token, undefined, undefined, true);
    }
    async function seekOwner(owner: string, token: number) {
        const { record, live } = current();
        if (!record) return;
        const advances = record.transitions[owner]?.advances ?? 0;
        if (live && record.live.parent === owner && record.live.advances === advances) return live;
        if (await restoreAt(record, { parent: owner, advances }, token)) return current().live;
    }
    async function advanceOwner(owner: string, token: number) {
        const live = await seekOwner(owner, token);
        if (!live?.simulation || token !== epoch || endReason(live)) return false;
        const owned = ids(current());
        try {
            const next = await stepRecord(live, token);
            if (next.live.simulation) owned.add(next.live.simulation);
            if (next.live.input) owned.add(next.live.input.id);
            const points = next.live.prelude ?? [];
            const check = await fingerprint(points);
            if (token !== epoch) return false;
            const record = current().record!;
            const advances = record.live.advances + 1;
            updateLive(next.live);
            updateRecord({ ...record, transitions: { ...record.transitions, [owner]: { advances, frames: points, check } },
                live: { parent: owner, advances }, termination: endReason(next.live) });
            return true;
        } finally { await release(owned, token); }
    }
    function loadWorkspace(fixture: string, supplied?: Document[], library?: LibraryUse) {
        if (current().pending) return;
        const docs = supplied ?? current().fixtures[fixture] ?? [emptyDoc];
        return perform('작업 공간 전환', async token => {
            const owned = ids(current());
            set({ documents: docs.map(doc => ({ ...doc })), active: supplied ? supplied.length - 1 : 0, fixture, dirty: Boolean(supplied), validation: '',
                validated: null, executed: null, live: null, last: null, retired: null,
                view: null, interrupted: false });
            workspaceLibrary = library;
            workspaceBasis = current().documents;
            if (fixture || !supplied) updateRecord(null);
            persist();
            await release(owned, token);
        });
    }
    return Object.assign(store, {
        setFixtures(fixtures: Fixtures) {
            set({ fixtures });
            if (!saved.data && !current().dirty && !current().fixture) void loadWorkspace(Object.keys(fixtures)[0] ?? '');
        },
        loadWorkspace,
        setTheme(theme: Session['theme']) { set({ theme }); persist(); },
        setActive(active: number) {
            if (current().documents[active]) { set({ active }); persist(); }
        },
        editSource(active: number, source: string) {
            const state = current();
            if (state.documents[active]?.source === source) return;
            edit(state.documents.map((doc, i) => i === active ? { ...doc, source } : doc), state.active);
        },
        addDocuments(input: Document[]) {
            const state = current();
            if (state.documents.length + input.length > maxDslDocuments)
                return `DSL 문서는 최대 ${maxDslDocuments}개까지 추가할 수 있습니다.`;
            const used = new Set(state.documents.map(doc => doc.file));
            const docs = input.map(doc => {
                let file = doc.file;
                for (let n = 2; used.has(file); n++) file = doc.file.replace(/(?:\.battle)?$/, '-' + n + '.battle');
                used.add(file);
                return { ...doc, file };
            });
            if (docs.length) edit([...state.documents, ...docs], state.documents.length);
            return '';
        },
        renameDocument(index: number, name: string) {
            const state = current();
            name = name.trim();
            if (!name || state.documents.some((doc, i) => i !== index && doc.file === name)) return '고유한 문서 이름을 입력하세요.';
            if (state.documents[index]?.file !== name) edit(state.documents.map((doc, i) => i === index ? { ...doc, file: name } : doc), index);
            return '';
        },
        removeDocument(index: number) {
            const docs = current().documents.filter((_, i) => i !== index);
            edit(docs.length ? docs : [emptyDoc], Math.max(0, Math.min(index, docs.length - 1)));
        },
        initialize: () => perform('실행 연결 확인', async token => {
            await send({ op: 'ping' }, token);
        }),
        selectLocation(location: ExecutionLocation) {
            if (current().pending || current().location === location) return;
            epoch++;
            set({ location, worker: 'uninitialized', metrics: null, error: null, closeWarning: '', allowAccountTransfer: false });
            detach();
            const { live, record } = current();
            // Completed batches are not handles; keep their visible result and provenance.
            if (live?.simulation || live?.input || record) clearRuntime(Boolean(record));
        },
        setAccountTransfer(allow: boolean) {
            if (!current().pending && current().location === 'server') set({ allowAccountTransfer: allow });
        },
        terminate() {
            if (current().pending) return;
            epoch++;
            set({ closeWarning: '', worker: 'terminated', error: null, metrics: null });
            detach();
            const { live, record } = current();
            if (live?.simulation || live?.input || record) clearRuntime(Boolean(record));
        },
        async fullRecording(record: Kifu): Promise<Kifu | undefined> {
            const missing = missingObservationOwners(record);
            if (!missing.length) return record;
            if (current().pending) return;
            let result: Kifu | undefined;
            await perform('내보낼 관측 복원', async token => {
                // Replay only the deepest missing segments: their shared prefixes
                // are verified by the existing replay contract along the way.
                const covered = new Set<string>();
                for (const owner of missing) {
                    for (let parent = record.nodes[owner]?.parent; parent && !covered.has(parent); parent = record.nodes[parent]?.parent)
                        covered.add(parent);
                }
                const start = current().record;
                let restored = record;
                const accept = () => current().record === start;
                for (const owner of missing) {
                    if (covered.has(owner)) continue;
                    const advances = record.transitions[owner]?.advances ?? 0;
                    if (!await restoreAt(restored, { parent: owner, advances }, token, undefined, undefined, true,
                        accept, undefined, value => { restored = value; })) return;
                }
                if (missingObservationOwners(restored).length) throw new Error('저장된 관측을 모두 복원하지 못했습니다.');
                if (token === epoch && accept()) result = restored;
            });
            return result;
        },
        resumeRecording(checkOtherBuild = false) {
            const { record, view, error } = current();
            if (!record || checkOtherBuild && (error?.code !== 'incompatible_engine' || !record.engine)) return;
            const cursorFor = (parent: string) => ({ parent, advances: record.transitions[parent]?.advances ?? 0 });
            return perform('기보 실행 상태 복원', async token => {
                const active = cursorFor(readView(record).cursor.owner);
                const accept = () => current().view === view && current().record?.documents === record.documents;
                // Replay confirmed inputs only; never resend a submission whose result was lost.
                if (!checkOtherBuild) {
                    await restoreAt(record, active, token, undefined, undefined, false, accept);
                    return;
                }
                // A different build is not considered compatible by version or by battle outcome alone.
                // Explicit opt-in: verify the saved observations of every branch before changing the engine in this tab.
                const parents = new Set(Object.values(record.nodes).map(node => node.parent));
                const leaves = [root, ...Object.keys(record.nodes)].filter(owner => !parents.has(owner));
                const calls = (cursor: Cursor) => 1 + cursor.advances +
                    pathTo(record, cursor.parent).reduce((sum, node) => sum + 1 + record.transitions[node.parent].advances, 0);
                if (leaves.length > 64 || leaves.reduce((sum, owner) => sum + calls(cursorFor(owner)), calls(active)) > 3000)
                    throw new IncompatibleEngine('다른 빌드에서 검증할 수 있는 기보 한도를 넘었습니다. 기존 기보는 보존됩니다.');
                const verification = { engine: undefined as string | undefined, verifyOnly: true };
                for (const owner of leaves) {
                    if (!await restoreAt(record, cursorFor(owner), token, undefined, undefined, true, accept, verification)) return;
                }
                if (verification.engine && accept())
                    await restoreAt(record, active, token, undefined, undefined, false, accept, { engine: verification.engine });
            });
        },
        compareHosts(operation: 'validate' | 'batch') {
            return perform('두 실행 위치 비교', async token => {
                const clients = [factory('wasm'), factory('server')] as const;
                set({ comparison: null });
                try {
                    const { equal, outcomes } = await compareExecution({ op: operation, documents: current().documents }, clients);
                    if (epoch === token) set({ comparison: { operation, equal, outcomes: outcomes.map(outcome => {
                        if (!('reply' in outcome)) return { location: outcome.location, ok: false,
                            detail: `연결/전송 실패 · ${outcome.transportError.status ?? ''} ${outcome.transportError.message}` };
                        const { engine, timing, response } = outcome.reply;
                        return { location: outcome.location, engine, timing, ok: response.ok,
                            detail: response.ok ? undefined : `Runtime 오류 · ${response.error.code} · ${response.error.message}` };
                    }) } });
                } finally { await Promise.allSettled(clients.map(host => host.close())); }
            });
        },
        query(request: Extract<Request, { op: 'analyze_turn_order' | 'analyze_prefix' | 'analyze_conditions' | 'inverse_search' | 'import_outerplane' | 'optimize_joint' | 'optimize_multi_party' | 'evaluate_opponents' | 'evaluate_opponent_team_specs' | 'find_battle_boundaries' | 'optimize_gear' | 'optimize_party' }> | { op: 'catalog'; documents: Document[] }) {
            let result: Data | undefined;
            return perform(request.op === 'catalog' ? '콘텐츠 검증' :
                request.op === 'import_outerplane' ? 'OUTERPLANE 스탯 조립' :
                request.op === 'analyze_conditions' ? '편성 목표 분석' :
                request.op === 'optimize_multi_party' ? '복수 전투 공동 배정' :
                request.op === 'optimize_joint' ? '파티·장비 통합 최적화' :
                request.op === 'evaluate_opponents' ? '복수 상대 가설 평가' :
                request.op === 'evaluate_opponent_team_specs' ? 'PvP 팀 스펙 가설 평가' :
                request.op === 'find_battle_boundaries' ? '전투 결과 변곡점 탐색' :
                request.op === 'optimize_gear' ? '장비 배정 최적화' :
                request.op === 'optimize_party' ? '파티 구성 최적화' :
                request.op === 'inverse_search' ? '스탯 역탐색' : '행동 순서 분석', async token => {
                result = await send(request, token);
            }).then(() => result);
        },
        livePolicyDecision,
        recommendPolicy(depth: number) {
            const input = livePolicyDecision();
            const teamId = current().live?.snapshot.state.units.find(unit => unit.id === input?.choice.actorId)?.team;
            if (!input || teamId === undefined) return Promise.resolve(undefined);
            const view = current().view;
            const firstLegal = { actions: [], otherwise: 'first_legal' as const };
            let result: Extract<Data, { kind: 'policy_search' }> | undefined;
            return perform('현재 행동 추천', async token => {
                const data = await send({ op: 'search_policy_from_decision', decisionId: input.id,
                    optimize: { teamId }, horizon: { maxDepth: depth },
                    baseline: firstLegal, opponent: firstLegal,
                    search: { mode: 'exact', maxNodes: 300, maxAttempts: 500, maxSplits: 64 },
                    verification: { mode: 'exact', maxNodes: 300, maxAttempts: 500, maxSplits: 64 } }, token);
                if (data?.kind === 'policy_search' && livePolicyDecision() === input && current().view === view)
                    result = data;
            }).then(() => result);
        },
        comparisonBatch(documents: Document[]) {
            let result: Run | undefined;
            return perform('성장 비교 전투', async token => {
                const data = await send({ op: 'batch', documents }, token);
                if (!data || (data.kind !== 'simulation_ended' && data.kind !== 'turn_limit')) return;
                const snapshot = frame(data).snapshot;
                const provenance: Provenance = { protocol: 1, mode: 'batch', seed: data.state.seed,
                    limit: data.state.turnLimit, engine: current().metrics?.engine, documents, actions: [] };
                result = fromBatch({ ...snapshot, provenance });
            }).then(() => ({ run: result, error: result ? undefined : current().error?.message }));
        },
        openArchivedBatch(snapshot: Snapshot) {
            return perform('저장 실행 열기', async token => {
                const owned = ids(current());
                set({ executed: snapshot.provenance?.documents ?? null,
                    live: { snapshot }, retired: null, last: null, view: null, interrupted: false });
                updateRecord(null);
                await release(owned, token);
            });
        },
        comparisonEntry(documents: Document[]) {
            let state: Snapshot['state'] | undefined;
            return perform('비교용 입장 상태', async token => {
                const data = await send({ op: 'prepare', documents, observe: true }, token);
                if (data?.kind !== 'prepared') return;
                state = data.state;
                await release(new Set([data.simulationId]), token);
            }).then(() => state);
        },
        start(op: 'validate' | 'batch' | 'prepare', inputDocuments?: Document[], library?: LibraryUse) {
            return perform({ validate: 'DSL 검증', batch: '일괄 실행', prepare: '전투 준비' }[op], async token => {
                const documents = inputDocuments ?? current().documents;
                if (op === 'validate') set({ validation: '', validated: null });
                const source = library ?? (workspaceBasis === documents ? workspaceLibrary : undefined);
                const owned = ids(current());
                if (op === 'prepare') {
                    const initial = await prepareRecord(documents, token);
                    const engine = initial.engine;
                    const initialCheck = await fingerprint(initial.frames);
                    if (token !== epoch) return;
                    set({ executed: documents, last: null, view: null });
                    updateLive(initial.live);
                    updateRecord({ format: 'battlelab-kifu', version: 1, documents, library: source,
                        engine, seed: initial.live.snapshot.state.seed, settings: defaultSettings, initial: initial.frames,
                        initialCheck, nodes: {}, main: {}, transitions: {}, live: { parent: root, advances: 0 },
                        termination: endReason(initial.live) });
                    await release(owned, token);
                    return;
                }
                const data = await send({ op, documents }, token);
                if (!data) return;
                if (data.kind === 'validated') {
                    set({ validation: `검증 완료 · ${data.unitCount}개 객체 · Seed ${data.seed}`, validated: documents });
                    return;
                }
                set({ executed: documents, view: null });
                updateRecord(null);
                const live = frame(data);
                const provenance: Provenance = { library: source, protocol: 1, mode: 'batch',
                    engine: 'engine' in data ? data.engine : undefined,
                    seed: live.snapshot.state.seed, limit: live.snapshot.state.turnLimit, documents, actions: [] };
                updateLive({ ...live, snapshot: { ...live.snapshot, provenance } });
                await release(owned, token);
            });
        },

        viewAt(owner: string, path?: string) {
            const record = current().record;
            if (!record || (owner !== root && !record.nodes[owner])) return;
            const selected = readView(record).path;
            const onPath = owner === root || lineFrom(record, selected).some(node => node.id === owner);
            const cursor = observationComplete(record, owner) ? lastObservation(record, owner) : { owner, index: -1 };
            set({ view: { cursor, path: path ?? (onPath ? selected : owner) }, error: null });
        },
        seekObservation(cursor: Observation) {
            const record = current().record;
            if (!record || cursor.index < 0 || !observationsAt(record, cursor.owner)[cursor.index]) return;
            const { path } = readView(record);
            if (cursor.owner !== root && !lineFrom(record, path).some(node => node.id === cursor.owner)) return;
            set({ view: { cursor, path }, error: null });
        },
        move(direction: -1 | 1) {
            const record = current().record;
            if (!record) return;
            const view = readView(record);
            const cursor = view.cursor.index < 0 ? lastObservation(record, view.cursor.owner) : view.cursor;
            const next = adjacentObservation(record, view.path, cursor, direction);
            if (next) { set({ view: { path: view.path, cursor: next } }); return; }
            const owners = [root, ...lineFrom(record, view.path).map(node => node.id)];
            const owner = owners[owners.indexOf(cursor.owner) + direction];
            if (owner && !observationsAt(record, owner).length) {
                const pendingView = { path: view.path, cursor: { owner, index: direction === 1 ? 0 : -1 } };
                set({ view: pendingView, error: null });
            }
        },
        position: readView,
        completeView() {
            return perform('관측 복원', async token => {
                const { record, view } = current();
                if (!record || !view) return;
                const owner = view.cursor.owner;
                await hydrateOwner(record, owner, token);
                if (view.cursor.index >= 0) return;
                while (token === epoch && current().view === view && !observationComplete(current().record!, owner)) {
                    if (!await advanceOwner(owner, token)) return;
                }
                if (token === epoch && current().view === view)
                    set({ view: { ...view, cursor: lastObservation(current().record!, owner) } });
            });
        },
        advance() {
            return perform('다음 턴', async token => {
                const record = current().record;
                if (!record) return;
                const view = readView(record);
                set({ view });
                const cursor = view.cursor;
                const index = observationsAt(record, cursor.owner).length;
                if (await advanceOwner(cursor.owner, token) && current().view === view && token === epoch)
                    set({ view: { ...view, cursor: { owner: cursor.owner, index } } });
            });
        },
        submit(choice: Choice, source: 'manual' | 'auto' | 'auto-once' = 'manual', jumpToEnd = false) {
            return perform(source === 'manual' ? '행동 제출' : '자동 행동 선택', async token => {
                const record = current().record;
                if (!record) return;
                const view = readView(record);
                const parent = view.cursor.owner;
                const point = observationsAt(record, parent).at(view.cursor.index);
                const decision = point?.decision;
                if (!decision || !validChoice(decision, choice)) throw new InvalidChoice('현재 결정에서 제출할 수 없는 행동입니다. 스킬과 대상을 다시 선택하세요.');
                const unit = point.state.units.find(item => item.id === decision.actorId);
                if (source === 'auto' && (!unit || effectiveMode(record.settings, unit.id, unit.team) !== 'auto')) return;
                const option = decision.presentation?.find(row => row.skillId === choice.skillId && row.burstLevel === choice.burstLevel);
                const action: RecordedAction = { actor: decision.actorId, turn: decision.turn, skill: choice.skillId,
                    burstLevel: choice.burstLevel, targets: choice.targets, selectedBy: source === 'manual' ? 'manual' : 'auto',
                    displayName: option?.name ?? undefined, slot: option?.slot ?? undefined };
                const existing = children(record, parent).find(node => sameAction(node.action, action));
                if (existing) {
                    const cursor = observationComplete(record, existing.id) ? lastObservation(record, existing.id) : { owner: existing.id, index: -1 };
                    set({ view: { path: existing.id, cursor } });
                    return;
                }
                set({ view });
                const live = await seekOwner(parent, token);
                if (!live || token !== epoch || current().view !== view) return;
                const owned = ids(current());
                try {
                    const next = await performAction(live, action, token);
                    if (next.live.simulation) owned.add(next.live.simulation);
                    const check = await fingerprint(next.frames);
                    if (token !== epoch) return;
                    const id = crypto.randomUUID();
                    const active = current().record!;
                    const node: KifuNode = { id, parent, name: '', action, frames: next.frames, check, termination: endReason(next.live) };
                    updateLive(next.live);
                    updateRecord({ ...active, nodes: { ...active.nodes, [id]: node },
                        main: active.main[parent] ? active.main : { ...active.main, [parent]: id },
                        live: { parent: id, advances: 0 }, termination: endReason(next.live) });
                    if (current().view === view)
                        set({ view: { path: id, cursor: { owner: id, index: jumpToEnd ? -1 : 0 } } });
                } finally { await release(owned, token); }
            });
        },
        restore(record: Kifu, cursor = record.live) {
            return perform('기보 복원', async token => {
                const view = current().view;
                if (await restoreAt(record, cursor, token, undefined, undefined, false, () => current().view === view))
                    set({ view: { path: cursor.parent, cursor: { owner: cursor.parent, index: -1 } } });
            });
        },
        revise(record: Kifu, documents: Document[], actions: RecordedAction[]) {
            return perform('행동 계획 재실행', async token => {
                const view = current().view;
                if (await restoreAt(record, { parent: root, advances: 0 }, token, documents, actions, false, () => current().view === view))
                    set({ view: null });
            });
        },
        setSettings(settings: Settings) {
            const { record } = current();
            if (record) updateRecord({ ...record, settings });
        },
        editBranch(id: string, name?: string) {
            const { record, pending } = current();
            const node = record?.nodes[id];
            if (!record || !node || pending) return;
            if (name !== undefined) updateRecord({ ...record, nodes: { ...record.nodes, [id]: { ...node, name: name.trim() } } });
            else updateRecord({ ...record, main: { ...record.main, ...Object.fromEntries(pathTo(record, id).map(row => [row.parent, row.id])) } });
        },
        deleteBranch(id: string) {
            return perform('분기 삭제', async token => {
                const { record } = current();
                if (!record?.nodes[id]) return;
                const parent = record.nodes[id].parent;
                const removed = new Set([id]);
                const pending = [id];
                while (pending.length) {
                    for (const child of children(record, pending.pop()!)) {
                        removed.add(child.id);
                        pending.push(child.id);
                    }
                }
                const owned = ids(current());
                if (removed.has(record.live.parent)) set({ live: null });
                const updated = current().record;
                if (!updated || token !== epoch) return;
                const main = Object.fromEntries(Object.entries(updated.main).filter(([key, child]) => !removed.has(key) && !removed.has(child)));
                const sibling = children(updated, parent).find(node => !removed.has(node.id));
                if (!main[parent] && sibling) main[parent] = sibling.id;
                const view = readView(updated);
                if (removed.has(view.cursor.owner)) set({ view: { cursor: lastObservation(updated, parent), path: parent } });
                else if (removed.has(view.path)) set({ view: { ...view, path: view.cursor.owner } });
                const live = removed.has(updated.live.parent) ? { parent, advances: updated.transitions[parent].advances } : updated.live;
                updateRecord({ ...updated, main, live, termination: live === updated.live ? updated.termination : undefined,
                    nodes: Object.fromEntries(Object.entries(updated.nodes).filter(([key]) => !removed.has(key))),
                    transitions: Object.fromEntries(Object.entries(updated.transitions).filter(([key]) => !removed.has(key))) });
                await release(owned, token);
            });
        }
    });
}
