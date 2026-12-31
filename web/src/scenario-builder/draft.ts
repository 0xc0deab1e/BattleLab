import { z } from 'zod';
import { publicBossWeaknessGauge } from './pveGoals';
import { equipmentRanksSchema, importGearSchema, importProgressSchema, importVersionSchema, maxDslDocuments,
    type Catalog, type Document, type OuterplaneImport, type OwnedCharacter } from '../contracts/protocol';

export const statFields = [
    ['speed', '속도'], ['max_hp', '최대 HP'], ['hp', '초기 HP'], ['attack', '공격력'],
    ['defense', '방어력'], ['gauge', '초기 행동 게이지'], ['ap', '초기 AP'], ['effectiveness', '효과 적중'],
    ['resilience', '효과 저항'], ['critical_rate', '치명 확률'], ['critical_damage', '치명 피해'],
    ['penetration', '관통력'], ['damage_increase', '피해 증가'], ['damage_reduction', '피해 감소'],
    ['critical_damage_reduction', '치명 피해 감소'], ['final_damage_increase', '최종 피해 증가'],
    ['final_damage_reduction', '최종 피해 감소'], ['growth', '초월 단계'], ['break_damage_bonus', '브레이크 대상 추가 피해(‰)'],
    ['revenge_set_tier', '복수 세트 단계'],
    ['patience_set_tier', '인내 세트 단계'],
    ['swiftness_set_tier', '신속 세트 단계'],
    ['fortification_charges', '개전 방벽 보호 횟수'],
    ['weakness_damage_bonus', '약화 대상 피해 증가(‰)'], ['augmentation_damage_bonus', '강화 보유 시 피해 증가(‰)'],
    ['exclusive_kill_ap', '전용장비 처치 AP'], ['exclusive_hit_ap', '전용장비 피격 AP'],
    ['armor_entry_ap', '방어구 세트 입장 AP'], ['armor_entry_immunity', '방어구 세트 입장 면역'],
    ['lifesteal', '흡혈(‰)'],
    ['counter_rate', '반격 확률(‰)'],
    ['armor_damage_reduction', '방어구 세트 피해 감소(‰)']
] as const;
const affinityStatKeys = ['affinity_attack', 'affinity_defense', 'affinity_hp', 'daily_gift_eligible'] as const;
export type StatField = typeof statFields[number][0] | 'team_talisman' | typeof affinityStatKeys[number];
const statKeys = [...statFields.map(([key]) => key), 'team_talisman', ...affinityStatKeys] as const;
const stats = z.partialRecord(z.enum(statKeys), z.string());
// Optional marker distinguishes a complete snapshot from older v1 drafts that
// preserved only speed, attack and HP. No change to the draft envelope version.
const baseline = z.strictObject({
    ...Object.fromEntries(statKeys.map(key => [key, z.string().optional()])) as Record<StatField, z.ZodOptional<z.ZodString>>,
    version: z.literal(2).optional()
});
export const battleModes = ['custom', 'pvp', 'pve-observed'] as const;
export type BattleMode = typeof battleModes[number];
const apRules = [
    'outerplane-natural-turn-ap', 'outerplane-ranger-natural-turn-ap',
    'outerplane-striker-basic-finish-ap', 'outerplane-defender-hit-ap', 'outerplane-healer-ally-hit-ap'
] as const;
const cpRule = 'outerplane-pve-observed-isolated-color-cp';
export const pveChainOpener = 'outerplane-pve-chain-open';
export function modeLibraryRoots(mode: BattleMode | undefined, roots: string[]): string[] {
    if (!mode || mode === 'custom') return roots;
    return [...new Set([...roots, 'outerplane/class-ap-gv1.11.801', ...(mode === 'pve-observed'
        ? ['outerplane/pve-observed-cp-gv1.11.801', 'outerplane/' + pveChainOpener] : [])])];
}

