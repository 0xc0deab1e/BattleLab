import { z } from 'zod';
import type { Event, State } from '../contracts/protocol';
import { actionOf, type Run } from '../simulator/compare';

const symbol = z.string().trim().min(1).max(100);
const numeric = z.number().finite().nonnegative().max(1e12);
export const measures = ['hp', 'gauge', 'ap', 'cp', 'wg', 'damage', 'status', 'statusTurns', 'statusApplied', 'statusRemoved', 'speed', 'maxHp', 'attack', 'defense'] as const;
export const phases = ['before', 'after', 'action'] as const;
const measure = z.enum(measures);
const phase = z.enum(phases);
export const isStatusMeasure = (metric: Measure) => ['status', 'statusTurns', 'statusApplied', 'statusRemoved'].includes(metric);
export const isActionMeasure = (metric: Measure) => ['damage', 'statusApplied', 'statusRemoved'].includes(metric);
const value = z.object({ kind: z.enum(['exact', 'rounded', 'estimate', 'unknown']), value: numeric.optional(), tolerance: numeric.optional() })
    .refine(v => v.kind === 'unknown' ? v.value === undefined && v.tolerance === undefined
        : v.value !== undefined && (v.kind === 'rounded' ? (v.tolerance ?? 0) > 0 : v.tolerance === undefined));
export const factSchema = z.object({
    slot: z.int().positive().max(256), phase, metric: measure, status: symbol.optional(), reading: value
}).refine(f => (isStatusMeasure(f.metric) === Boolean(f.status))
    && (isActionMeasure(f.metric) === (f.phase === 'action'))
    && (!['status', 'statusApplied', 'statusRemoved'].includes(f.metric) || f.reading.value === undefined || [0, 1].includes(f.reading.value)));
const observationRow = z.object({
    actor: z.int().positive().max(256).optional(), skill: symbol.optional(), target: z.int().positive().max(256).optional(),
    facts: z.array(factSchema).max(48)
});
const readingSchema = z.object({ slot: z.int().positive().max(256), phase, metric: measure, status: symbol.optional(), value: numeric });
// Keep the recorded engine identity as-is (four module IDs separated by dots).
const projection = z.object({
    engine: z.string().optional(), runKind: z.enum(['batch', 'kifu']).optional(),
    seed: z.string().regex(/^\d{1,30}$/), slotCount: z.int().positive().max(256),
    actions: z.array(z.object({ actor: z.int().positive().max(256), skill: symbol, selected: z.boolean(),
        targets: z.array(z.int().positive().max(256)).max(256), values: z.array(readingSchema) })).max(1000),
    entry: z.array(readingSchema)
});
export const observationSchema = z.object({
    version: z.literal(1), source: z.enum(['screen', 'recording', 'synthetic', 'other']), gameVersion: z.string().max(80),
    content: z.string().max(100), mode: z.enum(['pvp', 'pve', 'other', 'unspecified']), notes: z.string().max(1000),
    scope: z.enum(['partial', 'selected_prefix']), roster: z.array(z.object({ slot: z.int().positive().max(256), character: z.string().max(100), side: z.enum(['ally', 'enemy', 'other']).optional() })).max(256),
    initial: z.array(factSchema.refine(fact => fact.phase === 'before')).max(48), rows: z.array(observationRow).max(200), model: projection.optional()
});
export type Observation = z.infer<typeof observationSchema>;
export type Fact = z.infer<typeof factSchema>;
export type Measure = typeof measures[number];
type Projection = z.infer<typeof projection>;
type ModelFact = z.infer<typeof readingSchema>;
type Action = Projection['actions'][number];
export type Verdict = 'match' | 'mismatch' | 'unknown' | 'unmapped';

export function newObservation(): Observation {
    return { version: 1, source: 'screen', gameVersion: '', content: '', mode: 'unspecified',
        notes: '', scope: 'partial', roster: [], initial: [], rows: [] };
}

const numberOf = (v?: { numerator: string; denominator: string }) => v && Number(v.numerator) / Number(v.denominator);

