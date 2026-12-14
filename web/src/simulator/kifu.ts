import { z } from 'zod';
import { decisionSchema, documentListSchema, eventSchema, outcomeSchema, stateSchema, type Data, type Document, type Event, type Decision } from '../contracts/protocol';
import { libraryUseSchema } from '../content-library/library';
import { submittedSchema } from './model';

export const root = 'root';
const modeSchema = z.enum(['manual', 'auto']);
const settingsSchema = z.object({
    battle: modeSchema, teams: z.record(z.string(), modeSchema), actors: z.record(z.string(), modeSchema)
});
export type Settings = z.infer<typeof settingsSchema>;
export const defaultSettings: Settings = { battle: 'manual', teams: {}, actors: {} };
export const actionSchema = submittedSchema.extend({
    selectedBy: modeSchema, displayName: z.string().optional(), slot: z.int().min(1).max(3).optional()
});
export type RecordedAction = z.infer<typeof actionSchema>;
const frameSchema = z.object({
    kind: z.enum(['entry', 'action', 'settled', 'decision', 'victory', 'limit']),
    state: stateSchema, events: z.array(eventSchema), outcome: outcomeSchema.optional(), decision: decisionSchema.optional()
});
export type PlaybackFrame = z.infer<typeof frameSchema>;
const transitionSchema = z.object({ advances: z.int().min(0).max(251), frames: z.array(frameSchema), check: z.string() });
const nodeId = z.uuid();
const parentId = z.union([z.literal(root), nodeId]);
const nodeSchema = z.object({
    id: nodeId, parent: parentId, action: actionSchema, name: z.string(),
    frames: z.array(frameSchema), check: z.string(), termination: z.enum(['victory', 'limit']).optional()
});
export type KifuNode = z.infer<typeof nodeSchema>;
const cursorSchema = z.object({ parent: parentId, advances: z.int().min(0).max(251) });
export type Cursor = z.infer<typeof cursorSchema>;
export const kifuSchema = z.object({
    format: z.literal('battlelab-kifu'), version: z.literal(1), engine: z.string().optional(),
    documents: documentListSchema, seed: z.string().regex(/^\d+$/), library: libraryUseSchema.optional(),
    settings: settingsSchema, initial: z.array(frameSchema), initialCheck: z.string(),
    nodes: z.record(nodeId, nodeSchema), main: z.record(parentId, nodeId),
    transitions: z.record(parentId, transitionSchema), live: cursorSchema,
    termination: z.enum(['victory', 'limit', 'stopped', 'error']).optional()
}).superRefine((record, ctx) => {
    const issue = (message: string) => ctx.addIssue({ code: 'custom', message });
    if (Object.hasOwn(record.nodes, root)) issue('Invalid root node');
    function reachesRoot(id: string) {
        const seen = new Set<string>();
        while (id !== root) {
            if (seen.has(id) || !Object.hasOwn(record.nodes, id)) return false;
            seen.add(id);
            id = record.nodes[id].parent;
        }
        return true;
    }
    if (!reachesRoot(record.live.parent)) issue('Invalid execution position');
    for (const [id, node] of Object.entries(record.nodes)) {
        if (id !== node.id || !reachesRoot(id) || !Object.hasOwn(record.transitions, node.parent) ||
            !Object.hasOwn(record.main, node.parent)) issue('Invalid parent or transition');
    }
    for (const [parent, child] of Object.entries(record.main)) {
        if (!Object.hasOwn(record.nodes, child) || record.nodes[child].parent !== parent) issue('Invalid default path');
    }
});
export type Kifu = z.infer<typeof kifuSchema>;
export type Observation = { owner: string; index: number };
export type Choice = { skillId: string; burstLevel: number; targets: string[] };

export function observationsAt(record: Kifu, owner: string) {
    return [...(owner === root ? record.initial : record.nodes[owner]?.frames ?? []),
        ...(record.transitions[owner]?.frames ?? [])];
}

export function lastObservation(record: Kifu, owner: string): Observation {
    return { owner, index: observationsAt(record, owner).length - 1 };
}

