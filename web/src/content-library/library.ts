import { z } from 'zod';
import type { Catalog, Document } from '../contracts/protocol';
import { assetPath, documentName, librarySchema, registry, type Registered, type LibraryIndex } from './manifest';

export const libraryUseSchema = z.object({
    engineDigest: z.string().regex(/^[a-f0-9]{64}$/).optional(),
    entries: z.array(z.object({
        pack: z.string(), version: z.string(), id: z.string(), name: z.string(), kind: z.enum(['unit', 'status', 'equipment']),
        implementation: z.enum(['Draft', 'Partial', 'Implemented']), verification: z.enum(['Untested', 'Tested', 'Observed']),
        limitations: z.array(z.string()), omissions: z.array(z.object({ subject: z.string(), impact: z.string() }))
    }))
});
export type LibraryUse = z.infer<typeof libraryUseSchema>;

let indexRequest: Promise<LibraryIndex> | undefined;
const sources = new Map<string, Promise<string>>();
const base = import.meta.env.BASE_URL + 'library/';
async function request(relative: string, cache: RequestCache) {
    const response = await fetch(base + relative, { cache, redirect: 'error' });
    if (!response.ok) throw new Error('라이브러리 파일을 읽을 수 없습니다 · ' + relative);
    return response;
}

export function readIndex() {
    indexRequest ??= request('index.json', 'no-cache').then(async response => {
        const index = librarySchema.parse(await response.json());
        registry(index.packs);
        return index;
    }).catch(error => { indexRequest = undefined; throw error; });
    return indexRequest;
}

export async function resolveLibrary(roots: string[]) {
    const index = await readIndex();
    const entries = registry(index.packs).resolve(roots);
    const documents = await Promise.all(entries.map(async ({ pack, entry }) => {
        const file = assetPath(pack, entry.file);
        const digest = index.hashes[file];
        if (!digest) throw new Error('패키지 자산 인덱스 누락 · ' + file);
        const resource = digest + '/' + file;
        let pending = sources.get(resource);
        if (!pending) {
            pending = request(resource, 'default').then(response => response.text())
                .catch(error => { sources.delete(resource); throw error; });
            sources.set(resource, pending);
        }
        return { file: documentName(pack, entry.file), source: await pending } satisfies Document;
    }));
    return { index, entries, documents };
}

export function checkDefinitions(catalog: Catalog, entries: Registered[]) {
    for (const { pack, entry } of entries) {
        const file = documentName(pack, entry.file);
        const units = catalog.units.filter(unit => unit.location.file === file);
        const statuses = catalog.statuses.filter(status => status.location.file === file);
        const equipment = catalog.equipment.filter(item => item.location.file === file);
        const rows = { unit: units, status: statuses, equipment }[entry.kind];
        if (units.length + statuses.length + equipment.length !== 1 || rows[0]?.id !== entry.id)
            throw new Error('Manifest의 정의와 DSL 문서가 일치하지 않습니다 · ' + file);
    }
}

export function libraryUse(index: LibraryIndex, records: Registered[]): LibraryUse {
    return { engineDigest: index.engineDigest, entries: records.map(({ pack, entry }) => ({
        pack: pack.id, version: pack.version, id: entry.id, name: entry.name, kind: entry.kind,
        implementation: entry.implementation, verification: entry.verification, limitations: entry.limitations,
        omissions: entry.omissions.map(({ subject, impact }) => ({ subject, impact }))
    })) };
}
