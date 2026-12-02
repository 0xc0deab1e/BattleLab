import { isResponse, type Request, type WorkerResponse } from '../contracts/protocol';

type Reply = Extract<WorkerResponse, { response: unknown }> & { roundTripMs: number; workerCreateMs: number };
type Pending = { resolve: (value: Reply) => void; reject: (error: Error) => void; start: number };
export type WorkerState = 'uninitialized' | 'loading' | 'ready' | 'failed' | 'terminated';

export class BattleLabClient {
    status: WorkerState = 'uninitialized';
    private worker?: Worker;
    private handshake?: Promise<Reply>;
    private pending = new Map<number, Pending>();
    private nextRequest = 0;

    initialize(): Promise<Reply> {
        if (this.handshake) return this.handshake;
        this.status = 'loading';
        try {
            const start = performance.now();
            const worker = new Worker(new URL('../workers/engine.worker.ts', import.meta.url), { type: 'module' });
            const workerCreateMs = performance.now() - start;
            this.worker = worker;
            worker.onmessage = (event: MessageEvent<WorkerResponse>) => {
                if (this.worker !== worker) return;
                const reply = event.data;
                if (!reply || !Number.isSafeInteger(reply.requestId)) {
                    this.close('failed', new Error('Invalid worker envelope.'));
                    return;
                }
                const pending = this.pending.get(reply.requestId);
                if (!pending) return;
                if ('transportError' in reply) {
                    this.close('failed', new Error(reply.transportError));
                } else if (!isResponse(reply.response)) {
                    this.close('failed', new Error('Invalid runtime response.'));
                } else {
                    this.pending.delete(reply.requestId);
                    pending.resolve({ ...reply, workerCreateMs, roundTripMs: performance.now() - pending.start });
                }
            };
            const transportFailure = () => {
                if (this.worker === worker) this.close('failed', new Error('Worker transport failed.'));
            };
            worker.onerror = transportFailure;
            worker.onmessageerror = transportFailure;
            this.handshake = this.send({ op: 'ping' }).then(reply => {
                if (!reply.response.ok) throw new Error(reply.response.error.message);
                if (this.worker === worker) this.status = 'ready';
                return reply;
            }).catch(error => {
                if (this.worker === worker) this.close('failed', error);
                throw error;
            });
            return this.handshake;
        } catch (error) {
            this.close('failed', error instanceof Error ? error : new Error(String(error)));
            return Promise.reject(error);
        }
    }

    async request(request: Request): Promise<Reply> {
        const handshake = this.initialize();
        await handshake;
        if (this.handshake !== handshake) throw new Error('Worker changed before the request was sent.');
        return this.send(request);
    }

    terminate() {
        this.close('terminated', new Error('Worker terminated; its handles are invalid.'));
    }

    private close(status: WorkerState, error: Error) {
        this.worker?.terminate();
        this.worker = undefined;
        this.handshake = undefined;
        this.status = status;
        for (const pending of this.pending.values()) pending.reject(error);
        this.pending.clear();
    }

    private send(request: Request): Promise<Reply> {
        const worker = this.worker;
        if (!worker) return Promise.reject(new Error('Worker is unavailable.'));
        const requestId = ++this.nextRequest;
        return new Promise((resolve, reject) => {
            this.pending.set(requestId, { resolve, reject, start: performance.now() });
            try {
                worker.postMessage({ requestId, request });
            } catch (error) {
                this.pending.delete(requestId);
                reject(error);
            }
        });
    }
}
