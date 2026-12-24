import type { ImportRequest, OuterplaneImport, OwnedCharacter } from '../contracts/protocol';
import type { SpecPreviewRequest } from '../contracts/specPreview';
import type { GearSession } from './GearAnalysis';
import { assignedInventory } from './gearApply';
import { ownedParticipant, type Participant } from './draft';

export const ordinaryGearSlots = ['weapon', 'accessory', 'helmet', 'armor', 'gloves', 'boots'] as const;
type Inventory = NonNullable<OuterplaneImport['inventory']>;
export type OwnedGearItem = Inventory['items'][number];
const isOrdinary = (item: OwnedGearItem) => ordinaryGearSlots.some(slot => slot === item.slot);

// Object key order is not evidence; array (gear, skill, effect order) is.
const stable = (value: unknown): string => JSON.stringify(value, (_key, row) =>
    row && typeof row === 'object' && !Array.isArray(row) ? Object.fromEntries(Object.keys(row).sort().map(key => [key,row[key]])) : row);
const equal = (a: unknown, b: unknown) => stable(a) === stable(b);
const scenarioOnly = new Set(['hp','gauge','ap']);
function assemblyStats(stats: Participant['stats']) {
    return Object.fromEntries(Object.entries(stats).filter(([key,value]) => !scenarioOnly.has(key) && value !== '' && value !== undefined));
}
function matchingSnapshot(actor: Participant, character: OwnedCharacter, version: OuterplaneImport['version']) {
    if (!actor.imported || actor.assembledBaseline || actor.equipmentBaseline || actor.assembledSkillBaseline ||
        character.contentId !== actor.definition) return false;
    try {
        const expected=ownedParticipant(character,version,actor.team,true);
        return equal(actor.imported,expected.imported) &&
            equal(assemblyStats(actor.stats),assemblyStats(expected.stats)) &&
            equal(actor.levels,expected.levels) && equal(actor.equipment,expected.equipment) &&
            equal(actor.equipmentRanks??{},expected.equipmentRanks??{}) &&
            equal(actor.sharedEquipment??[],expected.sharedEquipment??[]) &&
            equal(actor.missingImportedSkillSlots??[],expected.missingImportedSkillSlots??[]);
    } catch { return false; }
}
export function ownedGearContext(allies: Participant[], actorId: string, session: GearSession) {
    const inventory=session.result.inventory;
    if (!inventory) throw new Error('계정 인벤토리를 포함해 가져오세요.');
    if (!equal(session.input.version,session.result.version)) throw new Error('계정 입력 및 조립 버전이 다릅니다.');
    const actor=allies.find(row=>row.id===actorId);
    if (!actor?.imported) throw new Error('실제 Import한 아군을 선택하세요. 가상 스탯은 보유 장비 증거가 아닙니다.');
    // Only unchanged snapshot assemblies can identify an owner without a raw ID
    // in the draft. Reject ambiguous identical account characters and alternative
    // imported loadouts (an originally unequipped item might be in use there).
    const owners=new Map<string,{character:OwnedCharacter; owner:string}>();
    for (const ally of allies.filter(row=>row.imported)) {
        const matches=session.result.characters.filter(row=>matchingSnapshot(ally,row,session.result.version));
        if (matches.length!==1) throw new Error('평가 당시 아군의 원래 계정 편성을 유일하게 확인할 수 없습니다. 가상 성장·장비 변경 또는 다른 계정은 제외합니다.');
        const owner=inventory.characters.find(row=>row.position===matches[0].position)?.characterId;
        if (!owner || [...owners.values()].some(row=>row.owner===owner)) throw new Error('계정 내 중복 없는 실제 장착자를 확인하세요.');
        owners.set(ally.id,{character:matches[0],owner});
    }
    const selected=owners.get(actorId)!;
    // Even if the loaded account has a level override, do not call the resulting
    // projection an actual owned build.
    if (session.input.overrides?.length) throw new Error('유효 레벨 가상 보정이 없는 실제 계정 스냅샷만 지원합니다.');
    const items=inventory.items.filter(item=>item.equippedTo===null && isOrdinary(item));
    const equipped=inventory.items.filter(item=>item.equippedTo===selected.owner);
    if (ordinaryGearSlots.some(slot=>equipped.filter(item=>item.slot===slot).length>1))
        throw new Error('현재 장착 슬롯이 중복되어 교체를 검증할 수 없습니다.');
    return { actor, ...selected, items, equipped, excluded:inventory.items.length-items.length };
}
type Context=ReturnType<typeof ownedGearContext>;
type Account=(request:ImportRequest)=>Promise<OuterplaneImport|undefined>;

