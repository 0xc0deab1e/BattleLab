import type { OpponentTeamSpecResult, OpponentWitness } from '../contracts/protocol';
import { modelCoverageSummary, opponentCoverage } from '../scenario-builder/pvpCoverage';
import { comparisonRecords, isPvpComparison, recordRuns, type PvpRecord, type ActualResult, type ObservedActor, type ObservedSkill, type LobbyRun } from '../scenario-builder/pvpRecord';
import { forms } from '../scenario-builder/scenarioMatrixModel';
import { seedCounts, type SeedCounts } from '../scenario-builder/pvpSamples';
import type { StoredEntry, WorkspaceRepository, WorkspaceRow } from './repository';

type Rational = { numerator: string; denominator: string };
type Evidence = NonNullable<OpponentTeamSpecResult['evaluation']>['policies'][number]['results'][number];
type ExactEvidence = Extract<Evidence['evidence'], {kind:'exact'}>;
type StrataEvidence = Extract<Evidence['evidence'], {kind:'initial_gauge_analysis'}>;
type Outcome = NonNullable<PvpRecord['actual']>['outcome'];
const zero = (r: Rational) => BigInt(r.numerator) === 0n;
const one = (r: Rational) => BigInt(r.numerator) === BigInt(r.denominator) && BigInt(r.denominator) > 0n;
const equal = (a: Rational, b: Rational) =>
    BigInt(a.numerator) * BigInt(b.denominator) === BigInt(b.numerator) * BigInt(a.denominator);
function add(a: Rational, b: Rational): Rational {
    return { numerator: (BigInt(a.numerator) * BigInt(b.denominator) + BigInt(b.numerator) * BigInt(a.denominator)).toString(),
        denominator: (BigInt(a.denominator) * BigInt(b.denominator)).toString() };
}
const unit: Rational = {numerator:'1', denominator:'1'};
const clamp = (r: Rational) => BigInt(r.numerator) > BigInt(r.denominator) ? unit : r;

type ReviewEvidence =
    | { kind:'exact'; lower:Rational; upper:Rational; complete:boolean;
        masses:Pick<ExactEvidence,'unexplored'|'indeterminate'|'policyRejected'|'constraintExcluded'|'error'> }
    | { kind:'seed'; requested:number; counts?:SeedCounts }
    | { kind:'stratified'; samples:number; mass:StrataEvidence['mass'] }
    | { kind:'missing'; reason:string };
type Match = 'match'|'different'|'unknown';
type FirstAction = {path:'win'|'loss';actor?:ObservedActor;skill?:ObservedSkill;actorMatch?:Match;skillMatch?:Match};
type World = { opponentPolicy:string; allyPolicy:string; hypothesis:string; profile:string; engine?:string;
    evidence:ReviewEvidence; modelGap:boolean; omissions:string[]; firstActions:FirstAction[] };

export type ReviewStatus = 'contradiction'|'possible'|'mixed'|'unresolved'|'missing_prediction'|'unknown'|'not_played'|'missing_outcome'|'condition_unknown'|'condition_different';
type ReviewRow = {
    id:string; name:string; capture:string; actual:Outcome|undefined; note:string|undefined;
    selected:string; status:ReviewStatus; conditionalMismatch:boolean; matchCondition:ActualResult['matchCondition']; firstActor?:ObservedActor; firstSkill?:ObservedSkill;
    worlds:World[]; expected:number; missing:number;
    coverage?:ReturnType<typeof modelCoverageSummary>;
    exactKey:string; inputKey?:string; duplicateOf?:string; sameInputRecords:number;
};
type UnreadRow = {id:string; name:string; reason:string};
export type ArchiveReview = { selected:number; rows:ReviewRow[]; other:UnreadRow[]; unread:UnreadRow[];
    outcomeMarked:number; distinctOutcomeMarked:number; distinctPayloads:number; exactCopies:number };

// Only exact saved content is considered an archive copy, never an inferred game identity.
// Key order is not semantically significant; preserve array order and the original capturedAt.
function canonicalJson(value: unknown): string {
    if (value === null || typeof value !== 'object') return JSON.stringify(value);
    if (Array.isArray(value)) return '[' + value.map(canonicalJson).join(',') + ']';
    const record = value as Record<string,unknown>;
    return '{' + Object.keys(record).filter(k=>record[k]!==undefined).sort()
        .map(k=>JSON.stringify(k)+':'+canonicalJson(record[k])).join(',') + '}';
}
async function digest(value: unknown) {
    const bytes=new TextEncoder().encode(canonicalJson(value));
    return Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256',bytes)), b=>b.toString(16).padStart(2,'0')).join('');
}

