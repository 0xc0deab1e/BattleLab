import { z } from 'zod';
import type { Catalog, Document } from '../contracts/protocol';
import { assetPath, definitionMatches, documentName, entryKind, librarySchema, registry, type Registered, type LibraryIndex, type Manifest } from './manifest';

export const libraryUseSchema = z.object({
    engineDigest: z.string().regex(/^[a-f0-9]{64}$/).optional(),
    entries: z.array(z.object({
        pack: z.string(), version: z.string(), id: z.string(), name: z.string(), kind: entryKind,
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

async function readDocument(index: LibraryIndex, pack: Manifest, entryFile: string): Promise<Document> {
    const file = assetPath(pack, entryFile);
    const digest = index.hashes[file];
    if (!digest) throw new Error('패키지 자산 인덱스 누락 · ' + file);
    const resource = digest + '/' + file;
    let pending = sources.get(resource);
    if (!pending) {
        pending = request(resource, 'default').then(response => response.text())
            .catch(error => { sources.delete(resource); throw error; });
        sources.set(resource, pending);
    }
    return { file: documentName(pack, entryFile), source: await pending };
}

export async function resolveLibrary(roots: string[]) {
    const index = await readIndex();
    const entries = registry(index.packs).resolve(roots);
    const documents = await Promise.all(entries.map(({ pack, entry }) => readDocument(index, pack, entry.file)));
    return { index, entries, documents };
}

export async function resolveScenario(packId: string, scenarioId: string) {
    const index = await readIndex();
    const pack = index.packs.find(item => item.id === packId);
    const scenario = pack?.scenarios.find(item => item.id === scenarioId);
    if (!pack || !scenario) throw new Error('등록된 전투 재현을 찾을 수 없습니다.');
    const [resolved, source] = await Promise.all([resolveLibrary(scenario.definitions), readDocument(index, pack, scenario.file)]);
    return { documents: [...resolved.documents, source], library: libraryUse(index, resolved.entries), description: scenario.description };
}

export function checkDefinitions(catalog: Catalog, entries: Registered[]) {
    for (const { pack, entry } of entries) {
        const file = documentName(pack, entry.file);
        const kinds = { unit: catalog.units, status: catalog.statuses, equipment: catalog.equipment,
            rules: catalog.rules, chain_opener: catalog.chainOpeners ?? [] } as const;
        const rows = entryKind.options.flatMap(kind => kinds[kind].filter(row => row.location.file === file)
            .map(row => ({ kind, id: row.id })));
        if (!definitionMatches(entry.kind, entry.id, rows))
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