const participant = z.object({
    weaknessGauge: z.string().optional(),
    initialWeaknessGauge: z.string().optional(),
    preset: z.literal('training-dummy-v1').optional(),
    assembledBaseline: baseline.optional(),
    equipmentBaseline: z.object({ equipment: z.array(z.string()), equipmentRanks: equipmentRanksSchema.optional(),
        sharedEquipment: z.array(z.string()).optional() }).strict().optional(),
    assembledSkillBaseline: z.record(z.string(), z.string()).optional(),
    missingImportedSkillSlots: z.array(z.int().min(1).max(3)).max(3).optional(),
    id: z.string(), definition: z.string(), team: z.string(), stats, element: z.string(),
    levels: z.record(z.string(), z.string()), equipment: z.array(z.string()),
    equipmentRanks: equipmentRanksSchema.optional(), sharedEquipment: z.array(z.string()).optional(),
    immunity: z.array(z.string()), restrictions: z.array(z.string()),
    imported: z.object({ version: importVersionSchema, evidence: z.string(), progress: importProgressSchema,
        definitionId: z.int(), effectiveDefinitionId: z.int(), gear: z.array(importGearSchema), complete: z.boolean(),
        diagnostics: z.array(z.string()), assumptions: z.array(z.string()), unsupported: z.array(z.string()) }).optional()
}).strict();
export const draftSchema = z.object({
    initialGaugeRandom: z.enum(['on', 'off']).optional(),
    libraryRoots: z.array(z.string()).max(maxDslDocuments).optional(),
    mode: z.enum(battleModes).optional(),
    pveInitialCp: z.string().optional(),
    pveStageMode: z.enum(['monad_gate', 'dimensional_singularity']).optional(),
    dailyGiftActor: z.string().optional(),
    version: z.literal(1), seed: z.string(), limit: z.string(), teams: z.array(z.string()).min(1).max(32),
    participants: z.array(participant).max(32),
    actions: z.array(z.object({ actor: z.string(), skill: z.string(), burst: z.enum(['0','1','2','3']).default('0'), targets: z.string() }).strict()).max(250)
}).strict();
export type Draft = z.infer<typeof draftSchema>;
export type Participant = z.infer<typeof participant>;
export const emptyDraft: Draft = { version: 1, seed: '42', limit: '250', teams: ['blue', 'red'], participants: [], actions: [] };
export const emptyParticipant = (id: string, definition: string, team: string): Participant =>
    ({ id, definition, team, stats: {}, element: '', levels: {}, equipment: [], immunity: [], restrictions: [] });

// Mirrors the current DSL stat_source assembled input requirements. Missing values cannot
// be supplied from manual defaults without re-applying equipment or inventing a stat.
export function missingAssembledStats(values?: Record<string,string> | null) {
    const required = ['speed','max_hp','attack','defense','effectiveness','resilience','critical_rate','critical_damage',
        'penetration','damage_increase','damage_reduction','critical_damage_reduction'];
    return statFields.flatMap(([key,label])=>required.includes(key)&&!values?.[key]?[label]:[]);
}

export function ownedParticipant(row: OwnedCharacter, version: OuterplaneImport['version'], team: string, allowPartial: boolean): Participant {
    const missingSkillSlots = row.skillLevels.flatMap((level, index) => level === null ? [index + 1] : []);
    if (!row.contentId || !row.progress || !row.stats || row.skillLevels.some(level => level !== null && (level < 1 || level > 5)) ||
        ((!row.complete || missingSkillSlots.length > 0) && !allowPartial))
        throw new Error('전투 콘텐츠, 계산 스탯 및 유효한 스킬 강화가 필요합니다. 부분 결과는 사용 동의를 확인하세요.');
    const missingStats = missingAssembledStats(row.stats);
    if (missingStats.length) throw new Error('전투에 필요한 조립 스탯이 없습니다: '+missingStats.join(', '));
    return {
        ...emptyParticipant('', row.contentId, team),
        stats: stats.parse({ ...row.stats, growth: String(row.progress.displayStars) }),
        levels: Object.fromEntries(Object.entries(row.levels).map(([id, level]) => [id, String(level)])),
        ...(missingSkillSlots.length && { missingImportedSkillSlots: missingSkillSlots }),
        equipment: row.equipment,
        equipmentRanks: row.equipmentRanks, sharedEquipment: row.sharedEquipment,
        imported: { version, evidence: row.evidence, progress: row.progress, gear: row.gear, complete: row.complete,
            definitionId: row.definitionId, effectiveDefinitionId: row.effectiveDefinitionId,
            diagnostics: row.diagnostics.map(diagnostic => diagnostic.code), assumptions: row.assumptions, unsupported: row.unsupported }
    };
}
const word = (value: string) => {
    if (!/^[^\s();]+$/u.test(value)) throw new Error('식별자에 공백, 괄호 또는 세미콜론을 사용할 수 없습니다.');
    return value;
};
const number = (value: string, expression: RegExp) => {
    if (!expression.test(value)) throw new Error('잘못된 수치 입력 · ' + value);
    return value;
};
const nat = /^\d+$/;
const decimal = /^[+-]?\d+(?:\.\d+)?$/;
const ratio = /^[+-]?\d+(?:\.\d+)?(?:(?:\/[+-]?\d+(?:\.\d+)?)|%)?$/;
const integerFields = new Set(['max_hp', 'hp', 'attack', 'defense', 'growth', 'break_damage_bonus',
    'exclusive_kill_ap', 'exclusive_hit_ap', 'armor_entry_ap', 'armor_entry_immunity', 'lifesteal', 'counter_rate', 'armor_damage_reduction', 'revenge_set_tier', 'patience_set_tier', 'swiftness_set_tier', 'fortification_charges', 'weakness_damage_bonus', 'augmentation_damage_bonus']);
