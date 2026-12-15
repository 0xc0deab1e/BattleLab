import { z } from 'zod';

// From BattleStatInput.ToDslFields. Effectiveness/resilience are flat fields,
// while the ratio fields need conversion to the percentage shown on a stat sheet.
export const statFields = [
    ['max_hp', '최대 HP', false], ['attack', '공격력', false], ['defense', '방어력', false],
    ['speed', '속도', false], ['critical_rate', '치명타 확률', true], ['critical_damage', '치명타 피해', true],
    ['effectiveness', '효과 적중', false], ['resilience', '효과 저항', false], ['penetration', '관통', true],
    ['damage_increase', '피해 증가', true], ['damage_reduction', '피해 감소', true],
    ['critical_damage_reduction', '치명타 피해 감소', true]
] as const;
export const observationFields = [...statFields, ['battle_power', '전투력', false]] as const;
export type StatKey = typeof observationFields[number][0];
export type Stats = Partial<Record<StatKey, string>>;
type Decimal = { coefficient: bigint; places: number };
const pow10 = (n: number) => 10n ** BigInt(n);
const abs = (value: bigint) => value < 0n ? -value : value;

const keys = z.enum(observationFields.map(([key]) => key));
export const observationSchema = z.strictObject({
    format: z.literal('battlelab-outerplane-stat-observation'),
    version: z.literal(1),
    source: z.enum(['in-game-display', 'synthetic-fixture']),
    gameVersion: z.string().trim().min(1).max(80).nullable(),
    character: z.strictObject({ definitionId: z.int().positive(), effectiveDefinitionId: z.int().positive() }),
    stats: z.partialRecord(keys, z.string().max(40))
});
export type Observation = z.infer<typeof observationSchema>;
export type ObservationDraft = Pick<Observation, 'source' | 'stats'> & { gameVersion: string };
export const newObservation = (): ObservationDraft => ({ source: 'in-game-display', gameVersion: '', stats: {} });

function decimal(input: string | undefined): Decimal | undefined {
    const value = input?.trim();
    if (!value || value.length > 40 || !/^-?\d+(\.\d+)?$/.test(value)) return;
    const [whole, fraction = ''] = value.split('.');
    return { coefficient: BigInt(whole + fraction), places: fraction.length };
}

function observedDecimal(input: string, percent: boolean) {
    return decimal(percent ? input.trim().replace(/%$/, '') : input);
}

function display({ coefficient, places }: Decimal) {
    const digits = abs(coefficient).toString().padStart(places + 1, '0');
    const number = places ? (digits.slice(0, -places) + '.' + digits.slice(-places)).replace(/0+$/, '').replace(/\.$/, '') : digits;
    return (coefficient < 0n ? '-' : '') + number;
}

export function compareStat(observed: string | undefined, calculation: string | undefined, percent: boolean) {
    const input = observed?.trim() ?? '';
    const supplied = observedDecimal(input, percent);
    const raw = decimal(calculation);
    const calculated = raw && percent
        ? { coefficient: raw.coefficient * pow10(Math.max(0, 2 - raw.places)), places: Math.max(0, raw.places - 2) }
        : raw;
    if (!supplied || !calculated) return { invalid: !!input && !supplied,
        calculated: calculated && display(calculated) };
    const places = Math.max(supplied.places, calculated.places);
    const before = supplied.coefficient * pow10(places - supplied.places);
    const after = calculated.coefficient * pow10(places - calculated.places);
    const error = abs(after - before);
    const denominator = abs(before);
    const relative = denominator === 0n ? undefined : (error * 1_000_000n + denominator / 2n) / denominator;
    return {
        invalid: false,
        calculated: display(calculated),
        absolute: display({ coefficient: error, places }),
        relative: relative === undefined ? undefined
            : relative === 0n && error !== 0n ? '<0.0001' : display({ coefficient: relative, places: 4 }),
        equal: error === 0n
    };
}

export function readObservation(raw: unknown, character: Observation['character']): ObservationDraft {
    const result = observationSchema.safeParse(raw);
    if (!result.success) throw new Error('관측 JSON 형식 또는 버전이 지원되지 않습니다. v1 예제를 확인하세요.');
    const value = result.data;
    if (value.character.definitionId !== character.definitionId ||
        value.character.effectiveDefinitionId !== character.effectiveDefinitionId)
        throw new Error('관측 파일의 캐릭터·융합 정의 ID가 현재 선택과 다릅니다.');
    const present = observationFields.filter(([key]) => value.stats[key]?.trim());
    if (!present.length || present.some(([key, , percent]) => !observedDecimal(value.stats[key]!, percent)))
        throw new Error('관측값을 하나 이상 입력하세요. 쉼표 없이 소수점을 쓰고, %는 비율 항목에만 사용할 수 있습니다.');
    return { gameVersion: value.gameVersion ?? '', source: value.source, stats: value.stats };
}
