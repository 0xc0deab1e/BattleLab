import { z } from 'zod';
import { documentListSchema, documentSchema, importVersionSchema, opponentTeamSpecResult, pvpLobbyRequestSchema, outerplaneImportLimits,
    type OpponentTeamSpecRequest, type OpponentTeamSpecResult } from '../contracts/protocol';
import { isLobbyStaticTable, parsePvpLobby } from './pvpLobby';
import { allyCoverageSchema, type AllyCoverage } from './pvpCoverage';

type Request = OpponentTeamSpecRequest;
export const outcomes = { unknown: '미확인', not_played: '미실행', win: '승리', loss: '패배' } as const;
export const matchConditions = { unknown:'비교 조건 미확인', same:'평가와 동일 (직접 확인)', different:'비교 조건 상이' } as const;
export const observedActor = z.object({side:z.enum(['ally','opponent']),position:z.int().min(1).max(4)});
export const observedSkill = z.union([z.literal(1),z.literal(2),z.literal(3)]);
export const actualResult = z.object({
    outcome: z.enum(['unknown', 'not_played', 'win', 'loss']), note: z.string().trim().max(500),
    matchCondition:z.enum(['unknown','same','different']).default('unknown'),
    firstActor:observedActor.optional(), firstSkill:observedSkill.optional()
});
export type ActualResult = z.infer<typeof actualResult>;
export type ObservedActor = z.infer<typeof observedActor>;
export type ObservedSkill = z.infer<typeof observedSkill>;
export const emptyActual = ():ActualResult=>({outcome:'unknown',note:'',matchCondition:'unknown'});
export const actorLabel = (actor:ObservedActor)=> (actor.side==='ally'?'아군':'상대')+' '+actor.position+'번';
const inventoryShape = z.object({
    version: importVersionSchema, tables: z.array(documentSchema).min(1).max(outerplaneImportLimits.maxFiles - 2),
    characters: z.array(z.looseObject({ CharUID: z.string() })).length(4),
    items: z.array(z.looseObject({ CharUID: z.string(), ItemUID: z.string() })).max(128)
});
const privateFields = new Set(['authorization','accesstoken','refreshtoken','sessiontoken','sessionid','cookie',
    'setcookie','password','credentials','apikey','clientsecret','email','phonenumber','credential',
    'pvpmatchinfo','charuid','itemuid','accountid','accountuid','playerid','playeruid','charlist','itemlist']);
function checkStatic(value: unknown) {
    if (value === null || typeof value !== 'object') return;
    for (const [key, field] of Object.entries(value)) {
        if (privateFields.has(key.replace(/[^a-z0-9]/gi, '').toLowerCase()))
            throw new Error('정적 테이블에서 계정·인증 필드를 발견했습니다. 공개 전투 테이블만 사용하세요.');
        checkStatic(field);
    }
}
function cleanInventory(value: z.infer<typeof inventoryShape>): z.infer<typeof inventoryShape> {
    // Apply exactly the same public combat field projection on both save and re-import.
    const { characters, items } = value;
    const charList = characters.map(row => row.CharUID);
    if (items.some(row => !charList.includes(row.CharUID))) throw new Error('저장된 장비의 자리 참조가 유효하지 않습니다.');
    const [team] = parsePvpLobby(JSON.stringify({ PVPMatchInfo: {
        ExCharInfo: characters, MatchList: [{ CharList: charList, ItemList: charList.map(id => items.filter(row => row.CharUID === id)) }]
    }}));
    if (!team || team.problem) throw new Error('저장된 공개 상대 입력을 확인하세요.');
    const names = new Set<string>();
    const tables = value.tables.map(doc => {
        if (!isLobbyStaticTable(doc.file) || names.has(doc.file)) throw new Error('저장할 수 없는 정적 테이블입니다.');
        names.add(doc.file);
        const data: unknown = JSON.parse(doc.source);
        if (!data || typeof data !== 'object') throw new Error('공개 정적 테이블 JSON이 필요합니다.');
        checkStatic(data);
        return { file: doc.file, source: JSON.stringify(data) };
    });
    if (!names.has('version.json')) throw new Error('정적 테이블 버전이 필요합니다.');
    const manifest = JSON.parse(tables.find(doc => doc.file === 'version.json')!.source);
    if (manifest.schema !== value.version.schema || manifest.resVersion !== value.version.resource || manifest.hash !== value.version.hash)
        throw new Error('저장된 공개 테이블과 실행 당시 버전이 일치하지 않습니다.');
    return { version: value.version, tables, characters: team.characters, items: team.items };
}
const frozenRun = z.object({
    policy: z.string().min(1).max(100), input: pvpLobbyRequestSchema,
    result: opponentTeamSpecResult.optional(), error: z.string().max(1000).optional()
});
export const pvpRecordSchema = z.object({
    slot: z.int().min(1).max(12), units: z.array(z.string()).length(4),
    capturedAt: z.iso.datetime(), documents: documentListSchema,
    allyCoverage: allyCoverageSchema.optional(),
    inventory: inventoryShape, runs: z.array(frozenRun).min(1).max(2),
    actual: actualResult.optional()
});
export type PvpRecord = z.infer<typeof pvpRecordSchema>;
export type LobbyRun = { policy: string; input: Request; result?: OpponentTeamSpecResult; error?: string };

