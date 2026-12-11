import type { Catalog, Document } from '../contracts/protocol';
import { emptyParticipant, type Participant } from './draft';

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

export const virtualStatFields = [
    ['speed', '속도'], ['attack', '공격력'], ['max_hp', '최대 HP'], ['hp', '초기 HP']
] as const;
export type VirtualStat = typeof virtualStatFields[number][0];

export function activeAssembledOverrides(participant: Participant): VirtualStat[] {
    const original = participant.assembledBaseline;
    if (!participant.imported || !original) return [];
    return virtualStatFields.map(([key]) => key).filter(key => (participant.stats[key] ?? '') !== (original[key] ?? ''));
}

export function changeAssembledStat(participant: Participant, field: VirtualStat, value?: string): Partial<Participant> {
    if (!participant.imported) return {};
    const { speed, attack, max_hp, hp } = participant.stats;
    const original = participant.assembledBaseline ?? { speed, attack, max_hp, hp };
    return { assembledBaseline: original, stats: { ...participant.stats, [field]: value || original[field] } };
}

export function startAtMaximumHp(participant: Participant): Partial<Participant> {
    return { ...changeAssembledStat(participant, 'hp'), stats: { ...participant.stats, hp: undefined } };
}

export type BulkLevel = 'base' | 'max' | number;

export function bulkSkillPreview(participant: Participant, skills: Catalog['units'][number]['skills'],
    selected: ReadonlySet<string>, level: BulkLevel) {
    const levels = { ...participant.levels };
    const rows = skills.map(skill => {
        const before = Number(levels[skill.id] || '1');
        const after = level === 'base' ? 1 : level === 'max' ? skill.maxLevel : level;
        const excluded = participant.imported ? '계정 강화 유지' : !selected.has(skill.id) ? '선택 안 함' :
            skill.maxLevel <= 1 ? '설정 가능한 강화 단계 없음' : after > skill.maxLevel ? '스킬 최대 단계 초과' : '';
        if (!excluded && before !== after) {
            if (after === 1) delete levels[skill.id];
            else levels[skill.id] = String(after);
        }
        return { id: skill.id, before, after, excluded, changed: !excluded && before !== after };
    });
    return { levels, rows, count: rows.filter(row => row.changed).length };
}
