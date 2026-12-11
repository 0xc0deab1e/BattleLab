import { z } from 'zod';

const slug = z.string().regex(/^[a-z0-9]+(?:-[a-z0-9]+)*$/);
const atom = z.string().regex(/^[^\s();]+$/u);
const relativePath = z.string().regex(/^[a-z0-9][a-z0-9_-]*(?:\/[a-z0-9][a-z0-9_-]*)*(?:\.[a-z0-9][a-z0-9_-]*)*\.battle$/);
const version = z.string().regex(/^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$/);
const text = z.string().trim().min(1);
const evidence = z.enum(['Confirmed', 'SourceDerived', 'Hypothesis', 'Unknown', 'Contradicted']);
const reference = z.string().regex(/^[a-z0-9]+(?:-[a-z0-9]+)*\/[^\s();/\\]+$/u);
export const entryKind = z.enum(['unit', 'status', 'equipment', 'rules', 'chain_opener']);
const entry = z.object({
    id: atom.regex(/^[^/\\]+$/), kind: entryKind, name: text,
    localizedNames: z.record(z.string(), text).optional(),
    // Optional, source-backed display metadata only, never part of the execution model.
    skillNames: z.record(atom, text).optional(),
    statusCategory: z.enum(['Buff', 'Debuff', 'Unique']).optional(),
    profile: z.object({ element: text, battleType: text, subclass: text, rarity: z.int().positive(),
        growth: z.tuple([z.int().positive(), z.int().positive()]), released: z.iso.date() }).strict().optional(),
    file: relativePath, dependencies: z.array(reference),
    implementation: z.enum(['Draft', 'Partial', 'Implemented']),
    verification: z.enum(['Untested', 'Tested', 'Observed']),
    sources: z.array(text).min(1), baseline: text, scope: text,
    observations: z.array(z.string().regex(/^observations\/[a-z0-9][a-z0-9_-]*\.md$/)).optional(),
    evidence: z.array(z.object({ rule: text, level: evidence }).strict()),
    limitations: z.array(text),
    omissions: z.array(z.object({ subject: text, specification: text, missing: text, required: text, impact: text, observation: text }).strict())
}).strict().superRefine((row, context) => {
    if (row.skillNames && row.kind !== 'unit')
        context.addIssue({ code: 'custom', path: ['skillNames'], message: 'Skill names belong on unit entries.' });
    if (row.statusCategory && row.kind !== 'status')
        context.addIssue({ code: 'custom', path: ['statusCategory'], message: 'Status categories belong on status entries.' });
    if (row.verification === 'Observed' && !row.observations?.length)
        context.addIssue({ code: 'custom', path: ['observations'], message: 'Observed entries must cite an observation record.' });
    if (row.implementation === 'Partial' && row.omissions.length === 0)
        context.addIssue({ code: 'custom', path: ['omissions'], message: 'Partial entries must document at least one omission.' });
    if (row.implementation === 'Implemented' && row.omissions.length > 0)
        context.addIssue({ code: 'custom', path: ['omissions'], message: 'Implemented entries cannot contain omissions in the declared scope.' });
});
const scenario = z.object({ id: slug, file: relativePath, definitions: z.array(reference).min(1), description: text }).strict();
export const manifestSchema = z.object({
    schemaVersion: z.literal(1), id: slug, name: text, version,
    entries: z.array(entry), scenarios: z.array(scenario)
}).strict();

export const packHeaderSchema = manifestSchema.omit({ entries: true, scenarios: true });
export const registrationSchema = manifestSchema.pick({ entries: true, scenarios: true }).partial()
    .refine(row => (row.entries?.length ?? 0) + (row.scenarios?.length ?? 0) > 0,
        'A registration must declare at least one definition or scenario.');

export type Manifest = z.infer<typeof manifestSchema>;
export type Entry = z.infer<typeof entry>;
export type Registered = { ref: string; pack: Manifest; entry: Entry };
const hash = z.string().regex(/^[a-f0-9]{64}$/);
export const librarySchema = z.object({
    schemaVersion: z.literal(1), engineDigest: hash.optional(), packs: z.array(manifestSchema),
    hashes: z.record(z.string(), hash)
}).strict();
export type LibraryIndex = z.infer<typeof librarySchema>;

export function assetPath(pack: Manifest, file: string) {
    return pack.id + '/' + pack.version + '/' + file;
}
export function documentName(pack: Manifest, file: string) {
    return 'content/packs/' + pack.id + '/' + file;
}

export function registry(packs: Manifest[]) {
    const seenPacks = new Set<string>();
    const names = new Set<string>();
    const registered = new Map<string, Registered>();
    for (const pack of packs) {
        if (seenPacks.has(pack.id)) throw new Error('중복 패키지 · ' + pack.id);
        seenPacks.add(pack.id);
        const files = new Set<string>();
        for (const entry of pack.entries) {
            const ref = pack.id + '/' + entry.id;
            const name = entry.kind + '/' + entry.id;
            if (registered.has(ref) || names.has(name)) throw new Error('중복 정의 ID · ' + name);
            if (files.has(entry.file)) throw new Error('중복 콘텐츠 문서 · ' + entry.file);
            files.add(entry.file);
            names.add(name);
            registered.set(ref, { ref, pack, entry });
        }
        const scenarios = new Set<string>();
        for (const scenario of pack.scenarios) {
            if (scenarios.has(scenario.id) || files.has(scenario.file))
                throw new Error('중복 검증 시나리오 · ' + pack.id + '/' + scenario.id);
            scenarios.add(scenario.id);
            files.add(scenario.file);
        }
    }
    function resolve(roots: string[]) {
        const active = new Set<string>();
        const visited = new Set<string>();
        const result: Registered[] = [];
        function visit(ref: string) {
            if (active.has(ref)) throw new Error('순환 의존성 · ' + [...active, ref].join(' → '));
            if (visited.has(ref)) return;
            const record = registered.get(ref);
            if (!record) throw new Error('누락된 의존성 · ' + ref);
            active.add(ref);
            for (const dependency of [...record.entry.dependencies].sort()) visit(dependency);
            active.delete(ref);
            visited.add(ref);
            result.push(record);
        }
        for (const ref of [...roots].sort()) visit(ref);
        return result;
    }
    resolve([...registered.keys()]);
    for (const pack of packs) for (const scenario of pack.scenarios) resolve(scenario.definitions);
    return { registered, resolve };
}

export function definitionMatches(kind: Entry['kind'], id: string, rows: { kind: Entry['kind']; id: string }[]) {
    return kind === 'rules' ? rows.length > 0 && rows.every(row => row.kind === kind)
        : rows.length === 1 && rows[0].kind === kind && rows[0].id === id;
}

export function mergeDocuments<T extends { file: string; source: string }>(editable: T[], library: T[]): T[] {
    const documents = new Map<string, T>();
    for (const doc of [...editable, ...library]) {
        const old = documents.get(doc.file);
        if (old && old.source !== doc.source) throw new Error('문서 충돌 · ' + doc.file);
        if (!old) documents.set(doc.file, doc);
    }
    return [...documents.values()];
}
