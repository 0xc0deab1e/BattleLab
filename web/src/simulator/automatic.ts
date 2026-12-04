import type { Decision, State } from '../contracts/protocol';
import { validChoice } from './kifu';

export function displayOptions(decision: Decision) {
    return [...(decision.presentation ?? [])].sort((a, b) =>
        (a.slot ?? 4) - (b.slot ?? 4) || a.order - b.order || a.burstLevel - b.burstLevel);
}

// This policy only picks from the decision contract. Presentation hints are produced by the runtime.
export function chooseAutomatic(decision: Decision, state: State) {
    const owner = state.units.find(unit => unit.id === decision.actorId);
    const full = owner && state.units.filter(unit => unit.team === owner.team && !unit.isDead).every(unit => unit.hp === unit.maxHp);
    const options = displayOptions(decision);
    const priority = (option: typeof options[number]) => [
        Number(!(full && option.pureHeal)),
        Number(option.extraTurn),
        // Chain attacks have no decision contract yet.
        option.burstLevel,
        option.slot ?? 0
    ];
    const ranked = options
        .map(option => ({ choice: { skillId: option.skillId, burstLevel: option.burstLevel, targets: option.recommendedTargets },
            priority: priority(option) }))
        .filter(row => validChoice(decision, row.choice))
        .sort((left, right) => {
            for (const [index, value] of left.priority.entries()) {
                const difference = right.priority[index] - value;
                if (difference) return difference;
            }
            return 0;
        });
    return ranked[0]?.choice;
}
