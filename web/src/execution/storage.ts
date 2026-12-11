import type { Request, Response } from '../contracts/protocol';
import { localApi, requireHttpSuccess } from './http';

export type ArtifactKind = 'content' | 'lineup' | 'scenario' | 'analysis-definition' | 'analysis' |
    'inverse-search' | 'gear-optimization' | 'kifu' | 'account-snapshot' | 'execution';
export type ArtifactDraft = {
    kind: Exclude<ArtifactKind, 'execution'>;
    name: string;
    description?: string;
    body?: unknown;
    request?: Request;
};
export type ArtifactMetadata = {
    id: string; kind: ArtifactKind; name: string; description: string;
    createdAt: string; updatedAt: string; version: number;
    sourceId: string | null; sourceVersion: number | null; engine: string | null; contentHash: string | null;
};
export type Artifact = {
    metadata: ArtifactMetadata;
    body: unknown;
    request: Request | null;
    result: Response | null;
};
export type ArtifactPage = { items: ArtifactMetadata[]; nextOffset: number | null };
export type RunRecord = { artifact: Artifact; engineChanged: boolean | null; contentChanged: boolean | null };

export class BattleLabStorageClient {
    private readonly base: string;
    constructor(api = '/api/v1') { this.base = `${localApi(api)}/resources`; }

    list(kind?: ArtifactKind, offset = 0, limit = 20) {
        const query = new URLSearchParams({ offset: String(offset), limit: String(limit) });
        if (kind) query.set('kind', kind);
        return this.send<ArtifactPage>(`?${query}`);
    }

    get(id: string) { return this.send<Artifact>(`/${encodeURIComponent(id)}`); }
    create(draft: ArtifactDraft) { return this.send<Artifact>('', 'POST', draft); }
    update(id: string, version: number, draft: ArtifactDraft) {
        return this.send<Artifact>(`/${encodeURIComponent(id)}`, 'PUT', draft, version);
    }
    async delete(id: string, version: number) {
        await this.send<null>(`/${encodeURIComponent(id)}`, 'DELETE', undefined, version);
    }
    rerun(id: string) { return this.send<RunRecord>(`/${encodeURIComponent(id)}/rerun`, 'POST'); }

    private async send<T>(path: string, method = 'GET', payload?: unknown, version?: number) {
        const headers = new Headers();
        if (payload !== undefined) headers.set('Content-Type', 'application/json');
        if (version !== undefined) headers.set('If-Match', `"${version}"`);
        const response = await fetch(`${this.base}${path}`, {
            method, headers, body: payload === undefined ? undefined : JSON.stringify(payload),
            credentials: 'omit', mode: 'same-origin', redirect: 'error'
        });
        await requireHttpSuccess(response);
        return (response.status === 204 ? null : await response.json()) as T;
    }
}
