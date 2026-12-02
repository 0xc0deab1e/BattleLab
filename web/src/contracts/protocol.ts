export type Document = { file: string; source: string };
export type Rational = { numerator: string; denominator: string };
export type Handle = string;
export type Request =
    | { op: 'ping' }
    | { op: 'validate' | 'batch' | 'prepare'; documents: Document[] }
    | { op: 'advance'; simulationId: Handle }
    | { op: 'submit'; decisionId: Handle; skillId: string; targets: string[] }
    | { op: 'inspect' | 'release'; id: Handle };

export type Unit = {
    id: string; definitionId: string; team: string; hp: number; maxHp: number; isDead: boolean;
    gauge: Rational; turnsConsumed: string; baseStats: Record<string, Rational>; effectiveStats: Record<string, Rational>;
    element: string; cooldowns: Record<string,number>;
    statuses: { id: string; instanceId: string; sourceId: string; holderId: string; value: Rational; stacks: number; remainingTurns: number | null; activeModifierIndices: number[] }[];
};
export type State = {
    units: Unit[]; turnsConsumed: string; time: Rational; nextStatusId: string;
    drawCount: string; extraTurn: string | null; seed: string; turnLimit: number;
};
export type Event = { kind: string; data: Record<string,unknown> };
export type Decision = {
    actorId: string; turnSource: string; turn: string;
    options: { skillId: string; policy: 'none' | 'unrestricted' | 'select'; count: number | null; eligibleTargets: string[] }[];
};
export type Data =
    | { kind: 'ready' | 'released' }
    | { kind: 'validated'; seed: string; turnLimit: number; unitCount: number }
    | { kind: 'input_required' | 'decision'; decisionId: Handle; state: State; decision: Decision; events?: Event[]; decisionEvents: Event[] }
    | { kind: 'prepared' | 'turn_advanced' | 'simulation' | 'simulation_ended' | 'turn_limit'; simulationId?: Handle; state: State; outcome: { kind: 'victory' | 'draw' | 'ongoing'; team?: string }; events?: Event[] };
export type RuntimeError = { code: string; message: string; location: { file: string; line: string; column: string } | null };
export type Response = { version: 1; timings: Record<string, number>; runtimeMs: number } &
    ({ ok: true; data: Data } | { ok: false; error: RuntimeError });
export type WorkerRequest = { requestId: number; request: Request };
export type WorkerResponse = { requestId: number } &
    ({ response: Response; workerInitMs: number; interopMs: number; decodeMs: number; bytes: number } | { transportError: string });

export function isResponse(value: unknown): value is Response {
    if (typeof value !== 'object' || value === null) return false;
    const row = value as Record<string, unknown>;
    if (row.version !== 1 || typeof row.runtimeMs !== 'number' || !row.timings || typeof row.timings !== 'object') return false;
    if (row.ok === true) return typeof (row.data as Data | undefined)?.kind === 'string';
    return row.ok === false && typeof (row.error as RuntimeError | undefined)?.code === 'string'
        && typeof (row.error as RuntimeError | undefined)?.message === 'string';
}