export function canonicalPvp(value: PvpRecord): PvpRecord {
    return { ...value, inventory: cleanInventory(value.inventory) };
}

export function capturePvp(slot: number, units: string[], runs: LobbyRun[], capturedAt: string, allyCoverage?:AllyCoverage): PvpRecord {
    const first = runs[0].input;
    const { version, files } = first.teamSpec.inventory;
    const parsed = (name: string) => JSON.parse(files.find(row => row.file === name)!.source);
    const inventory = { version, tables: files.filter(row => isLobbyStaticTable(row.file)),
        characters: parsed('user_character.json').CharList, items: parsed('user_item.json').ItemList };
    return canonicalPvp(pvpRecordSchema.parse({ slot, units, inventory, documents: first.documents,
        capturedAt, allyCoverage, runs: runs.map(({ input, ...run }) => {
            const { documents: _documents, teamSpec: {inventory: _inventory, ...teamSpec}, ...request } = input;
            return { ...run, input: { ...request, teamSpec } };
        }) }));
}

export function recordRuns(record: PvpRecord): LobbyRun[] {
    const { version, tables, characters, items } = record.inventory;
    const inventory = { version, files: [...tables,
        { file: 'user_character.json', source: JSON.stringify({ CharList: characters }) },
        { file: 'user_item.json', source: JSON.stringify({ ItemList: items }) }] };
    return record.runs.map(({ input, ...run }) => ({
        ...run, input: { ...input, documents: record.documents, teamSpec: { ...input.teamSpec, inventory,
            ...(input.teamSpec.firstLegal ? { firstLegal: true as const } : { legalPolicy: input.teamSpec.legalPolicy! }) } }
    }));
}

// A comparison is one archive item. Documents (including static tables) are
// interned by exact contents to avoid repeating large public tables per cell.
const reference = z.int().nonnegative();
const packedRecord = pvpRecordSchema.omit({ documents:true, inventory:true, actual:true }).extend({
    documentRefs:z.array(reference).min(1), inventoryRef:reference
});
const packedInventory = inventoryShape.omit({ tables:true }).extend({ tableRefs:z.array(reference).min(1).max(outerplaneImportLimits.maxFiles-2) });
const comparisonCell = z.object({
    lineupIndex:z.int().min(0).max(3), slot:z.int().min(1).max(12),
    record:packedRecord.optional(), error:z.string().max(1000).optional()
});
export const pvpComparisonSchema = z.object({
    comparison:z.literal(true), capturedAt:z.iso.datetime(),
    lineups:z.array(z.string().min(1).max(60)).min(2).max(4),
    slots:z.array(z.int().min(1).max(12)).min(1).max(12),
    documents:z.array(documentSchema), inventories:z.array(packedInventory),
    cells:z.array(comparisonCell).min(2).max(48),
    actual:actualResult.extend({ lineupIndex:z.int().min(0).max(3), slot:z.int().min(1).max(12) }).optional()
});
export const pvpArchiveSchema = z.union([pvpComparisonSchema,pvpRecordSchema]);
export type PvpComparison = z.infer<typeof pvpComparisonSchema>;
export type PvpArchive = z.infer<typeof pvpArchiveSchema>;
export type PvpComparisonCell = {lineupIndex:number;slot:number;record?:PvpRecord;error?:string};
export const isPvpComparison = (value:PvpArchive): value is PvpComparison => 'comparison' in value;

