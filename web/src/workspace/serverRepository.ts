import { z } from 'zod';
import { pathTo, planDocuments } from '../simulator/kifu';
import { encoded, infoSchema, safePayload, supportedVersion, versionInfo, workspaceFormat, type Entry, type Payload } from './model';
import type { StoredEntry, WorkspaceRepository, WorkspaceRow } from './repository';

const resourcePath = '/api/v1/resources';
const resourceKinds = {
    lineup: 'lineup', goal: 'analysis-definition', analysis: 'analysis', inverse: 'inverse-search',
    kifu: 'kifu', batch: 'scenario', gear: 'content', party: 'content', comparison: 'content', pvp: 'content'
} as const;
const browserKinds: Record<string, WorkspaceRow['kind']> = {
    lineup: 'lineup', 'analysis-definition': 'goal', analysis: 'analysis', 'inverse-search': 'inverse',
    kifu: 'kifu', scenario: 'batch', content: 'archive'
};
const metadata = z.object({
    id: z.uuid(), kind: z.string(), name: z.string().min(1), description: z.string(),
    updatedAt: z.iso.datetime({ offset: true }), version: z.int().positive()
});
const page = z.object({ items: z.array(metadata), nextOffset: z.int().nonnegative().nullable() });
const artifact = z.object({ metadata, body: z.unknown() });
const archive = z.object({ format: z.literal(workspaceFormat), version: z.literal(1), payload: z.unknown() });
const tag = (version: number) => '"' + version + '"';

export class WorkspaceServerError extends Error {
    constructor(readonly status: number, message: string) { super(message); }
}
async function call(suffix = '', method = 'GET', body?: string, revision?: string) {
    let reply: Response;
    try {
        reply = await fetch(resourcePath + suffix, { method, body, mode: 'same-origin', credentials: 'omit',
            redirect: 'error', cache: 'no-store', signal: AbortSignal.timeout(10_000), headers: {
                Accept: 'application/json', ...(body !== undefined ? { 'Content-Type': 'application/json' } : {}),
                ...(revision ? { 'If-Match': revision } : {})
            } });
    } catch {
        const reason = method === 'GET' ? '서버에 연결할 수 없습니다.'
            : '서버 응답을 받지 못해 저장·삭제 결과를 알 수 없습니다. 목록을 새로고침해 확인하세요.';
        throw new WorkspaceServerError(0, reason + ' 로컬 작업공간은 계속 사용할 수 있습니다.');
    }
    const expectedStatus = method === 'POST' ? 201 : method === 'DELETE' ? 204 : 200;
    if (reply.status === expectedStatus && (expectedStatus === 204 || reply.headers.get('content-type')?.includes('application/json')))
        return reply;
    const messages: Record<number, string> = {
        400: '서버가 저장 형식을 거부했습니다. 자료와 문서에 개인정보나 계정 원본이 없는지 확인하세요.',
        403: '서버의 로컬 접근 또는 브라우저 출처 제한에 걸렸습니다.',
        500: method === 'GET' ? '서버 저장에 연결하지 못했습니다. 로컬 작업공간은 사용할 수 있습니다.'
            : '서버 오류로 저장·삭제 결과를 확인하지 못했습니다. 목록을 새로고침해 확인하세요.',
        404: suffix ? '서버에 이 작업이 없습니다. 다른 브라우저에서 삭제했을 수 있습니다.' : '서버 저장이 연결되지 않았습니다.',
        409: '서버 리소스의 참조 또는 종류 제약으로 수정·삭제할 수 없습니다.',
        412: '다른 브라우저에서 작업을 변경했습니다. 최신본을 확인하거나 별도 복제하세요.',
        413: '서버 저장 크기 한도를 초과했습니다.',
        428: '서버 저장 버전이 없습니다. 작업을 다시 여세요.'
    };
    throw new WorkspaceServerError(reply.status, messages[reply.status] ??
        '서버 저장에 연결하지 못했습니다. 서버 설정을 확인하세요. 로컬 작업공간은 계속 사용할 수 있습니다.');
}

function wire(entry: Entry) {
    const value = safePayload(entry.payload);
    if (value.kind !== entry.info.kind) throw new Error('작업 종류와 저장할 내용이 일치하지 않습니다.');
    if (value.kind === 'observation') throw new Error('수동 관측은 이 브라우저에만 저장됩니다.');
    const body = value.kind === 'kifu' ? value.record : { format: workspaceFormat, version: 1, payload: value };
    const request = value.kind === 'analysis' || value.kind === 'inverse' ? value.result.input
        : value.kind === 'batch' ? { op: 'batch', documents: value.run.documents }
        : value.kind === 'kifu' ? { op: 'batch', documents: planDocuments(value.record.documents,
            pathTo(value.record, value.record.live.parent).map(node => node.action), value.record.seed) } : undefined;
    // S2's dedicated optimizer resource requires Import files. Store only D31's aliased summary as content.
    return encoded({ kind: resourceKinds[value.kind], name: entry.info.name, description: entry.info.description, body, request });
}
async function unpack(reply: Response): Promise<StoredEntry> {
    const value = artifact.parse(await reply.json());
    const body = value.body;
    let content: Payload;
    if (value.metadata.kind === 'kifu') {
        supportedVersion(body);
        content = safePayload({ kind: 'kifu', record: body });
    } else {
        if (body === null || typeof body !== 'object' || !('format' in body) || body.format !== workspaceFormat)
            throw new Error('이 서버 자료는 브라우저 작업공간 형식이 아닙니다.');
        supportedVersion(body);
        content = safePayload(archive.parse(body).payload);
    }
    if (content.kind === 'observation' || resourceKinds[content.kind] !== value.metadata.kind) throw new Error('서버 자료 종류가 저장 내용과 일치하지 않습니다.');
    const revision = reply.headers.get('etag');
    if (revision !== tag(value.metadata.version)) throw new Error('서버 작업의 수정 버전을 확인하지 못했습니다.');
    const { id, name, description, updatedAt } = value.metadata;
    return { info: infoSchema.parse({ id, name, description, updatedAt: new Date(updatedAt).toISOString(), kind: content.kind, versions: versionInfo(content) }),
        payload: content, revision };
}
const itemPath = (id: string) => '/' + z.uuid().parse(id);
const expected = (entry: StoredEntry) => {
    if (!entry.revision) throw new Error('서버 작업을 다시 연 뒤 수정하세요.');
    return entry.revision;
};

export const serverWorkspace: WorkspaceRepository = {
    async list() {
        const rows = new Map<string, WorkspaceRow>();
        let offset: number | null = 0;
        while (offset !== null) {
            const response = await call('?limit=100&offset=' + offset);
            const result = page.parse(await response.json());
            for (const { id, kind, name, description, updatedAt } of result.items)
                if (Object.hasOwn(browserKinds, kind)) rows.set(id, { id, kind: browserKinds[kind], name, description, updatedAt: new Date(updatedAt).toISOString() });
            if (result.nextOffset !== null && result.nextOffset <= offset) throw new Error('서버 목록 페이지를 확인하지 못했습니다.');
            offset = result.nextOffset;
        }
        return [...rows.values()].sort((a, b) => b.updatedAt.localeCompare(a.updatedAt));
    },
    async read(id) { return unpack(await call(itemPath(id))); },
    async write(entry) { return unpack(await call('', 'POST', wire(entry))); },
    async edit(current, info, payload = current.payload) {
        return unpack(await call(itemPath(current.info.id), 'PUT', wire({ info, payload }), expected(current)));
    },
    async remove(current) { await call(itemPath(current.info.id), 'DELETE', undefined, expected(current)); }
};
