import type { Event, Rational } from '../contracts/protocol';
import { actionOf } from './compare';
import { lineFrom, observationsAt, root, type Kifu, type Observation, type PlaybackFrame } from './kifu';

export type Metric = 'dealt' | 'healed' | 'received';
type Totals = Record<Metric, Record<string, number>>;
type Unknown = Record<'dealt' | 'received', Record<string, number>>;
type Point = {
    observation: Observation;
    kind: PlaybackFrame['kind'];
    time: Rational;
    sameTimeOrder: number;
    action?: ReturnType<typeof actionOf>;
    totals: Totals;
    unknown: Unknown;
    unquantified: number;
    unattributedHeal: number;
    unmappedDamage: number;
};
const empty = () => Object.create(null) as Record<string, number>;
const rationalCompare = (a: Rational, b: Rational) =>
    BigInt(a.numerator) * BigInt(b.denominator) - BigInt(b.numerator) * BigInt(a.denominator);
const add = (bag: Record<string, number>, id: string, value: number) => { bag[id] = (bag[id] ?? 0) + value; };
const actorId = (value: unknown) => typeof value === 'string' ? value : undefined;
const hp = (value: unknown) => typeof value === 'number' && Number.isSafeInteger(value) && value >= 0 ? value : undefined;
const equalAction = (a: ReturnType<typeof actionOf>, b: ReturnType<typeof actionOf>) => Boolean(a && b &&
    a.actor === b.actor && a.kind === b.kind && a.skill === b.skill && a.burstLevel === b.burstLevel &&
    a.targets.length === b.targets.length && a.targets.every((target, i) => target === b.targets[i]));

function accumulator() {
    const totals: Totals = { dealt: empty(), healed: empty(), received: empty() };
    const unknown: Unknown = { dealt: empty(), received: empty() };
    let unquantified = 0, unattributedHeal = 0, unmappedDamage = 0;
    let action: ReturnType<typeof actionOf>;
    let healingSource: string | undefined;

    function read(event: Event) {
        switch (event.kind) {
            case 'action_started':
                action = actionOf(event);
                healingSource = undefined;
                break;
            case 'skill_used':
                // Battle.executeAction runs skill effects with the actual skill user as owner, even on invoked skills.
                // Match the active execution scope, not the actor who acquired the turn or a previous SkillUsed.
                healingSource = equalAction(action, actionOf(event)) ? action?.actor : undefined;
                break;
            case 'action_finished': case 'action_cancelled': case 'effect_activated':
            case 'turn_acquired': case 'turn_started': case 'turn_ended': case 'entered_battle':
                action = undefined;
                healingSource = undefined;
                break;
            case 'healed': {
                const before = hp(event.data.before), after = hp(event.data.after);
                if (before === undefined || after === undefined || after <= before) break;
                if (healingSource === undefined) unattributedHeal += after - before;
                else add(totals.healed, healingSource, after - before);
                break;
            }
            case 'damage_resolved': {
                const ctx = event.data.context as { actorId?: unknown; targetId?: unknown } | undefined | null;
                const from = actorId(ctx?.actorId), to = actorId(ctx?.targetId), value = hp(event.data.hpLost);
                if (value === undefined || from === undefined || to === undefined) unmappedDamage++;
                if (value === undefined) {
                    if (from !== undefined) add(unknown.dealt, from, 1);
                    if (to !== undefined) add(unknown.received, to, 1);
                } else {
                    if (from !== undefined) add(totals.dealt, from, value);
                    if (to !== undefined) add(totals.received, to, value);
                }
                break;
            }
            case 'unquantified_attack_hit': {
                unquantified++;
                const from = actorId(event.data.sourceId), to = actorId(event.data.targetId);
                if (from !== undefined) add(unknown.dealt, from, 1);
                if (to !== undefined) add(unknown.received, to, 1);
                break;
            }
        }
    }
    const copy = (bag: Record<string, number>) => Object.assign(empty(), bag);
    return { read, snapshot: () => ({
        totals: { dealt: copy(totals.dealt), healed: copy(totals.healed), received: copy(totals.received) },
        unknown: { dealt: copy(unknown.dealt), received: copy(unknown.received) },
        unquantified, unattributedHeal, unmappedDamage
    }) };
}
export type ContributionTotals = ReturnType<ReturnType<typeof accumulator>['snapshot']>;
export function summarizeContributions(events: readonly Event[]) {
    const aggregate = accumulator();
    events.forEach(aggregate.read);
    return aggregate.snapshot();
}

export function contributionPath(record: Kifu, path: string) {
    const aggregate = accumulator();
    const points: Point[] = [];
    for (const owner of [root, ...lineFrom(record, path).map(node => node.id)]) {
        const frames = observationsAt(record, owner);
        // Never interpret a compact or partially hydrated gap as zero or mix its descendants into the totals.
        if (!frames.length) return { points, gap: true };
        frames.forEach((frame, index) => {
            frame.events.forEach(aggregate.read);
            const prior = points.at(-1);
            const last = frame.events.at(-1);
            points.push({ ...aggregate.snapshot(), observation: { owner, index }, kind: frame.kind, time: frame.state.time,
                sameTimeOrder: prior && rationalCompare(prior.time, frame.state.time) === 0n ? prior.sameTimeOrder + 1 : 1,
                action: frame.kind === 'action' && last?.kind === 'action_finished' ? actionOf(last) : undefined });
        });
    }
    return { points, gap: false };
}

export function timeFraction(time: Rational, end: Rational): number {
    if (end.numerator === '0') return 0;
    // Scale while still at BigInt precision; direct conversion could overflow a valid large rational.
    const numerator = BigInt(time.numerator) * BigInt(end.denominator);
    const denominator = BigInt(time.denominator) * BigInt(end.numerator);
    return Number(numerator * 1_000_000n / denominator) / 1_000_000;
}