const decimalFields = new Set(['speed', 'gauge', 'effectiveness', 'resilience']);
export const teamTalismanPattern = /^(?:\((?:attack|defense|max_hp|critical_rate|critical_damage|effectiveness|resilience|damage_increase|damage_reduction) [1-9]\d{0,9} [1-9]\d{0,3}\))(?: \((?:attack|defense|max_hp|critical_rate|critical_damage|effectiveness|resilience|damage_increase|damage_reduction) [1-9]\d{0,9} [1-9]\d{0,3}\))*$/u;
const ordered = (values: Record<string, string>) => Object.keys(values).sort().filter(key => values[key] !== '');
// Undefined means use the current definition's default; empty is an explicit opt-out.
export const effectiveWeaknessGauge = (p: Pick<Participant, 'definition' | 'weaknessGauge'>) =>
    p.weaknessGauge ?? publicBossWeaknessGauge(p.definition) ?? '';

export function generateFighter(p: Participant, catalog: Catalog, includeNote = false, mode?: BattleMode): string {
    const def = catalog.units.find(unit => unit.id === p.definition);
    if (!def) throw new Error(`${p.id}의 캐릭터 정의 ${p.definition}이 없습니다. 라이브러리에서 추가하거나 콘텐츠 파일을 가져오세요.`);
    if (def.growthRange && p.stats.growth) {
        const [minimum, maximum] = def.growthRange;
        if (!nat.test(p.stats.growth) || Number(p.stats.growth) < minimum || Number(p.stats.growth) > maximum)
            throw new Error(`${p.id}의 초월 단계는 ${minimum}~${maximum} 중에서 선택하세요.`);
    }
    const maxHp = p.stats.max_hp || def.defaults?.maxHp;
    if (!maxHp || Number(maxHp) <= 0) throw new Error(`${p.id}의 최대 HP에 양수를 입력하세요.`);
    if (Number(p.stats.hp || maxHp) < 1 || Number(p.stats.hp || maxHp) > Number(maxHp))
        throw new Error(`${p.id}의 초기 HP는 1에서 최대 HP 사이여야 합니다.`);
    if (Number(p.stats.speed || def.defaults?.speed || 0) <= 0)
        throw new Error(`${p.id}의 속도에 양수를 입력하세요.`);
    const fields = statFields.flatMap(([key]) => {
        const raw = p.stats[key];
        if (raw === undefined || raw === '') return [];
        try {
            return ['(' + key + ' ' + number(raw, integerFields.has(key) || key === 'ap' ? nat : decimalFields.has(key) ? decimal : ratio) + ')'];
        } catch { throw new Error(`${p.id}의 ${statFields.find(([field]) => field === key)?.[1]} 입력을 확인하세요 · ${raw}`); }
    });
    if (mode === 'pve-observed') {
        const maximum = effectiveWeaknessGauge(p);
        if (p.initialWeaknessGauge && !maximum) throw new Error('초기 WG를 지정하려면 최대 WG가 필요합니다.');
        if (maximum) {
            const wg = positiveResource(maximum, '최대 WG');
            const initial = p.initialWeaknessGauge ? positiveResource(p.initialWeaknessGauge, '초기 WG') : undefined;
            if (initial && Number(initial) > Number(wg)) throw new Error('초기 WG는 최대 WG를 넘을 수 없습니다.');
            fields.push(initial ? `(weakness_gauge ${wg} ${initial})` : `(weakness_gauge ${wg})`);
        }
    }
    if (p.stats.team_talisman) {
        fields.push('(team_talisman ' + number(p.stats.team_talisman, teamTalismanPattern) + ')');
    }
    for (const key of affinityStatKeys) {
        if (p.stats[key]) fields.push('(' + key + ' ' + number(p.stats[key], nat) + ')');
    }
    if (p.imported) fields.push('(stat_source assembled)');
    if (p.element) {
        if (!['neutral', 'fire', 'water', 'earth', 'light', 'dark'].includes(p.element)) throw new Error('정의되지 않은 속성입니다.');
        fields.push('(element ' + p.element + ')');
    }
    const levels = ordered(p.levels).map(skill => {
        const configured = def.skills.find(row => row.id === skill);
        const level = number(p.levels[skill], nat);
        if (!configured || Number(level) < 1 || Number(level) > configured.maxLevel)
            throw new Error(`${p.id}의 ${skill} 강화가 유효하지 않습니다. 스킬 강화 값을 다시 선택하세요.`);
        return '(' + word(skill) + ' ' + level + ')';
    });
    if (levels.length) fields.push('(levels ' + levels.join(' ') + ')');
    const equipment = p.equipment.map(id => {
        if (p.sharedEquipment?.includes(id) && !catalog.equipment.some(row => row.id === id))
            throw new Error(`${p.id}에 장착된 ${id}의 공통 장비 문서를 선택하거나 해당 장비 효과를 비활성화하세요.`);
        const rank = p.equipmentRanks?.[id];
        const qualifiers = [rank?.stars === undefined ? '' : `(stars ${number(String(rank.stars), nat)})`,
            rank?.enhancement === undefined ? '' : `(enhancement ${number(String(rank.enhancement), nat)})`,
            rank?.breakthrough === undefined ? '' : `(breakthrough ${number(String(rank.breakthrough), nat)})`].filter(Boolean);
        return qualifiers.length ? `(${word(id)} ${qualifiers.join(' ')})` : word(id);
    });
    if (equipment.length) fields.push('(equipment ' + equipment.join(' ') + ')');
    for (const [name, values] of [['immunity', p.immunity], ['restriction', p.restrictions]] as const) {
        if (values.length) fields.push('(' + name + ' ' + values.map(word).join(' ') + ')');
    }
    const fighter = '(fighter ' + [word(p.id), word(p.definition), word(p.team), ...fields].join(' ') + ')';
    if (!includeNote) return fighter;
    if (!p.imported) return '  ' + fighter;
    const { progress, version, complete } = p.imported;
    const safe = (value: string) => value.replace(/[^A-Za-z0-9._-]/g, '_');
    return `  ; OUTERPLANE ${safe(version.resource)} / ${safe(version.hash)} · Lv ${progress.effectiveLevel} · TransStar ${progress.transcendence} · ${complete ? 'FormulaDerived' : 'FormulaDerived partial'}\n  ${fighter}`;
}
function nonnegativeResource(value: string, label: string) {
    if (!nat.test(value) || BigInt(value) > 2147483647n) throw new Error(label + '에 0 이상의 정수를 입력하세요.');
    return value;
}
function positiveResource(value: string, label: string) {
    if (+nonnegativeResource(value, label) === 0) throw new Error(label + '에 양수를 입력하거나 비워 두세요.');
    return value;
}

