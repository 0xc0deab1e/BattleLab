import { z } from 'zod';
import type { Participant } from './draft';
import type { LobbyRun } from './pvpRecord';
import type { OpponentTeamSpecResult } from '../contracts/protocol';

// Store only public machine codes and the evaluated ally's ordinal seat. Never
// copy actor IDs, item instances, gear objects, raw diagnostics, or assumptions.
const publicCode=z.string().max(160).regex(/^[a-zA-Z][a-zA-Z0-9_.:-]*(?:\/[a-zA-Z0-9_.:-]+)*$/)
    .refine(code=>!/[0-9]{11,}/.test(code));
const codes=z.array(publicCode).max(256);
export const allyCoverageSchema=z.array(z.discriminatedUnion('source',[
    z.object({position:z.int().min(1).max(4),source:z.literal('manual')}),
    z.object({position:z.int().min(1).max(4),source:z.literal('imported'),
        unsupported:codes, diagnostics:codes, incomplete:z.boolean(), metadataIncomplete:z.boolean(), virtualEquipment:z.boolean().optional()})
])).min(1).max(4).refine(rows=>rows.every((row,i)=>row.position===i+1));
export type AllyCoverage=z.infer<typeof allyCoverageSchema>;
function clean(values:string[]|undefined){
    const valid=[...new Set((values??[]).filter(value=>publicCode.safeParse(value).success))];
    return {values:valid.slice(0,256),missing:!values||valid.length!==new Set(values).size||valid.length>256};
}
export function captureAllyCoverage(allies:readonly Participant[],mode?:'pvp'|'nonpvp',trackVirtual=false):AllyCoverage|undefined{
    if(!allies.length||allies.length>4)return undefined;
    return allies.map((ally,index)=>{
        const position=index+1;
        if(!ally.imported)return {position,source:'manual'};
        const unsupported=clean(ally.imported.unsupported),diagnostics=clean(ally.imported.diagnostics);
        // GV802/GV903 client-derived reference excludes these effects in PvP.
        // Preserve raw import and previously archived rows; only filter fresh PvP coverage.
        const noAffinity=mode==='pvp'&&['1.11.802','1.11.903'].includes(ally.imported.version?.resource);
        const applicable=unsupported.values.filter(key=>!noAffinity||
            (key!=='trust-combat-effects'&&key!=='daily-gift-activation-unverified'));
        // A model may be partial despite no listed unsupported effect (e.g.
        // unknown growth / skill inputs). A deferred key isn't a guessed effect.
        return {position,source:'imported',unsupported:applicable,diagnostics:diagnostics.values,
            incomplete:!ally.imported.complete||!!ally.missingImportedSkillSlots?.length||
                (trackVirtual&&(!!ally.assembledBaseline||!!ally.assembledSkillBaseline||
                    Number(ally.stats.growth)!==ally.imported.progress.displayStars)),
            metadataIncomplete:unsupported.missing||diagnostics.missing,
            ...(trackVirtual&&ally.equipmentBaseline?{virtualEquipment:true,metadataIncomplete:true}:{})};
    });
}
type Candidate=OpponentTeamSpecResult['candidates'][number];
export function opponentCoverage(candidate:Candidate|undefined){
    if(!candidate||candidate.status==='unassemblable'||!candidate.slots)return undefined;
    const slots=candidate.slots.map((slot,index)=>({position:index+1,unsupported:slot.unsupported,
        diagnostics:slot.diagnostics}));
    // Explicit account profiles are modeled inputs, not omissions; distinguish
    // them from unresolved archive / geas and assembly diagnostic codes.
    const unresolved=candidate.accountUncertainty?.filter(note=>note.endsWith(': unresolved'))??[];
    return {slots,unresolved,unknown:!candidate.accountUncertainty||slots.length!==4||
        unresolved.length>0||slots.some(slot=>!slot.diagnostics||slot.diagnostics.length>0||!slot.unsupported)};
}
export function modelCoverageSummary(allies:AllyCoverage|undefined,runs:readonly LobbyRun[]){
    const allyImported=allies?.filter(row=>row.source==='imported').length;
    const allyUnsupported=allies?.filter(row=>row.source==='imported'&&row.unsupported.length>0).length??0;
    const allyUnknown=allies===undefined?undefined:allies.filter(row=>row.source==='manual'||row.incomplete||
        row.metadataIncomplete||row.diagnostics.length>0).length;
    const hypotheses=runs.flatMap(run=>{
        if(!run.result?.evaluation)return [];
        const ids=new Set(run.result.evaluation.hypotheses.map(h=>h.id));
        return run.result.candidates.filter(candidate=>ids.has(candidate.id)).map(opponentCoverage);
    });
    const opponentUnsupported=hypotheses.filter(h=>h?.slots.some(slot=>slot.unsupported?.length)).length;
    const opponentUnknown=hypotheses.filter(h=>!h||h.unknown).length;
    return {allyImported,allyUnsupported,allyUnknown,opponentUnsupported,opponentUnknown,evaluatedHypotheses:hypotheses.length};
}

export const comparisonSideCoverageSchema=z.object({allies:allyCoverageSchema.optional(),opponents:allyCoverageSchema.optional(),publicOpponent:z.boolean().optional()});
export type ComparisonSideCoverage=z.infer<typeof comparisonSideCoverageSchema>;
export function captureComparisonCoverage(participants:readonly Participant[],team:string,publicOpponent=false,mode?:'pvp'|'custom'|'pve-observed'):ComparisonSideCoverage{
    const evaluatedMode=mode==='pvp'&&!publicOpponent?'pvp':'nonpvp';
    return {allies:captureAllyCoverage(participants.filter(p=>p.team===team),evaluatedMode,true),
        ...(publicOpponent?{publicOpponent:true}:{opponents:captureAllyCoverage(participants.filter(p=>p.team!==team),evaluatedMode,true)})};
}