export function projectRun(run: Run): { model: Projection; slots: State['units']; skills: string[] } {
    const slots = run.checkpoints.at(-1)?.state.units ?? [];
    if (!slots.length || slots.length > 256) throw new Error('경로의 참가자 스냅샷이 없거나 허용 인원을 초과합니다.');
    if (run.events.reduce((n, event) => n + Number(event.kind === 'action_started'), 0) > 1000)
        throw new Error('최대 1,000개 행동까지 비교할 수 있습니다. 짧은 기보 분기를 선택하세요.');
    const slot = (id: unknown) => slots.findIndex(unit => unit.id === id) + 1;
    // HP-based state can be optimistic after even one unquantified hit. Do not
    // use a later replay-state number as a known value on that target.
    const unresolvedAfter = new Map<number, number>();
    for (const [index, event] of run.events.entries()) if (event.kind === 'unquantified_attack_hit') {
        const target = slot(event.data.targetId);
        for (const affected of target ? [target] : slots.map((_, i) => i + 1)) {
            if (!unresolvedAfter.has(affected)) unresolvedAfter.set(affected, index + 1);
        }
    }
    const facts = (state: State, phase: Fact['phase'], afterEvent: number): ModelFact[] => state.units.flatMap(unit => {
        const i = slot(unit.id);
        if (!i) return [];
        const result: ModelFact[] = [];
        const add = (metric: Measure, value?: number, status?: string) => {
            if (value !== undefined && numeric.safeParse(value).success) result.push({ slot: i, phase, metric, value, status });
        };
        if ((unresolvedAfter.get(i) ?? Infinity) > afterEvent) add('hp', unit.hp);
        add('maxHp', unit.maxHp); add('gauge', numberOf(unit.gauge)); add('ap', unit.actionPoints);
        add('cp', state.teamChainPoints?.[unit.team]); add('wg', unit.weaknessGauge?.current);
        add('speed', numberOf(unit.effectiveStats.speed)); add('attack', numberOf(unit.effectiveStats.attack));
        add('defense', numberOf(unit.effectiveStats.defense));
        for (const status of new Set(unit.statuses.map(item => item.id))) {
            const instances = unit.statuses.filter(item => item.id === status);
            add('status', 1, status);
            if (instances.length === 1) add('statusTurns', instances[0].remainingTurns ?? undefined, status);
        }
        return result;
    });
    const checkpoints = new Map<string, State>();
    for (const point of run.checkpoints) checkpoints.set(point.kind + ':' + point.after, point.state);
    const entryPoint = run.checkpoints.find(point => point.kind === 'entry');
    const actions: Action[] = [];
    const actionKey = (value: unknown) => {
        const id = value as { turn?: unknown; ordinal?: unknown } | undefined;
        return typeof id?.turn === 'string' && typeof id.ordinal === 'number' ? id.turn + ':' + id.ordinal : undefined;
    };
    const stack: { action: Action; damage: Map<number, number | null>; trace?: string }[] = [];
    const settled = (event: Event) => {
        const active = stack.at(-1);
        if (!active) return;
        const ctx = event.data.context as { actorId?: unknown; targetId?: unknown; actionId?: unknown; transfer?: unknown } | undefined;
        const unknown = event.kind === 'unquantified_attack_hit';
        const from = slot(unknown ? event.data.sourceId : ctx?.actorId);
        const target = slot(unknown ? event.data.targetId : ctx?.targetId);
        const origin = actionKey(unknown ? event.data.actionId : ctx?.actionId);
        if (from !== active.action.actor || !target || !origin || active.trace !== origin) return;
        if (!ctx?.transfer && !active.action.targets.includes(target)) active.action.targets.push(target);
        const hit = event.data.hpLost;
        const prior = active.damage.get(target);
        if (unknown || prior === null || typeof hit !== 'number' || !numeric.safeParse(hit).success) active.damage.set(target, null);
        else active.damage.set(target, (prior ?? 0) + hit);
    };
    for (const [index, event] of run.events.entries()) {
        if (event.kind === 'action_started') {
            const action = actionOf(event);
            if (!action || !slot(action.actor)) continue;
            const before = checkpoints.get('decision:' + index);
            const row: Action = { actor: slot(action.actor), skill: action.skill, selected: action.kind === 'Selected',
                targets: action.targets.map(slot).filter(Boolean), values: before ? facts(before, 'before', index) : [] };
            actions.push(row);
            stack.push({ action: row, damage: new Map() });
        } else if (event.kind === 'skill_used') {
            const active = stack.at(-1), action = actionOf(event);
            if (active && action && active.action.actor === slot(action.actor) && active.action.skill === action.skill)
                active.trace = actionKey(event.data.actionId);
        } else if (event.kind === 'damage_resolved' || event.kind === 'unquantified_attack_hit') settled(event);
        else if (event.kind === 'status_applied' || event.kind === 'status_removed') {
            const active = stack.at(-1), target = slot(event.data.targetId), status = event.data.statusId;
            if (active && target && typeof status === 'string') active.action.values.push({ slot: target, phase: 'action',
                metric: event.kind === 'status_applied' ? 'statusApplied' : 'statusRemoved', status, value: 1 });
        } else if (event.kind === 'action_finished' || event.kind === 'action_cancelled') {
            const action = actionOf(event);
            const top = stack.at(-1);
            if (!top || !action || top.action.actor !== slot(action.actor) || top.action.skill !== action.skill) continue;
            stack.pop();
            const after = checkpoints.get('action:' + (index + 1));
            if (event.kind !== 'action_finished') {
                // A cancelled action is not an observed skill resolution.
                actions.splice(actions.indexOf(top.action), 1); continue;
            }
            if (after) top.action.values.push(...facts(after, 'after', index + 1));
            for (const [target, damage] of top.damage) if (damage !== null) {
                top.action.values.push({ slot: target, phase: 'action', metric: 'damage', value: damage });
            }
        }
    }
    for (const dangling of stack) actions.splice(actions.indexOf(dangling.action), 1);
    const engine = run.kind === 'kifu' ? run.record.engine : run.snapshot.provenance?.engine;
    const model = projection.parse({ engine, runKind: run.kind, seed: run.seed, slotCount: slots.length, actions,
        entry: entryPoint ? facts(entryPoint.state, 'before', entryPoint.after) : [] });
    return { model, slots, skills: [...new Set(actions.map(action => action.skill))] };
}