export function chainParticipants(draft: Draft, catalog: Catalog) {
    if (draft.mode !== 'pve-observed') return [];
    const members = draft.participants.filter(p => p.team === draft.teams[0]);
    const opener = catalog.chainOpeners?.find(row => row.id === pveChainOpener);
    if (!opener || members.length !== opener.memberCount) return [];
    return members.every(p => catalog.units.find(unit => unit.id === p.definition)?.skills.some(skill => skill.id === opener.memberSkill))
        ? members : [];
}

export function modeDeclarations(draft: Draft, catalog: Catalog, chain = chainParticipants(draft, catalog)) {
    const gift = draft.mode !== 'pvp' && draft.dailyGiftActor
        && draft.participants.some(p => p.id === draft.dailyGiftActor && ['200', '400'].includes(p.stats.daily_gift_eligible ?? ''))
        ? ['(daily_gift ' + word(draft.dailyGiftActor) + ')'] : [];
    if (!draft.mode || draft.mode === 'custom') return gift;
    for (const id of apRules) if (!catalog.rules.some(row => row.id === id)) throw new Error('직업별 AP 공용 규칙을 불러오세요.');
    const combatMode = draft.mode === 'pvp' ? 'pvp' : draft.pveStageMode ?? 'pve';
    const rules = ['(battle_mode ' + combatMode + ')', ...gift, ...apRules.map(id => '(enable_rule ' + id + ')')];
    if (draft.mode === 'pvp') {
        // Omitting a pool does not disable innate/equipment CP writes; cap existing writes instead.
        return [...rules, ...draft.teams.filter(team => draft.participants.some(p => p.team === team))
            .map(team => '(team_cp ' + word(team) + ' 0 0)')];
    }
    const side = draft.teams[0];
    if (!draft.participants.some(p => p.team === side)) return rules;
    if (!catalog.rules.some(row => row.id === cpRule) || !catalog.chainOpeners?.some(row => row.id === pveChainOpener))
        throw new Error('PvE 공용 CP·체인 규칙을 불러오세요.');
    const initial = nonnegativeResource(draft.pveInitialCp || '0', '초기 CP');
    const members = chain.map(p => word(p.id)).join(' ');
    return [...rules, '(team_cp ' + word(side) + ' ' + initial + ')',
        '(enable_rule ' + cpRule + ' (team ' + word(side) + '))',
        ...(members ? ['(enable_chain ' + pveChainOpener + ' (openers ' + members + ') (members ' + members + '))'] : [])];
}

