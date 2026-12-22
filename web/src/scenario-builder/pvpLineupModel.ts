import type { OuterplaneImport } from '../contracts/protocol';
import type { Draft, Participant } from './draft';
import type { Lineup } from './scenarioMatrixModel';

/** Captures use prepared assignments, not new inventory selections.
 * Snapshots intentionally omit physical IDs, but current compatible inventory
 * proves an assignment impossible if it uses more matching copies than owned. */
export function eligibleLobbyLineup(participants: Participant[], account?: OuterplaneImport) {
    if (!account?.inventory) return;
    const key = (row: { definitionId:number; slot:string|null; enhancement:number|null;
        breakthrough:number|null; singularity:number|null }) =>
        JSON.stringify([row.definitionId, row.slot?.toLowerCase() ?? null, row.enhancement, row.breakthrough, row.singularity]);
    const available = new Map<string,number>();
    for (const item of account.inventory.items) {
        const sig=key(item); available.set(sig,(available.get(sig) ?? 0)+1);
    }
    for (const character of participants) {
        const imported=character.imported;
        if (!imported || imported.version.hash!==account.version.hash || imported.version.resource!==account.version.resource)
            continue;
        for (const gear of imported.gear) {
            const sig=key(gear), count=available.get(sig) ?? 0;
            if (!count) throw new Error('보유 장비 사본이 부족하거나 현재 인벤토리와 편성의 장비 성장 조건이 다릅니다.');
            available.set(sig,count-1);
        }
    }
}

export function replaceLobbyLineup(draft: Draft, lineup: Lineup, account?: OuterplaneImport): Draft {
    if (!draft.teams.includes(lineup.team)) throw new Error('선택한 편성의 아군 진영이 현재 초안에 없습니다.');
    const allies = lineup.draft.participants.filter(p => p.team===lineup.team);
    const other = draft.participants.filter(p => p.team!==lineup.team);
    const participants = [...structuredClone(allies), ...other];
    if (new Set(participants.map(p => p.id)).size !== participants.length)
        throw new Error('편성과 현재 상대의 참가자 ID가 중복됩니다.');
    const previous=new Map(draft.participants.map(p=>[p.id,p.definition]));
    const next=new Map(participants.map(p=>[p.id,p.definition]));
    for(const action of draft.actions)
        if([action.actor,...action.targets.trim().split(/\s+/).filter(Boolean)].some(id=>!next.has(id)||next.get(id)!==previous.get(id)))
            throw new Error('편성 변경이 기록된 행동과 충돌합니다. 기존 행동 계획을 확인하세요.');
    eligibleLobbyLineup(participants,account);
    const libraryRoots = [...new Set([...(draft.libraryRoots ?? []), ...(lineup.draft.libraryRoots ?? [])])];
    return {...draft, participants, ...(libraryRoots.length?{libraryRoots}:{})};
}
