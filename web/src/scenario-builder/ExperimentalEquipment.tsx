import type { Catalog } from '../contracts/protocol';
import { Button } from '../shared/ui';
import type { Participant } from './draft';
import { exclusiveFamilies, exclusiveRank, familyIds, restoreEquipment, setExclusive, setOtherEquipment, setSharedEquipment } from './experimentEquipment';

const parseRank = (value: string, bound: number) => value === '' || !/^\d+$/.test(value) || Number(value) < bound
    || !Number.isSafeInteger(Number(value)) || Number(value) > 2147483647 ? undefined : Number(value);

export function ExperimentalEquipment({ participant, unit, catalog, registeredOuterplane, patch, openCatalog }: {
    participant: Participant; unit?: Catalog['units'][number]; catalog: Catalog['equipment'];
    registeredOuterplane: boolean; patch: (next: Partial<Participant>) => void; openCatalog: () => void;
}) {
    const current = participant;
    const loaded = new Map(catalog.map(row => [row.id, row]));
    const shared = new Set([...(current.sharedEquipment ?? []), ...(current.equipmentBaseline?.sharedEquipment ?? []),
        ...catalog.map(row => row.id)]);
    const known = new Set([...(unit?.unlocks.filter(gate => gate.kind === 'equipment').map(gate => gate.value) ?? []),
        ...current.equipment, ...(current.equipmentBaseline?.equipment ?? []), ...shared]);
    const families = exclusiveFamilies(current.definition, registeredOuterplane || !!current.imported, known, shared);
    const exclusiveIds = new Set(families.flatMap(familyIds));
    const selected = families.filter(row => exclusiveRank(current, row) !== undefined);
    const chosen = selected.length === 1 ? selected[0] : undefined;
    const rank = chosen ? exclusiveRank(current, chosen) : undefined;
    const legacyRank = rank?.enhancement !== undefined && rank.enhancement > 10 ? [rank.enhancement] : [];
    const talismans = [...shared].filter(id => id.startsWith('talisman-') && !exclusiveIds.has(id));
    const talisman = current.equipment.filter(id => talismans.includes(id));
    const talismanId = talisman.length === 1 ? talisman[0] : undefined;
    const options = [...shared].filter(id => !talismans.includes(id) && !exclusiveIds.has(id));
    const remaining = [...known].filter(id => !shared.has(id) && !exclusiveIds.has(id));
    const name = (id: string) => loaded.get(id)?.displayName ?? id;
    const ranks = (id: string) => <div className="builder-fields">
        <label>성급<input type="number" min="1" aria-label={name(id) + ' 성급'} value={current.equipmentRanks?.[id]?.stars ?? ''} onChange={event => {
            if (!event.target.validity.valid) return;
            patch(setSharedEquipment(current, [id], id, { ...current.equipmentRanks?.[id], stars: parseRank(event.target.value, 1) }));
        }}/></label>
        <label>강화<input type="number" min="0" aria-label={name(id) + ' 강화'} value={current.equipmentRanks?.[id]?.enhancement ?? ''} onChange={event => {
            if (!event.target.validity.valid) return;
            patch(setSharedEquipment(current, [id], id, { ...current.equipmentRanks?.[id], enhancement: parseRank(event.target.value, 0) }));
        }}/></label>
    </div>;
    return <section aria-label="실험용 장비 효과">
        {current.imported && <p className="muted">전투에 적용할 장비 효과만 변경합니다. 가져온 장비와 조립 스탯은 그대로입니다.</p>}
        {families.length > 0 && <div className="builder-fields">
            <label>전용장비<select aria-label="전용장비" value={chosen?.base ?? (selected.length ? 'multiple' : '')} onChange={event => {
                const family = families.find(row => row.base === event.target.value);
                const previous = family && exclusiveRank(current, family);
                patch(setExclusive(current, families, family, family ? previous ?? { enhancement: 0 } : undefined));
            }}>
                <option value="">미장착</option>
                {selected.length > 1 && <option value="multiple" disabled>여러 장비가 설정됨 · 한 장비를 선택하세요</option>}
                {families.map(row => <option key={row.base} value={row.base}>{loaded.get(row.base)?.displayName ??
                    (row.base === 'lisha-ee' && current.definition === 'core-fusion-lisha' ? '리샤 전용장비' : '전용장비 장착')}</option>)}
            </select></label>
            {chosen && <label>전용장비 강화<select aria-label="전용장비 강화" value={rank?.enhancement ?? ''} onChange={event => {
                patch(setExclusive(current, families, chosen, { ...rank, enhancement: parseRank(event.target.value, 0) }));
            }}>
                <option value="">미확인 · 기본 효과만</option>
                {[...Array.from({ length: 11 }, (_, i) => i), ...legacyRank].map(i => <option value={i} key={i}>+{i}</option>)}
            </select></label>}
        </div>}
        <div className="builder-fields"><label>탈리스만<select aria-label="탈리스만" value={talismanId ?? (talisman.length ? 'multiple' : '')} onChange={event => {
            const id = event.target.value || undefined;
            patch(setSharedEquipment(current, talismans, id, id ? current.equipmentRanks?.[id] ??
                current.equipmentBaseline?.equipmentRanks?.[id] : undefined));
        }}>
            <option value="">미장착</option>
            {talisman.length > 1 && <option value="multiple" disabled>여러 탈리스만이 설정됨 · 하나를 선택하세요</option>}
            {talismans.map(id => <option key={id} value={id} disabled={!loaded.has(id) && !talisman.includes(id)}>{name(id)}</option>)}
        </select></label></div>
        {talismanId && ranks(talismanId)}
        {current.equipment.some(id => shared.has(id) && !loaded.has(id)) &&
            <p className="notice" role="status">선택한 장비의 전투 정의가 없습니다.</p>}
        <Button size="compact" variant="outline" onClick={openCatalog}>장비 정의 불러오기</Button>
        {options.length > 0 && <details><summary>기타 공통 장비 효과</summary>{options.map(id => <div key={id}>
            <label className="model-check"><input type="checkbox" checked={current.equipment.includes(id)}
                disabled={!loaded.has(id) && !current.equipment.includes(id)}
                onChange={event => patch(setSharedEquipment(current, [id], event.target.checked ? id : undefined,
                    current.equipmentRanks?.[id] ?? current.equipmentBaseline?.equipmentRanks?.[id]))}/>{name(id)}</label>
            {current.equipment.includes(id) && ranks(id)}
        </div>)}</details>}
        {remaining.length > 0 && <details><summary>고급 장비 조건</summary>{remaining.map(id => <label className="model-check" key={id}>
            <input type="checkbox" checked={current.equipment.includes(id)}
                onChange={event => patch(setOtherEquipment(current, id, event.target.checked))}/>{name(id)}
            {current.equipmentRanks?.[id]?.breakthrough !== undefined && ` · T${current.equipmentRanks[id].breakthrough}`}
        </label>)}</details>}
        {current.equipmentBaseline && <Button size="compact" variant="outline" onClick={() => patch(restoreEquipment(current))}>장비 조건 원복</Button>}
    </section>;
}
