import { z } from 'zod';
import { multiPartyRequest, type JointOptimizationRequest, type MultiPartyOptimizationResult } from '../contracts/protocol';
import { draftSchema, type Draft } from './draft';
import type { GearSession } from './GearAnalysis';

export type MultiRequest = z.input<typeof multiPartyRequest>;
export type MultiSettings = Pick<MultiRequest, 'goal' | 'characterReuse' | 'equipmentReuse' | 'maxAssignments'>;
export type BattleInput = { id: string; weight?: number; draft: Draft; request: z.infer<typeof multiPartyRequest.shape.battles.element>['request'] };
export type Assignment = MultiPartyOptimizationResult['assignments'][number];
export const defaults: MultiSettings = { goal: 'all_success', characterReuse: 'forbid', equipmentReuse: 'forbid', maxAssignments: 256 };
const fileFormat = 'battlelab-multi-party';
const savedBattle = multiPartyRequest.shape.battles.element.extend({ draft: draftSchema, weight: z.number().optional() });
const savedPlan = multiPartyRequest.omit({ battles: true, op: true }).extend({
    format: z.literal(fileFormat), version: z.literal(1), inventoryHash: z.string().regex(/^[0-9a-f]{64}$/),
    battles: z.array(savedBattle).min(1).max(8)
}).strict();

export function inventoryInput(session: GearSession): JointOptimizationRequest['inventory'] {
    const { files, version, overrides } = session.input;
    return { files, version, overrides };
}
async function inventoryFingerprint(session: GearSession) {
    // Do not put account files or raw instance identifiers in the save. Require identical
    // normalized inputs on re-open before resolving anonymous ordinals back to their instances.
    const input = inventoryInput(session);
    const sorted = { ...input, files: [...input.files].sort((a,b) => a.file < b.file ? -1 : a.file > b.file ? 1 : 0) };
    const bytes = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(JSON.stringify(sorted)));
    return [...new Uint8Array(bytes)].map(byte => byte.toString(16).padStart(2, '0')).join('');
}
function alias(ids: string[], mode: 'enco' | 'deco') {
    return (id: string) => {
        if (mode === 'enco') {
            const index = ids.indexOf(id);
            if (index >= 0) return String(index + 1);
        } else if (/^[1-9][0-9]*$/.test(id) && ids[Number(id)-1] !== undefined) {
            return ids[Number(id)-1];
        }
        throw new Error('현재 인벤토리에서 저장된 후보를 확인할 수 없습니다.');
    };
}
function mapResources(request: z.infer<typeof multiPartyRequest.shape.battles.element>['request'], session: GearSession, mode: 'enco' | 'deco') {
    const inventory = session.result.inventory;
    if (!inventory) throw new Error('보유 장비 인벤토리가 필요합니다.');
    const character = alias(inventory.characters.map(row => row.characterId), mode);
    const equipment = alias(inventory.items.map(row => row.itemId), mode);
    const existing = request.party.baselineInstances ?? {};
    return { ...request, party: { ...request.party,
        baselineInstances: Object.fromEntries(Object.entries(existing).map(([actor,id]) => [actor, character(id)])),
        slots: request.party.slots.map(slot => ({ ...slot, candidates: slot.candidates.map(candidate => ({ ...candidate,
            instanceId: candidate.instanceId === undefined ? undefined : character(candidate.instanceId)
        })) }))
    }, slots: request.slots.map(slot => ({ ...slot, candidates: slot.candidates.map(id => id === null ? null : equipment(id)) })) };
}

export async function saveMultiPlan(settings: MultiSettings, battles: BattleInput[], session: GearSession) {
    const rows = battles.map(({ draft, request, ...row }) => ({
        ...row, draft, request: mapResources(request,session,'enco')
    }));
    return JSON.stringify(savedPlan.parse({ ...settings, format: fileFormat, version: 1,
        inventoryHash: await inventoryFingerprint(session), battles: rows }), null, 2);
}
export async function openMultiPlan(text: string, session: GearSession) {
    const { battles, inventoryHash, format: _, version: _version, ...settings } = savedPlan.parse(JSON.parse(text));
    if (inventoryHash !== await inventoryFingerprint(session))
        throw new Error('저장할 때 사용한 것과 같은 계정 인벤토리를 먼저 불러오세요.');
    if (new Set(battles.map(row => row.id)).size !== battles.length)
        throw new Error('전투 이름은 서로 달라야 합니다.');
    return { settings, battles: battles.map(({ request, ...row }) => ({...row,
        request: mapResources(request,session,'deco')
    })) };
}

export function reuseConflicts(report: MultiPartyOptimizationResult, assignment: Assignment, battles: BattleInput[]) {
    const characters = new Map<string, string[]>(), equipment = new Map<string,string[]>();
    const put = (map: Map<string,string[]>, id: string, battle: string) => {
        if (!map.get(id)?.includes(battle)) map.set(id,[...(map.get(id) ?? []),battle]);
    };
    for (const choice of assignment.choices) {
        const candidate = report.battles.find(row => row.id === choice.battleId)?.candidates.find(row => row.index === choice.candidateIndex);
        const team = battles.find(row => row.id === choice.battleId)?.request.party.teamId;
        for (const row of candidate?.party ?? []) if (row.teamId === team && row.instanceId) put(characters,row.instanceId,choice.battleId);
        for (const item of candidate?.equippedItemIds ?? []) put(equipment,item,choice.battleId);
    }
    return { characters: [...characters].filter(([,rows]) => rows.length > 1),
        equipment: [...equipment].filter(([,rows]) => rows.length > 1) };
}