export function adjacentObservation(record: Kifu, path: string, cursor: Observation, direction: -1 | 1): Observation | undefined {
    const owners = [root, ...lineFrom(record, path).map(node => node.id)];
    const index = cursor.index + direction;
    if (index >= 0 && index < observationsAt(record, cursor.owner).length) return { owner: cursor.owner, index };
    const owner = owners[owners.indexOf(cursor.owner) + direction];
    if (owner !== undefined && observationsAt(record, owner).length) {
        return direction === -1 ? lastObservation(record, owner) : { owner, index: 0 };
    }
}

export function observationComplete(record: Kifu, owner: string) {
    const frame = observationsAt(record, owner).at(-1);
    return Boolean(frame && (frame.kind === 'decision' && frame.decision ||
        frame.kind === 'victory' || frame.kind === 'limit' || frame.outcome && frame.outcome.kind !== 'ongoing'));
}

export function validChoice(decision: Decision, choice: Choice) {
    const option = decision.options.find(row => row.available && row.skillId === choice.skillId && row.burstLevel === choice.burstLevel);
    return Boolean(option && (option.count === null || option.count === choice.targets.length) &&
        new Set(choice.targets).size === choice.targets.length && choice.targets.every(target => option.eligibleTargets.includes(target)));
}
export function effectiveMode(settings: Settings, actor: string, team: string) {
    if (Object.hasOwn(settings.actors, actor)) return settings.actors[actor];
    if (Object.hasOwn(settings.teams, team)) return settings.teams[team];
    return settings.battle;
}
export const children = (record: Kifu, parent: string) => Object.values(record.nodes).filter(node => node.parent === parent);

export function pathTo(record: Kifu, id: string) {
    const path: KifuNode[] = [];
    while (id !== root) {
        const node = record.nodes[id];
        if (!node) throw new Error('기보에서 행동 경로를 찾지 못했습니다.');
        path.push(node);
        id = node.parent;
    }
    return path.reverse();
}

export function lineFrom(record: Kifu, id: string) {
    const path = pathTo(record, id);
    while (record.main[id]) {
        id = record.main[id];
        path.push(record.nodes[id]);
    }
    return path;
}

export function pathRecord(record: Kifu, id: string): Kifu {
    const path = lineFrom(record, id);
    const end = path.at(-1)?.id ?? root;
    const live = end === record.live.parent ? record.live
        : { parent: end, advances: record.transitions[end]?.advances ?? 0 };
    const tail = record.transitions[end]?.frames.at(-1)?.kind;
    const termination = live === record.live ? record.termination : tail === 'victory' || tail === 'limit' ? tail : record.nodes[end]?.termination;
    const parents = new Set([root, ...path.map(node => node.id)]);
    return { ...record, nodes: Object.fromEntries(path.map(node => [node.id, node])),
        main: Object.fromEntries(path.map(node => [node.parent, node.id])),
        transitions: Object.fromEntries(Object.entries(record.transitions).filter(([parent]) => parents.has(parent))), live, termination };
}

export function sameAction(left: RecordedAction, right: RecordedAction) {
    return left.actor === right.actor && left.skill === right.skill && left.burstLevel === right.burstLevel
        && left.targets.length === right.targets.length && left.targets.every((target, index) => target === right.targets[index]);
}

export function frames(data: Data, events: Event[], offset = 0): PlaybackFrame[] {
    if (!('state' in data)) throw new Error('전투 상태 응답이 필요합니다.');
    let from = 0;
    const result: PlaybackFrame[] = [];
    for (const point of data.observations ?? []) {
        const end = point.afterEvent - offset;
        if (end <= from || end > events.length) throw new Error('원자적 행동의 사건 위치가 일치하지 않습니다.');
        result.push({ kind: point.kind, state: point.state, events: events.slice(from, end) });
        from = end;
    }
    const kind = data.kind === 'prepared' ? 'entry' : data.kind === 'input_required' ? 'decision'
        : data.kind === 'simulation_ended' ? 'victory' : data.kind === 'turn_limit' ? 'limit' : 'settled';
    result.push({ kind, state: data.state, events: events.slice(from), outcome: 'outcome' in data ? data.outcome : undefined,
        decision: data.kind === 'input_required' ? data.decision : undefined });
    return result;
}

export async function fingerprint(points: PlaybackFrame[]) {
    // Keep v1 observation checks compatible with recordings made before choices were cached.
    const bytes = new TextEncoder().encode(JSON.stringify(points.map(point => ({ ...frameSchema.parse(point), decision: undefined }))));
    const digest = await crypto.subtle.digest('SHA-256', bytes);
    return Array.from(new Uint8Array(digest), byte => byte.toString(16).padStart(2, '0')).join('');
}

