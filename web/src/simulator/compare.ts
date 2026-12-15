import type { Document, Event, Outcome, State } from '../contracts/protocol';
import { observationsAt, pathRecord, pathTo, root, type Kifu } from './kifu';
import type { Snapshot } from './model';

export type Checkpoint = { after: number; kind: string; state: State };
type Holder = { documents: Document[]; seed: string; events: Event[]; checkpoints: Checkpoint[]; outcome?: Outcome };
export type Run = Holder & ({ kind: 'batch'; snapshot: Snapshot } | { kind: 'kifu'; record: Kifu });
type Pair<T> = { left?: T; right?: T };
type Indexed<T> = { index: number; value: T };
type Delta = { field: string; left: unknown; right: unknown };

export function fromKifu(record: Kifu, path: string): Run | undefined {
    const selected = pathRecord(record, path);
    const owners = [root, ...pathTo(selected, selected.live.parent).map(node => node.id)];
    const sections = owners.map(owner => observationsAt(selected, owner));
    // Compact exports omit all observations until the existing kifu replay restores them.
    if (sections.some(section => !section.length)) return;
    const events: Event[] = [];
    const checkpoints: Checkpoint[] = [];
    const points = sections.flat();
    for (const frame of points) {
        events.push(...frame.events);
        checkpoints.push({ after: events.length, kind: frame.kind, state: frame.state });
    }
    return { kind: 'kifu', record: selected, documents: selected.documents, seed: selected.seed, events, checkpoints,
        outcome: points.at(-1)?.outcome };
}

export function fromBatch(snapshot: Snapshot, entry?: State): Run | undefined {
    if (snapshot.provenance?.mode !== 'batch' || snapshot.eventOffset || !snapshot.provenance.documents) return;
    return { kind: 'batch', documents: snapshot.provenance.documents, seed: snapshot.provenance.seed, snapshot,
        events: snapshot.events, outcome: snapshot.outcome, checkpoints: [
            ...(entry ? [{ after: -1, kind: 'entry', state: entry }] : []),
            { after: snapshot.events.length, kind: 'final', state: snapshot.state }
        ] };
}

function align<T>(left: T[], right: T[], key: (value: T) => string): { rows: Pair<T>[]; approximate: boolean } {
    const a = left.map(key), b = right.map(key);
    const width = b.length + 1, cells = (a.length + 1) * width;
    const approximate = cells > 300_000;
    const table = approximate ? undefined : new Uint32Array(cells);
    if (table) for (let i = a.length - 1; i >= 0; i--) {
        for (let j = b.length - 1; j >= 0; j--) {
            const at = i * width + j;
            table[at] = a[i] === b[j] ? 1 + table[at + width + 1] : Math.max(table[at + width], table[at + 1]);
        }
    }
    const rows: Pair<T>[] = [];
    let i = 0, j = 0;
    while (i < a.length || j < b.length) {
        if (i < a.length && j < b.length && a[i] === b[j]) rows.push({ left: left[i++], right: right[j++] });
        else if (i === a.length) rows.push({ right: right[j++] });
        else if (j === b.length) rows.push({ left: left[i++] });
        else if (table) {
            if (table[i * width + j + 1] > table[(i + 1) * width + j]) rows.push({ right: right[j++] });
            else rows.push({ left: left[i++] });
        } else {
            // Bound the memory and CPU for long recordings; don't pair unrelated events.
            const intoLeft = a.slice(i + 1, i + 33).indexOf(b[j]);
            const intoRight = b.slice(j + 1, j + 33).indexOf(a[i]);
            if (intoRight >= 0 && (intoLeft < 0 || intoRight < intoLeft)) rows.push({ right: right[j++] });
            else if (intoLeft >= 0) rows.push({ left: left[i++] });
            else { rows.push({ left: left[i++] }); rows.push({ right: right[j++] }); }
        }
    }
    return { rows, approximate };
}

function object(value: unknown): Record<string, unknown> {
    return value && typeof value === 'object' && !Array.isArray(value) ? value as Record<string, unknown> : {};
}

const traceLocalKeys = new Set(['actionId', 'parentAction', 'damageId', 'applicationId', 'instanceId', 'statusInstanceId', 'chainId']);
function stable(value: unknown, stripTraceIds = false): unknown {
    if (Array.isArray(value)) return value.map(item => stable(item, stripTraceIds));
    if (value === null || typeof value !== 'object') return value;
    const data = object(value);
    return Object.fromEntries(Object.keys(data).sort().filter(key => !stripTraceIds || !traceLocalKeys.has(key))
        .map(key => [key, stable(data[key], stripTraceIds)]));
}
const equal = (left: unknown, right: unknown) => JSON.stringify(stable(left)) === JSON.stringify(stable(right));

