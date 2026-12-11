import type { Request } from '../contracts/protocol';
import { ServerExecutionClient, WasmExecutionClient, type ExecutionClient, type ExecutionLocation } from './client';
import { HttpExecutionError } from './http';

export const executionNames = { wasm: '브라우저 WASM', server: '서버 Native' } satisfies Record<ExecutionLocation, string>;
export const usesHandle = (request: Request) =>
    request.op === 'prepare' || request.op === 'advance' || request.op === 'submit'
    || request.op === 'inspect' || request.op === 'release';

export const defaultExecutionClient = (location: ExecutionLocation): ExecutionClient =>
    location === 'wasm' ? new WasmExecutionClient() : new ServerExecutionClient();

export class ExecutionFailure extends Error {
    constructor(readonly code: string, message: string, readonly retire: boolean) { super(message); }
}

export function executionFailure(location: ExecutionLocation, request: Request, cause: unknown) {
    const original = cause instanceof Error ? cause.message : String(cause);
    const uncertain = usesHandle(request) && request.op !== 'inspect'
        ? ' 서버의 처리 완료 여부는 확인할 수 없습니다. 자동으로 재전송하지 않았습니다.' : '';
    if (location === 'wasm') return new ExecutionFailure('transport_error', original, true);
    if (cause instanceof HttpExecutionError) {
        if (cause.status === 404 && cause.problem.title === 'Unknown or expired execution session.')
            return new ExecutionFailure('session_expired', '서버 세션이 만료되었거나 종료되었습니다. 마지막으로 확인된 기보에서 복원하세요.', true);
        if (cause.status === 404 && !cause.problem.title)
            return new ExecutionFailure('server_unavailable', '같은 주소의 Native 실행 API를 찾을 수 없습니다. 로컬 서버와 프록시 설정을 확인하세요.', usesHandle(request));
        if (cause.status < 500 && cause.status !== 408)
            return new ExecutionFailure('server_http_error', `HTTP ${cause.status} · ${original}`, false);
        return new ExecutionFailure('server_unavailable', `HTTP ${cause.status} · ${original}${uncertain}`, usesHandle(request));
    }
    return new ExecutionFailure(cause instanceof TypeError ? 'server_network_error' : 'server_response_error',
        `${original}${uncertain}`, usesHandle(request));
}
