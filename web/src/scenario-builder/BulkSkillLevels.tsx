import { useState } from 'react';
import type { Catalog } from '../contracts/protocol';
import { Badge, Button } from '../shared/ui';
import type { Participant } from './draft';
import { bulkSkillPreview, type BulkLevel } from './training';

export function BulkSkillLevels({ participant, unit, apply }: {
    participant: Participant; unit: Catalog['units'][number];
    apply: (levels: Participant['levels'], count: number) => void;
}) {
    const [setting, setSetting] = useState<BulkLevel>('max');
    const [excluded, setExcluded] = useState<string[]>([]);
    const selected = new Set(unit.skills.filter(skill => skill.maxLevel > 1 && !excluded.includes(skill.id)).map(skill => skill.id));
    const maximum = Math.max(1, ...unit.skills.map(skill => skill.maxLevel));
    if (maximum <= 1) return null;
    if (participant.imported) return <p className="muted">가져온 스킬 강화는 계정값을 유지합니다. 일괄 변경은 수동 편성에서 사용할 수 있습니다.</p>;
    const preview = bulkSkillPreview(participant, unit.skills, selected, setting);
    // Bound the menu irrespective of a custom definition's maximum level.
    const groupLevels = Array.from({ length: Math.min(20, maximum - 1) }, (_, i) => i + 2);
    return <section aria-label="스킬 강화 일괄 설정">
        <div className="builder-tools">
            <label>일괄 강화 단계<select aria-label="일괄 강화 단계" value={setting} onChange={event => {
                const value = event.target.value;
                setSetting(value === 'base' || value === 'max' ? value : Number(value));
            }}><option value="max">각 스킬 최대 단계</option><option value="base">기본 Lv 1</option>
                {groupLevels.map(level => <option key={level} value={level}>같은 단계 Lv {level}</option>)}
            </select></label>
            <Badge>{preview.count}개 변경 · {preview.rows.filter(row => row.excluded).length}개 제외</Badge>
            <Button type="button" size="compact" variant="outline" disabled={!preview.count}
                onClick={() => apply(preview.levels, preview.count)}>강화 일괄 적용</Button>
        </div>
        <details><summary>변경 미리보기 및 스킬 선택</summary>
            <p className="muted">강화 단계만 바뀝니다. 초월·장비 조건이 요구되는 효과의 해금 여부는 전투에서 그대로 판정합니다.</p>
            {preview.rows.map(row => <label key={row.id} className="model-check">
                <input type="checkbox" checked={selected.has(row.id)} disabled={!unit.skills.some(skill => skill.id === row.id && skill.maxLevel > 1)}
                    onChange={event => setExcluded(before => event.target.checked ? before.filter(id => id !== row.id) : [...before, row.id])}/>
                {row.id} · {row.excluded || `Lv ${row.before} → Lv ${row.after}`}
                {unit.unlocks.some(unlock => unlock.skillId === row.id) && <small>조건부 효과 있음</small>}
            </label>)}
        </details>
    </section>;
}
