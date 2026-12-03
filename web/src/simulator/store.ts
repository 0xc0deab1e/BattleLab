import { createStore } from 'zustand/vanilla';
import type { LibraryUse } from '../content-library/library';
import { type Data, type Decision, type Document, type Handle, type Request, type RuntimeError } from '../contracts/protocol';
import { BattleLabClient, type WorkerState } from '../wasm/client';
import { type BranchSnapshot, type Provenance, type Snapshot, restore, save } from './model';

type Runtime = Pick<BattleLabClient, 'request' | 'initialize' | 'terminate' | 'status'>;
type Metrics = Pick<Awaited<ReturnType<Runtime['request']>>, 'roundTripMs' | 'workerInitMs' | 'bytes'>;
type Input = { id: Handle; choice: Decision };
type Live = { snapshot: Snapshot; simulation?: Handle; input?: Input };
type Pin = { input: Input; base: Snapshot; origin: NonNullable<BranchSnapshot['origin']> };
type Branch = BranchSnapshot & { simulation?: Handle };
type Fixtures = Record<string, Document[]>;
type Problem = RuntimeError & { freshLocation?: boolean; source?: Document };
type Session = {
    documents: Document[]; active: number; fixtures: Fixtures; fixture: string; dirty: boolean;
    theme: 'light' | 'dark'; storageWarning: string;
    worker: WorkerState; pending: string | null; error: Problem | null;
    metrics: Metrics | null; validation: string; validated: Document[] | null; executed: Document[] | null;
    live: Live | null; last: Snapshot | null; retired: Snapshot | null; pin: Pin | null; branches: Branch[];
    skill: string; burstLevel: number; targets: string[]; interrupted: boolean;
};
const emptyDoc = { file: 'scenario.battle', source: '' };
const message = (error: unknown) => error instanceof Error ? error.message : String(error);
const ids = (state: Session) => new Set([
    state.live?.simulation, state.live?.input?.id, state.pin?.input.id, ...state.branches.map(branch => branch.simulation)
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
const displayBranches = (branches: Branch[]) => branches.map(({ simulation: _, ...branch }) => branch);

export function makeStore(client: Runtime, storage?: Storage) {
    const saved = restore(storage);
    let epoch = 0;
    let branchNumber = 0;
    const store = createStore<Session>(() => ({
        documents: saved.data?.documents ?? [emptyDoc], active: saved.data?.active ?? 0,
        fixture: saved.data?.fixture ?? '', fixtures: {}, dirty: Boolean(saved.data),
        theme: saved.data?.theme ?? 'dark', storageWarning: saved.warning, worker: 'uninitialized',
        pending: null, error: null, metrics: null, validation: '', validated: null,
        executed: null, live: null, last: saved.data?.last ?? null, retired: null, pin: null, branches: saved.data?.branches ?? [],
        skill: '', burstLevel: 0, targets: [], interrupted: false
    }));
    let workspaceLibrary: LibraryUse | undefined;
    let workspaceBasis: Document[] | undefined;
    const current = store.getState;
    const set = store.setState;

    function persist() {
        const { active, documents, fixture, theme, last, branches } = current();
        const warning = save(storage, { version: 1, active, documents, fixture, theme, last, branches: displayBranches(branches) });
        if (warning) set({ storageWarning: warning });
    }
    function edit(documents: Document[], active: number) {
        set({ documents, active, dirty: true, validation: '', validated: null, error: null });
        persist();
    }
    function clearRuntime(interrupted: boolean) {
        const { live, retired, branches } = current();
        set({ live: null, retired: live?.snapshot ?? retired, pin: null, branches: displayBranches(branches),
            skill: '', burstLevel: 0, targets: [], interrupted, pending: null });
        persist();
    }
    async function release(owned: Set<Handle>, token: number) {
        for (const id of owned) {
            if (token !== epoch || ids(current()).has(id)) continue;
            const { response } = await client.request({ op: 'release', id });
            if (!response.ok && response.error.code !== 'unknown_handle') throw new Error(response.error.message);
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
                set({ worker, error: { code: 'transport_error', message: message(error), location: null } });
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
    function loadWorkspace(fixture: string, supplied?: Document[], library?: LibraryUse) {
        if (current().pending) return;
        const docs = supplied ?? current().fixtures[fixture] ?? [emptyDoc];
        return perform('작업 공간 전환', async token => {
            const owned = ids(current());
            set({ documents: docs.map(doc => ({ ...doc })), active: supplied ? supplied.length - 1 : 0, fixture, dirty: Boolean(supplied), validation: '',
                validated: null, executed: null, live: null, last: null, retired: null, pin: null, branches: [],
                skill: '', burstLevel: 0, targets: [], interrupted: false });
            workspaceLibrary = library;
            workspaceBasis = current().documents;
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
            const { live, pin, pending } = current();
            clearRuntime(Boolean(live?.simulation || live?.input || pin || pending));
            set({ worker: client.status, error: null });
        },
        query(request: Extract<Request, { op: 'analyze_turn_order' }> | { op: 'catalog'; documents: Document[] }) {
            let result: Data | undefined;
            return perform(request.op === 'catalog' ? '콘텐츠 검증' : '행동 순서 분석', async token => {
                result = await send(request, token);
            }).then(() => result);
        },
        start(op: 'validate' | 'batch' | 'prepare', inputDocuments?: Document[], library?: LibraryUse) {
            return perform({ validate: 'DSL 검증', batch: '일괄 실행', prepare: '전투 준비' }[op], async token => {
                const documents = inputDocuments ?? current().documents;
                if (op === 'validate') set({ validation: '', validated: null });
                const data = await send({ op, documents }, token);
                if (!data) return;
                if (data.kind === 'validated') {
                    set({ validation: `검증 완료 · ${data.unitCount}개 객체 · Seed ${data.seed}`, validated: documents });
                    return;
                }
                const owned = ids(current());
                if ('simulationId' in data && data.simulationId) owned.add(data.simulationId);
                set({ executed: documents, branches: [], pin: null });
                const live = frame(data);
                const provenance: Provenance = { library: library ?? (workspaceBasis === documents ? workspaceLibrary : undefined),
                    protocol: 1, mode: op === 'batch' ? 'batch' : 'step',
                    seed: live.snapshot.state.seed, limit: live.snapshot.state.turnLimit, documents, actions: [] };
                updateLive({ ...live, snapshot: { ...live.snapshot, provenance } });
                persist();
                await release(owned, token);
            });
        },
        advance: () => perform('다음 결정', async token => {
            const { live } = current();
            if (!live?.simulation || live.input) return;
            const owned = ids(current());
            const data = await send({ op: 'advance', simulationId: live.simulation }, token);
            if (!data) return;
            if ('simulationId' in data && data.simulationId) owned.add(data.simulationId);
            updateLive(frame(data, live.snapshot));
            await release(owned, token);
        }),
        selectSkill(skill: string, burstLevel: number) { set({ skill, burstLevel, targets: [] }); },
        toggleTarget(id: string) {
            const { targets, skill, burstLevel, live, pin } = current();
            const option = (live?.input ?? pin?.input)?.choice.options.find(row => row.skillId === skill && row.burstLevel === burstLevel && row.available);
            if (!option?.eligibleTargets.includes(id) || option.policy === 'none') return;
            if (targets.includes(id)) set({ targets: targets.filter(target => target !== id) });
            else if (option.count === 1) set({ targets: [id] });
            else if (option.count === null || targets.length < option.count) set({ targets: [...targets, id] });
        },
        pinDecision() {
            const { live, pin, pending } = current();
            if (pending || pin || !live?.input) return;
            const { actorId, turn } = live.input.choice;
            const origin = { group: globalThis.crypto.randomUUID?.() ?? String(Date.now()), actor: actorId, turn,
                start: live.snapshot.events.length + live.snapshot.preview.length };
            set({ pin: { input: live.input, base: live.snapshot, origin }, branches: [] });
            persist();
        },
        selectPinned() {
            const { pin, pending } = current();
            if (pending || !pin) return;
            return perform('고정 결정 열기', async token => {
                const owned = ids(current());
                updateLive({ input: pin.input, snapshot: pin.base });
                await release(owned, token);
            });
        },
        submit(asBranch = false) {
            return perform(asBranch ? '분기 실행' : '행동 제출', async token => {
                const { live, pin, branches, skill, burstLevel, targets } = current();
                const input = live?.input;
                if (!input || (asBranch && (pin?.input.id !== input.id || branches.length >= 4))) return;
                const option = input.choice.options.find(row => row.skillId === skill && row.burstLevel === burstLevel && row.available);
                if (!option || (option.count !== null && targets.length !== option.count) ||
                    !targets.every(id => option.eligibleTargets.includes(id))) return;
                const owned = ids(current());
                const data = await send({ op: 'submit', decisionId: input.id, skillId: skill, burstLevel, targets }, token);
                if (!data) return;
                if ('simulationId' in data && data.simulationId) owned.add(data.simulationId);
                const result = frame(data, live?.snapshot);
                const provenance = result.snapshot.provenance;
                if (provenance?.actions) {
                    result.snapshot.provenance = { ...provenance, actions: [...provenance.actions,
                        { actor: input.choice.actorId, turn: input.choice.turn, skill, burstLevel, targets }] };
                }
                if (asBranch && pin) {
                    const number = ++branchNumber;
                    set({ branches: [...branches, {
                        id: String(number), name: `분기 ${number}`, skill, burstLevel, targets, snapshot: result.snapshot, simulation: result.simulation, origin: pin.origin
                    }] });
                    persist();
                } else updateLive(result);
                await release(owned, token);
            });
        },
        continueBranch(id: string) {
            return perform('분기에서 계속', async token => {
                const branch = current().branches.find(item => item.id === id);
                if (!branch?.simulation) return;
                const owned = ids(current());
                updateLive({ simulation: branch.simulation, snapshot: branch.snapshot });
                await release(owned, token);
            });
        },
        renameBranch(id: string, name: string) {
            if (current().pending || !name.trim()) return;
            set({ branches: current().branches.map(branch => branch.id === id ? { ...branch, name: name.trim() } : branch) });
            persist();
        },
        removeBranch(id: string) {
            return perform('분기 해제', async token => {
                const owned = ids(current());
                set({ branches: current().branches.filter(branch => branch.id !== id) });
                persist();
                await release(owned, token);
            });
        },
        discardPin() {
            return perform('고정 해제', async token => {
                const owned = ids(current());
                set({ pin: null, branches: displayBranches(current().branches) });
                persist();
                await release(owned, token);
            });
        }
    });
}
