import type { Participant } from './draft';

export type EquipmentState = Pick<Participant, 'equipment' | 'equipmentRanks' | 'sharedEquipment'>;
type Rank = NonNullable<EquipmentState['equipmentRanks']>[string];

function capture(p: EquipmentState): EquipmentState {
    return {
        equipment: [...p.equipment],
        equipmentRanks: p.equipmentRanks && Object.fromEntries(Object.entries(p.equipmentRanks).map(([id, rank]) => [id, { ...rank }])),
        sharedEquipment: p.sharedEquipment && [...p.sharedEquipment]
    };
}

export function equipmentPatch(p: Participant, next: EquipmentState): Partial<Participant> {
    const baseline = p.equipmentBaseline ?? capture(p);
    if (JSON.stringify(capture(next)) === JSON.stringify(baseline)) return { ...capture(baseline), equipmentBaseline: undefined };
    return { ...next, equipmentBaseline: baseline };
}

export function restoreEquipment(p: Participant): Partial<Participant> {
    return p.equipmentBaseline ? { ...capture(p.equipmentBaseline), equipmentBaseline: undefined } : {};
}

export type ExclusiveFamily = { base: string; legacy?: string; older?: string[]; shared?: boolean };
export const familyIds = ({ base, legacy, older }: ExclusiveFamily) => [base, ...(legacy ? [legacy] : []), ...(older ?? [])];

/**
 * Recognize Outerplane's canonical ID convention only when corroborated by a
 * loaded unlock or imported gear. Other/manual IDs remain separate conditions.
 */
export function exclusiveFamilies(unit: string, registeredOuterplane: boolean, available: Iterable<string>, shared: ReadonlySet<string> = new Set()): ExclusiveFamily[] {
    if (!registeredOuterplane) return [];
    const ids = new Set(available);
    const bases = [unit + '-ee', ...(unit === 'core-fusion-lisha' ? ['lisha-ee'] : [])];
    return bases.flatMap(base => {
        const legacy = base + '-plus10';
        const older = base === 'summer-knights-dream-ember-ee' && ids.has('summer-ember-ee-plus10') ? ['summer-ember-ee-plus10'] : [];
        return ids.has(base) || ids.has(legacy) || older.length ? [{
            base, legacy: ids.has(legacy) ? legacy : older[0], older, shared: shared.has(base)
        }] : [];
    });
}

export function exclusiveRank(p: EquipmentState, family: ExclusiveFamily): Rank | undefined {
    const onBase = p.equipment.includes(family.base);
    const onLegacy = familyIds(family).slice(1).some(id => p.equipment.includes(id));
    if (!onBase && !onLegacy) return undefined;
    const rank = p.equipmentRanks?.[family.base] ?? familyIds(family).slice(1).map(id => p.equipmentRanks?.[id]).find(Boolean);
    return { ...rank, enhancement: onLegacy ? Math.max(10, rank?.enhancement ?? 0) : rank?.enhancement };
}

function replace(p: Participant, remove: string[], add: string[], ranks: Record<string, Rank>, shared: string[]) {
    const retainedRanks = Object.fromEntries(Object.entries(p.equipmentRanks ?? {}).filter(([id]) => !remove.includes(id)));
    const sharedIds = [...(p.sharedEquipment ?? []).filter(id => !remove.includes(id)), ...shared];
    return equipmentPatch(p, {
        equipment: [...new Set([...p.equipment.filter(id => !remove.includes(id)), ...add])],
        equipmentRanks: { ...retainedRanks, ...ranks },
        sharedEquipment: p.sharedEquipment !== undefined || shared.length ? [...new Set(sharedIds)] : undefined
    });
}

export function setExclusive(p: Participant, families: ExclusiveFamily[], family?: ExclusiveFamily, rank?: Rank) {
    const ids = families.flatMap(familyIds);
    if (!family) return replace(p, ids, [], {}, []);
    // Match Outerplane Import: one ranked canonical ID, plus the existing
    // compatibility gate at +10. Old +10 unlocks replace the same key in DSL.
    const enhancement = rank?.enhancement;
    const add = [family.base, ...(family.legacy && enhancement !== undefined && enhancement >= 10 ? [family.legacy] : [])];
    return replace(p, ids, add, rank ? { [family.base]: { ...rank } } : {}, family.shared ? [family.base] : []);
}

export function setSharedEquipment(p: Participant, slot: string[], id?: string, rank?: Rank) {
    return replace(p, slot, id ? [id] : [], id && rank ? { [id]: rank } : {}, id ? [id] : []);
}

export function setOtherEquipment(p: Participant, id: string, active: boolean) {
    const rank = p.equipmentRanks?.[id] ?? p.equipmentBaseline?.equipmentRanks?.[id];
    return replace(p, [id], active ? [id] : [], active && rank ? { [id]: rank } : {}, []);
}