export function generateScenario(draft: Draft, catalog: Catalog, reserved: string[] = []): Document {
    if (!draft.participants.length) throw new Error('참가 객체를 추가하세요.');
    const teams = new Set(draft.teams.map(word));
    if (teams.size !== draft.teams.length) throw new Error('팀 이름은 서로 달라야 합니다.');
    const ids = new Set(draft.participants.map(p => word(p.id)));
    if (ids.size !== draft.participants.length) throw new Error('인스턴스 ID는 서로 달라야 합니다.');
    const seed = number(draft.seed, nat), limit = number(draft.limit, nat);
    if (BigInt(seed) > 18446744073709551615n || BigInt(limit) > 250n) throw new Error('Seed 또는 턴 한도를 확인하세요.');
    const fighters = draft.participants.map(p => {
        if (!teams.has(p.team)) throw new Error(`${p.id}의 진영 ${p.team}을 찾을 수 없습니다. 편성의 진영 설정을 확인하세요.`);
        return generateFighter(p, catalog, true, draft.mode);
    });
    if (new Set(draft.participants.map(row => row.team)).size !== 2)
        throw new Error('전투를 구성하려면 참가자가 있는 진영이 정확히 두 개여야 합니다.');
    const chain = chainParticipants(draft, catalog);
    const declarations = modeDeclarations(draft, catalog, chain);
    const acts = draft.actions.map(action => {
        const targets = action.targets.trim() ? action.targets.trim().split(/\s+/).map(word) : [];
        if (!ids.has(action.actor) || targets.some(target => !ids.has(target)) || new Set(targets).size !== targets.length)
            throw new Error('행동 계획의 참가자와 중복 대상을 확인하세요.');
        const actor = draft.participants.find(row => row.id === action.actor);
        const opener = action.skill === pveChainOpener && chain.some(p => p.id === action.actor);
        if (!opener && !catalog.units.find(unit => unit.id === actor?.definition)?.skills.some(skill => skill.id === action.skill))
            throw new Error(`${action.actor}에게 ${action.skill} 스킬이 없습니다. 행동 계획의 스킬을 확인하세요.`);
        const level = action.burst ?? '0';
        if (opener && (level !== '0' || targets.length !== chain.length || targets.some(target => !chain.some(p => p.id === target))))
            throw new Error('체인 공격에는 버스트 없이 아군 참가자 네 명을 순서대로 입력하세요.');
        const burst = level === '0' ? [] : [`(burst ${level})`];
        return '  (act ' + [word(action.actor), word(action.skill), ...burst, ...targets].join(' ') + ')';
    });
    const used = new Set([...catalog.documents.map(doc => doc.file), ...reserved]);
    let file = 'scenario-builder.battle';
    for (let n = 2; used.has(file); n++) file = 'scenario-builder-' + n + '.battle';
    const gaugeRandom = draft.initialGaugeRandom ? ' (initial_gauge_random ' + draft.initialGaugeRandom + ')' : '';
    return { file, source: ['(scenario (seed ' + seed + ') (max_turns ' + limit + ')' + gaugeRandom, ...declarations.map(row => '  ' + row), ...fighters, ...acts, ')', ''].join('\n') };
}

const storageKey = 'battlelab.builder.v1';
export function openDraft(): { draft: Draft; warning: string } {
    try {
        const raw = sessionStorage.getItem(storageKey);
        return { draft: raw ? draftSchema.parse(JSON.parse(raw)) : emptyDraft, warning: '' };
    } catch { return { draft: emptyDraft, warning: '저장된 빌더 초안을 복원할 수 없습니다.' }; }
}
export function saveDraft(draft: Draft) {
    try { sessionStorage.setItem(storageKey, JSON.stringify(draft)); return ''; }
    catch { return '이 탭에 빌더 초안을 저장할 수 없습니다.'; }
}