const key = 'battlelab.kifu.v1';
export function restoreKifu(storage?: Storage): { record: Kifu | null; warning: string } {
    try {
        const raw = storage?.getItem(key);
        return { record: raw ? kifuSchema.parse(JSON.parse(raw)) : null, warning: '' };
    } catch { return { record: null, warning: '이 탭에 저장된 기보를 읽지 못했습니다.' }; }
}

export function saveKifu(storage: Storage | undefined, record: Kifu | null) {
    try {
        if (!record) storage?.removeItem(key);
        else storage?.setItem(key, JSON.stringify(record));
        return '';
    } catch {
        if (!record) return '탭의 기보를 갱신하지 못했습니다.';
        try { storage?.setItem(key, JSON.stringify(compactRecord(record))); return ''; }
        catch { return '탭 저장 공간이 부족합니다. 기보를 JSON으로 내보내세요.'; }
    }
}

// An empty zero-advance transition is valid; it contains no observations.
export function missingObservationOwners(record: Kifu) {
    return [root, ...Object.keys(record.nodes)].filter(owner => {
        const points = owner === root ? record.initial : record.nodes[owner].frames;
        const transition = record.transitions[owner];
        const missingChoice = (point: PlaybackFrame) => point.kind === 'decision' && !point.decision;
        return !points.length || Boolean(transition?.advances && !transition.frames.length)
            || points.some(missingChoice) || transition?.frames.some(missingChoice);
    });
}

export function compactRecord(record: Kifu): Kifu {
    return { ...record, initial: [],
        nodes: Object.fromEntries(Object.entries(record.nodes).map(([id, node]) => [id, { ...node, frames: [] }])),
        transitions: Object.fromEntries(Object.entries(record.transitions).map(([id, row]) => [id, { ...row, frames: [] }])) };
}

// DSL tokens exclude comments. Only immediate children of the real scenario are edited.
export function planDocuments(documents: Document[], actions: RecordedAction[], seed?: string) {
    if (seed !== undefined && (!/^\d+$/.test(seed) || BigInt(seed) > 18446744073709551615n)) throw new Error('올바른 Seed를 입력하세요.');
    let found = false;
    const result = documents.map(doc => {
        const tokens = [...doc.source.matchAll(/;[^\r\n]*|[^\s();]+|[()]/g)].filter(match => !match[0].startsWith(';'));
        const spans: { start: number; end: number; text: string }[] = [];
        let depth = 0, scenario = false, child = 0;
        for (let index = 0; index < tokens.length; index++) {
            const { 0: token, index: start } = tokens[index];
            if (token === '(') {
                if (depth === 0 && tokens[index + 1]?.[0] === 'scenario') {
                    if (found) throw new Error('시나리오가 두 개 이상입니다.');
                    found = scenario = true;
                }
                if (scenario && depth === 1) child = index;
                depth++;
            } else if (token === ')') {
                depth--;
                if (scenario && depth === 1) {
                    const name = tokens[child + 1]?.[0];
                    if (name === 'act' || (name === 'seed' && seed !== undefined)) {
                        spans.push({ start: tokens[child].index, end: start + 1, text: name === 'seed' ? `(seed ${seed})` : '' });
                    }
                }
                if (scenario && depth === 0) {
                    const plan = actions.map(action => {
                        const args = [action.actor, action.skill, ...action.targets];
                        if (args.some(arg => !/^[^\s();]+$/u.test(arg))) throw new Error('행동 계획에 잘못된 식별자가 있습니다.');
                        const burst = action.burstLevel ? [`(burst ${action.burstLevel})`] : [];
                        return '  (act ' + [action.actor, action.skill, ...burst, ...action.targets].join(' ') + ')\n';
                    });
                    spans.push({ start, end: start, text: plan.length ? '\n' + plan.join('') : '' });
                    scenario = false;
                }
            }
        }
        let source = doc.source;
        for (const span of spans.reverse()) source = source.slice(0, span.start) + span.text + source.slice(span.end);
        return { ...doc, source };
    });
    if (!found) throw new Error('실행 문서에서 시나리오를 찾지 못했습니다.');
    return result;
}
