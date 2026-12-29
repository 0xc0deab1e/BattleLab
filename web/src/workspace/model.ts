import { z } from 'zod';
import { analyzeConditionsSchema, analysisConditionsResult, inverseResult, gearResult, partyResult, documentListSchema, eventSchema, outcomeSchema, stateSchema,
    type Document, type GearOptimizationResult } from '../contracts/protocol';
import { redactParty } from '../scenario-builder/partyModel';
import { draftSchema } from '../scenario-builder/draft';
import { fromBatch, fromKifu, type Run } from '../simulator/compare';
import { kifuSchema } from '../simulator/kifu';
import { snapshotSchema } from '../simulator/model';
import { exportObservation, observationSchema, sharedObservationFormat } from '../manual-observation/model';

import { comparisonSideCoverageSchema } from '../scenario-builder/pvpCoverage';
import { archiveRecords, canonicalPvpArchive, pvpArchiveSchema } from '../scenario-builder/pvpRecord';

export const maxBytes = 20_000_000;
export const workspaceFormat = 'battlelab-local-workspace';
export const labels = { lineup: '편성 및 문서', goal: '목표·제약', analysis: '목표 분석', inverse: '스탯 역탐색',
    gear: '장비 최적화 요약', party: '파티 최적화', kifu: '전투 기보', batch: '일괄 실행', comparison: '실행 비교', observation: '수동 전투 관측', pvp: 'PvP 로비 예측' } as const;
const kind = z.enum(Object.keys(labels) as [keyof typeof labels, ...(keyof typeof labels)[]]);
const versions = z.object({ workspace: z.literal(1), protocol: z.literal(1), engine: z.string().optional(), content: z.string().optional() });
export const infoSchema = z.object({ id: z.string().uuid(), name: z.string().trim().min(1).max(100),
    description: z.string().trim().max(1000), updatedAt: z.iso.datetime(), kind, versions }).strict();
export type Info = z.infer<typeof infoSchema>;

const checkpoint = z.object({ after: z.int().min(-1), kind: z.string(), state: stateSchema });
const holder = z.object({ documents: documentListSchema, seed: z.string().regex(/^\d+$/),
    events: z.array(eventSchema), checkpoints: z.array(checkpoint), outcome: outcomeSchema.optional() });
const batchRun = holder.extend({ kind: z.literal('batch'), snapshot: snapshotSchema });
const run = z.discriminatedUnion('kind', [batchRun, holder.extend({ kind: z.literal('kifu'), record: kifuSchema })]);
const comparison = z.object({ kind: z.literal('comparison'), runs: z.tuple([run, run]),
    basis: z.literal('growth_and_plan').optional(),
    modelCoverage: z.tuple([comparisonSideCoverageSchema.nullish(),comparisonSideCoverageSchema.nullish()]).optional(),
    goal: analyzeConditionsSchema.optional(), verdicts: z.tuple([analysisConditionsResult.nullish(), analysisConditionsResult.nullish()]).optional() });
const payload = z.discriminatedUnion('kind', [
    z.object({ kind: z.literal('lineup'), draft: draftSchema.optional(), documents: documentListSchema }),
    z.object({ kind: z.literal('goal'), request: analyzeConditionsSchema }),
    z.object({ kind: z.literal('analysis'), result: analysisConditionsResult }),
    z.object({ kind: z.literal('inverse'), result: inverseResult }),
    z.object({ kind: z.literal('gear'), result: gearResult }),
    z.object({ kind: z.literal('party'), result: partyResult }),
    z.object({ kind: z.literal('kifu'), record: kifuSchema }),
    z.object({ kind: z.literal('batch'), run: batchRun }),
    comparison,
    z.object({ kind: z.literal('pvp'), record: pvpArchiveSchema }),
    z.object({ kind: z.literal('observation'), observation: observationSchema })
]);
export type Payload = z.infer<typeof payload>;
export type Comparison = z.infer<typeof comparison>;
export type Entry = { info: Info; payload: Payload };
const entry = z.object({ format: z.literal(workspaceFormat), version: z.literal(1), info: infoSchema, payload }).strict();
const fail = (message: string): never => { throw new Error(message); };
const object = (value: unknown): Record<string, unknown> =>
    value !== null && typeof value === 'object' && !Array.isArray(value) ? value as Record<string, unknown> : {};

