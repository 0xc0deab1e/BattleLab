import './style.css';
import { BattleLabClient } from './wasm/client';
import type { Decision, Document, Request, State } from './contracts/protocol';

function byId<T extends HTMLElement>(id: string): T {
    return document.getElementById(id) as T;
}
const client = new BattleLabClient();
const fixture = byId<HTMLSelectElement>('fixture');
const documentField = byId<HTMLSelectElement>('document');
const source = byId<HTMLTextAreaElement>('source');
const status = byId('status');
const skill = byId<HTMLSelectElement>('skill');
const targets = byId<HTMLSelectElement>('targets');
const held = new Set<string>();
let documents: Document[] = [];
let simulationId: string | undefined;
let current: { id: string; choice: Decision } | undefined;
let branches: string[] = [];

function refresh() {
    const states = { uninitialized: '대기 중', loading: 'WASM 초기화 중', ready: '실행 가능', failed: 'Worker 오류', terminated: 'Worker 종료' };
    status.textContent = states[client.status];
    byId<HTMLButtonElement>('advance').disabled = !simulationId;
    byId<HTMLButtonElement>('release').disabled = !held.size;
    byId<HTMLButtonElement>('submit').disabled = !current;
    skill.disabled = !current;
    targets.disabled = !current;
    byId('actor').textContent = current ? '현재 행동자 ' + current.choice.actorId : '';
    byId('branches').textContent = branches.join(' / ');
}

function clearHandles() {
    held.clear();
    simulationId = undefined;
    current = undefined;
    branches = [];
    skill.replaceChildren();
    targets.replaceChildren();
}

function fillTargets() {
    const option = current?.choice.options.find(row => row.skillId === skill.value);
    targets.replaceChildren();
    if (!option) return;
    for (const id of option.eligibleTargets) targets.add(new Option(id, id));
}

function selectDecision(id: string, choice: Decision) {
    current = { id, choice };
    branches = [];
    skill.replaceChildren(...choice.options.map(row => new Option(row.skillId, row.skillId)));
    fillTargets();
}

function displayError(error: unknown) {
    byId('output').textContent = error instanceof Error ? error.message : String(error);
    if (client.status === 'failed') clearHandles();
}

async function send(request: Request) {
    try {
        const promise = client.request(request);
        refresh();
        const reply = await promise;
        const response = reply.response;
        byId('timings').textContent =
            '초기화 ' + reply.workerInitMs.toFixed(1) + ' ms · 왕복 ' + reply.roundTripMs.toFixed(1) +
            ' ms · Interop ' + reply.interopMs.toFixed(1) + ' ms · 응답 ' + reply.bytes + ' B';
        if (!response.ok) {
            byId('output').textContent = JSON.stringify(response.error, null, 2);
            return;
        }
        const data = response.data;
        if ('simulationId' in data && data.simulationId) {
            simulationId = data.simulationId;
            held.add(data.simulationId);
        }
        if ('decisionId' in data) {
            held.add(data.decisionId);
            selectDecision(data.decisionId, data.decision);
        } else if (request.op === 'prepare' || request.op === 'advance') {
            current = undefined;
            branches = [];
        }
        if (request.op === 'submit' && 'state' in data) {
            const snapshot = (state: State) => state.units.map(unit => unit.id + '=' + unit.hp).join(', ');
            const actor = data.state.units.find(unit => unit.id === current?.choice.actorId);
            const cooldowns = Object.entries(actor?.cooldowns ?? {}).map(([id, turns]) => id + '=' + turns).join(', ');
            const choice = request.skillId + '(' + request.targets.join(',') + ')';
            branches = [...branches.slice(-1), choice + ' → HP ' + snapshot(data.state) + ' · 쿨타임 ' + (cooldowns || '없음')];
        }
        byId('output').textContent = JSON.stringify(data, null, 2);
    } catch (error) {
        displayError(error);
    } finally {
        refresh();
    }
}

for (const op of ['validate', 'batch', 'prepare'] as const) byId(op).onclick = () => void send({ op, documents });
byId('initialize').onclick = () => {
    const initializing = client.initialize();
    refresh();
    void initializing.then(reply => {
        byId('timings').textContent = 'Worker 준비 ' + reply.roundTripMs.toFixed(1) + ' ms';
    }).catch(displayError).finally(refresh);
};
byId('advance').onclick = () => { if (simulationId) void send({ op: 'advance', simulationId }); };
skill.onchange = fillTargets;
byId('submit').onclick = () => {
    if (current) void send({ op: 'submit', decisionId: current.id, skillId: skill.value,
        targets: Array.from(targets.selectedOptions, option => option.value) });
};
byId('release').onclick = async () => {
    try {
        for (const id of held) {
            const { response } = await client.request({ op: 'release', id });
            if (!response.ok && response.error.code !== 'unknown_handle') throw new Error(response.error.message);
            held.delete(id);
        }
        clearHandles();
        byId('output').textContent = '실행 값을 해제했습니다.';
    } catch (error) { displayError(error); }
    refresh();
};
byId('terminate').onclick = () => {
    client.terminate();
    clearHandles();
    refresh();
};

source.oninput = () => {
    const row = documents[documentField.selectedIndex];
    if (row) row.source = source.value;
};
documentField.onchange = () => { source.value = documents[documentField.selectedIndex]?.source ?? ''; };
async function loadFixtures() {
    const response = await fetch(import.meta.env.BASE_URL + 'fixtures.json');
    if (!response.ok) throw new Error('예제 목록을 불러올 수 없습니다.');
    const cases = await response.json() as Record<string, Document[]>;
    fixture.replaceChildren(...Object.keys(cases).map(name => new Option(name, name)));
    fixture.onchange = () => {
        documents = cases[fixture.value].map(row => ({ ...row }));
        documentField.replaceChildren(...documents.map(row => new Option(row.file, row.file)));
        source.value = documents[0]?.source ?? '';
    };
    fixture.dispatchEvent(new Event('change'));
}
void loadFixtures().catch(displayError);
refresh();