function exactEvidence(row:Evidence, evidence:ExactEvidence):ReviewEvidence {
    const masses={unexplored:evidence.unexplored,indeterminate:evidence.indeterminate,
        error:evidence.error,policyRejected:evidence.policyRejected,constraintExcluded:evidence.constraintExcluded};
    const upper=clamp(add(add(row.success.upper,evidence.policyRejected),evidence.constraintExcluded));
    // Require a normalized, fully resolved exact prediction, not merely a rounded 0/100 or mass from a partial result.
    const probabilities=[row.success.lower,row.success.upper,evidence.success,evidence.failure,evidence.total,...Object.values(masses)];
    const complete=evidence.complete && probabilities.every(r=>BigInt(r.denominator)>0n&&BigInt(r.numerator)>=0n&&BigInt(r.numerator)<=BigInt(r.denominator))
        && Object.values(masses).every(zero) && one(evidence.total) && one(add(evidence.success,evidence.failure))
        && equal(row.success.lower,evidence.success)&&equal(row.success.upper,evidence.success);
    return {kind:'exact',lower:row.success.lower,upper,complete,masses};
}
function reviewEvidence(row:Evidence, mode:'exact'|'seed'|'stratified', requested:number):ReviewEvidence {
    const evidence=row.evidence;
    if(evidence.kind==='error') return {kind:'missing',reason:evidence.message};
    if(mode==='exact'&&evidence.kind==='exact') return exactEvidence(row,evidence);
    if(mode==='seed') return {kind:'seed',requested,counts:seedCounts(evidence,requested)};
    if(mode==='stratified'&&evidence.kind==='initial_gauge_analysis') return {kind:'stratified',samples:evidence.samples,mass:evidence.mass};
    return {kind:'missing',reason:'저장한 실행 방식과 증거가 일치하지 않음'};
}
// Slot metadata is read only from the frozen input definitions, using the DSL's
// own form syntax. Missing/ambiguous definitions or slots remain unknown.
function skillSlots(record:PvpRecord) {
    const mappings=new Map<string, Map<string,ObservedSkill|undefined>|undefined>();
    for(const doc of record.documents) {
        try {
            for(const unit of forms(doc.source).filter(form=>form.words[0]==='unit')) {
                const id=unit.words[1];
                if(mappings.has(id)) { mappings.set(id,undefined); continue; }
                const skills=new Map<string,ObservedSkill|undefined>();
                mappings.set(id,skills);
                for(const skill of unit.children.filter(form=>form.words[0]==='skill')) {
                    const id=skill.words[1],slots=skill.children.filter(form=>form.words[0]==='slot');
                    const slot=slots.length===1&&slots[0].words.length===2?slots[0].words[1]:undefined;
                    skills.set(id,!skills.has(id)&&/^[123]$/.test(slot??'')?Number(slot) as ObservedSkill:undefined);
                }
            }
        } catch { /* The stored witness can still identify an actor. No slot inference. */ }
    }
    return mappings;
}

function compareWitness(path:FirstAction['path'],witness:OpponentWitness,run:LobbyRun,
    actual:ActualResult,slots:ReturnType<typeof skillSlots>):FirstAction {
    const action=witness.actions[0], units=witness.initialState?.units;
    const members=units?.filter(unit=>unit.id===action?.actorId)??[];
    const member=members.length===1?members[0]:undefined;
    let actor:ObservedActor|undefined, skill:ObservedSkill|undefined;
    if(member&&units) {
        if(member.team===run.input.teamId) {
            // Runtime projects units in scenario order, the order of saved lineup slots.
            const allies=units.filter(unit=>unit.team===run.input.teamId);
            const position=allies.indexOf(member)+1;
            if(allies.length<=4&&position>=1&&position<=4) actor={side:'ally',position};
        }else {
            const matches=run.input.teamSpec.slots.filter(slot=>slot.actorId===member.id);
            const position=matches.length===1?matches[0].position:undefined;
            if(position!==undefined&&position>=1&&position<=4)actor={side:'opponent',position};
        }
        skill=slots.get(member.definitionId)?.get(action.skillId);
    }
    const actorMatch=actual.firstActor?(actor?(actual.firstActor.side===actor.side&&actual.firstActor.position===actor.position?'match':'different'):'unknown'):undefined;
    const skillMatch=actual.firstSkill?(skill?(actual.firstSkill===skill?'match':'different'):'unknown'):undefined;
    return {path,actor,skill,actorMatch,skillMatch};
}

