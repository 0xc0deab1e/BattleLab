import { z } from 'zod';
import type { Catalog } from '../contracts/protocol';
import { assembledCardSchema, cardCharacter, type AssembledCard } from './assembledCard';
import { generateFighter, ownedParticipant, type Participant } from './draft';

const whole = z.string().regex(/^\d{0,10}$/);
const stat = z.string().regex(/^\d{0,8}(?:\.\d{1,6})?$/);
const label = z.string().max(80);
const id = z.string().regex(/^[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}$|^$/);
export const publicSpecSchema = z.strictObject({
    format: z.literal('battlelab-public-opponent-spec'), version: z.literal(1),
    definition: id, source: z.enum(['unconfirmed', 'game-screen', 'published']), level: whole, stars: whole,
    equipment: id, equipmentEnhancement: whole,
    rows: z.array(z.strictObject({ name: label, speed: stat, attack: whole, maxHp: whole })).max(12),
    cards: z.array(assembledCardSchema).max(12), budget: z.int().min(1).max(12)
});
export type PublicSpec = z.infer<typeof publicSpecSchema>;
export const emptyPublicSpec = (definition: string): PublicSpec => ({
    format: 'battlelab-public-opponent-spec', version: 1, definition, source: 'unconfirmed',
    level: '', stars: '', equipment: '', equipmentEnhancement: '', rows: [], cards: [], budget: 4
});
export type SpecCandidate = {
    actor: Participant; name: string; type: 'assembled' | 'virtual'; unknown: string[];
    values: { speed: number; attack: number; maxHp: number };
};

export function buildPublicSpec(before: Participant, catalog: Catalog, raw: PublicSpec, contentVersion?: string) {
    const spec = publicSpecSchema.parse(raw);
    const unit = catalog.units.find(unit => unit.id === before.definition);
    if (before.definition !== spec.definition || !unit) throw new Error('현재 상대 캐릭터와 가설의 공개 캐릭터 정의가 다릅니다.');
    if (spec.equipmentEnhancement && !spec.equipment) throw new Error('강화 단계와 함께 공개 장비 정의를 선택하세요.');
    if (spec.equipment && !catalog.equipment.some(row => row.id === spec.equipment) && !before.equipment.includes(spec.equipment))
        throw new Error('현재 콘텐츠에서 공개 장비 정의를 찾을 수 없습니다.');
    if ((spec.level && +spec.level < 1) || (spec.stars && (+spec.stars < 1 || unit.growthRange &&
        (+spec.stars < unit.growthRange[0] || +spec.stars > unit.growthRange[1]))))
        throw new Error('공개 레벨 또는 성급이 유효하지 않습니다.');
    const rejected: string[] = [];
    const valid: SpecCandidate[] = [];
    const seen = new Set<string>();
    let duplicate = 0;
    function include(actor: Participant, name: string, type: SpecCandidate['type'], unknown: string[]) {
        const signature = generateFighter(actor, catalog);
        if (seen.has(signature)) { duplicate++; return; }
        seen.add(signature);
        valid.push({ actor, name, type, unknown, values: {
            speed: Number(actor.stats.speed || unit!.defaults?.speed),
            attack: Number(actor.stats.attack || unit!.defaults?.attack),
            maxHp: Number(actor.stats.max_hp || unit!.defaults?.maxHp)
        } });
    }
    for (const [index, card] of spec.cards.entries()) {
        const name = '조립 카드 ' + (index + 1);
        try {
            if (!contentVersion || card.content.version !== contentVersion || card.content.definition !== before.definition)
                throw new Error('공개 캐릭터 또는 현재 콘텐츠 버전과 일치하지 않습니다.');
            if (spec.stars && card.progress.displayStars !== +spec.stars)
                throw new Error('공개 성급과 일치하지 않습니다.');
            if (spec.level && card.progress.effectiveLevel !== +spec.level)
                throw new Error('공개 유효 레벨과 일치하지 않습니다.');
            if (spec.equipment && !card.effects.some(effect => effect.id === spec.equipment &&
                (!spec.equipmentEnhancement || effect.rank?.enhancement === +spec.equipmentEnhancement)))
                throw new Error('공개 장비 효과 또는 강화 단계와 일치하지 않습니다.');
            const actor = ownedParticipant(cardCharacter(card, before.definition), card.dataVersion, before.team, true);
            const unknown = card.complete ? [] : ['부분 조립: 미산정 보정이 남아 있습니다.'];
            if (actor.missingImportedSkillSlots?.length) unknown.push('미확인 스킬 강화는 콘텐츠 기본값을 사용합니다.');
            // Use the complete supplied profile, never supplement it from another
            // source. Retain only scenario-specific gauge/AP and slot identity.
            include({ ...actor, id: before.id, stats: { ...actor.stats, gauge: before.stats.gauge,
                ap: before.stats.ap }, immunity: before.immunity, restrictions: before.restrictions }, name, 'assembled', unknown);
        } catch (error) { rejected.push(name + ': ' + (error as Error).message); }
    }
    for (const [index, row] of spec.rows.entries()) {
        const name = row.name.trim() || '가상 가설 ' + (index + 1);
        try {
            if (!(+row.speed > 0 && row.attack !== '' && +row.attack <= 2147483647 && +row.maxHp > 0 && +row.maxHp <= 2147483647))
                throw new Error('속도·공격력·최대 HP를 하나의 조합으로 입력하세요.');
            if (spec.stars && before.imported && +spec.stars !== before.imported.progress.displayStars)
                throw new Error('기존 조립 캐릭터의 공개 성급이 다릅니다. 맞는 조립 카드를 사용하세요.');
            if (spec.level && before.imported && +spec.level !== before.imported.progress.effectiveLevel)
                throw new Error('기존 조립 캐릭터의 공개 레벨이 다릅니다. 맞는 조립 카드를 사용하세요.');
            if (spec.equipment && (!before.equipment.includes(spec.equipment) ||
                spec.equipmentEnhancement && before.equipmentRanks?.[spec.equipment]?.enhancement !== +spec.equipmentEnhancement))
                throw new Error('기존 캐릭터의 공개 장비 조건과 다릅니다. 맞는 조립 카드를 사용하세요.');
            const unknown = ['장비·계정 보정 및 해당 스탯 조합의 실현 가능성 미검증'];
            if (spec.level && !before.imported) unknown.push('입력한 공개 레벨의 조립값은 적용하지 않았습니다.');
            include({ ...before, stats: { ...before.stats,
                growth: spec.stars || before.stats.growth, speed: String(+row.speed), attack: String(+row.attack), max_hp: String(+row.maxHp),
                hp: before.stats.hp ? String(Math.min(+before.stats.hp, +row.maxHp)) : undefined } }, name, 'virtual', unknown);
        } catch (error) { rejected.push(name + ': ' + (error as Error).message); }
    }
    return { candidates: valid.slice(0, spec.budget), remaining: Math.max(0, valid.length - spec.budget), duplicate, rejected };
}

export function parsePublicSpec(source: string): PublicSpec {
    if (new TextEncoder().encode(source).byteLength > 400 * 1024) throw new Error('공개 상대 조건 파일이 너무 큽니다.');
    return publicSpecSchema.parse(JSON.parse(source));
}