export function actionOf(event: Event) {
    const row = object(event.data.action ?? event.data);
    return typeof row.actorId === 'string' && typeof row.actionKind === 'string' && typeof row.skillId === 'string'
        && typeof row.burstLevel === 'number' && Array.isArray(row.targets) && row.targets.every(target => typeof target === 'string')
        ? { actor: row.actorId, kind: row.actionKind, skill: row.skillId, burstLevel: row.burstLevel, targets: row.targets as string[] } : undefined;
}
function actionKey(event: Event) {
    const action = actionOf(event);
    return JSON.stringify([action?.actor, action?.kind, action?.skill]);
}
function eventKey({ value }: Indexed<Event>) {
    const data = value.data, context = object(data.context), status = object(data.status), action = actionOf(value);
    return JSON.stringify([value.kind, action?.actor ?? data.actorId ?? context.actorId, action?.kind,
        action?.skill ?? data.skillId, data.unitId, data.team, data.targetId ?? context.targetId,
        data.sourceId ?? status.sourceId, data.statusId ?? status.id, data.triggerId, data.effect, data.formulaId,
        object(data.consequence).kind]);
}
function split(run: Holder) {
    const prelude: Indexed<Event>[] = [];
    const actions: { start: Indexed<Event>; events: Indexed<Event>[] }[] = [];
    for (const [index, value] of run.events.entries()) {
        const row = { index, value };
        if (value.kind === 'action_started') actions.push({ start: row, events: [row] });
        else (actions.at(-1)?.events ?? prelude).push(row);
    }
    return { prelude, actions };
}

type EventPair = Pair<Indexed<Event>> & { changed: boolean };
function pairEvents(pair: Pair<Indexed<Event>>): EventPair {
    return { ...pair, changed: !pair.left || !pair.right ||
        !equal(stable(pair.left.value, true), stable(pair.right.value, true)) };
}

export function compare(left: Holder, right: Holder) {
    const a = split(left), b = split(right);
    const actions = align(a.actions, b.actions, item => actionKey(item.start.value));
    const prelude = align(a.prelude, b.prelude, eventKey);
    let approximate = actions.approximate || prelude.approximate;
    const groups = [
        { kind: 'entry' as const, events: prelude.rows.map(pairEvents), action: undefined },
        ...actions.rows.map(({ left: before, right: after }) => {
            const events = align(before?.events ?? [], after?.events ?? [], eventKey);
            approximate ||= events.approximate;
            return { kind: 'action' as const, action: pairEvents({ left: before?.start, right: after?.start }), events: events.rows.map(pairEvents) };
        })
    ];
    const chronological = groups.flatMap(group => group.events);
    const firstAction = groups.findIndex(group => group.action?.changed);
    const firstOrder = Array.from({ length: Math.max(a.actions.length, b.actions.length) }, (_, i) => ({
        ordinal: i + 1, left: a.actions[i]?.start, right: b.actions[i]?.start
    })).find(row => !row.left || !row.right || actionKey(row.left.value) !== actionKey(row.right.value));
    const firstEvent = groups.findIndex(group => group.events.some(row => row.changed));
    // A state comparison is only meaningful at matching boundaries. For one-sided events,
    // retain the surrounding available observations without assigning an exact event state.
    const leftToRight = new Map(chronological.flatMap(row =>
        row.left && row.right ? [[row.left.index + 1, row.right.index + 1] as const] : []));
    const byBoundary = new Map(right.checkpoints.map(point => [point.kind + ':' + point.after, point]));
    const rightEntry = right.checkpoints.find(point => point.kind === 'entry');
    const stateDifference = (pair: Pair<Checkpoint>) => ({
        ...pair, differences: stateDeltas(pair.left?.state, pair.right?.state)
    });
    const initial = stateDifference({ left: left.checkpoints.find(point => point.kind === 'entry'), right: rightEntry });
    const final = stateDifference({ left: left.checkpoints.at(-1), right: right.checkpoints.at(-1) });
    let firstState: ReturnType<typeof stateDifference> | undefined;
    for (const point of left.checkpoints) {
        if (point.kind === 'entry') continue;
        const other = byBoundary.get(point.kind + ':' + leftToRight.get(point.after));
        if (!other) continue;
        const delta = stateDifference({ left: point, right: other });
        if (delta.differences.length) { firstState = delta; break; }
    }
    const coverage = [left, right].map(run => run.events.filter(event => event.kind === 'unquantified_attack_hit').length);
    return { groups, firstAction, firstOrder, firstEvent, initial, firstState, final, coverage, approximate,
        inputs: inputDeltas(left, right), outcomes: { left: left.outcome, right: right.outcome } };
}

