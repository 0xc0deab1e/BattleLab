// Only visible/eligible selected instances are candidates. Selection order, not
// inventory order, governs the bounded evaluation and its pre-run preview.
export function planOwnedGearCandidates<T extends { itemId: string }>(visible: readonly T[], chosen: readonly string[], limit: number) {
    const byId = new Map(visible.map(item => [item.itemId, item]));
    const selected = [...new Set(chosen)].flatMap(id => {
        const item = byId.get(id);
        return item ? [item] : [];
    });
    return { selected, candidates: selected.slice(0, limit), untested: selected.slice(limit) };
}

export function moveOwnedGearCandidate(chosen: string[], id: string, direction: -1 | 1): string[] {
    const index = chosen.indexOf(id);
    const next = index + direction;
    if (index < 0 || next < 0 || next >= chosen.length) return chosen;
    const ordered = [...chosen];
    [ordered[index], ordered[next]] = [ordered[next], ordered[index]];
    return ordered;
}