export function comparisonRecords(value:PvpComparison):PvpComparisonCell[] {
    const getDocuments=(refs:number[])=>refs.map(index=>{
        const doc=value.documents[index];if(!doc)throw new Error('저장된 비교 문서 참조를 확인하세요.');return doc;
    });
    return value.cells.map(cell=>{
        if(!cell.record)return {lineupIndex:cell.lineupIndex,slot:cell.slot,error:cell.error};
        const {documentRefs,inventoryRef,...fields}=cell.record;
        const packed=value.inventories[inventoryRef];
        if(!packed)throw new Error('저장된 비교 인벤토리 참조를 확인하세요.');
        const {tableRefs,...inventory}=packed;
        const record=canonicalPvp(pvpRecordSchema.parse({...fields,documents:getDocuments(documentRefs),
            inventory:{...inventory,tables:getDocuments(tableRefs)}}));
        if(record.slot!==cell.slot)throw new Error('저장된 비교 상대 참조를 확인하세요.');
        return {lineupIndex:cell.lineupIndex,slot:cell.slot,record,error:cell.error};
    });
}
export function captureComparison(lineups:string[],slots:number[],cells:PvpComparisonCell[],capturedAt:string,actual?:PvpComparison['actual']):PvpComparison {
    // Every requested pair must be explicitly represented, including an assembly
    // failure. Only one actual game is associated with the recorded comparison.
    const keys=new Set(cells.map(cell=>cell.lineupIndex+':'+cell.slot));
    if(keys.size!==cells.length||new Set(slots).size!==slots.length||new Set(lineups).size!==lineups.length||
        keys.size!==lineups.length*slots.length||!lineups.every((_,i)=>slots.every(slot=>keys.has(i+':'+slot)))||
        cells.some(cell=>!cell.record&&!cell.error)||actual&&!keys.has(actual.lineupIndex+':'+actual.slot))
        throw new Error('저장할 비교의 편성·상대·실제 경기 참조가 유효하지 않습니다.');
    const documents:z.infer<typeof documentSchema>[]=[];
    const inventories:z.infer<typeof packedInventory>[]=[];
    const docs=new Map<string,number>(), invs=new Map<string,number>();
    function intern<T>(array:T[],index:Map<string,number>,item:T){
        const key=JSON.stringify(item);
        const known=index.get(key);
        if(known!==undefined)return known;
        const next=array.length;array.push(item);index.set(key,next);return next;
    }
    const docRefs=(values:z.infer<typeof documentSchema>[])=>values.map(doc=>intern(documents,docs,doc));
    const packedCells=cells.map(({record,...cell})=>{
        if(!record)return cell;
        const {documents:defs,inventory,actual:_actual,...fields}=canonicalPvp(pvpRecordSchema.parse(record));
        if(record.slot!==cell.slot)throw new Error('저장할 비교 상대 참조를 확인하세요.');
        const {tables,...rest}=inventory;
        return {...cell,record:{...fields,documentRefs:docRefs(defs),inventoryRef:intern(inventories,invs,{...rest,tableRefs:docRefs(tables)})}};
    });
    return pvpComparisonSchema.parse({comparison:true,capturedAt,lineups,slots,documents,inventories,cells:packedCells,actual});
}
export function canonicalPvpArchive(value:PvpArchive):PvpArchive {
    return isPvpComparison(value)?captureComparison(value.lineups,value.slots,comparisonRecords(value),value.capturedAt,value.actual):canonicalPvp(value);
}
export function archiveRecords(value:PvpArchive):PvpRecord[]{
    return isPvpComparison(value)?comparisonRecords(value).flatMap(cell=>cell.record?[cell.record]:[]):[value];
}
