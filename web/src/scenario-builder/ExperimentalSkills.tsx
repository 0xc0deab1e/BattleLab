import type { Catalog } from '../contracts/protocol';
import { Button } from '../shared/ui';
import { BulkSkillLevels } from './BulkSkillLevels';
import type { Participant } from './draft';
import { originalSkillLevels, patchSkillLevels, resetSkillLevel, skillLevelOverrides } from './training';

export function ExperimentalSkills({ participant, unit, nameOf, patch, notify }: {
    participant: Participant; unit: Catalog['units'][number]; nameOf: (id: string) => string;
    patch: (change: Partial<Participant>) => void; notify: (message: string) => void;
}) {
    const original = originalSkillLevels(participant);
    const changed = skillLevelOverrides(participant);
    const missing = participant.missingImportedSkillSlots ?? [];
    return <section aria-label="조립 참가자의 실험 스킬 강화">
        <p className="muted">실험용 스킬 단계만 바뀝니다. 계정 원본과 조립 스탯은 유지되며, 강화 단계에 따른 상시 스탯은 다시 계산하지 않습니다.</p>
        {missing.length > 0 && <p className="notice" role="status">
            원본에서 확인되지 않은 강화 슬롯: {missing.map(slot => `S${slot}`).join(', ')}.
            아래에서 실험값을 직접 정할 수 있습니다. 값을 입력하지 않은 스킬은 전투에서 기본 Lv 1을 사용하며, 계정 단계가 확인된 것은 아닙니다.
        </p>}
        <BulkSkillLevels participant={participant} unit={unit} nameOf={nameOf} apply={(levels, count) => {
            patch(patchSkillLevels(participant, levels)); notify(`실험 스킬 강화 ${count}개를 변경했습니다.`);
        }}/>
        {changed.length > 0 && <Button size="compact" variant="outline" onClick={() => {
            patch(patchSkillLevels(participant, { ...original })); notify('실험 스킬 강화를 모두 조립 원본으로 되돌렸습니다.');
        }}>스킬 강화 모두 원복</Button>}
        <div className="builder-fields">{unit.skills.filter(skill => skill.maxLevel > 1).map(skill => (
            <div key={skill.id}>
                <label>{nameOf(skill.id)} 강화
                    <select aria-label={nameOf(skill.id) + ' 강화'} value={participant.levels[skill.id] ?? ''} onChange={event => {
                        if (!event.target.value) patch(resetSkillLevel(participant, skill.id));
                        else patch(patchSkillLevels(participant, { ...participant.levels, [skill.id]: event.target.value }));
                    }}>
                        {!original[skill.id] && <option value="">미기록 · 전투 기본 Lv 1</option>}
                        {Array.from({ length: skill.maxLevel }, (_, index) => <option key={index}>{index + 1}</option>)}
                    </select>
                    <small>원본 {original[skill.id] ? `Lv ${original[skill.id]}` : '미기록'} → 적용 Lv {participant.levels[skill.id] || '1'}</small>
                </label>
                {changed.includes(skill.id) && <Button size="compact" variant="outline" aria-label={nameOf(skill.id) + ' 강화 원복'}
                    onClick={() => patch(resetSkillLevel(participant, skill.id))}>원복</Button>}
            </div>
        ))}</div>
    </section>;
}
