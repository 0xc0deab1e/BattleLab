import { z } from 'zod';
const skillLevel = z.int().min(1).max(5);
const slotProfile = z.strictObject({
    id: z.string().trim().min(1).max(64), effectiveLevel: z.int().min(1).max(120).optional(),
    transcendence: z.int().min(0).max(100).optional(),
    skills: z.strictObject({ first: skillLevel.optional(), second: skillLevel.optional(), ultimate: skillLevel.optional() }).optional()
});
export const profileInput = z.strictObject({
    slots: z.array(z.array(slotProfile).min(1).max(12)).length(4).optional(),
    accountProfiles: z.array(z.strictObject({
        id: z.string().trim().min(1).max(64), archiveLevel: z.int().min(0).max(10000).optional(),
        gifts: z.record(z.string().regex(/^[1-9]\d*$/).refine(id=>Number(id)<=2147483647), z.int().min(1).max(100)).refine(map=>Object.keys(map).length<=128).optional()
    })).min(1).max(12).optional()
}).refine(config=>[...(config.slots??[]),...(config.accountProfiles?[config.accountProfiles]:[])].every(rows=>
    new Set(rows.map(row=>row.id)).size===rows.length),'같은 축의 후보 ID는 서로 달라야 합니다.');
export type Profiles = z.infer<typeof profileInput>;
export type SlotProfile = z.infer<typeof slotProfile>;
export type AccountProfile = NonNullable<Profiles['accountProfiles']>[number];
