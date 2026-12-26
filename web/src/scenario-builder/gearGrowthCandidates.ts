import type { GrowthEdit, GrowthLimits } from '../contracts/specPreview';

export const growthSlotNames: Record<string, string> = {
    weapon: '무기', accessory: '액세서리', helmet: '투구', armor: '갑옷', gloves: '장갑', boots: '신발'
};
export type GrowthItem = {
    itemId: string; slot: string | null; enhancement: number | null; growthLimits?: GrowthLimits;
};
type Switches = Record<'enhancement' | 'breakthrough' | 'reforge' | 'activate', boolean>;
type Reforge = NonNullable<GrowthEdit['growth']['reforge']>;
export const growthAxes = [
    ['speed', '속도'], ['attack', '공격력'], ['max_hp', '최대 HP'], ['defense', '방어력']
] as const;

type GrowthTarget = { axis: typeof growthAxes[number][0]; min: number; max: number };

function reforgeSpace(rows: Reforge, remaining: number) {
    const max = Math.min(remaining, rows.reduce((sum, row) => sum + row.increments, 0));
    // ways[i][sum] counts allocations of exactly sum increments to rows i and later.
    const sums = Array.from({ length: max + 1 }, (_, sum) => sum);
    const ways = [sums.map(sum => Number(sum === 0))];
    for (const row of [...rows].reverse()) {
        const suffix = ways[0];
        ways.unshift(sums.map(sum => suffix.slice(sum - Math.min(sum, row.increments), sum + 1)
            .reduce((count, value) => count + value, 0)));
    }
    const counts = ways[0];
    const offsets = counts.map((_, sum) => counts.slice(0, sum).reduce((count, value) => count + value, 0));
    const total = offsets[max] + counts[max];
    function at(index: number): Reforge {
        let sum = 0;
        while (sum < max && offsets[sum + 1] <= index) sum++;
        index -= offsets[sum];
        return rows.flatMap((row, i) => {
            // At the same total, try existing rows in captured order.
            let step = Math.min(row.increments, sum);
            while (index >= ways[i + 1][sum - step]) {
                index -= ways[i + 1][sum - step];
                step--;
            }
            sum -= step;
            return step ? [{ row: row.row, increments: step }] : [];
        });
    }
    return { counts, offsets, total, at };
}

function itemSpace(item: GrowthItem, switches: Switches) {
    const limits = item.growthLimits;
    const enhancements = [undefined, ...(switches.enhancement ? limits?.enhancements ?? [] : [])];
    const breakthroughs = [undefined, ...(switches.breakthrough ? limits?.breakthroughs ?? [] : [])];
    const reforge = reforgeSpace(switches.reforge ? limits?.reforgeRows ?? [] : [], limits?.remainingReforges ?? 0);
    const regular = reforge.total * enhancements.length * breakthroughs.length;
    const activation = switches.activate ? limits?.activation : undefined;
    const canEnhance = activation && (activation.enhancement === item.enhancement || enhancements.includes(activation.enhancement));
    const activationCount = canEnhance ? reforge.counts[activation.reforges] ?? 0 : 0;
    const total = regular + activationCount * breakthroughs.length;
    // Keep the combined enhancement/breakthrough probe. For reforging, try
    // one increment on the first eligible captured row before larger changes.
    const preferred = activationCount ? total - 1 : regular - reforge.total + Math.min(1, reforge.total - 1);
    const unresolved = Object.entries(switches).flatMap(([key, enabled]) =>
        enabled ? limits?.unresolved[key] ?? (!limits ? ['gear-growth-limits-unavailable'] : []) : []);
    function at(index: number): GrowthEdit[] {
        if (!index) return [];
        const growth: GrowthEdit['growth'] = {};
        if (activation && index >= regular) {
            const activated = index - regular;
            growth.activate = true;
            if (activation.enhancement !== item.enhancement) growth.enhancement = activation.enhancement;
            growth.breakthrough = breakthroughs[Math.floor(activated / activationCount)];
            growth.reforge = reforge.at(reforge.offsets[activation.reforges] + activated % activationCount);
        } else {
            const tier = Math.floor(index / reforge.total);
            growth.enhancement = enhancements[tier % enhancements.length];
            growth.breakthrough = breakthroughs[Math.floor(tier / enhancements.length)];
            growth.reforge = reforge.at(index % reforge.total);
        }
        if (!growth.reforge.length) delete growth.reforge;
        return [{ itemId: item.itemId, growth }];
    }
    return { total, preferred, unresolved, at };
}

export function boundedGrowthCandidates(items: GrowthItem[], switches: Switches, budget: number, target?: GrowthTarget) {
    if (!Number.isInteger(budget) || budget < 1 || budget > 32) throw new Error('평가 수는 1~32개여야 합니다.');
    const spaces = items.map(item => itemSpace(item, switches));
    const strides: bigint[] = [];
    let product = 1n;
    for (const space of spaces) {
        strides.push(product);
        product *= BigInt(space.total);
    }
    const total = product - 1n;
    const indices = new Set<bigint>();
    const add = (index: bigint) => {
        if (index > 0n && indices.size < budget) indices.add(index);
    };
    if (total <= BigInt(budget)) {
        for (let i = 1n; i <= total; i++) add(i);
    } else {
        // Within the one-tick block each eligible row has exactly one allocation,
        // in captured order. Probe it alone to avoid unrelated changes to the delta.
        if (switches.reforge && target && target.max > 0) {
            for (const [i, item] of items.entries()) {
                const limits = item.growthLimits;
                if (!limits?.remainingReforges) continue;
                limits.reforgeRows.forEach((row, offset) => {
                    if (row.increasingAxis === target.axis) add(strides[i] * BigInt(offset + 1));
                });
            }
        }
        add(spaces.reduce((index, space, i) => index + strides[i] * BigInt(space.preferred), 0n));
        for (const [i, space] of spaces.entries()) {
            if (indices.size >= Math.max(1, Math.floor(budget / 2))) break;
            add(strides[i] * BigInt(space.preferred));
        }
        for (let i = 1; i <= budget; i++) add(total * BigInt(i) / BigInt(budget));
        for (let i = 1n; indices.size < budget; i++) add(i);
    }
    const candidates = [...indices].map(index => spaces.flatMap((space, i) =>
        space.at(Number((index / strides[i]) % BigInt(space.total)))));
    return { total, candidates, unresolved: [...new Set(spaces.flatMap(space => space.unresolved))] };
}
