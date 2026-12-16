import { z } from 'zod';
export const importProgressSchema = z.object({ earnedLevel: z.int(), effectiveLevel: z.int(), maximumLevel: z.int(),
    transcendence: z.int(), displayStars: z.int(), plusSteps: z.int() });
const status = z.enum(['SnapshotEquipped', 'SnapshotInventory', 'ConformsToCheckedRules',
    'CheckedGrowthProjection', 'RejectedByCheckedRules', 'Undetermined']);
export const specEvidence = z.object({ status, diagnostics: z.array(z.string()) });
const previewRow = specEvidence.extend({
    kind: z.enum(['equipped', 'reassignment', 'ascension', 'growth', 'growth_reassignment', 'equipment_growth']), complete: z.boolean(),
    growth: z.object({ battleReady: z.boolean(), slot: z.string(), activated: z.boolean(),
        reforge: z.array(z.object({ row: z.int().positive(), increments: z.int().positive() })).max(4) }).optional(),
    characterGrowth: z.object({
        progress: importProgressSchema,
        levels: z.record(z.string(), z.int().min(1).max(5)).optional()
    }).optional(),
    stats: z.record(z.string(), z.string()).nullable(),
    displayPower: z.object({ value: z.int(), complete: z.boolean() }).nullish(),
    gear: z.array(z.object({ definitionId: z.int(), name: z.string().nullable(), slot: z.string().nullable(),
        enhancement: z.int().nullable(), breakthrough: z.int().nullable() }))
});
export const specPreviewResult = z.object({
    position: z.int().positive(), definitionId: z.int(), effectiveDefinitionId: z.int(),
    levelCaps: z.array(z.object({ limitBreak: z.int(), maximumLevel: z.int(), modifierPermille: z.int(), assemblyFallback: z.boolean() })),
    ranks: z.array(z.object({ internalRank: z.int(), displayStars: z.int(), plusSteps: z.int(), passiveSkillRank: z.int() })),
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
    equipmentGrowth?: GearGrowth; growthCandidates?: GrowthEdit[][] };
