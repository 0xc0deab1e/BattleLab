import type { GrowthEdit } from '../contracts/specPreview';

export const growthSlots = ['weapon', 'accessory', 'helmet', 'armor', 'gloves', 'boots'] as const;
export const growthSlotNames: Record<string, string> = {
    weapon: '무기', accessory: '액세서리', helmet: '투구', armor: '갑옷', gloves: '장갑', boots: '신발'
};
export type GrowthItem = {
    itemId: string; slot: string | null; enhancement: number | null; breakthrough: number | null;
    subOptions: { id: number; level: number | null; baseLevel: number | null }[] | null;
};
type Choice = { item: string; kind: 'enhancement' | 'breakthrough' | 'reforge' | 'activate'; cap: number; row?: number; from?: number };
type Switches = Record<Choice['kind'], boolean>;
export const growthAxes = [
    ['speed', '속도'], ['attack', '공격력'], ['max_hp', '최대 HP'], ['defense', '방어력']
] as const;

export function boundedGrowthCandidates(items: GrowthItem[], switches: Switches, budget: number) {
    if (!Number.isInteger(budget) || budget < 1 || budget > 32) throw new Error('평가 수는 1~32개여야 합니다.');
    const axes: Choice[] = [];
    const add = (axis: Choice) => { if (switches[axis.kind] && axis.cap > 0) axes.push(axis); };
    for (const item of items) {
        const id = item.itemId;
        if (item.enhancement !== null) add({ item: id, kind: 'enhancement', from: item.enhancement, cap: 10 - item.enhancement });
        if (item.breakthrough !== null) add({ item: id, kind: 'breakthrough', from: item.breakthrough, cap: 4 - item.breakthrough });
        for (const [i, option] of (item.subOptions ?? []).slice(0, 4).entries())
            if (option.id > 0 && option.level !== null && option.baseLevel !== null)
                add({ item: id, kind: 'reforge', row: i + 1, cap: 5 - option.level });
        if (item.enhancement !== null && (item.enhancement === 10 || (item.enhancement < 10 && switches.enhancement)))
            add({ item: id, kind: 'activate', cap: 1 });
    }
    // Compact mixed-radix box. Probe isolated changes, the joint extreme, then
    // evenly spaced indices. Only conformance-checked Runtime rows are usable.
    const choices = axes.map(a => BigInt(a.cap + 1));
    const strides = choices.map((_, i) => choices.slice(0, i).reduce((a, b) => a * b, 1n));
    const total = choices.reduce((a, b) => a * b, 1n) - 1n;
    const indices = new Set<bigint>();
    const addIndex = (index: bigint) => {
        if (index > 0n && index <= total && indices.size < budget) indices.add(index);
    };
    if (total <= BigInt(budget)) {
        for (let i = 1n; i <= total; i++) addIndex(i);
    } else {
        addIndex(total);
        for (const [i, axis] of axes.entries()) {
            if (indices.size >= Math.max(1, Math.floor(budget / 2))) break;
            addIndex(strides[i] * BigInt(axis.cap));
        }
        for (let i = 1; i <= budget; i++) addIndex(total * BigInt(i) / BigInt(budget));
        for (let i = 1n; indices.size < budget; i++) addIndex(i);
    }
    const candidates = [...indices].map(index => {
        const edits = new Map<string, GrowthEdit>();
        for (const [i, axis] of axes.entries()) {
            const step = Number((index / strides[i]) % choices[i]);
            if (!step) continue;
            const edit = edits.get(axis.item) ?? { itemId: axis.item, growth: {} };
            if (axis.kind === 'reforge') (edit.growth.reforge ??= []).push({ row: axis.row!, increments: step });
            else if (axis.kind === 'activate') edit.growth.activate = true;
            else edit.growth[axis.kind] = axis.from! + step;
            edits.set(axis.item, edit);
        }
        return [...edits.values()];
    });
    return { total, candidates };
}
