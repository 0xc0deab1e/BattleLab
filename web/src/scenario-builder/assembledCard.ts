import { z } from 'zod';
import type { OuterplaneImport, OwnedCharacter } from '../contracts/protocol';
import { equipmentRankSchema } from '../contracts/specPreview';
import { statFields } from './statObservation';
import { teamTalismanPattern } from './draft';

export const maxAssembledCardBytes = 32 * 1024;
const decimal = z.string().max(40).regex(/^-?\d+(?:\.\d+)?$/);
const whole = z.string().max(10).regex(/^\d+$/).refine(value => Number(value) <= 2_147_483_647);
const positive = decimal.refine(value => Number(value) > 0);
const token = z.string().max(128).regex(/^[a-zA-Z0-9][a-zA-Z0-9_.-]*$/)
    .refine(value => !['constructor', 'prototype', '__proto__'].includes(value));
const id = z.int().positive();
const level = z.int().min(1).max(5);
const statsSchema = z.strictObject({
    max_hp: whole.refine(value => Number(value) > 0),
    attack: whole,
    defense: whole,
    speed: positive,
    critical_rate: decimal.optional(),
    critical_damage: decimal.optional(),
    effectiveness: decimal.optional(),
    resilience: decimal.optional(),
    penetration: decimal.optional(),
    damage_increase: decimal.optional(),
    break_damage_bonus: whole.optional(),
    revenge_set_tier: z.enum(['0', '1', '2']).optional(),
    patience_set_tier: z.enum(['0', '1', '2']).optional(),
    swiftness_set_tier: z.enum(['0', '1', '2']).optional(),
    fortification_charges: z.enum(['0', '1', '2']).optional(),
    weakness_damage_bonus: whole.optional(),
    augmentation_damage_bonus: whole.optional(),
    exclusive_kill_ap: whole.refine(value => Number(value) <= 20).optional(),
    exclusive_hit_ap: whole.refine(value => Number(value) <= 10).optional(),
    armor_entry_ap: whole.refine(value => Number(value) <= 25).optional(),
    armor_entry_immunity: z.enum(['0', '1']).optional(),
    lifesteal: whole.refine(value => Number(value) <= 1000).optional(),
    counter_rate: whole.refine(value => Number(value) <= 1000).optional(),
    armor_damage_reduction: z.enum(['0', '300']).optional(),
    team_talisman: z.string().max(512).regex(teamTalismanPattern).optional(),
    damage_reduction: decimal.optional(),
    critical_damage_reduction: decimal.optional(),
    final_damage_increase: decimal.optional(),
    final_damage_reduction: decimal.optional()
});
const rankSchema = equipmentRankSchema.strict();

export const assembledCardSchema = z.strictObject({
    format: z.literal('battlelab-outerplane-assembled-card'),
    version: z.literal(1),
    source: z.literal('stat-assembly'),
    units: z.literal('battlelab-dsl-v1'),
    dataVersion: z.strictObject({ schema: id, resource: token, hash: token }),
    content: z.strictObject({ pack: z.literal('outerplane'), version: token, definition: token }),
    identity: z.strictObject({ definitionId: id, effectiveDefinitionId: id, fusionDefinitionId: id.nullable() }),
    progress: z.strictObject({ earnedLevel: id, effectiveLevel: id, maximumLevel: id, transcendence: z.int().nonnegative(),
        displayStars: id, plusSteps: z.int().min(0).max(10) }),
    stats: statsSchema,
    skillLevels: z.tuple([level.nullable(), level.nullable(), level.nullable()]),
    levels: z.record(token, level),
    effects: z.array(z.strictObject({ id: token, rank: rankSchema.optional(), shared: z.boolean() })).max(32),
    complete: z.boolean(),
    diagnosticCount: z.int().nonnegative()
}).superRefine((card, context) => {
    if (new Set(card.effects.map(effect => effect.id)).size !== card.effects.length)
        context.addIssue({ code: 'custom', path: ['effects'], message: '효과 ID 중복' });
    if (JSON.stringify(Object.values(card.levels).sort()) !== JSON.stringify(card.skillLevels.filter(level => level !== null).sort()))
        context.addIssue({ code: 'custom', path: ['levels'], message: '스킬 강화 요약과 스킬별 강화가 다릅니다.' });
    if (card.progress.effectiveLevel > card.progress.maximumLevel || card.progress.earnedLevel > card.progress.maximumLevel)
        context.addIssue({ code: 'custom', path: ['progress'], message: '최대 레벨 초과' });
});
export type AssembledCard = z.infer<typeof assembledCardSchema>;

