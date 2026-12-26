import { z } from 'zod';

const amount = z.int().nonnegative().max(1_000_000_000);
const material = z.object({ item: z.object({ id: z.string().regex(/^\d+$/), name: z.object({ kr: z.string() }) }), count: amount });
const step = z.object({ level: amount, gold: amount });
const tiers = <T extends z.ZodType>(row: T) => z.object({ '1': z.array(row), '2': z.array(row), '3': z.array(row) });
export const growthTable = z.object({
    xpCurve: z.array(amount), affinityCurve: z.array(amount),
    limitBreak: tiers(z.object({ fromLevel: amount, toLevel: amount, pieces: amount, gold: amount })),
    skillUpgrade: tiers(step.extend({ manuals: z.array(material) })),
    specialEquip: z.object({ ee: z.array(step.extend({ materials: z.array(material) })),
        talisman: z.array(step.extend({ materials: z.array(material) })) }),
    fusion: z.array(z.object({ baseId: z.string(), fusionId: z.string(), requiredStar: amount,
        levels: z.array(z.object({ level: amount, cost: material })) }))
});
export const growthKinds = ['level', 'affinity', 'limit', 'skill', 'ee', 'talisman', 'fusion'] as const;
export type GrowthKind = typeof growthKinds[number];
export type GrowthTable = z.infer<typeof growthTable>;
type Cost = { id: string; name: string; count: number };

export function projectGrowth(table: GrowthTable, kind: GrowthKind, from: number, to: number,
    rarity: '1' | '2' | '3', hero: string): Cost[] {
    if (!Number.isInteger(from) || !Number.isInteger(to) || from < 0 || to < from || to > 120)
        throw new Error('현재·목표 단계 범위를 확인하세요.');
    if (kind === 'level' || kind === 'affinity') {
        const curve = kind === 'level' ? table.xpCurve : table.affinityCurve;
        if (from < 1 || to > curve.length || curve.slice(from - 1, to).some((x,i,a) => i > 0 && x < a[i-1]))
            throw new Error('단계를 지원하는 누적 경험치 표가 없습니다.');
        return [{ id: kind, name: kind === 'level' ? '캐릭터 경험치' : '애정도 경험치', count: curve[to-1] - curve[from-1] }];
    }
    const costs = new Map<string, Cost>();
    const add = (id: string, name: string, count: number) => costs.set(id, { id, name, count: (costs.get(id)?.count ?? 0) + count });
    const addMaterials = (rows: { item: { id: string; name: { kr: string } }; count: number }[]) =>
        rows.forEach(({ item, count }) => add(item.id, item.name.kr, count));
    if (kind === 'limit') {
        const caps = [100, 105, 110, 120];
        const first = caps.indexOf(from), last = caps.indexOf(to);
        if (first < 0 || last < 0) throw new Error('돌파 상한은 100·105·110·120 중에서 선택하세요.');
        for (let i = first; i < last; i++) {
            const rows = table.limitBreak[rarity].filter(r => r.fromLevel === caps[i] && r.toLevel === caps[i+1]);
            if (rows.length !== 1) throw new Error('돌파 단계의 비용이 없거나 중복됩니다.');
            add('pieces','해당 캐릭터 피스', rows[0].pieces); add('gold','골드',rows[0].gold);
        }
    } else {
        const matches = table.fusion.filter(row => row.baseId === hero || row.fusionId === hero);
        if (kind === 'fusion' && matches.length !== 1) throw new Error('융합할 캐릭터의 원본 정의 ID를 확인하세요.');
        const rows = kind === 'fusion' ? matches[0].levels : kind === 'skill' ? table.skillUpgrade[rarity] : table.specialEquip[kind];
        if (from < (kind === 'skill' ? 1 : 0) || to > Math.max(0, ...rows.map(r => r.level)))
            throw new Error('데이터에 포함된 단계 범위를 확인하세요.');
        for (let lv = from + 1; lv <= to; lv++) {
            const atLevel = rows.filter(r => r.level === lv);
            if (atLevel.length !== 1) throw new Error('성장 단계의 비용이 없거나 중복됩니다.');
            const r = atLevel[0];
            if ('gold' in r) add('gold','골드',r.gold);
            addMaterials('cost' in r ? [r.cost] : 'manuals' in r ? r.manuals : r.materials);
        }
    }
    return [...costs.values()];
}

