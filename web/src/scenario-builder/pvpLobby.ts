import type { Document, ImportRequest } from '../contracts/protocol';

// Only public combat fields are projected; game account/character/item identifiers
// never leave this parser. Each team receives a separate synthetic identity space.
const staticFiles = new Set(['version','archive-bonus','buffs','char-level-max','characters','codex-curve','ee-passives',
    'enhance','equipment-passives','equipment','exp-character','gems','multi-tier-passives','options','progression',
    'sets','singularity-options','stat-keys','sub-ticks','trust-buffs','trust-character','items'].map(x => x + '.json'));
export const lobbyMaxBytes = 4 * 1024 * 1024;
type Json = Record<string, unknown>;
type Character = { CharUID:string; CharID:number; Exp:number; TransStar:number; FusionCharID:number; FusionLevel:number; LevelMaxStep:number };
type Item = { CharUID: string; ItemUID: string } & Record<string, number | string | number[] | Record<string,number>[]>;
export type LobbyTeam = { slot:number; characters:Character[]; items:Item[]; displayedPower:number | null; problem?:string };
const object = (value: unknown): Json => {
    if (!value || typeof value !== 'object' || Array.isArray(value)) throw new Error('PvP JSON 객체 구조를 확인하세요.');
    return value as Json;
};
const array = (v:unknown): unknown[] => { if (!Array.isArray(v)) throw new Error('PvP JSON 배열 구조를 확인하세요.'); return v; };
const integer = (v:unknown):number => {
    if (typeof v !== 'number' || !Number.isSafeInteger(v) || v < 0 || v > 2147483647) throw new Error('전투 데이터의 정수 필드를 확인하세요.');
    return v;
};
const identity = (v:unknown): string => {
    // Never coerce a long numeric UID through JavaScript Number.
    if (typeof v !== 'string' || !/^\d{1,20}$/.test(v) || /^0+$/.test(v)) throw new Error('장착 참조의 형식을 확인하세요.');
    return v;
};
const numberFields = ['Exp','ItemID','BreakLimitLevel','Quantity','SmeltingCount','SelectSubOptionNum',
    'SingularityStep','SingularityLevel','SingularityOptionID','SpecialOptionID'] as const;

export function parsePvpLobby(text: string): LobbyTeam[] {
    if (new TextEncoder().encode(text).byteLength > lobbyMaxBytes) throw new Error('PvP JSON은 4 MiB까지 지원합니다.');
    let parsed: unknown; try { parsed=JSON.parse(text); } catch { throw new Error('PvP JSON을 읽지 못했습니다.'); }
    const match=object(object(parsed).PVPMatchInfo);
    const matches=array(match.MatchList), extras=array(match.ExCharInfo);
    if (!matches.length || matches.length > 12 || extras.length > 48) throw new Error('상대 목록의 지원 범위를 확인하세요.');
    const indexed=new Map<string,Json>();
    const duplicated = new Set<string>();
    for(const data of extras){
        const row=object(data), id=identity(row.CharUID);
        if(indexed.has(id)) duplicated.add(id);
        indexed.set(id,row);
    }
    return matches.map((raw,i)=>{
        try {
            const row=object(raw), refs=array(row.CharList).map(identity), groups=array(row.ItemList);
            if (refs.length !== 4 || groups.length !== refs.length || new Set(refs).size !== refs.length)
                throw new Error('4자리 편성 순서 또는 중복 참조를 확인하세요.');
            if (row.BlindDeck !== undefined && array(row.BlindDeck).some(v=>integer(v)!==0))
                throw new Error('숨겨진 편성은 평가하지 않습니다.');
            const characters=refs.map((ref,index)=>{
                const c=indexed.get(ref);
                if (!c || duplicated.has(ref)) throw new Error('참가자 참조가 누락되거나 중복되었습니다.');
                return {CharUID:String(index+1),CharID:integer(c.CharID),Exp:integer(c.Exp),TransStar:integer(c.TransStar),
                    FusionCharID:integer(c.FusionCharID),FusionLevel:integer(c.FusionLevel),LevelMaxStep:integer(c.LevelMaxStep)};
            });
            const seen=new Set<string>(), items:Item[]=[];
            for (let index=0; index<groups.length;index++) {
                const group=array(groups[index]); if(group.length>32) throw new Error('자리별 장비 수를 확인하세요.');
                for(const rawItem of group){
                    const item=object(rawItem), uid=identity(item.ItemUID);
                    if(seen.has(uid) || identity(item.CharUID)!==refs[index]) throw new Error('장비 중복 또는 장착자 참조 불일치입니다.');
                    seen.add(uid);
                    const safe:Item={CharUID:String(index+1),ItemUID:String(items.length+1)};
                    for(const key of numberFields) if(item[key]!==undefined) safe[key]=integer(item[key]);
                    if(!safe.ItemID) throw new Error('장비 정의 ID가 없습니다.');
                    if(item.OptionList!==undefined) safe.OptionList=array(item.OptionList).map(integer);
                    if(item.SubOptionList!==undefined) safe.SubOptionList=array(item.SubOptionList).map(rawSub=>{
                        const sub=object(rawSub), result:Record<string,number>={OptionID:integer(sub.OptionID)};
                        for(const key of ['Level','BaseLevel']) if(sub[key]!==undefined) result[key]=integer(sub[key]);
                        return result;
                    });
                    items.push(safe);
                }
            }
            return {slot:i+1,characters,items,displayedPower:row.DefenderBattlePower===undefined?null:integer(row.DefenderBattlePower)};
        }catch(err){return {slot:i+1,characters:[],items:[],displayedPower:null,problem:err instanceof Error?err.message:'상대 편성 오류'};}
    });
}

export const isLobbyStaticTable = (file:string) => staticFiles.has(file);

export function lobbyStaticTables(documents:Document[]):Document[] {
    return documents.filter(doc=>isLobbyStaticTable(doc.file));
}

export function lobbyImport(team:LobbyTeam, kit:Document[], assumption?:1|5):ImportRequest{
    if(team.problem || team.characters.length!==4) throw new Error('유효한 4자리 상대 편성이 필요합니다.');
    const files=lobbyStaticTables(kit);
    const version=object(JSON.parse(files.find(doc=>doc.file==='version.json')?.source??'null'));
    if(typeof version.resVersion!=='string'||typeof version.hash!=='string')throw new Error('정적 테이블의 버전 정보가 없습니다.');
    return {op:'import_outerplane',version:{schema:integer(version.schema),resource:version.resVersion,hash:version.hash},
        includeInventory:false,files:[...files,
            {file:'user_character.json',source:JSON.stringify({CharList:team.characters.map(row=>assumption === undefined ? row :
                {...row,First:assumption,Second:assumption,Ultimate:assumption})})},
            {file:'user_item.json',source:JSON.stringify({ItemList:team.items})}]};
}