export async function reassembleOwnedGear(context:Context,item:OwnedGearItem,session:GearSession,account:Account):Promise<Participant>{
    if (!context.items.includes(item) || item.equippedTo!==null || !isOrdinary(item))
        throw new Error('미장착 일반 장비만 교체할 수 있습니다.');
    const slot=item.slot!;
    const old=context.equipped.find(row=>row.slot===slot);
    const request:ImportRequest & {specPreview:SpecPreviewRequest} = {
        ...session.input,includeInventory:false,specPreview:{position:context.character.position,swapItemId:item.itemId}
    };
    const preview=(await account(request))?.specPreview;
    const baseline=preview?.rows.find(row=>row.kind==='equipped');
    const candidate=preview?.rows.find(row=>row.kind==='reassignment');
    if (!preview || preview.position!==context.character.position || preview.definitionId!==context.character.definitionId ||
        preview.effectiveDefinitionId!==context.character.effectiveDefinitionId || baseline?.status!=='SnapshotEquipped' ||
        !equal(baseline.stats,context.character.stats) || candidate?.status!=='SnapshotInventory' || !candidate.stats)
        throw new Error('장착 가능성 또는 조립 스탯을 확인하지 못했습니다. '+(candidate?.status??'검증 응답 없음'));
    // The preview establishes legality; re-import the actual changed item owner
    // rows for all combat stats, registered effects and deferred diagnostics.
    const assignment={characterId:context.owner,slot,itemId:item.itemId};
    const result=await account(assignedInventory(session.input,{
        assignment:[assignment],changes:[{characterId:context.owner,slot,before:old?.itemId??null,after:item.itemId}]
    }));
    const row=result?.characters.find(row=>row.position===context.character.position);
    if (!result || !equal(result.version,session.result.version) || !row?.stats ||
        row.definitionId!==context.character.definitionId || row.effectiveDefinitionId!==context.character.effectiveDefinitionId ||
        !equal(row.progress,context.character.progress) || !equal(row.levels,context.character.levels) ||
        !equal(row.stats,candidate.stats) ||
        !equal(row.gear.map(stable).sort(),candidate.gear.map(g=>stable({...g,singularity:g.singularity??null})).sort()))
        throw new Error('재조립한 장비, 성장 또는 스탯이 검증된 후보와 다릅니다.');
    const assembled=ownedParticipant(row,result.version,context.actor.team,true);
    const before=context.actor;
    // Reuse existing gear application HP convention (full starts full; an
    // explicit injured HP is carried and capped). AG and AP remain frozen.
    const hp=before.stats.hp && Number(before.stats.hp)!==Number(before.stats.max_hp)
        ? String(Math.min(Number(before.stats.hp),Number(assembled.stats.max_hp))) : undefined;
    return {...before,stats:{...assembled.stats,hp,gauge:before.stats.gauge,ap:before.stats.ap},
        equipment:assembled.equipment,equipmentRanks:assembled.equipmentRanks,sharedEquipment:assembled.sharedEquipment,
        imported:assembled.imported,missingImportedSkillSlots:assembled.missingImportedSkillSlots};
}