function reviewWorlds(record:PvpRecord,actual?:ActualResult){
    const slots=actual&&(actual.firstActor||actual.firstSkill)?skillSlots(record):undefined;
    const runs=recordRuns(record);
    const worlds:World[]=[];
    let expected=0, missing=0;
    const coverage=modelCoverageSummary(record.allyCoverage,runs);
    for(const run of runs){
        const count=run.input.teamSpec.slots.reduce((n,slot)=>n*slot.profiles.length,run.input.teamSpec.accountProfiles.length);
        const policies=run.input.policies;
        expected+=count*policies.length;
        const result=run.result, evaluation=result?.evaluation;
        let compared=0;
        const candidateIds=new Set<string>();
        for(const candidate of result?.candidates??[]){
            if(candidateIds.has(candidate.id)) continue;
            candidateIds.add(candidate.id);
            const opponent=opponentCoverage(candidate);
            const modelGap=!opponent||opponent.unknown||opponent.slots.some(slot=>!!slot.unsupported?.length);
            const column=evaluation?.hypotheses.findIndex(h=>h.id===candidate.id)??-1;
            for(const policy of policies){
                const row=column>=0?evaluation?.policies.find(p=>p.id===policy.id)?.results[column]:undefined;
                const firstActions:FirstAction[]=[];
                let evidence:ReviewEvidence={kind:'missing',reason:candidate.status==='unassemblable'?'조립 불가':'평가 없음'};
                if(row&&!run.error&&candidate.status!=='unassemblable'){
                    evidence=reviewEvidence(row,run.input.mode,run.input.mode==='seed'?run.input.seeds.length:0);
                    if(evidence.kind!=='missing') {
                        compared++;
                        if(actual&&slots) for(const path of ['win','loss'] as const) {
                            const witness=row.witnesses?.[path];
                            if(witness)firstActions.push(compareWitness(path,witness,run,actual,slots));
                        }
                    }
                }
                const omissions=opponent?.slots.flatMap(slot=>slot.unsupported?.map(code=>slot.position+'번 '+code)??[])??[];
                worlds.push({opponentPolicy:run.policy,allyPolicy:policy.id,hypothesis:candidate.id,
                    profile:[candidate.accountProfileId,...candidate.slotProfiles.map(slot=>slot.profileId)].join(' / '),
                    engine:evaluation?.engine,evidence,modelGap,omissions,firstActions});
            }
        }
        const absent=Math.max(0,count*policies.length-compared);
        const consistent=!!result&&!run.error&&result.coverage.total===count&&result.coverage.attempted===count
            && result.coverage.unexplored===0&&result.coverage.unassemblable===0
            && candidateIds.size===count&&result.candidates.length===count
            && evaluation?.hypotheses.length===count&&new Set(evaluation.hypotheses.map(h=>h.id)).size===count
            && new Set(policies.map(p=>p.id)).size===policies.length
            && evaluation.policies.length===policies.length&&evaluation.policies.every(p=>p.results.length===count);
        // Even a malformed archive count may not silently certify completeness.
        missing+=consistent?absent:Math.max(1,absent);
    }
    return {worlds,expected,missing,coverage};
}
const impossible = (world:World,outcome:'win'|'loss') =>
    world.evidence.kind==='exact'&&world.evidence.complete
        && (outcome==='win'?zero(world.evidence.upper):one(world.evidence.lower));

