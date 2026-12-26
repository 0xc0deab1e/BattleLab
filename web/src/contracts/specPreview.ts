import { z } from 'zod';
export const importProgressSchema = z.object({ earnedLevel: z.int(), effectiveLevel: z.int(), maximumLevel: z.int(),
    transcendence: z.int(), displayStars: z.int(), plusSteps: z.int() });
const status = z.enum(['SnapshotEquipped', 'SnapshotInventory', 'ConformsToCheckedRules',
    'CheckedGrowthProjection', 'RejectedByCheckedRules', 'Undetermined']);
export const specEvidence = z.object({ status, diagnostics: z.array(z.string()) });
export const breakthroughSchema = z.int().min(0).max(4);
export const equipmentRankSchema = z.object({ stars: z.int().positive().optional(),
    enhancement: z.int().nonnegative().optional(), breakthrough: breakthroughSchema.optional() });
export const equipmentRanksSchema = z.record(z.string(), equipmentRankSchema);
const equippedEffects = {
    equipment: z.array(z.string()).optional(), sharedEquipment: z.array(z.string()).optional(),
    equipmentRanks: equipmentRanksSchema.optional()
};
const reforgeIncrement = z.object({ row: z.int().positive(), increments: z.int().positive() });
export const growthLimits = z.object({
    enhancements: z.array(z.int().nonnegative()),
    breakthroughs: z.array(z.int().nonnegative()),
    remainingReforges: z.int().nonnegative().nullable(),
    reforgeRows: z.array(reforgeIncrement.extend({
        increasingAxis: z.enum(['speed', 'attack', 'max_hp', 'defense']).nullish()
    })).max(4),
    activation: z.object({ enhancement: z.int().nonnegative(), reforges: z.int().nonnegative() }).nullable(),
    unresolved: z.record(z.string(), z.array(z.string()))
});
export type GrowthLimits = z.infer<typeof growthLimits>;
const previewRow = specEvidence.extend({
    ...equippedEffects,
    kind: z.enum(['equipped', 'reassignment', 'ascension', 'growth', 'growth_reassignment', 'equipment_growth']), complete: z.boolean(),
    growth: z.object({ battleReady: z.boolean(), slot: z.string(), activated: z.boolean(),
        reforge: z.array(reforgeIncrement).max(4) }).optional(),
    characterGrowth: z.object({
        progress: importProgressSchema,
        levels: z.record(z.string(), z.int().min(1).max(5)).optional(),
        battleReady: z.boolean().optional(), fusionLevel: z.int().nullish(),
        ...equippedEffects
    }).optional(),
    stats: z.record(z.string(), z.string()).nullable(),
    displayPower: z.object({ value: z.int(), complete: z.boolean() }).nullish(),
    gear: z.array(z.object({ definitionId: z.int(), name: z.string().nullable(), slot: z.string().nullable(),
        enhancement: z.int().nullable(), breakthrough: z.int().nullable(), singularity: z.int().nullish() }))
});
export const specPreviewResult = z.object({
    position: z.int().positive(), definitionId: z.int(), effectiveDefinitionId: z.int(),
    levelCaps: z.array(z.object({ limitBreak: z.int(), maximumLevel: z.int(), modifierPermille: z.int(), assemblyFallback: z.boolean() })),
    ranks: z.array(z.object({ internalRank: z.int(), displayStars: z.int(), plusSteps: z.int(), passiveSkillRank: z.int() })),
    fusionStatRows: z.array(z.int().nonnegative()).optional(),
    rows: z.array(previewRow).max(6),
    growthCandidates: z.array(previewRow).max(32).optional()
});
export type SpecPreviewResult = z.infer<typeof specPreviewResult>;
export type GearGrowth = { enhancement?: number; breakthrough?: number; activate?: boolean;
    reforge?: { row: number; increments: number }[] };
export type GrowthEdit = { itemId: string; growth: GearGrowth };
export type SpecPreviewRequest = { position: number; swapItemId?: string; previewAscension?: boolean;
    projectedEffectiveLevel?: number; projectedRank?: number;
    projectedSkills?: Partial<Record<'first' | 'second' | 'ultimate', number>>;
    projectedFusionLevel?: number; projectedExclusiveEnhancement?: number; projectedTalismanEnhancement?: number;
    equipmentGrowth?: GearGrowth; growthCandidates?: GrowthEdit[][] };
