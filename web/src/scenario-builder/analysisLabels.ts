import type { GoalActor } from './GoalAnalysis';

export type AnalysisLabels = {
    actor: (id: string) => string;
    team: (id: string) => string;
    skill: (actorId: string, id: string) => string;
    status: (id: string) => string;
};
export const fallbackLabels: AnalysisLabels = {
    actor: id => id, team: id => id, skill: (_, id) => id, status: id => id
};
export type StatusNames = ReadonlyMap<string, string>;
export type StatusCategory = 'Buff' | 'Debuff' | 'Unique';
export const categoryLabels: Record<StatusCategory, string> = { Buff: '강화 효과', Debuff: '약화 효과', Unique: '고유 상태' };
export const categoryName = (category: StatusCategory | undefined) => category ? categoryLabels[category] : '종류 미확인';
export const matchesStatus = (id: string, names: StatusNames, query: string) =>
    [id, names.get(id)].some(text => text?.toLocaleLowerCase().includes(query.trim().toLocaleLowerCase()));

export function analysisLabels(actors: GoalActor[], names: StatusNames, teamOrder: readonly string[]): AnalysisLabels {
    const byId = new Map(actors.map(actor => [actor.id, actor]));
    const team = (id: string) => teamOrder[0] === id ? '아군' : teamOrder[1] === id ? '적군' : id;
    return {
        actor: id => {
            const actor = byId.get(id);
            if (!actor) return id;
            // Slot is counted in the original lineup, not the filtered selector.
            if (actors.filter(other => other.name === actor.name).length === 1) return actor.name;
            const slot = actors.filter(other => other.team === actor.team).findIndex(other => other.id === id) + 1;
            return `${actor.name} (${team(actor.team)} ${slot}번)`;
        },
        team,
        skill: (actorId, id) => byId.get(actorId)?.skillNames?.[id] ?? id,
        status: id => names.get(id) ?? id
    };
}
