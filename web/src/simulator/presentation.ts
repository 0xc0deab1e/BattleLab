import type { LibraryUse } from '../content-library/library';
import type { Unit } from '../contracts/protocol';

const priority = (team: string) => team === 'blue' ? 0 : team === 'red' ? 1 : 2;
export const combatTeamName = (team: string) => team === 'blue' ? '아군' : team === 'red' ? '적군' : team;
export const combatTeams = (units: Unit[]) => [...new Set(units.map(unit => unit.team))]
    .sort((a, b) => priority(a) - priority(b) || (a < b ? -1 : a > b ? 1 : 0));
export function combatNames(units: Unit[], library?: LibraryUse) {
    const base = new Map(library?.entries.filter(row => row.kind === 'unit').map(row => [row.id, row.name]));
    const groups = new Map<string, Unit[]>();
    for (const unit of units) {
        const name = base.get(unit.definitionId) || unit.definitionId;
        const group = groups.get(name) ?? [];
        group.push(unit);
        groups.set(name, group);
    }
    const names = new Map<string, string>();
    for (const [name, matches] of groups) {
        for (const team of combatTeams(matches)) {
            const sameTeam = matches.filter(unit => unit.team === team);
            sameTeam.forEach((unit, i) => names.set(unit.id, matches.length === 1 ? name :
                `${name} · ${combatTeamName(team)}${sameTeam.length > 1 ? ' ' + (i + 1) : ''}`));
        }
    }
    return (id: string) => names.get(id) ?? id;
}