const check = (fact: Fact, facts: ModelFact[] | undefined, paired = true, slotCount = 0) => {
    const match = facts?.find(model => model.slot === fact.slot && model.metric === fact.metric
        && model.phase === fact.phase && model.status === fact.status);
    // Missing status is known only if this unit's state actually exists at this boundary.
    const statusAbsent = fact.metric === 'status' && facts?.some(model => model.slot === fact.slot
        && model.phase === fact.phase && model.metric === 'maxHp');
    const noTransition = (fact.metric === 'statusApplied' || fact.metric === 'statusRemoved') && facts !== undefined && fact.slot <= slotCount;
    const modelValue = match?.value ?? (statusAbsent || noTransition ? 0 : undefined);
    const { value: observed, tolerance, kind } = fact.reading;
    const verdict: Verdict = !paired ? 'unmapped' : observed === undefined || modelValue === undefined || kind === 'estimate'
        ? 'unknown' : kind === 'rounded' ? (Math.abs(observed - modelValue) <= tolerance! + 1e-9 ? 'unknown' : 'mismatch')
        : Math.abs(observed - modelValue) <= 1e-9 ? 'match' : 'mismatch';
    return { fact, modelValue, verdict };
};

export function compareObservation(input: Observation) {
    const model = input.model;
    const initial = input.initial.map(fact => check(fact, model?.entry));
    const selected = model?.actions.filter(action => action.selected) ?? [];
    const pool = input.scope === 'selected_prefix' ? selected : model?.actions ?? [];
    const actorSkill = (row: Observation['rows'][number], candidate: Action) => row.actor === candidate.actor && row.skill === candidate.skill;
    const identity = (row: Observation['rows'][number], candidate: Action) => actorSkill(row, candidate)
        && (row.target === undefined || candidate.targets.includes(row.target));
    let previous = -1;
    const rows = input.rows.map((row, i) => {
        const known = row.actor !== undefined && row.skill !== undefined;
        const candidates = known ? pool.flatMap((item, idx) => identity(row, item) ? [idx] : []) : [];
        let matched: Action | undefined;
        let verdict: Verdict = !model ? 'unmapped' : 'unknown';
        let modelIndex: number | undefined;
        if (model && known && input.scope === 'selected_prefix' && pool[i]) {
            modelIndex = i; matched = pool[i];
            verdict = identity(row, matched) ? 'match'
                : actorSkill(row, matched) && matched.targets.length === 0 ? 'unknown' : 'mismatch';
        } else if (model && known && input.scope === 'partial' && candidates.length === 1) {
            modelIndex = candidates[0]; matched = pool[modelIndex];
            verdict = modelIndex <= previous ? 'mismatch' : 'match';
            previous = Math.max(previous, modelIndex);
        } else if (model && known && candidates.length === 0 &&
            !pool.some(item => actorSkill(row, item) && item.targets.length === 0)) verdict = 'unmapped';
        return { verdict, row, matched, modelIndex, comparisons: row.facts.map(fact => check(fact,
            verdict === 'match' ? matched?.values : undefined, verdict === 'match', model?.slotCount)) };
    });
    const first = initial.some(row => row.verdict === 'mismatch') ? 0
        : rows.findIndex(row => row.verdict === 'mismatch' || row.comparisons.some(item => item.verdict === 'mismatch')) + 1 || undefined;
    return { initial, rows, first };
}

export const sharedObservationFormat = 'battlelab-manual-observation';
export function exportObservation(input: Observation) {
    const data = observationSchema.parse(input);
    const aliases = new Map<string, string>();
    const alias = (id?: string) => {
        if (id === undefined) return undefined;
        if (!aliases.has(id)) aliases.set(id, 'ref-' + (aliases.size + 1));
        return aliases.get(id)!;
    };
    const fact = <T extends Fact | ModelFact>(row: T) => ({ ...row, status: alias(row.status) });
    return { format: sharedObservationFormat, observation: { ...data, notes: '', content: '', gameVersion:
        /^(?:GV\s*)?\d+(?:\.\d+){1,3}$/i.test(data.gameVersion) ? data.gameVersion : '',
        roster: data.roster.map(row => ({ ...row, character: '' })), initial: data.initial.map(fact),
        rows: data.rows.map(row => ({ ...row, skill: alias(row.skill), facts: row.facts.map(fact) })),
        model: data.model && { ...data.model, engine: /^[a-f0-9]{7,64}$/i.test(data.model.engine ?? '') ? data.model.engine : undefined,
            entry: data.model.entry.map(fact),
            actions: data.model.actions.map(action => ({ ...action, skill: alias(action.skill)!, values: action.values.map(fact) })) }
    } };
}
