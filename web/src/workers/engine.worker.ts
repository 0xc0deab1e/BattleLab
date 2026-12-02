import { isResponse, type WorkerRequest, type WorkerResponse } from '../contracts/protocol';

const scope = self as unknown as DedicatedWorkerGlobalScope;
let initialization: Promise<{ handle: (request: string) => string; workerInitMs: number }> | undefined;

function initialize() {
    initialization ??= (async () => {
        const start = performance.now();
        const base = new URL(import.meta.env.BASE_URL, scope.location.origin);
        const url = new URL('wasm/_framework/dotnet.js', base).href;
        const { dotnet } = await import(/* @vite-ignore */ url);
        const runtime = await dotnet.create();
        const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
        const handle: unknown = exports.BattleLab?.Wasm?.Exports?.Handle;
        if (typeof handle !== 'function') throw new Error('BattleLab .NET export is missing.');
        return { handle: handle as (request: string) => string, workerInitMs: performance.now() - start };
    })();
    return initialization;
}

scope.onmessage = async ({ data }: MessageEvent<WorkerRequest>) => {
    let reply: WorkerResponse;
    try {
        const { handle, workerInitMs } = await initialize();
        const input = JSON.stringify(data.request);
        const start = performance.now();
        const json = handle(input);
        const decodedFrom = performance.now();
        const response: unknown = JSON.parse(json);
        const decodeMs = performance.now() - decodedFrom;
        if (!isResponse(response)) throw new Error('Invalid .NET runtime response.');
        reply = { requestId: data.requestId, response, workerInitMs,
            interopMs: decodedFrom - start, decodeMs, bytes: new TextEncoder().encode(json).length };
    } catch (error) {
        reply = { requestId: data.requestId, transportError: error instanceof Error ? error.message : String(error) };
    }
    scope.postMessage(reply);
};
