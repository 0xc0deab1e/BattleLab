import { isResponse, type Request, type Response } from '../contracts/protocol';
import { BattleLabClient } from '../wasm/client';
import { HttpExecutionError, localApi, requireHttpSuccess } from './http';

export type ExecutionLocation = 'wasm' | 'server';
export type ExecutionTiming = {
    roundTripMs: number;
    runtimeMs: number;
    encodeMs?: number;
    headersMs?: number;
    bodyMs?: number;
    decodeMs?: number;
    httpRuntimeMs?: number;
    httpAppMs?: number;
    interopMs?: number;
    workerInitMs?: number;
    bytes?: number;
};
export type ExecutionReply = {
    location: ExecutionLocation;
    engine?: string;
    contentHash?: string;
    response: Response;
    timing: ExecutionTiming;
};

export interface ExecutionClient {
    readonly location: ExecutionLocation;
    request(request: Request): Promise<ExecutionReply>;
    close(): Promise<void>;
}

const sessionOperations = new Set<Request['op']>(['prepare', 'advance', 'submit', 'inspect', 'release', 'search_policy_from_decision']);

export class WasmExecutionClient implements ExecutionClient {
    readonly location = 'wasm' as const;
    private readonly worker = new BattleLabClient();
    private closed = false;

    async request(request: Request): Promise<ExecutionReply> {
        if (this.closed) throw new Error('WASM execution client has closed.');
        const ready = (await this.worker.initialize()).response;
        const reply = await this.worker.request(request);
        return {
            location: this.location, engine: ready.ok && ready.data.kind === 'ready' ? ready.data.engine : undefined,
            response: reply.response, timing: {
                roundTripMs: reply.roundTripMs, runtimeMs: reply.response.runtimeMs, interopMs: reply.interopMs,
                workerInitMs: reply.workerInitMs, decodeMs: reply.decodeMs, bytes: reply.bytes
            }
        };
    }

    async close() { this.closed = true; this.worker.terminate(); }
}

function timing(header: string | null, name: 'runtime' | 'app') {
    const value = header?.split(',').map(entry => entry.trim()).find(entry => entry.startsWith(`${name};dur=`));
    const number = Number(value?.slice(name.length + 5));
    return Number.isFinite(number) ? number : undefined;
}

export class ServerExecutionClient implements ExecutionClient {
    readonly location = 'server' as const;
    private readonly base: string;
    private session?: Promise<string>;
    private readonly active = new Set<Promise<ExecutionReply>>();
    private closing?: Promise<void>;

    constructor(api = '/api/v1') { this.base = localApi(api); }

    request(request: Request, signal?: AbortSignal): Promise<ExecutionReply> {
        if (this.closing) return Promise.reject(new Error('Server execution client has closed.'));
        const pending = this.send(request, signal);
        this.active.add(pending);
        return pending.finally(() => this.active.delete(pending));
    }

    private async makeSession() {
        const response = await fetch(`${this.base}/sessions`, {
            method: 'POST', credentials: 'omit', mode: 'same-origin', redirect: 'error'
        });
        await requireHttpSuccess(response);
        const { id } = await response.json() as { id?: unknown };
        if (typeof id !== 'string' || !/^[\da-f-]{36}$/i.test(id)) throw new Error('Invalid server execution session.');
        return id;
    }

    private async send(request: Request, signal?: AbortSignal): Promise<ExecutionReply> {
        signal?.throwIfAborted();
        const start = performance.now();
        let segment = '';
        if (sessionOperations.has(request.op)) {
            this.session ??= this.makeSession().catch(error => { this.session = undefined; throw error; });
            segment = `/sessions/${await this.session}`;
        }
        const encodeStart = performance.now();
        const body = JSON.stringify(request);
        const sent = performance.now();
        const response = await fetch(`${this.base}${segment}/execute/${encodeURIComponent(request.op)}`, {
            method: 'POST', headers: { 'Content-Type': 'application/json' }, credentials: 'omit',
            mode: 'same-origin', redirect: 'error', body, signal
        });
        const headers = performance.now();
        await requireHttpSuccess(response);
        const text = await response.text();
        const read = performance.now();
        const envelope: unknown = JSON.parse(text);
        if (!isResponse(envelope)) throw new Error('Invalid HTTP Runtime response.');
        const finished = performance.now();
        const serverTiming = response.headers.get('Server-Timing');
        return {
            location: this.location, engine: response.headers.get('X-BattleLab-Engine') ?? undefined,
            contentHash: response.headers.get('X-BattleLab-Content') ?? undefined, response: envelope,
            timing: {
                roundTripMs: finished - start, runtimeMs: envelope.runtimeMs, encodeMs: sent - encodeStart,
                headersMs: headers - sent, bodyMs: read - headers, decodeMs: finished - read,
                httpRuntimeMs: timing(serverTiming, 'runtime'), httpAppMs: timing(serverTiming, 'app'),
                bytes: new TextEncoder().encode(text).length
            }
        };
    }

    close() {
        this.closing ??= (async () => {
            await Promise.allSettled(this.active);
            if (!this.session) return;
            const id = await this.session;
            const response = await fetch(`${this.base}/sessions/${id}`, {
                method: 'DELETE', credentials: 'omit', mode: 'same-origin', redirect: 'error'
            });
            if (response.status !== 404) await requireHttpSuccess(response);
        })();
        return this.closing;
    }
}

export type ExecutionOutcome = { location: ExecutionLocation; reply: ExecutionReply } |
    { location: ExecutionLocation; transportError: { message: string; status?: number } };

export function comparableResponse(response: Response): unknown {
    if (!response.ok) return { version: response.version, error: {
        ...response.error, message: response.error.message.replaceAll('\r\n', '\n')
    } };
    const { engine, ...data } = response.data as typeof response.data & { engine?: string };
    return { version: response.version, data };
}

function canonical(value: unknown): string {
    return JSON.stringify(value, (_, item: unknown) =>
        item && typeof item === 'object' && !Array.isArray(item)
            ? Object.fromEntries(Object.entries(item).sort(([a], [b]) => a < b ? -1 : a > b ? 1 : 0))
            : item);
}

export async function compareExecution(request: Request, clients: readonly [ExecutionClient, ExecutionClient]) {
    if (sessionOperations.has(request.op)) throw new Error('Run stepped comparisons with separate host sessions.');
    const outcomes: ExecutionOutcome[] = await Promise.all(clients.map(async client => {
        try { return { location: client.location, reply: await client.request(request) }; }
        catch (error) {
            return { location: client.location, transportError: {
                message: error instanceof Error ? error.message : String(error),
                status: error instanceof HttpExecutionError ? error.status : undefined
            } };
        }
    }));
    const [first, second] = outcomes;
    const equal = 'reply' in first && 'reply' in second
        ? canonical(comparableResponse(first.reply.response)) === canonical(comparableResponse(second.reply.response))
        : null;
    return { outcomes, equal };
}
