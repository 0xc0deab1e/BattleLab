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

export function AccountInventory({ result, characterName }: {
    result: OuterplaneImport;
    characterName: (row: OwnedCharacter) => string;
}) {
    const [ownership, setOwnership] = useState<'all' | 'equipped' | 'free'>('all');
    const [slot, setSlot] = useState('');
    const [query, setQuery] = useState('');
    const [page, setPage] = useState(0);
    const rows = useMemo(() => {
        const characters = new Map(result.characters.map(character => [character.position, characterName(character)]));
        const owners = new Map(result.inventory?.characters.map(character => [character.characterId, characters.get(character.position)]));
        const names = new Map(result.characters.flatMap(character => character.gear.flatMap(gear =>
            gear.name ? [[gear.definitionId, gear.name] as const] : [])));
        return result.inventory?.items.map(item => ({
            id: item.itemId, name: names.get(item.definitionId) ?? '이름 미확인 장비', definitionId: item.definitionId,
            slot: slotLabel(item.slot), set: item.set, stars: item.stars, enhancement: item.enhancement,
            owner: item.equippedTo === null ? null : owners.get(item.equippedTo) || '장착 캐릭터 미확인'
        })) ?? [];
    }, [result, characterName]);
    const slots = [...new Set(rows.map(row => row.slot))].sort();
    const needle = query.trim().toLocaleLowerCase();
    const visible = rows.filter(row => (!slot || row.slot === slot) &&
        (ownership === 'all' || (row.owner === null) === (ownership === 'free')) &&
        [row.name, row.owner, row.set].some(value => value?.toLocaleLowerCase().includes(needle)));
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
            <label>장비 이름·세트·장착 캐릭터 검색<input value={query} onChange={event => { setQuery(event.target.value); setPage(0); }}/></label>
        </div>
        {!visible.length && <p>이 조건에 맞는 장비가 없습니다.</p>}
        {visible.slice(effectivePage * pageSize, (effectivePage + 1) * pageSize).map(item => <div className="definition-detail" key={item.id}>
            <div className="builder-tools"><strong>{item.name}</strong><Badge>{item.owner ?? '미장착'}</Badge></div>
            <p>{item.slot} · {item.set ?? '세트 미확인'} · {item.stars === null ? '성급 미확인' : item.stars + '성'}
                {' · '}{item.enhancement === null ? '강화 미확인' : '+' + item.enhancement}</p>
            <details><summary>공개 장비 정의 정보</summary>정의 번호 {item.definitionId}</details>
        </div>)}
        {visible.length > pageSize && <div className="builder-tools">
            <Button size="compact" variant="outline" disabled={effectivePage === 0} onClick={() => setPage(effectivePage - 1)}>이전 장비</Button>
            <span>{effectivePage * pageSize + 1}–{Math.min((effectivePage + 1) * pageSize, visible.length)} / {visible.length}</span>
            <Button size="compact" variant="outline" disabled={(effectivePage + 1) * pageSize >= visible.length} onClick={() => setPage(effectivePage + 1)}>다음 장비</Button>
        </div>}
    </section>;
}