const allowedStats = [...statFields.map(([key]) => key), 'final_damage_increase', 'final_damage_reduction', 'team_talisman',
    'exclusive_kill_ap', 'exclusive_hit_ap', 'armor_entry_ap', 'armor_entry_immunity', 'lifesteal', 'counter_rate', 'armor_damage_reduction', 'revenge_set_tier', 'patience_set_tier', 'swiftness_set_tier', 'fortification_charges', 'weakness_damage_bonus', 'augmentation_damage_bonus'] as const;

export function assembleCard(row: OwnedCharacter, version: OuterplaneImport['version'], contentVersion: string): AssembledCard {
    const answer = assembledCardSchema.safeParse({
        format: 'battlelab-outerplane-assembled-card', version: 1, source: 'stat-assembly', units: 'battlelab-dsl-v1',
        dataVersion: version, content: { pack: 'outerplane', version: contentVersion, definition: row.contentId },
        identity: { definitionId: row.definitionId, effectiveDefinitionId: row.effectiveDefinitionId, fusionDefinitionId: row.fusionDefinitionId },
        progress: row.progress,
        stats: Object.fromEntries(allowedStats.flatMap(key => row.stats?.[key] === undefined ? [] : [[key, row.stats[key]]])),
        skillLevels: row.skillLevels, levels: row.levels, complete: row.complete, diagnosticCount: row.diagnostics.length,
        effects: row.equipment.map(id => ({ id, rank: row.equipmentRanks?.[id], shared: row.sharedEquipment?.includes(id) ?? false }))
    });
    if (!answer.success) throw new Error('등록된 캐릭터 정의, 계산 스탯, 성장 및 일관된 스킬 강화 정보가 있어야 카드로 내보낼 수 있습니다.');
    return answer.data;
}

export function parseAssembledCard(text: string): AssembledCard {
    if (new TextEncoder().encode(text).byteLength > maxAssembledCardBytes)
        throw new Error('조립 카드는 32 KiB 이하의 JSON 파일이어야 합니다.');
    let value: unknown;
    try { value = JSON.parse(text); } catch { throw new Error('카드를 JSON으로 읽을 수 없습니다.'); }
    if (!value || typeof value !== 'object' || !('format' in value) || value.format !== 'battlelab-outerplane-assembled-card')
        throw new Error('BattleLab의 조립 카드 파일이 아닙니다. 계정 원본과 게임 화면 관측 파일은 다른 입력입니다.');
    if (!('version' in value) || value.version !== 1) throw new Error('지원하지 않는 조립 카드 버전입니다.');
    const parsed = assembledCardSchema.safeParse(value);
    if (!parsed.success)
        throw new Error('조립 카드의 공개 ID, 스탯, 강화 또는 지원 필드를 확인하세요: ' + (parsed.error.issues[0]?.path.join('.') || '카드 구조'));
    return parsed.data;
}

// Adapt only at the existing roster-to-participant boundary. No roster position
// or inventory identity is reconstructed from a portable card.
export function cardCharacter(card: AssembledCard, name: string): OwnedCharacter {
    return {
        position: 0, ...card.identity, name, variant: null, contentId: card.content.definition,
        evidence: 'ImportedAssembledCard', stats: card.stats, progress: card.progress,
        skillLevels: card.skillLevels, levels: card.levels, equipment: card.effects.map(effect => effect.id),
        equipmentRanks: Object.fromEntries(card.effects.flatMap(effect => effect.rank ? [[effect.id, effect.rank]] : [])),
        sharedEquipment: card.effects.filter(effect => effect.shared).map(effect => effect.id),
        gear: [], complete: card.complete,
        diagnostics: card.diagnosticCount ? [{ code: 'assembled-card-original-diagnostics', impact: '원본 조립 단계에 진단이 있었습니다.' }] : [],
        assumptions: [], unsupported: []
    };
}
