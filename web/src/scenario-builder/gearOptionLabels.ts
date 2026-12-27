import type { ImportRequest, OuterplaneImport } from '../contracts/protocol';

type OptionStats = Record<string, { st?: string }>;
type Item = NonNullable<OuterplaneImport['inventory']>['items'][number];

export function readGearOptionStats(input?: ImportRequest): OptionStats {
    try {
        const file = input?.files.find(row => row.file === 'options.json');
        return file ? JSON.parse(file.source) ?? {} : {};
    } catch { return {}; }
}

export function gearOptionLabel(stats: OptionStats, id: number): string {
    return typeof stats?.[id]?.st === 'string' ? stats[id].st + ' (#' + id + ')' : String(id);
}

export function gearOptionDetails(stats: OptionStats, item: Item): string {
    const describe = (list: string[] | undefined) => list ? list.join(', ') || '없음' : '미확인';
    const main = describe(item.mainOptions?.map(id => gearOptionLabel(stats, id)));
    const sub = describe(item.subOptions?.map(({id, level, baseLevel}) => gearOptionLabel(stats, id) +
        (level === null ? '' : ' 단계 ' + level) + (baseLevel === null ? '' : ' (기본 ' + baseLevel + ')')));
    return (item.set ?? '세트 없음') + ' · ' + (item.stars ?? '–') + '성 · 주옵션 ' + main + ' · 부옵션 ' + sub;
}
