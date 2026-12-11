import type { Catalog, Document } from '../contracts/protocol';
import { emptyParticipant, statFields, type Participant, type StatField } from './draft';

export const trainingDummyName = '분석용 고체력 더미';
export const trainingDummyId = 'battlelab-training-dummy-v1';
export const trainingDummyDocument: Document = {
    file: 'battlelab-training-dummy-v1.battle',
    source: `; BattleLab synthetic training opponent. Not an in-game boss.
(unit ${trainingDummyId}
  (stats (speed 1) (max_hp 100000) (attack 0) (defense 0))
  (element neutral)
  (skill wait (display_name "대기") (input_targets none)))
`
};

export function trainingDummy(team: string): Participant {
    return { ...emptyParticipant('', trainingDummyId, team), preset: 'training-dummy-v1' };
}

// Growth affects both assembly and combat unlocks; AP/gauge are already editable
// scenario starting conditions, not assembled stats.
const scenarioOnly = new Set<StatField>(['growth', 'ap', 'gauge']);
const legacyFields = new Set<StatField>(['speed', 'attack', 'max_hp', 'hp']);
export const basicVirtualStats = new Set<StatField>([...legacyFields, 'defense']);
export const virtualStatFields = statFields.filter(([key]) => !scenarioOnly.has(key));
export type VirtualStat = Exclude<StatField, 'growth' | 'ap' | 'gauge'>;
export function isVirtualStat(field: StatField): field is VirtualStat {
    return !scenarioOnly.has(field);
}

export function assembledStatBaseline(participant: Participant): NonNullable<Participant['assembledBaseline']> {
    const previous = participant.assembledBaseline;
    if (previous?.version === 2) return previous;
    return { ...Object.fromEntries(virtualStatFields.map(([key]) => [
        key, previous && legacyFields.has(key) ? previous[key] : participant.stats[key]
    ])), version: 2 };
}

export function activeAssembledOverrides(participant: Participant): StatField[] {
    if (!participant.imported || !participant.assembledBaseline) return [];
    const original = assembledStatBaseline(participant);
    return virtualStatFields.map(([key]) => key).filter(key => (participant.stats[key] ?? '') !== (original[key] ?? ''));
}

function updateAssembledStats(participant: Participant, stats: Participant['stats']): Partial<Participant> {
    const assembledBaseline = assembledStatBaseline(participant);
    const active = activeAssembledOverrides({ ...participant, stats, assembledBaseline }).length > 0;
    return { stats, assembledBaseline: active ? assembledBaseline : undefined };
}

export function changeAssembledStat(participant: Participant, field: StatField, value?: string): Partial<Participant> {
    if (!participant.imported || !isVirtualStat(field)) return {};
    const original = assembledStatBaseline(participant);
    return updateAssembledStats(participant, { ...participant.stats, [field]: value || original[field] });
}

export function startAtMaximumHp(participant: Participant): Partial<Participant> {
    return updateAssembledStats(participant, { ...participant.stats, hp: undefined });
}

export function originalSkillLevels(participant: Participant) {
    return participant.assembledSkillBaseline ?? participant.levels;
}

export function patchSkillLevels(participant: Participant, levels: Participant['levels']): Pick<Participant, 'levels' | 'assembledSkillBaseline'> {
    const assembledSkillBaseline = participant.imported ? { ...originalSkillLevels(participant) } : undefined;
    const changed = skillLevelOverrides({ ...participant, levels, assembledSkillBaseline }).length > 0;
    return { levels, assembledSkillBaseline: changed ? assembledSkillBaseline : undefined };
}

export function skillLevelOverrides(participant: Participant): string[] {
    const original = participant.assembledSkillBaseline;
    if (!participant.imported || !original) return [];
    return [...new Set([...Object.keys(original), ...Object.keys(participant.levels)])]
        .filter(id => (participant.levels[id] || '') !== (original[id] || ''));
}

export function hasAssembledSkillOverrides(participant: Participant): boolean {
    return skillLevelOverrides(participant).length > 0;
}

export function resetSkillLevel(participant: Participant, skill: string) {
    const original = originalSkillLevels(participant);
    const levels = { ...participant.levels };
    if (original[skill]) levels[skill] = original[skill];
    else delete levels[skill];
    return patchSkillLevels(participant, levels);
}

export type BulkLevel = 'base' | 'max' | number;

export function bulkSkillPreview(participant: Participant, skills: Catalog['units'][number]['skills'],
    selected: ReadonlySet<string>, level: BulkLevel) {
    const levels = { ...participant.levels };
    const rows = skills.map(skill => {
        const before = Number(levels[skill.id] || '1');
        const after = level === 'base' ? 1 : level === 'max' ? skill.maxLevel : level;
        const excluded = !selected.has(skill.id) ? '선택 안 함' :
            skill.maxLevel <= 1 ? '설정 가능한 강화 단계 없음' : after > skill.maxLevel ? '스킬 최대 단계 초과' : '';
        const explicit = participant.imported && !!participant.missingImportedSkillSlots?.length && !levels[skill.id];
        const changed = !excluded && (before !== after || explicit);
        if (changed) {
            if (after === 1 && !participant.imported) delete levels[skill.id];
            else levels[skill.id] = String(after);
        }
        return { id: skill.id, before, after, excluded, changed };
    });
    return { levels, rows, count: rows.filter(row => row.changed).length };
}
