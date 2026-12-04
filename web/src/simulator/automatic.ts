import type { Decision, State } from '../contracts/protocol';

export function displayOptions(decision: Decision) {
    return [...(decision.presentation ?? [])].sort((a, b) =>
        (a.slot ?? 4) - (b.slot ?? 4) || a.order - b.order || a.burstLevel - b.burstLevel);
}

// This policy only picks from the decision contract. Presentation hints are produced by the runtime.
export function chooseAutomatic(decision: Decision, state: State) {
    const owner = state.units.find(unit => unit.id === decision.actorId);
    const full = owner && state.units.filter(unit => unit.team === owner.team && !unit.isDead).every(unit => unit.hp === unit.maxHp);
    const options = displayOptions(decision);
    const priority = (option: typeof options[number]) =>
        full && option.pureHeal ? 0 : option.extraTurn ? 9 : option.burstLevel > 0 ? 5 + option.burstLevel
            : option.slot ?? 1;
    const available = options.filter(option => option.available);
    const best = available.reduce<typeof options[number] | undefined>((best, option) =>
        !best || priority(option) > priority(best) ? option : best, undefined);
    if (!best) return undefined;
    return { skillId: best.skillId, burstLevel: best.burstLevel, targets: best.recommendedTargets };
}
