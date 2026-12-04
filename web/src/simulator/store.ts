import { createStore } from 'zustand/vanilla';
import type { LibraryUse } from '../content-library/library';
import { type Data, type Decision, type Document, type Handle, type Request, type RuntimeError } from '../contracts/protocol';
import { BattleLabClient, type WorkerState } from '../wasm/client';
import { type Provenance, type Snapshot, restore, save } from './model';
import { children, defaultSettings, effectiveMode, fingerprint, frames, pathTo, restoreKifu, root, sameAction, saveKifu,
    type Cursor, type Kifu, type KifuNode, type PlaybackFrame, type RecordedAction, type Settings } from './kifu';

type Runtime = Pick<BattleLabClient, 'request' | 'initialize' | 'terminate' | 'status'>;
type Metrics = Pick<Awaited<ReturnType<Runtime['request']>>, 'roundTripMs' | 'workerInitMs' | 'bytes'>;
type Input = { id: Handle; choice: Decision };
type Live = { snapshot: Snapshot; simulation?: Handle; input?: Input; prelude?: PlaybackFrame[] };
type SourceFrame = { live: Live; frames: PlaybackFrame[]; engine?: string };
type Fixtures = Record<string, Document[]>;
type Problem = RuntimeError & { freshLocation?: boolean; source?: Document };
type Session = {
    documents: Document[]; active: number; fixtures: Fixtures; fixture: string; dirty: boolean;
    theme: 'light' | 'dark'; storageWarning: string;
    worker: WorkerState; pending: string | null; error: Problem | null;
    metrics: Metrics | null; validation: string; validated: Document[] | null; executed: Document[] | null;
    live: Live | null; last: Snapshot | null; retired: Snapshot | null; record: Kifu | null;
    skill: string; burstLevel: number; targets: string[]; interrupted: boolean;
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
export function makeStore(client: Runtime, storage?: Storage) {
    const saved = restore(storage);
    const recorded = restoreKifu(storage);
    let epoch = 0;
    const store = createStore<Session>(() => ({
        documents: saved.data?.documents ?? [emptyDoc], active: saved.data?.active ?? 0,
        fixture: saved.data?.fixture ?? '', fixtures: {}, dirty: Boolean(saved.data),
        theme: saved.data?.theme ?? 'dark', storageWarning: recorded.warning || saved.warning, worker: 'uninitialized',
        pending: null, error: null, metrics: null, validation: '', validated: null,
        executed: null, live: null, last: saved.data?.last ?? null, retired: null, record: recorded.record,
        skill: '', burstLevel: 0, targets: [], interrupted: false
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
            skill: '', burstLevel: 0, targets: [], interrupted, pending: null });
        persist();
    }
    async function release(owned: Set<Handle>, token: number, retain?: Live) {
        for (const id of owned) {
            if (token !== epoch || ids(current()).has(id) || retain?.simulation === id || retain?.input?.id === id) continue;
            const { response } = await client.request({ op: 'release', id });
            if (!response.ok && response.error.code !== 'unknown_handle') throw new Error(response.error.message);
            owned.delete(id);
        }
    }
    async function perform(label: string, work: (token: number) => Promise<void>) {
        if (current().pending) return;
        const token = epoch;
        set({ pending: label, error: null });
        try {
            await work(token);
        } catch (error) {
            if (token === epoch) {
                const worker = client.status;
                if (worker === 'failed' || worker === 'terminated') clearRuntime(true);
                const previous = current().error;
                const code = previous?.code ?? (worker === 'failed' || worker === 'terminated' ? 'transport_error' : 'replay_error');
                set({ worker, error: { code, message: message(error), location: previous?.location ?? null,
                    freshLocation: previous?.freshLocation, source: previous?.source } });
                const record = current().record;
                if (record && (label === '다음 턴' || label === '행동 제출')) updateRecord({ ...record, termination: 'error' });
            }
        } finally {
            if (token === epoch) set({ worker: client.status, pending: null });
        }
    }
    async function send(request: Request, token: number) {
        const promise = client.request(request);
        set({ worker: client.status });
        const reply = await promise;
        if (token !== epoch) return;
        set({ metrics: { bytes: reply.bytes, roundTripMs: reply.roundTripMs, workerInitMs: reply.workerInitMs } });
        if (reply.response.ok) return reply.response.data;
        const error = reply.response.error;
        set({ error: { ...error, freshLocation: 'documents' in request && current().documents === request.documents,
            source: 'documents' in request ? request.documents.find(doc => doc.file === error.location?.file) : undefined } });
    }
    function updateLive(live: Live) {
        const completed = ['simulation_ended', 'turn_limit', 'turn_advanced'].includes(live.snapshot.kind);
        const first = live.input?.choice.options.find(row => row.available);
        set({ live, retired: null, ...(completed ? { last: live.snapshot } : {}), skill: first?.skillId ?? '', burstLevel: first?.burstLevel ?? 0,
            targets: [], interrupted: false });
        if (completed) persist();
    }
    function updateRecord(record: Kifu | null) {
        set({ record });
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
    async function restoreAt(record: Kifu, cursor: Cursor, token: number, revised?: Document[], planned?: RecordedAction[], viewOnly = false) {
        const owned = ids(current());
        const track = ({ live }: SourceFrame) => {
            if (live.simulation) owned.add(live.simulation);
            if (live.input) owned.add(live.input.id);
        };
        try {
            const initial = await prepareRecord(revised ?? record.documents, token);
            track(initial);
            const engine = initial.engine;
            if (!revised && (!record.engine || record.engine !== engine)) throw new Error('저장된 기보의 엔진 버전이 없거나 현재 실행 환경과 다릅니다.');
            const initialCheck = await fingerprint(initial.frames);
            if (!revised && initialCheck !== record.initialCheck) throw new Error('초기 상태와 사건이 기보와 일치하지 않습니다.');
            let restored: Kifu = revised
                ? { ...record, documents: revised, engine, seed: initial.live.snapshot.state.seed, initial: initial.frames, initialCheck,
                    nodes: {}, main: {}, transitions: {}, live: { parent: root, advances: 0 }, termination: undefined }
                : { ...record, initial: initial.frames, transitions: { ...record.transitions }, nodes: { ...record.nodes } };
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
                if (advances >= (expected?.advances ?? 0)) restored.transitions[parent] = { advances, frames: before, check };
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
            if (token !== epoch) return false;
            if (!viewOnly) {
                restored = { ...restored, live: { parent, advances }, termination: endReason(live) };
                set({ executed: restored.documents, last: null });
                updateLive(live);
            }
            updateRecord(restored);
            return true;
        } finally {
            await release(owned, token);
        }
    }
    function loadWorkspace(fixture: string, supplied?: Document[], library?: LibraryUse) {
        if (current().pending) return;
        const docs = supplied ?? current().fixtures[fixture] ?? [emptyDoc];
        return perform('작업 공간 전환', async token => {
            const owned = ids(current());
            set({ documents: docs.map(doc => ({ ...doc })), active: supplied ? supplied.length - 1 : 0, fixture, dirty: Boolean(supplied), validation: '',
                validated: null, executed: null, live: null, last: null, retired: null,
                skill: '', burstLevel: 0, targets: [], interrupted: false });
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
            if (state.documents.length + input.length > 32) return 'DSL 문서는 최대 32개까지 추가할 수 있습니다.';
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
        initialize: () => perform('Worker 초기화', async token => {
            const pending = client.initialize();
            set({ worker: client.status });
            const reply = await pending;
            if (epoch === token) set({ metrics: reply });
        }),
        terminate() {
            epoch++;
            client.terminate();
            const { live, pending } = current();
            clearRuntime(Boolean(live?.simulation || live?.input || pending));
            set({ worker: client.status, error: null });
        },
        query(request: Extract<Request, { op: 'analyze_turn_order' | 'analyze_prefix' }> | { op: 'catalog'; documents: Document[] }) {
            let result: Data | undefined;
            return perform(request.op === 'catalog' ? '콘텐츠 검증' : '행동 순서 분석', async token => {
                result = await send(request, token);
            }).then(() => result);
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
                    set({ executed: documents, last: null });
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
                set({ executed: documents });
                updateRecord(null);
                const live = frame(data);
                const provenance: Provenance = { library: source, protocol: 1, mode: 'batch',
                    seed: live.snapshot.state.seed, limit: live.snapshot.state.turnLimit, documents, actions: [] };
                updateLive({ ...live, snapshot: { ...live.snapshot, provenance } });
                await release(owned, token);
            });
        },
        advance: () => perform('다음 턴', async token => {
            const { live, record } = current();
            if (!live?.simulation || !record) return;
            const owned = ids(current());
            const next = await stepRecord(live, token);
            if (next.live.simulation) owned.add(next.live.simulation);
            if (next.live.input) owned.add(next.live.input.id);
            const { parent, advances } = record.live;
            const points = next.live.prelude ?? [];
            const check = await fingerprint(points);
            if (token !== epoch) return;
            const previous = record.transitions[parent];
            if (previous?.advances === advances + 1 && previous.check !== check) {
                await release(owned, token);
                throw new Error('기존 기보의 결정 또는 정산 경계와 일치하지 않습니다.');
            }
            updateLive(next.live);
            updateRecord({ ...record, settings: current().record?.settings ?? record.settings,
                transitions: previous && previous.advances > advances + 1 ? record.transitions
                    : { ...record.transitions, [parent]: { advances: advances + 1, frames: points, check } },
                live: { parent, advances: advances + 1 }, termination: endReason(next.live) ??
                    (current().record?.termination === 'stopped' ? 'stopped' : undefined) });
            await release(owned, token);
        }),
        selectSkill(skill: string, burstLevel: number) { set({ skill, burstLevel, targets: [] }); },
        toggleTarget(id: string) {
            const { targets, skill, burstLevel, live } = current();
            const option = live?.input?.choice.options.find(row => row.skillId === skill && row.burstLevel === burstLevel && row.available);
            if (!option?.eligibleTargets.includes(id) || option.policy === 'none') return;
            if (targets.includes(id)) set({ targets: targets.filter(target => target !== id) });
            else if (option.count === 1) set({ targets: [id] });
            else if (option.count === null || targets.length < option.count) set({ targets: [...targets, id] });
        },
        submit(automatic?: { skillId: string; burstLevel: number; targets: string[] }) {
            let id: string | undefined;
            return perform('행동 제출', async token => {
                const { live, record, skill, burstLevel, targets } = current();
                if (!record || !live?.input) return;
                const choice = automatic ?? { skillId: skill, burstLevel, targets };
                const { actorId, turn } = live.input.choice;
                const unit = live.snapshot.state.units.find(item => item.id === actorId);
                const option = live.input.choice.presentation?.find(row => row.skillId === choice.skillId && row.burstLevel === choice.burstLevel);
                if (automatic && (!unit || effectiveMode(record.settings, actorId, unit.team) !== 'auto')) return;
                const action: RecordedAction = { actor: actorId, turn, skill: choice.skillId, burstLevel: choice.burstLevel,
                    targets: choice.targets, selectedBy: automatic ? 'auto' : 'manual',
                    displayName: option?.name ?? undefined, slot: option?.slot ?? undefined };
                const parent = record.live.parent;
                const existing = children(record, parent).find(node => sameAction(node.action, action));
                if (existing) {
                    if (await restoreAt(record, { parent: existing.id, advances: 0 }, token)) id = existing.id;
                    return;
                }
                const owned = ids(current());
                const next = await performAction(live, action, token);
                if (next.live.simulation) owned.add(next.live.simulation);
                const check = await fingerprint(next.frames);
                if (token !== epoch) return;
                id = crypto.randomUUID();
                const node: KifuNode = { id, parent, name: '', action, frames: next.frames, check, termination: endReason(next.live) };
                updateLive(next.live);
                updateRecord({ ...record, settings: current().record?.settings ?? record.settings,
                    nodes: { ...record.nodes, [id]: node }, main: record.main[parent] ? record.main : { ...record.main, [parent]: id },
                    live: { parent: id, advances: 0 }, termination: endReason(next.live) ??
                        (current().record?.termination === 'stopped' ? 'stopped' : undefined) });
                await release(owned, token);
            }).then(() => id);
        },
        restore(record: Kifu, cursor = record.live) {
            return perform('기보 복원', async token => { await restoreAt(record, cursor, token); });
        },
        hydrate(record: Kifu, id: string) {
            return perform('기보 조회 복원', async token => {
                await restoreAt(record, { parent: id, advances: 0 }, token, undefined, undefined, true);
            });
        },
        revise(record: Kifu, documents: Document[], actions: RecordedAction[]) {
            return perform('행동 계획 재실행', async token => { await restoreAt(record, { parent: root, advances: 0 }, token, documents, actions); });
        },
        setSettings(settings: Settings) {
            const { record } = current();
            if (record) updateRecord({ ...record, settings });
        },
        stop() {
            const { record } = current();
            if (record) updateRecord({ ...record, termination: 'stopped' });
        },
        resume() {
            const { record } = current();
            if (record && (record.termination === 'stopped' || record.termination === 'error')) {
                set({ error: null });
                updateRecord({ ...record, termination: undefined });
            }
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
                if (removed.has(record.live.parent) && !await restoreAt(record, { parent, advances: record.transitions[parent].advances }, token)) return;
                const updated = current().record;
                if (!updated || token !== epoch) return;
                const main = Object.fromEntries(Object.entries(updated.main).filter(([key, child]) => !removed.has(key) && !removed.has(child)));
                const sibling = children(updated, parent).find(node => !removed.has(node.id));
                if (!main[parent] && sibling) main[parent] = sibling.id;
                updateRecord({ ...updated, main, nodes: Object.fromEntries(Object.entries(updated.nodes).filter(([key]) => !removed.has(key))),
                    transitions: Object.fromEntries(Object.entries(updated.transitions).filter(([key]) => !removed.has(key))) });
            });
        }
    });
}
