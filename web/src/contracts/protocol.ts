import { z } from 'zod';

const decimal = z.string().regex(/^-?\d+$/);
const natural = z.string().regex(/^\d+$/);
export const rationalSchema = z.object({ numerator: decimal, denominator: z.string().regex(/^[1-9]\d*$/) });
export const documentSchema = z.object({ file: z.string().min(1), source: z.string() });
const handle = z.string().min(1);
const integers = z.record(z.string(), z.int());
const stats = z.record(z.string(), rationalSchema);
export const stateSchema = z.object({
    units: z.array(z.object({
        id: z.string(), definitionId: z.string(), team: z.string(), hp: z.int(), maxHp: z.int().positive(),
        isDead: z.boolean(), gauge: rationalSchema, turnsConsumed: natural, baseStats: stats, effectiveStats: stats,
        element: z.string(), cooldowns: integers,
        statuses: z.array(z.object({
            id: z.string(), instanceId: natural, sourceId: z.string(), holderId: z.string(),
            value: rationalSchema, stacks: z.int(), remainingTurns: z.int().nullable(), activeModifierIndices: z.array(z.int())
        }))
    })),
    turnsConsumed: natural, time: rationalSchema, nextStatusId: natural, drawCount: natural,
    extraTurn: z.string().nullable(), seed: natural, turnLimit: z.int()
});
export const eventSchema = z.object({ kind: z.string().min(1), data: z.record(z.string(), z.unknown()) });
export const outcomeSchema = z.discriminatedUnion('kind', [
    z.object({ kind: z.literal('victory'), team: z.string() }),
    z.object({ kind: z.enum(['ongoing', 'draw']) })
]);
const decision = z.object({
    actorId: z.string(), turnSource: z.string(), turn: natural,
    options: z.array(z.object({
        skillId: z.string(), policy: z.enum(['none', 'unrestricted', 'select']),
        count: z.int().nonnegative().nullable(), eligibleTargets: z.array(z.string())
    }).refine(option => option.policy === 'unrestricted' ? option.count === null :
        option.policy === 'none' ? option.count === 0 : option.count !== null))
});
const dataSchema = z.discriminatedUnion('kind', [
    z.object({ kind: z.enum(['ready', 'released']) }),
    z.object({ kind: z.literal('validated'), seed: natural, turnLimit: z.int(), unitCount: z.int() }),
    z.object({ kind: z.enum(['decision', 'input_required']), decisionId: handle, state: stateSchema,
        decision, events: z.array(eventSchema).optional(), decisionEvents: z.array(eventSchema) }),
    z.object({ kind: z.enum(['prepared', 'turn_advanced', 'simulation']), simulationId: handle, state: stateSchema,
        outcome: outcomeSchema, events: z.array(eventSchema).optional() }),
    z.object({ kind: z.enum(['simulation_ended', 'turn_limit']), simulationId: handle.optional(), state: stateSchema,
        outcome: outcomeSchema, events: z.array(eventSchema) })
]);
const errorSchema = z.object({ code: z.string().min(1), message: z.string(),
    location: z.object({ file: z.string(), line: natural, column: natural }).nullable() });
const envelope = { version: z.literal(1), timings: z.record(z.string(), z.number()), runtimeMs: z.number() };
const responseSchema = z.discriminatedUnion('ok', [
    z.object({ ...envelope, ok: z.literal(true), data: dataSchema }),
    z.object({ ...envelope, ok: z.literal(false), error: errorSchema })
]);

export type Document = z.infer<typeof documentSchema>;
export type Rational = z.infer<typeof rationalSchema>;
export type State = z.infer<typeof stateSchema>;
export type Unit = State['units'][number];
export type Event = z.infer<typeof eventSchema>;
export type Outcome = z.infer<typeof outcomeSchema>;
export type Decision = z.infer<typeof decision>;
export type Data = z.infer<typeof dataSchema>;
export type RuntimeError = z.infer<typeof errorSchema>;
export type Response = z.infer<typeof responseSchema>;
export type Handle = string;
export type Request =
    | { op: 'ping' }
    | { op: 'validate' | 'batch' | 'prepare'; documents: Document[] }
    | { op: 'advance'; simulationId: Handle }
    | { op: 'submit'; decisionId: Handle; skillId: string; targets: string[] }
    | { op: 'inspect' | 'release'; id: Handle };
export type WorkerRequest = { requestId: number; request: Request };
export type WorkerResponse = { requestId: number } &
    ({ response: Response; workerInitMs: number; interopMs: number; decodeMs: number; bytes: number } | { transportError: string });

export function isResponse(value: unknown): value is Response {
    return responseSchema.safeParse(value).success;
}