function inputDeltas(left: Holder, right: Holder): Delta[] {
    const a = new Map(left.documents.map(doc => [doc.file, doc.source]));
    const b = new Map(right.documents.map(doc => [doc.file, doc.source]));
    const diffs: Delta[] = [];
    if (left.seed !== right.seed) diffs.push({ field: 'Seed', left: left.seed, right: right.seed });
    for (const file of new Set([...a.keys(), ...b.keys()])) {
        const x = a.get(file), y = b.get(file);
        if (x === y) continue;
        if (x === undefined || y === undefined) {
            diffs.push({ field: file, left: x === undefined ? '없음' : '문서 있음', right: y === undefined ? '없음' : '문서 있음' });
            continue;
        }
        const xs = x.split(/\r?\n/), ys = y.split(/\r?\n/);
        const first = Array.from({ length: Math.max(xs.length, ys.length) }, (_, i) => i).find(i => xs[i] !== ys[i]);
        if (first === undefined) diffs.push({ field: file, left: '줄바꿈 변경 전', right: '줄바꿈 변경 후' });
        else diffs.push({ field: file + ':' + (first + 1), left: xs[first]?.trim().slice(0, 240), right: ys[first]?.trim().slice(0, 240) });
    }
    return diffs;
}

export function stateDeltas(left?: State, right?: State): Delta[] {
    if (!left || !right) return [];
    const differences: Delta[] = [];
    const row = (field: string, a: unknown, b: unknown) => {
        if (!equal(a, b)) differences.push({ field, left: a, right: b });
    };
    row('전투 시각', left.time, right.time);
    row('소비 턴', left.turnsConsumed, right.turnsConsumed);
    row('턴 한도', left.turnLimit, right.turnLimit);
    row('팀 CP', left.teamChainPoints, right.teamChainPoints);
    row('추가 턴 예약', left.extraTurn, right.extraTurn);
    const a = new Map(left.units.map(unit => [unit.id, unit]));
    const b = new Map(right.units.map(unit => [unit.id, unit]));
    for (const id of new Set([...a.keys(), ...b.keys()])) {
        const x = a.get(id), y = b.get(id);
        if (!x || !y) { row(id + ' 참가자', x?.definitionId, y?.definitionId); continue; }
        row(id + ' 정의', x.definitionId, y.definitionId);
        row(id + ' 팀', x.team, y.team);
        row(id + ' 속성', x.element, y.element);
        row(id + ' HP', x.hp, y.hp);
        row(id + ' 최대 HP', x.maxHp, y.maxHp);
        row(id + ' 사망', x.isDead, y.isDead);
        row(id + ' 사망 횟수', x.deathCount, y.deathCount);
        row(id + ' 부활 제한', x.revivalProhibited, y.revivalProhibited);
        row(id + ' 행동게이지', x.gauge, y.gauge);
        row(id + ' AP', x.actionPoints, y.actionPoints);
        row(id + ' WG', x.weaknessGauge, y.weaknessGauge);
        for (const field of new Set([...Object.keys(x.cooldowns), ...Object.keys(y.cooldowns)]))
            row(id + ' 쿨타임 ' + field, x.cooldowns[field], y.cooldowns[field]);
        for (const kind of ['baseStats', 'effectiveStats'] as const) {
            const xs = x[kind], ys = y[kind];
            for (const field of new Set([...Object.keys(xs), ...Object.keys(ys)]))
                row(id + (kind === 'baseStats' ? ' 기본 ' : ' 유효 ') + field, xs[field], ys[field]);
        }
        const status = (unit: typeof x) => unit.statuses.map(({ instanceId: _, ...entry }) => stable(entry))
            .sort((l, r) => JSON.stringify(l).localeCompare(JSON.stringify(r)));
        row(id + ' 상태·스택·지속', status(x), status(y));
    }
    return differences;
}

export function near(run: Run, index: number | undefined) {
    if (index === undefined) return {};
    // after counts events, whereas index is zero-based.
    return { before: [...run.checkpoints].reverse().find(point => point.after <= index),
        after: run.checkpoints.find(point => point.after > index) };
}
