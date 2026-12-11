export type HttpProblem = { status?: number; title?: string; detail?: string };

export class HttpExecutionError extends Error {
    constructor(readonly status: number, readonly problem: HttpProblem) {
        super(problem.detail ?? problem.title ?? `HTTP ${status}`);
        this.name = 'HttpExecutionError';
    }
}

export function localApi(path: string) {
    const url = new URL(path, window.location.href);
    if (url.origin !== window.location.origin || !['http:', 'https:'].includes(url.protocol) ||
        url.username || url.password || url.search || url.hash) {
        throw new Error('BattleLab HTTP requests require a same-origin API.');
    }
    return url.href.replace(/\/$/, '');
}

export async function requireHttpSuccess(response: Response) {
    if (response.ok) return;
    const body: unknown = await response.json().catch(() => null);
    const object = body && typeof body === 'object' ? body as Record<string, unknown> : {};
    throw new HttpExecutionError(response.status, {
        status: response.status,
        title: typeof object.title === 'string' ? object.title : undefined,
        detail: typeof object.detail === 'string' ? object.detail : undefined
    });
}
