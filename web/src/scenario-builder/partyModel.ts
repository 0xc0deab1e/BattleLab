import { partyRequest, type Catalog, type Document, type PartyOptimizationRequest as Request, type PartyOptimizationResult as Result } from '../contracts/protocol';
import { generateFighter, generateScenario, type Draft, type Participant } from './draft';

export type Candidate = { id: string; instance: string; participant: Participant; label: string };
export type Slot = { actorId: string; candidates: Candidate[] };

export function integer(value: string, min: number, max: number) {
    if (!/^\d+$/.test(value) || +value < min || +value > max) throw new Error(`${min}~${max} 범위의 정수를 입력하세요.`);
    return +value;
}
export function probability(value: string) {
    if (!/^\d+(\.\d{1,6})?$/.test(value) || +value <= 0 || +value > 100) throw new Error('성공 기준은 0 초과 100 이하입니다.');
    const [whole, places = ''] = value.split('.');
    return { numerator: BigInt(whole + places).toString(), denominator: (100n * 10n ** BigInt(places.length)).toString() };
}
export function parseSeeds(value: string) {
    const seeds = value.trim().split(/[\s,]+/).map(raw => {
        if (!/^\d+$/.test(raw) || BigInt(raw) > 18446744073709551615n) throw new Error('Seed는 부호 없는 64비트 정수입니다.');
        return BigInt(raw).toString();
    });
    if (seeds.length > 64 || new Set(seeds).size !== seeds.length) throw new Error('서로 다른 Seed 1~64개를 입력하세요.');
    return seeds;
}
export function actionPolicy(kind: Request['policy']['kind'], draft: Draft): Request['policy'] {
    if (kind !== 'priorities') return { kind };
    const actors = [...new Set(draft.actions.map(row => row.actor))].map(actorId => ({ actorId,
        choices: draft.actions.filter(row => row.actor === actorId).map(row => ({
            skillId: row.skill, burstLevel: +row.burst, targets: row.targets.trim().split(/\s+/).filter(Boolean)
        })) }));
    if (!actors.length || actors.some(row => row.choices.length > 16)) throw new Error('참가자당 1~16개의 빌더 행동이 필요합니다.');
    return { kind, actors };
}
export function stableParticipant(source: Participant, slot: Participant): Participant {
    return { ...source, id: slot.id, team: slot.team, weaknessGauge: slot.weaknessGauge, initialWeaknessGauge: slot.initialWeaknessGauge };
}
export function partySlots(draft: Draft, teamId: string, slots: Slot[], catalog: Catalog, instances: boolean): Request['slots'] {
    if (!slots.length || slots.length > 6 || new Set(slots.map(slot => slot.actorId)).size !== slots.length ||
        slots.some(slot => slot.candidates.length < 1 || slot.candidates.length > 16) ||
        slots.reduce((size, slot) => size * slot.candidates.length, 1) > 256)
        throw new Error('교체 슬롯 1~6개, 슬롯당 후보 1~16개, 후보 곱 256개 이하가 필요합니다.');
    return slots.map(slot => {
        const actor = draft.participants.find(p => p.id === slot.actorId && p.team === teamId);
        if (!actor) throw new Error(`${slot.actorId}: 현재 탐색 진영의 슬롯이 아닙니다.`);
        return { actorId: actor.id, candidates: slot.candidates.map(row => ({
            id: row.id, definitionId: row.participant.definition,
            ...(instances ? { instanceId: row.instance } : {}),
            fighter: generateFighter(stableParticipant(row.participant, actor), catalog, false, draft.mode)
        })) };
    });
}

export function applyParty(before: Draft, catalog: Catalog, request: Request, slots: Slot[],
    chosen: Result['baseline']): Draft {
    if (chosen.verdict === 'execution_error') throw new Error('실행 오류가 있는 후보는 적용할 수 없습니다.');
    const participants = before.participants.map(actor => {
        const option = chosen.assignment.find(row => row.actorId === actor.id && row.teamId === actor.team);
        const target = request.slots.find(slot => slot.actorId === actor.id && actor.team === request.teamId);
        if (!target) return actor;
        if (!option?.candidateId) throw new Error('평가 결과에서 교체 슬롯을 확인할 수 없습니다.');
        const row = slots.find(slot => slot.actorId === actor.id)?.candidates.find(candidate => candidate.id === option.candidateId);
        const searched = target.candidates.find(candidate => candidate.id === option.candidateId);
        if (!row || !searched || searched.definitionId !== option.definitionId ||
            (searched.instanceId !== undefined && searched.instanceId !== option.instanceId))
            throw new Error('선택한 평가의 후보 정의 또는 인스턴스가 다릅니다.');
        const replacement = stableParticipant(row.participant, actor);
        if (generateFighter(replacement, catalog, false, before.mode) !== searched.fighter) throw new Error('적용할 전투 입력이 평가 때의 후보와 다릅니다.');
        return replacement;
    });
    if (chosen.assignment.filter(row => row.candidateId !== null).length !== request.slots.length)
        throw new Error('선택한 평가의 교체 슬롯 수가 다릅니다.');
    const after = { ...before, participants };
    generateScenario(after, catalog); // Preserve, and verify, the user's existing recorded actions.
    return after;
}

export function redactParty(result: Result): Result {
    // Keep opaque identity equality, never serialize an account ID from a caller-supplied report.
    const aliases = new Map<string, string>();
    function alias(id: string) {
        if (!aliases.has(id)) aliases.set(id, 'instance-' + (aliases.size + 1));
        return aliases.get(id)!;
    }
    const nullable = (id: string | null) => id === null ? null : alias(id);
    const input = partyRequest.parse(result.input);
    const safeInput = { ...input, baselineInstances: input.baselineInstances && Object.fromEntries(
        Object.entries(input.baselineInstances).map(([actor, id]) => [actor, alias(id)])),
        slots: input.slots.map(slot => ({ ...slot, candidates: slot.candidates.map(row =>
            ({ ...row, instanceId: row.instanceId === undefined ? undefined : alias(row.instanceId) })) })) };
    const assignment = (rows: Result['baseline']['assignment']) => rows.map(row => ({ ...row, instanceId: nullable(row.instanceId) }));
    const message = '실행 오류 (저장 시 상세 제외)';
    const candidate = (row: Result['baseline']) => ({
        ...row, assignment: assignment(row.assignment), changes: row.changes.map(change => ({
            ...change, beforeInstanceId: nullable(change.beforeInstanceId), afterInstanceId: nullable(change.afterInstanceId)
        })), evidence: row.evidence.kind === 'error' ? { ...row.evidence, message } :
            row.evidence.kind === 'seed' ? { ...row.evidence, samples: row.evidence.samples.map(sample =>
                ({ ...sample, error: sample.error === null ? null : message })) } :
                row.evidence.kind === 'seed_summary' ? row.evidence : { ...row.evidence, errors: row.evidence.errors.map(() => message) }
    });
    return { ...result, input: safeInput, baseline: candidate(result.baseline),
        candidates: result.candidates.map(candidate), untested: result.untested.map(assignment) };
}

export const sameDocuments = (a: Document[] | undefined, b: Document[] | undefined) =>
    a === b || !!a && !!b && a.length === b.length && a.every((doc, i) => doc.file === b[i].file && doc.source === b[i].source);
