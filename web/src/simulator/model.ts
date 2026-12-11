import { z } from 'zod';
import { libraryUseSchema } from '../content-library/library';
import { documentListSchema, documentSchema, eventSchema, outcomeSchema, stateSchema, type Rational } from '../contracts/protocol';

export const submittedSchema = z.object({ actor: z.string(), turn: z.string(), skill: z.string(), burstLevel: z.int().min(0).max(3).default(0), targets: z.array(z.string()) });
export const provenanceSchema = z.object({
    library: libraryUseSchema.optional(),
    engine: z.string().optional(), protocol: z.literal(1), mode: z.enum(['batch', 'step']), seed: z.string(), limit: z.int(),
    documents: z.array(documentSchema).optional(), actions: z.array(submittedSchema).optional()
});
export type Provenance = z.infer<typeof provenanceSchema>;

export const snapshotSchema = z.object({
    provenance: provenanceSchema.optional(),
    state: stateSchema, outcome: outcomeSchema.optional(),
    kind: z.enum(['prepared', 'input_required', 'turn_advanced', 'turn_limit', 'simulation_ended']),
    events: z.array(eventSchema), preview: z.array(eventSchema),
    eventOffset: z.int().nonnegative().optional(), turnOffset: z.int().nonnegative().optional()
});
export const branchSchema = z.object({
    id: z.string(), name: z.string(), skill: z.string(), burstLevel: z.int().min(0).max(3).default(0), targets: z.array(z.string()), snapshot: snapshotSchema,
    origin: z.object({ group: z.string(), actor: z.string(), turn: z.string(), start: z.int().nonnegative() }).optional()
});
export type Snapshot = z.infer<typeof snapshotSchema>;
export type BranchSnapshot = z.infer<typeof branchSchema>;

export function exact(r: Rational | undefined) {
    return !r ? '–' : r.denominator === '1' ? r.numerator : r.numerator + '/' + r.denominator;
}
export function decimal(r: Rational) {
    const n = BigInt(r.numerator), d = BigInt(r.denominator);
    const cents = (n < 0n ? -n : n) * 100n / d;
    const text = (cents / 100n).toString() + '.' + (cents % 100n).toString().padStart(2, '0');
    return (n < 0n ? '−' : '') + text.replace(/\.?0+$/, '');
}
export function gaugePercent(r: Rational) {
    const percent = BigInt(r.numerator) * 100n / BigInt(r.denominator);
    return Number(percent < 0n ? 0n : percent > 10000n ? 10000n : percent) / 100;
}
export function gaugeOverflow(r: Rational) {
    const n = BigInt(r.numerator) - 100n * BigInt(r.denominator);
    return n <= 0n ? null : { numerator: n.toString(), denominator: r.denominator };
}

const workspaceSchema = z.object({
    version: z.literal(1), fixture: z.string(), documents: documentListSchema,
    active: z.int().nonnegative(), theme: z.enum(['dark', 'light']),
    last: snapshotSchema.nullable(), branches: z.array(branchSchema).max(4)
}).refine(data => data.active < data.documents.length && new Set(data.documents.map(doc => doc.file)).size === data.documents.length);

export type Saved = z.infer<typeof workspaceSchema>;
const key = 'battlelab.workspace.v1';
export function restore(storage?: Storage) {
    try {
        const raw = storage?.getItem(key);
        if (!raw) return { data: null, warning: '' };
        if (raw.length > 1_200_000) throw new Error('oversized');
        const parsed = workspaceSchema.safeParse(JSON.parse(raw));
        if (!parsed.success) throw new Error('invalid');
        return { data: parsed.data, warning: '' };
    } catch { return { data: null, warning: '저장된 작업을 읽을 수 없어 기본 작업을 열었습니다.' }; }
}
function trim(snapshot: Snapshot | null, limit: number) {
    if (!snapshot) return null;
    const remove = Math.max(0, snapshot.events.length - limit);
    const turns = snapshot.events.slice(0, remove).filter(event => event.kind === 'turn_acquired').length;
    return { ...snapshot, preview: [], events: snapshot.events.slice(remove),
        eventOffset: (snapshot.eventOffset ?? 0) + remove, turnOffset: (snapshot.turnOffset ?? 0) + turns };
}
export function save(storage: Storage | undefined, data: Saved) {
    if (!storage) return '';
    const summary = { ...data, last: trim(data.last, 120),
        branches: data.branches.map(branch => ({ ...branch, snapshot: trim(branch.snapshot, 50)! })) };
    const persist = (data: Saved) => {
        const raw = JSON.stringify(data);
        if (raw.length > 1_200_000) throw new Error('oversized');
        storage.setItem(key, raw);
    };
    try {
        persist(summary);
        return '';
    } catch {
        const withoutInput = (snapshot: Snapshot | null) => snapshot && {
            ...snapshot, provenance: snapshot.provenance && {
                ...snapshot.provenance, documents: undefined, actions: undefined
            }
        };
        try {
            persist({ ...summary, last: withoutInput(summary.last),
                branches: summary.branches.map(branch => ({ ...branch, snapshot: withoutInput(branch.snapshot)! })) });
            return '저장 공간이 부족해 결과의 실행 원본과 제출 행동을 보관하지 못했습니다.';
        } catch {
            try {
                const draft = JSON.stringify({ ...data, last: null, branches: [] });
            if (draft.length > 1_200_000) throw new Error('oversized');
            storage.setItem(key, draft);
                return '저장 공간이 부족해 편집 문서와 설정만 보관했습니다.';
            } catch { return '이 탭에 작업을 저장할 수 없습니다.'; }
        }
    }
}