export function remainingCost(total: number, held: string): number | undefined {
    if (!/^\d+$/.test(held)) return undefined;
    const count = Number(held);
    return Number.isSafeInteger(count) ? Math.max(0, total - count) : undefined;
}

export type SkillCostTier = '1' | '2' | '3';
export type SkillInvestment = { id: string; from?: number; to: number };

export type SpecialInvestment = { kind: 'ee' | 'talisman'; from: number; to: number };
export const specialInvestmentLabel = { ee: '전용장비', talisman: '탈리스만' };

/** Count only uniquely documented levels. A subtotal is not an estimate for missing steps. */
function investmentCost(table: GrowthTable | undefined, tier: SkillCostTier | '',
    kind: 'skill' | SpecialInvestment['kind'], steps: readonly SkillInvestment[]): { known: Cost[]; missing: string[] } {
    const sums = new Map<string, Cost>();
    const missing: string[] = [];
    for (const { id, from, to } of steps) {
        if (from === undefined) { missing.push(id + ' 기준 단계 미확인'); continue; }
        if (!table || (kind === 'skill' && !tier)) {
            missing.push(id + (kind === 'skill' ? ' 성장 표 버전·등급 미확인' : ' 성장 표 버전 미확인'));
            continue;
        }
        for (let step = from + 1; step <= to; step++) {
            try {
                for (const cost of projectGrowth(table, kind, step - 1, step, tier || '1', '')) {
                    sums.set(cost.id, { ...cost, count: (sums.get(cost.id)?.count ?? 0) + cost.count });
                }
            } catch {
                missing.push(id + (kind === 'skill' ? ' Lv ' : ' +') + step + ' 비용 미확인');
            }
        }
    }
    return { known: [...sums.values()], missing };
}

export const skillInvestmentCost = (table: GrowthTable | undefined, tier: SkillCostTier | '',
    skills: readonly SkillInvestment[]) => investmentCost(table, tier, 'skill', skills);
export const specialInvestmentCost = (table: GrowthTable | undefined, investment: SpecialInvestment) =>
    investmentCost(table, '', investment.kind, [{ ...investment, id: specialInvestmentLabel[investment.kind] }]);

/** One investment consumes one shared pool, regardless of growth kind. */
export function combinedInvestmentCost(table: GrowthTable | undefined, tier: SkillCostTier | '',
    skills: readonly SkillInvestment[], specials: readonly SpecialInvestment[]) {
    const sums = new Map<string, Cost>();
    const missing: string[] = [];
    for (const result of [skillInvestmentCost(table, tier, skills), ...specials.map(item => specialInvestmentCost(table, item))]) {
        for (const cost of result.known)
            sums.set(cost.id, { ...cost, count: (sums.get(cost.id)?.count ?? 0) + cost.count });
        missing.push(...result.missing);
    }
    return { known: [...sums.values()], missing };
}

type GrowthGear = {
    readonly slot: string | null; readonly definitionId: number; readonly enhancement: number | null;
    readonly breakthrough: number | null; readonly singularity?: number | null;
};
type GrowthRanks = Readonly<Record<string, { readonly stars?: number; readonly enhancement?: number; readonly breakthrough?: number }>>;

