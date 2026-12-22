import type { GoalRequest } from './GoalAnalysis';

// Public stage-sheet capacities, not monster growth-table maxima or synthetic starting WG.
// Kept with the corresponding published stage-model selections.
const publicBossCapacities = new Map([
    ['unidentified-chimera-13', '63'], ['glicys-13', '60'], ['shichifuja-very-hard', '60']
]);
export const publicBossWeaknessGauge = (definition: string) => publicBossCapacities.get(definition);

const action = (actorId: string, skillId: string) => ({
    number: 1, event: { kind: 'skill_used' as const, actorId, skillId, actionKind: 'selected' as const }
});
const damage = (target: string, value: number): GoalRequest['goals'][number] => ({
    name: '보스에게 정산된 아군 피해 ' + value.toLocaleString('ko-KR') + ' 이상',
    condition: { kind: 'compare', metric: { kind: 'damage', source: { teamId: 'blue' }, target: { actorId: target } }, operator: 'gte', value }
});
const precedes: GoalRequest['goals'][number] = {
    name: '이터널이 키메라보다 먼저 공격',
    condition: { kind: 'precedes', first: action('eternal', 'feast-of-the-dead'), last: action('chimera', 'who-are-you') }
};
const fromGlicys = (actorId: string, statusId: string) => ({
    kind: 'status_applied' as const, actorId, statusId, sourceId: 'glicys'
});
const glicysElementFilter: GoalRequest['goals'][number] = {
    name: '화·수 속성만 빙결·속도 감소',
    condition: { kind: 'and', items: [
        ...['aer', 'snow'].flatMap(actorId => ['outerplane-freeze', 'outerplane-speed-down'].map(statusId => ({
            kind: 'occurs' as const, event: fromGlicys(actorId, statusId)
        }))),
        ...['outerplane-freeze', 'outerplane-speed-down'].map(statusId => ({
            kind: 'not' as const, item: { kind: 'occurs' as const, event: fromGlicys('rhona', statusId) }
        }))
    ] }
};
const shichifujaPoisonGuard: GoalRequest['goals'][number] = {
    name: '중독 대상에게만 방어·속도 감소',
    condition: { kind: 'and', items: ['outerplane-defense-down', 'outerplane-speed-down'].flatMap(statusId => [
        { kind: 'occurs' as const, event: { kind: 'status_applied' as const, actorId: 'poisoned', statusId, sourceId: 'boss' } },
        { kind: 'not' as const, item: { kind: 'occurs' as const, event: { kind: 'status_applied' as const, actorId: 'control', statusId, sourceId: 'boss' } } }
    ]) }
};
const glicysOpeningComplete: GoalRequest['goals'][number] = {
    name: '두 번째 단일 공격 실행',
    condition: { kind: 'occurs', event: action('second', 'strike').event }
};
const shichifujaBasicContact: GoalRequest['goals'][number] = {
    name: '시치후샤 기본기 사용',
    condition: { kind: 'occurs', event: action('shichifuja', 'creeping-toxin').event }
};
export const pveOpenings: ReadonlyArray<{ id: string; name: string; depth: number; goals: GoalRequest['goals'] }> = [
    { id: 'gustav-very-hard-wg-opening', name: '구스타프 베리 하드 1-5 · 선행 공격', depth: 2, goals: [{
        name: '광역기 전에 스노우의 서릿발 사용',
        condition: { kind: 'precedes', first: action('snow', 'frostblow'), last: action('gustav', 'gluttony') }
    }] },
    { id: 'chimera-13-turn-order', name: '미확인 키메라 13 · 시작 게이지 95', depth: 3, goals: [precedes, damage('chimera', 1100)] },
    { id: 'chimera-13-slower-boss-gauge', name: '미확인 키메라 13 · 시작 게이지 82', depth: 3, goals: [precedes, damage('chimera', 1100)] },
    { id: 'chimera-13-break-opening', name: '미확인 키메라 13 · 초기 WG 2에서 Break', depth: 1, goals: [{
        name: '첫 공격으로 Break 진입',
        condition: { kind: 'occurs', event: { kind: 'break_entered', actorId: 'chimera' } }
    }] },
    { id: 'glicys-13-turn-start-elements', name: '글리시스 13 · 화·수·지속성 첫 빙결', depth: 1, goals: [glicysElementFilter] },
    { id: 'glicys-13-boss-first', name: '글리시스 13 · 보스 직공', depth: 2, goals: [glicysOpeningComplete] },
    { id: 'glicys-13-underling-first', name: '글리시스 13 · 하수인 우선 처치', depth: 2, goals: [glicysOpeningComplete] },
    { id: 'shichifuja-very-hard-poison-guard', name: '시치후샤 베리 하드 · 중독 대상 S2', depth: 1, goals: [shichifujaPoisonGuard] },
    { id: 'shichifuja-very-hard-wg', name: '시치후샤 베리 하드 · 마법형', depth: 2, goals: [damage('shichifuja', 1)] },
    { id: 'shichifuja-very-hard-non-mage', name: '시치후샤 베리 하드 · 비마법형', depth: 2, goals: [damage('shichifuja', 1)] },
    { id: 'shichifuja-very-hard-left-mage', name: '시치후샤 베리 하드 · 맨 왼쪽 마법형 (WG 60, 턴 시작 회복)', depth: 1, goals: [shichifujaBasicContact] },
    { id: 'shichifuja-very-hard-left-non-mage', name: '시치후샤 베리 하드 · 맨 왼쪽 비마법형 (WG 60, 턴 시작 회복)', depth: 1, goals: [shichifujaBasicContact] }
];