export function supportedVersion(value: unknown) {
    const source = object(value);
    if (source.version !== 1) fail('지원하지 않는 저장 형식 버전입니다 (지원: 1).');
}

function canonicalRun(value: Run): Run {
    const checked = value.kind === 'kifu' ? fromKifu(value.record, value.record.live.parent)
        : fromBatch(value.snapshot, value.checkpoints.find(point => point.kind === 'entry')?.state);
    return checked ?? fail('기보 또는 일괄 실행의 원본과 관측 기록을 확인할 수 없습니다.');
}

export function comparableRun(value: Payload): Run | undefined {
    if (value.kind === 'batch') return value.run;
    if (value.kind === 'kifu') return fromKifu(value.record, value.record.live.parent);
}

function redactGear(input: GearOptimizationResult): GearOptimizationResult {
    // Account instance IDs are private on both the request and the result side. Use session-local
    // numeric labels because the Runtime DTO's existing validator checks integer strings.
    const chars = new Map<string, string>(), items = new Map<string, string>();
    const alias = (map: Map<string, string>, id: string) => {
        const known = map.get(id);
        if (known) return known;
        const next = String(map.size + 1); map.set(id, next); return next;
    };
    const char = (id: string) => alias(chars, id);
    const item = (id: string | null) => id === null ? null : alias(items, id);
    const assignment = (value: GearOptimizationResult['baseline']['assignment'][number]) =>
        ({ ...value, characterId: char(value.characterId), itemId: item(value.itemId) });
    const candidate = (value: GearOptimizationResult['baseline']) => ({
        ...value, assignment: value.assignment.map(assignment), changes: value.changes.map(change =>
            ({ ...change, characterId: char(change.characterId), before: item(change.before), after: item(change.after) })),
        // Diagnostic strings may contain source identifiers or paths. Keep typed evidence/counts, not messages.
        deferred: {}, evidence: value.evidence.kind === 'error'
            ? { ...value.evidence, message: '실행 오류 (개인 정보 제외)' }
            : value.evidence.kind === 'seed' ? { ...value.evidence, samples: value.evidence.samples.map(sample =>
                ({ ...sample, error: sample.error === null ? null : '실행 오류 (개인 정보 제외)' })) }
                : value.evidence.kind === 'seed_summary' ? value.evidence
                : { ...value.evidence, errors: value.evidence.errors.map(() => '실행 오류 (개인 정보 제외)') }
    });
    return {
        ...input, input: { ...input.input, actors: input.input.actors.map(actor =>
            ({ ...actor, characterId: char(actor.characterId) })), slots: input.input.slots.map(slot =>
            ({ ...slot, candidates: slot.candidates.map(item) })) },
        baseline: candidate(input.baseline), candidates: input.candidates.map(candidate),
        untested: input.untested.map(values => values.map(assignment))
    };
}

export function safePayload(value: unknown): Payload {
    const checked = payload.safeParse(value);
    if (!checked.success) fail('지원하는 작업 자료 형식이 아니거나 필수 필드가 손상되었습니다.');
    const parsed = checked.data!;
    if (parsed.kind === 'pvp') return { ...parsed, record: canonicalPvpArchive(parsed.record) };
    if (parsed.kind === 'party') return { ...parsed, result: redactParty(parsed.result) };
    if (parsed.kind === 'gear') return { ...parsed, result: redactGear(parsed.result) };
    if (parsed.kind === 'comparison') return { ...parsed, runs: parsed.runs.map(canonicalRun) as [Run, Run] };
    if (parsed.kind === 'batch') return { ...parsed, run: canonicalRun(parsed.run) as typeof parsed.run };
    return parsed;
}

