import { useMemo, useState } from 'react';
import type { OuterplaneImport, OwnedCharacter } from '../contracts/protocol';
import { Badge, Button } from '../shared/ui';

const pageSize = 40;
const slotNames: Record<string, string> = {
    weapon: '무기', accessory: '장신구', helmet: '투구', helm: '투구', armor: '갑옷',
    gloves: '장갑', glove: '장갑', boots: '신발', shoes: '신발',
    talisman: '탈리스만', ooparts: '탈리스만', exclusive: '전용장비', exclusive_equipment: '전용장비'
};
const slotLabel = (slot: string | null) => slot ? slotNames[slot.toLowerCase()] ?? slot : '슬롯 미확인';

type InventoryItem = NonNullable<OuterplaneImport['inventory']>['items'][number];

// The same versioned equipment.json that Import validated. Its public numeric
// keys identify individual definitions; the content manifest's effect IDs do not.
function equipmentNames(source?: string): Map<number, string> {
    const names = new Map<number, string>();
    if (!source) return names;
    try {
        const rows: unknown = JSON.parse(source);
        if (!rows || typeof rows !== 'object' || Array.isArray(rows)) return names;
        for (const [key, row] of Object.entries(rows)) {
            if (!/^\d+$/.test(key) || Number(key) <= 0 || Number(key) > 2_147_483_647 ||
                !row || typeof row !== 'object' || Array.isArray(row) || typeof row.name !== 'string' || !row.name.trim()) continue;
            names.set(Number(key), row.name.trim());
        }
    } catch { /* Keep the already-normalized names from Import, if any. */ }
    return names;
}

const optionSummary = (item: Pick<InventoryItem, 'mainOptions' | 'subOptions'>) => {
    const describe = (list: string[] | undefined) => list ? list.join(', ') || '없음' : '미확인';
    return {
        main: describe(item.mainOptions?.map(id => '#' + id)),
        sub: describe(item.subOptions?.map(({ id, level, baseLevel }) => '#' + id +
            (level === null ? '' : ' 단계 ' + level) + (baseLevel === null ? '' : ' (기본 ' + baseLevel + ')')))
    };
};

export function AccountInventory({ result, characterName, equipmentDefinitions }: {
    result: OuterplaneImport;
    characterName: (row: OwnedCharacter) => string;
    equipmentDefinitions?: string;
}) {
    const [ownership, setOwnership] = useState<'all' | 'equipped' | 'free'>('all');
    const [slot, setSlot] = useState('');
    const [query, setQuery] = useState('');
    const [page, setPage] = useState(0);
    const rows = useMemo(() => {
        const characters = new Map(result.characters.map(character => [character.position, characterName(character)]));
        const owners = new Map(result.inventory?.characters.map(character => [character.characterId, characters.get(character.position)]));
        const names = equipmentNames(equipmentDefinitions);
        for (const { gear } of result.characters) for (const item of gear) {
            if (item.name?.trim() && !names.has(item.definitionId)) names.set(item.definitionId, item.name.trim());
        }
        return result.inventory?.items.map(item => {
            const name = names.get(item.definitionId);
            return {
                id: item.itemId, name, definitionId: item.definitionId,
                slot: slotLabel(item.slot), set: item.set, stars: item.stars, enhancement: item.enhancement,
                breakthrough: item.breakthrough, singularity: item.singularity,
                options: optionSummary(item),
                owner: item.equippedTo === null ? null : owners.get(item.equippedTo) || '장착 캐릭터 미확인'
            };
        }) ?? [];
    }, [result, characterName, equipmentDefinitions]);
    const slots = [...new Set(rows.map(row => row.slot))].sort();
    const needle = query.trim().toLocaleLowerCase();
    const visible = rows.filter(row => (!slot || row.slot === slot) &&
        (ownership === 'all' || (row.owner === null) === (ownership === 'free')) &&
        (!needle || [row.name, row.owner, row.set, row.slot, '#' + row.definitionId, row.options.main, row.options.sub]
            .some(value => value?.toLocaleLowerCase().includes(needle))));
    const effectivePage = Math.min(page, Math.max(0, Math.ceil(visible.length / pageSize) - 1));
    return <section aria-label="보유 장비 인벤토리" className="definition-detail">
        <p>보유 장비 {rows.length}개 · 장착 {rows.filter(row => row.owner !== null).length}개 · 미장착 {rows.filter(row => row.owner === null).length}개</p>
        <p className="muted">현재 계정 가져오기의 읽기 전용 목록입니다. 전투에 등록한 참가자나 자동 후보는 이 목록을 바꾸지 않습니다.</p>
        <div className="builder-tools">
            <label>장착 상태<select aria-label="장착 상태" value={ownership} onChange={event => { setOwnership(event.target.value as typeof ownership); setPage(0); }}>
                <option value="all">전체</option><option value="equipped">장착</option><option value="free">미장착</option>
            </select></label>
            <label>장비 슬롯<select aria-label="장비 슬롯" value={slot} onChange={event => { setSlot(event.target.value); setPage(0); }}>
                <option value="">모든 슬롯</option>{slots.map(name => <option key={name}>{name}</option>)}
            </select></label>
            <label>이름·세트·장착 캐릭터·공개 번호 검색<input value={query} onChange={event => { setQuery(event.target.value); setPage(0); }}/></label>
        </div>
        {!visible.length && <p>이 조건에 맞는 장비가 없습니다.</p>}
        {visible.slice(effectivePage * pageSize, (effectivePage + 1) * pageSize).map(item => <div className="definition-detail" key={item.id}>
            <div className="builder-tools">
                <strong>{item.name ?? `이름 미확인 장비 · 정의 #${item.definitionId}`}</strong>
                <Badge>{item.owner ?? '미장착'}</Badge>
            </div>
            <p>{item.slot} · {item.set ?? '세트 미확인'} · {item.stars === null ? '성급 미확인' : item.stars + '성'}
                {' · '}{item.enhancement === null ? '강화 미확인' : '+' + item.enhancement}</p>
            <p>주옵션 {item.options.main} · 부옵션 {item.options.sub}</p>
            <details><summary>공개 장비 정의 정보</summary>
                <p>정의 번호 {item.definitionId} · 돌파 {item.breakthrough ?? '미확인'} · 특이점 단계 {item.singularity ?? '미확인'}</p>
                <p>옵션 번호와 단계는 확인 가능한 원본 값입니다. 이름이나 스탯을 추정하지 않습니다.</p>
            </details>
        </div>)}
        {visible.length > pageSize && <div className="builder-tools">
            <Button size="compact" variant="outline" disabled={effectivePage === 0} onClick={() => setPage(effectivePage - 1)}>이전 장비</Button>
            <span>{effectivePage * pageSize + 1}–{Math.min((effectivePage + 1) * pageSize, visible.length)} / {visible.length}</span>
            <Button size="compact" variant="outline" disabled={(effectivePage + 1) * pageSize >= visible.length} onClick={() => setPage(effectivePage + 1)}>다음 장비</Button>
        </div>}
    </section>;
}