// Jointly verify the entire projected gear/rank/effect set, including unchanged
// items. A valid EE +10 alias is an effect reference, not another item.
export function confirmedSpecialInvestments(targets: readonly { kind: SpecialInvestment['kind']; target: number }[],
    equipped: readonly (GrowthGear & { readonly stars: number | null })[],
    baseline: readonly GrowthGear[], projected: readonly GrowthGear[],
    baseRanks: GrowthRanks, projectedRanks: GrowthRanks, shared: readonly string[],
    baseEffects: readonly string[], projectedEffects: readonly string[]): SpecialInvestment[] | undefined {
    if (new Set(targets.map(x => x.kind)).size !== targets.length) return;
    const changes = new Map<GrowthGear, number>();
    const changedIds = [...new Set([...Object.keys(baseRanks), ...Object.keys(projectedRanks)])]
        .filter(id => baseRanks[id]?.stars !== projectedRanks[id]?.stars || baseRanks[id]?.enhancement !== projectedRanks[id]?.enhancement ||
            baseRanks[id]?.breakthrough !== projectedRanks[id]?.breakthrough);
    if (changedIds.length !== targets.length) return;
    const used = new Set<string>();
    const expectedEffects = [...baseEffects];
    const investments: SpecialInvestment[] = [];
    for (const { kind, target } of targets) {
        const atSlot = ({ slot }: GrowthGear) => kind === 'ee' ? slot === 'exclusive' : slot === 'talisman' || slot === 'ooparts';
        const items = equipped.filter(atSlot), before = baseline.filter(atSlot), after = projected.filter(atSlot);
        if (items.length !== 1 || before.length !== 1 || after.length !== 1) return;
        const [item] = items, [base] = before, [next] = after;
        const from = item.enhancement;
        if (from === null || !Number.isInteger(from) || from < 0 || !Number.isInteger(target) || target <= from || target > 10 ||
            item.stars === null || item.definitionId !== base.definitionId || item.definitionId !== next.definitionId ||
            base.enhancement !== from || next.enhancement !== target || item.slot !== base.slot || item.slot !== next.slot ||
            item.breakthrough !== base.breakthrough || (item.singularity ?? null) !== (base.singularity ?? null)) return;
        const matching = changedIds.filter(id => shared.includes(id) === (kind === 'talisman') &&
            baseRanks[id]?.stars === item.stars && projectedRanks[id]?.stars === item.stars &&
            baseRanks[id]?.enhancement === from && projectedRanks[id]?.enhancement === target &&
            baseRanks[id]?.breakthrough === projectedRanks[id]?.breakthrough);
        if (matching.length !== 1 || used.has(matching[0]) || !expectedEffects.includes(matching[0])) return;
        used.add(matching[0]);
        if (kind === 'ee' && target === 10) expectedEffects.push(matching[0] + '-plus10');
        changes.set(base, target);
        investments.push({ kind, from, to: target });
    }
    const rowKey = (gear: GrowthGear, rank = gear.enhancement) =>
        JSON.stringify([gear.slot, gear.definitionId, rank, gear.breakthrough, gear.singularity ?? null]);
    if (JSON.stringify(baseline.map(gear => rowKey(gear, changes.get(gear) ?? gear.enhancement)).sort()) !==
        JSON.stringify(projected.map(gear => rowKey(gear)).sort())) return;
    if (JSON.stringify(expectedEffects.sort()) !== JSON.stringify([...projectedEffects].sort())) return;
    return investments;
}

export function confirmedSpecialInvestment(kind: SpecialInvestment['kind'], target: number,
    equipped: Parameters<typeof confirmedSpecialInvestments>[1], baseline: readonly GrowthGear[], projected: readonly GrowthGear[],
    baseRanks: GrowthRanks, projectedRanks: GrowthRanks, shared: readonly string[],
    baseEffects: readonly string[], projectedEffects: readonly string[]): SpecialInvestment | undefined {
    return confirmedSpecialInvestments([{ kind, target }], equipped, baseline, projected, baseRanks,
        projectedRanks, shared, baseEffects, projectedEffects)?.[0];
}