export function versionInfo(value: Payload): Info['versions'] {
    const engine = value.kind === 'pvp' ? [...new Set(archiveRecords(value.record).flatMap(r=>r.runs.flatMap(run=>run.result?.evaluation?.engine?[run.result.evaluation.engine]:[])))].join(' / ')
        : value.kind === 'observation' ? value.observation.model?.engine : 'result' in value ? value.result.engine : value.kind === 'kifu' ? value.record.engine
        : value.kind === 'comparison' ? [...new Set(value.runs.flatMap(r => r.kind === 'kifu' ? [r.record.engine]
            : r.snapshot.provenance?.engine ? [r.snapshot.provenance.engine] : []))].join(' / ')
            : value.kind === 'batch' ? value.run.snapshot.provenance?.engine : undefined;
    const packs = (r: { entries: { pack: string; version: string }[] } | undefined) =>
        [...new Set(r?.entries.map(e => e.pack + ' ' + e.version) ?? [])].join(' / ');
    const content = value.kind === 'pvp' ? [...new Set(archiveRecords(value.record).map(r=>r.inventory.version.resource+' / '+r.inventory.version.hash))].join(' / ')
        : value.kind === 'gear' ? value.result.inventoryVersion.resource + ' / ' + value.result.inventoryVersion.hash
        : value.kind === 'kifu' ? packs(value.record.library) : value.kind === 'batch' ? packs(value.run.snapshot.provenance?.library)
        : value.kind === 'lineup' ? [...new Set(value.draft?.participants.flatMap(p => p.imported
            ? [p.imported.version.resource + ' / ' + p.imported.version.hash] : []) ?? [])].join(' / ') : undefined;
    return { workspace: 1, protocol: 1, engine: engine || undefined, content: content || undefined };
}

export function imported(value: unknown, documents: Document[]): { payload: Payload; name?: string; description?: string } {
    const source = object(value);
    if (source.format === workspaceFormat) {
        supportedVersion(source);
        const stored = entry.parse(source);
        if (stored.info.kind !== stored.payload.kind) fail('작업 종류와 내용이 일치하지 않습니다.');
        return { payload: safePayload(stored.payload), name: stored.info.name, description: stored.info.description };
    }
    if (source.format === sharedObservationFormat) return { payload: safePayload({ kind: 'observation', observation: source.observation }) };
    if (source.format === 'battlelab-kifu') {
        supportedVersion(source);
        return { payload: safePayload({ kind: 'kifu', record: source }) };
    }
    if (source.format === 'battlelab-run-comparison') {
        supportedVersion(source);
        const result = object(source.goal);
        const selected = z.tuple([run, run]).parse(source.runs);
        const goal = result.goals ? analyzeConditionsSchema.parse({ op: 'analyze_conditions', mode: 'seed',
            documents: selected[0].documents, goals: result.goals, constraints: result.constraints, horizon: { maxDepth: 0 } }) : undefined;
        return { payload: safePayload({ kind: 'comparison', runs: selected, basis: source.basis, modelCoverage: source.modelCoverage, goal, verdicts: result.verdicts }) };
    }
    if (source.format === 'battlelab-gear-optimization' || source.format === 'battlelab-party-optimization') supportedVersion(source);
    // Never persist the supplied request copy with a result. A5's validated response input omits inventory.
    const result = object(source.result ?? source);
    if (result.kind === 'party_optimization') return { payload: safePayload({ kind: 'party', result }) };
    if (result.kind === 'gear_optimization') return { payload: safePayload({ kind: 'gear', result }) };
    if (result.kind === 'analysis_conditions') return { payload: safePayload({ kind: 'analysis', result }) };
    if (result.kind === 'inverse_search') return { payload: safePayload({ kind: 'inverse', result }) };
    if (source.op === 'analyze_conditions' || object(source.request).op === 'analyze_conditions')
        return { payload: safePayload({ kind: 'goal', request: source.request ?? source }) };
    if ('participants' in source && 'actions' in source) {
        supportedVersion(source);
        return { payload: safePayload({ kind: 'lineup', draft: value, documents }) };
    }
    return fail('작업, 시나리오 초안, 분석 결과, 기보 또는 실행 비교 JSON을 선택하세요. 계정 원본은 여기서 가져오지 않습니다.');
}

export function encoded(value: unknown) {
    const raw = JSON.stringify(value);
    if (new TextEncoder().encode(raw).byteLength > maxBytes) fail('작업 한 항목은 최대 20 MB까지 저장하거나 가져올 수 있습니다.');
    return raw;
}

export function exportEntry(value: Entry) {
    if (value.payload.kind === 'observation') return encoded(exportObservation(value.payload.observation));
    return encoded({ format: workspaceFormat, version: 1, info: value.info, payload: safePayload(value.payload) });
}