export async function reviewEntry(entry:StoredEntry):Promise<ReviewRow>{
    if(entry.payload.kind!=='pvp') throw new Error('PvP 저장 기록이 아닙니다.');
    const archive=entry.payload.record, actual=archive.actual;
    let record:PvpRecord|undefined;
    let selected:string;
    if(isPvpComparison(archive)){
        const selectedCell=archive.actual;
        const cell=selectedCell?comparisonRecords(archive).find(c=>c.lineupIndex===selectedCell.lineupIndex&&c.slot===selectedCell.slot):undefined;
        record=cell?.record;
        selected=selectedCell ? (archive.lineups[selectedCell.lineupIndex]??'편성 미확인')+' · 상대 '+selectedCell.slot
            +(cell?.error?' · 조립 불가':!cell?' · 조합 없음':'') : '실제 경기 조합 미선택';
    }else{
        record=archive;
        selected='상대 '+archive.slot+'번';
    }
    const prediction=record?reviewWorlds(record,actual):{worlds:[],expected:0,missing:0,coverage:undefined};
    const outcome=actual?.outcome, matchCondition=actual?.matchCondition??'unknown';
    const allExact=prediction.worlds.length>0&&prediction.missing===0&&prediction.worlds.length===prediction.expected
        && prediction.worlds.every(world=>world.evidence.kind==='exact'&&world.evidence.complete);
    const conditionalMismatch=(outcome==='win'||outcome==='loss')&&allExact&&prediction.worlds.every(world=>impossible(world,outcome));
    const gap=!prediction.coverage||prediction.coverage.allyUnknown===undefined||prediction.coverage.allyUnknown>0
        ||prediction.coverage.allyUnsupported>0||prediction.coverage.opponentUnsupported>0||prediction.coverage.opponentUnknown>0;
    let status:ReviewStatus;
    if(outcome===undefined) status='missing_outcome';
    else if(outcome==='unknown'||outcome==='not_played')status=outcome;
    else if(!record||!prediction.worlds.some(w=>w.evidence.kind!=='missing'))status='missing_prediction';
    else if(matchCondition==='unknown')status='condition_unknown';
    else if(matchCondition==='different')status='condition_different';
    else if(!allExact||gap)status='unresolved';
    else if(conditionalMismatch)status='contradiction';
    else if(prediction.worlds.some(w=>impossible(w,outcome)))status='mixed';
    else status='possible';
    return {id:entry.info.id,name:entry.info.name,capture:archive.capturedAt,actual:outcome,note:actual?.note,
        selected,status,conditionalMismatch,matchCondition,firstActor:actual?.firstActor,firstSkill:actual?.firstSkill,...prediction,exactKey:await digest(archive),
        inputKey:record?await digest({slot:record.slot,documents:record.documents,inventory:record.inventory,
            runs:record.runs.map(({policy,input})=>({policy,input}))}):undefined,sameInputRecords:0};
}

export function summarizeReview(rows:ReviewRow[],other:UnreadRow[],unread:UnreadRow[],selected:number):ArchiveReview {
    const first=new Map<string,string>();
    const inputGroups=new Map<string,Set<string>>();
    for(const row of rows){
        if(!first.has(row.exactKey))first.set(row.exactKey,row.id);
        if(row.inputKey){
            const group=inputGroups.get(row.inputKey)??new Set<string>();
            group.add(row.exactKey);inputGroups.set(row.inputKey,group);
        }
    }
    const summarized=rows.map(row=>({...row,duplicateOf:first.get(row.exactKey)===row.id?undefined:first.get(row.exactKey),
        sameInputRecords:row.inputKey?(inputGroups.get(row.inputKey)?.size??0):0}));
    return {selected,rows:summarized,other,unread,outcomeMarked:rows.filter(row=>row.actual==='win'||row.actual==='loss').length,
        distinctOutcomeMarked:summarized.filter(row=>!row.duplicateOf&&(row.actual==='win'||row.actual==='loss')).length,
        distinctPayloads:first.size,exactCopies:rows.length-first.size};
}

// Only explicitly selected archives are read, in sequence. No write or Runtime evaluation.
export async function readReview(repository:WorkspaceRepository,selection:WorkspaceRow[]):Promise<ArchiveReview>{
    const rows:ReviewRow[]=[],other:UnreadRow[]=[],unread:UnreadRow[]=[];
    for(const item of selection){
        try{
            const entry=await repository.read(item.id);
            if(entry.payload.kind!=='pvp')other.push({id:item.id,name:item.name,reason:'다른 종류의 저장 자료'});
            else rows.push(await reviewEntry(entry));
        }catch(error){
            unread.push({id:item.id,name:item.name,reason:error instanceof Error?error.message:'읽기 실패'});
        }
    }
    return summarizeReview(rows,other,unread,selection.length);
}
