import {registerAccountCards} from './accountCards';
import {listAccountSlots, removeAccountSlot, watchCards} from './cardRegistry';
import { missingAssembledStats } from './draft';
import { useCallback, useEffect, useRef, useState } from 'react';
import { importVersionSchema, outerplaneImportLimits, type ImportRequest, type OuterplaneImport, type OwnedCharacter } from '../contracts/protocol';
import { readIndex } from '../content-library/library';
import { Badge, Button } from '../shared/ui';
import { AssembledCards, assembledDefinition, downloadAssembledCard, type CardBatch } from './AssembledCards';
import {useCharacterFilters,type Destination} from './CharacterChooser';
import type { Registered } from '../content-library/manifest';
import { AccountInventory } from './AccountInventory';
import { assembleCard } from './assembledCard';
import { StatComparison } from './StatComparison';
import { DisplayPowerComparison } from './DisplayPowerComparison';
import { GrowthCostPanel } from './GrowthCostPanel';
import { newObservation, type ObservationDraft } from './statObservation';

type Props = {
    busy: boolean;
    destinations: Destination[];
    profiles?: Map<string, Registered>;
    addBatch: CardBatch;
    request: (input: ImportRequest) => Promise<OuterplaneImport | undefined>;
    add: (row: OwnedCharacter, version: OuterplaneImport['version'], allowPartial: boolean, destination: string) => void;
    rosterChanged?: (value: OuterplaneImport) => void;
    inventoryChanged: (value?: { input: ImportRequest; result: OuterplaneImport }) => void;
    fail: (message: string) => void;
};

export function OwnedRoster({ busy, destinations, profiles, request, add, addBatch, inventoryChanged, rosterChanged, fail }: Props) {
    const [result, setResult] = useState<OuterplaneImport>();
    const [localizedNames, setLocalizedNames] = useState<ReadonlyMap<string, string>>();
    const characterLabel = useCallback((character: OwnedCharacter) =>
        (character.contentId && localizedNames?.get(character.contentId)) ||
        ([character.name, character.variant].filter(Boolean).join(' · ') || '이름 미확인 캐릭터'), [localizedNames]);
    const [selected, setSelected] = useState<number>();
    const [pending, setPending] = useState(false);
    const [partial, setPartial] = useState(false);
    const [revision, setRevision] = useState(0);
    const currentRevision = useRef(0);
    const [observations, setObservations] = useState<Record<number, ObservationDraft>>({});
    const [level, setLevel] = useState('');
    const latest = useRef<ImportRequest>(undefined);
    const inFlight = useRef(false);
    const comparisonOnly = useRef(false);
    const row = result?.characters.find(character => character.position === selected);
    const [accountNotice, setAccountNotice] = useState('');
    const [exporting, setExporting] = useState(false);
    const [slots,setSlots]=useState<Awaited<ReturnType<typeof listAccountSlots>>>([]);
    const [saveTo,setSaveTo]=useState('new');
    useEffect(()=>{
        let mounted=true;
        const refresh=()=>void listAccountSlots().then(rows=>{if(mounted)setSlots(rows);}).catch(()=>{});
        refresh();
        const unwatch=watchCards(refresh);
        return ()=>{mounted=false;unwatch();};
    },[]);
    const disabled = busy || pending;
    const list = (result?.characters ?? []).map(character => ({character, name:characterLabel(character),
        variant:character.variant, profile:profiles?.get('unit/'+character.contentId)?.entry.profile}));
    const {controls, matching} = useCharacterFilters(list);
    const [growth, setGrowth] = useState('');
    const visible = matching.filter(r=>!growth||String(r.character.progress?.displayStars)===growth);
    const missingStats = row?.stats ? missingAssembledStats(row.stats) : [];
    const selectedHidden = !!row && !visible.some(r=>r.character.position===row.position);
    const addToSides = destinations.map(dest => ({side:dest.label,canAdd:dest.canAdd,
        add:(character:OwnedCharacter,version:OuterplaneImport['version'],allowPartial:boolean)=>add(character,version,allowPartial,dest.id)}));

    function select(position?: number) { setSelected(position); setLevel(''); setPartial(false); }

    async function apply(makeRequest: () => Promise<ImportRequest>, replace: boolean, register = replace) {
        if (inFlight.current || busy) return;
        inFlight.current = true;
        setPending(true);
        setAccountNotice('');
        try {
            const input = await makeRequest();
            const response = await request(input);
            if (!response) { fail('계정 데이터를 가져오지 못했습니다. 파일과 오류 내용을 확인하세요.'); return; }
            setRevision(++currentRevision.current);
            latest.current = input;
            if (replace) comparisonOnly.current = !register;
            setResult(response);
            if (!localizedNames) void readIndex().then(index => {
                const units = index.packs.flatMap(pack => pack.entries.filter(entry => entry.kind === 'unit'));
                setLocalizedNames(new Map(units.map(entry => [entry.id, entry.localizedNames?.ko ?? entry.name])));
            }).catch(() => { /* Account table names remain available if the catalog is unavailable. */ });
            if (register) {
                const target=saveTo;
                setSaveTo('new');
                try {
                    const {skipped}=await registerAccountCards(response,target);
                    if(skipped)setAccountNotice(`카드로 저장할 정보가 부족한 ${skipped}명은 이 탭에서만 확인할 수 있습니다.`);
                } catch(error) {
                    setAccountNotice('보유 카드를 저장하지 못했습니다. '+(error instanceof Error?error.message:'이 탭의 계산값은 유지됩니다.'));
                }
            }
            if (!comparisonOnly.current) {
                rosterChanged?.(response);
                inventoryChanged(input.includeInventory && response.inventory ? { input, result: response } : undefined);
            }
            if (replace) {
                setObservations({});
                select(response.characters.find(character => character.contentId)?.position ?? response.characters[0]?.position);
            } else {
                // An override changes the comparison configuration for the selected row.
                if (selected !== undefined) setObservations(current => {
                    const next = { ...current }; delete next[selected]; return next;
                });
                setPartial(false);
            }
        } catch (error) { fail(error instanceof Error ? error.message : '파일을 읽지 못했습니다.'); }
        finally { inFlight.current = false; setPending(false); }
    }

    async function read(files: File[], includeInventory: boolean): Promise<ImportRequest> {
        const limits = outerplaneImportLimits;
        if (files.length > limits.maxFiles || files.some(file => file.size > limits.maxFileBytes) ||
            files.reduce((sum, file) => sum + file.size, 0) > limits.maxTotalBytes)
            throw new Error(`가져오기 한도는 파일 ${limits.maxFiles}개, 파일당 ${limits.maxFileBytes / 1048576} MiB, 합계 ${limits.maxTotalBytes / 1048576} MiB입니다.`);
        if (new Set(files.map(file => file.name)).size !== files.length) throw new Error('이름이 같은 파일이 있습니다.');
        const documents = await Promise.all(files.map(async file => ({ file: file.name, source: await file.text() })));
        const version = documents.find(document => document.file === 'version.json');
        if (!version) throw new Error('정적 테이블의 version.json을 함께 선택하세요.');
        const metadata = JSON.parse(version.source);
        return { op: 'import_outerplane', includeInventory, files: documents, version: importVersionSchema.parse({
            schema: metadata.schema, resource: metadata.resVersion, hash: metadata.hash
        }) };
    }

    async function exportCard() {
        if (!row || !result || !row.contentId || exporting) return;
        setExporting(true);
        try {
            const { contentVersion } = await assembledDefinition(row.contentId);
            downloadAssembledCard(assembleCard(row, result.version, contentVersion));

        } catch (error) { fail(error instanceof Error ? error.message : '조립 카드를 내보내지 못했습니다.'); }
        finally { setExporting(false); }
    }

    return <><AssembledCards busy={disabled} destinations={destinations} addBatch={addBatch}/>
    <details>
        <summary>OUTERPLANE 계정 가져오기{result ? ` · ${result.characters.length}명` : ''}</summary>
        <p className="muted">정적 테이블과 계정 JSON을 한 번에 선택하세요. 폴더가 나뉜 경우 두 파일 선택란을 사용하세요.</p>
        <form onSubmit={event => {
            event.preventDefault();
            const inputs = new FormData(event.currentTarget);
            const files = ['tables', 'account'].flatMap(key => inputs.getAll(key).filter((value): value is File => value instanceof File && value.name !== ''));
            const register = (event.nativeEvent as SubmitEvent).submitter?.getAttribute('value') !== 'compare';
            void apply(() => read(files, inputs.has('inventory')), true, register);
        }}>
            <label className="builder-file">정적 테이블<input name="tables" type="file" accept=".json" multiple disabled={disabled}/></label>
            <label className="builder-file">계정 JSON<input name="account" type="file" accept=".json" multiple disabled={disabled}/></label>
            <label className="model-check"><input name="inventory" type="checkbox" disabled={disabled}/>이 탭에서 장비 인벤토리도 불러오기 (자동 저장하지 않음)</label>
            {slots.length>0&&<label>조립 카드 저장 위치<select aria-label="조립 카드 저장 위치" value={saveTo} disabled={disabled}
                onChange={event=>setSaveTo(event.target.value)}>
                <option value="new">새 보유 목록</option>
                {slots.map(slot=><option key={slot.id} value={slot.id}>{slot.label} 갱신</option>)}
            </select><small>같은 계정이라면 기존 보유 목록을 선택하세요. 별도로 등록한 카드는 그대로 둡니다.</small></label>}
            <Button size="compact" type="submit" disabled={disabled}>{pending ? '계산 중' : '스탯 조립'}</Button>
            <Button size="compact" variant="outline" type="submit" value="compare" disabled={disabled}>저장 없이 비교용으로 불러오기</Button>
        </form>
        {slots.length>0&&<details><summary>저장된 보유 목록 관리</summary>
            {slots.map(slot=><div className="builder-tools" key={slot.id}>
                <span>{slot.label} · {slot.count}장</span>
                <Button size="compact" variant="outline" disabled={disabled} onClick={()=>{
                    if(!window.confirm(`${slot.label}을 삭제하시겠습니까? 별도로 저장한 카드는 남습니다.`))return;
                    void removeAccountSlot(slot.id).then(()=>{if(saveTo===slot.id)setSaveTo('new');},
                        ()=>fail('보유 목록을 삭제하지 못했습니다.'));
                }}>보유 목록 삭제</Button>
            </div>)}
        </details>}
        {accountNotice && <p className="notice" role="status">{accountNotice}</p>}
        {result && <>
            {comparisonOnly.current && <p>비교용 자료입니다. 기존 보유 목록과 편성은 유지됩니다.</p>}
            <details><summary>데이터 버전과 가져오기 진단</summary><p>데이터 {result.version.resource} · {result.version.hash}</p>
                {[...new Set(result.diagnostics.map(d => d.code))].join(' · ')}</details>
            {controls}
            <label>현재 초월<select aria-label="현재 초월" value={growth} onChange={e=>setGrowth(e.target.value)}>
                <option value="">전체</option>{[...new Set(list.flatMap(r=>r.character.progress ? [r.character.progress.displayStars] : []))]
                    .sort((a,b)=>a-b).map(star=><option value={star} key={star}>{star}성</option>)}
            </select></label>
            <label>보유 캐릭터<select aria-label="보유 캐릭터" value={selectedHidden ? '' : selected ?? ''} disabled={disabled}
                onChange={event => select(event.target.value ? Number(event.target.value) : undefined)}>
                <option value="">{visible.length ? '캐릭터 선택' : '조건에 맞는 캐릭터 없음'}</option>
                {visible.map(({character}) => <option key={character.position} value={character.position}>
                    {characterLabel(character)} · {character.stats ? character.complete ? '계산 완료' : '부분 결과' : '계산 불가'} · {character.contentId ? '콘텐츠 지원' : '미등록'}
                </option>)}
            </select></label>
        </>}
        {result && <DisplayPowerComparison roster={result} label={characterLabel} selected={selectedHidden ? undefined : row}
            busy={disabled} tryAffinity={async position => {
                const input = latest.current;
                if (!input || inFlight.current) return;
                inFlight.current = true;
                try {
                    const preview = await request({ ...input, includeInventory: false, displayPowerAffinityAt: position });
                    return preview?.characters.find(character => character.position === position)?.displayPower;
                } catch (error) {
                    fail(error instanceof Error ? error.message : '애정도 가설을 계산하지 못했습니다.');
                } finally { inFlight.current = false; }
            }}/>}
        {result && <details>
            <summary>장착·미장착 장비 인벤토리</summary>
            {result.inventory ? <AccountInventory result={result} key={revision} characterName={characterLabel}
                equipmentDefinitions={latest.current?.files.find(file => file.file === 'equipment.json')?.source}/> :
                <>
                    <p>아직 장비 목록을 불러오지 않았습니다. 계속하면 현재 계정 자료에서 장비 목록도 읽어서 이 탭에만 보관합니다.</p>
                    <Button size="compact" variant="outline" disabled={disabled} onClick={() => {
                        const input = latest.current;
                        if (input) void apply(async () => ({ ...input, includeInventory: true }), false);
                    }}>이 계정의 장비 목록 가져오기</Button>
                </>}
        </details>}
        {row && result && !selectedHidden && <>
            <div className="builder-tools"><Badge>{row.stats ? row.complete ? '계산 완료' : '부분 결과' : '계산 불가'}</Badge>
                <Badge>{row.contentId ? '전투 콘텐츠 지원' : '전투 콘텐츠 미등록'}</Badge></div>
            {row.progress && <>
                <p>Lv. {row.progress.effectiveLevel} · {row.progress.displayStars}성{'+'.repeat(row.progress.plusSteps)}</p>
                <div className="builder-tools">
                    <label>유효 레벨<input type="number" min="1" max={row.progress.maximumLevel} value={level}
                        placeholder={String(row.progress.effectiveLevel)} onChange={event => setLevel(event.target.value)}/></label>
                    <Button size="compact" variant="outline" disabled={disabled || !/^[0-9]+$/.test(level) ||
                        Number(level) < 1 || Number(level) > row.progress.maximumLevel} onClick={() => {
                        const input = latest.current;
                        if (!input) return;
                        void apply(async () => ({ ...input, overrides: [...(input.overrides ?? []).filter(override => override.position !== row.position),
                            { position: row.position, level: Number(level) }] }), false);
                    }}>유효 레벨 적용</Button>
                </div>
            </>}
            {row.stats && <p>공격 {row.stats.attack} · 방어 {row.stats.defense} · 생명 {row.stats.max_hp} · 속도 {row.stats.speed}
                {' · '}{row.gear.length ? `장착 장비 ${row.gear.length}개` : '장착 장비 정보 없음'}</p>}
            <StatComparison key={revision + ':' + row.position} character={row} version={result.version}
                observation={observations[row.position] ?? newObservation()}
                change={observation => {
                    if (revision === currentRevision.current) setObservations(current => ({ ...current, [row.position]: observation }));
                }}/>
            <details><summary>계산 근거 및 장착 장비</summary>
                <p>{row.evidence} · 스킬 {row.skillLevels.map(value => value ?? '미확인').join(' / ')}</p>
                {row.stats && <p>ATK {row.stats.attack} · DEF {row.stats.defense} · HP {row.stats.max_hp} · SPD {row.stats.speed}</p>}
                {row.gear.map((gear, index) => <p key={index}>{gear.name ?? gear.slot ?? gear.definitionId} · 강화 {gear.enhancement ?? '미확인'}
                    {' · 돌파 '}{gear.breakthrough ?? '미확인'}{gear.singularity ? ` · 특이점 ${gear.singularity}` : ''}</p>)}
                {row.diagnostics.map((diagnostic, index) => <p key={index}>{diagnostic.code} · {diagnostic.impact}</p>)}
                {row.assumptions.map(assumption => <p key={assumption}>{assumption}</p>)}
                {!!row.unsupported.length && <p>전투 효과 미지원 또는 별도 모델 필요 · {row.unsupported.join(' · ')}</p>}
            </details>
            {(!row.complete || row.skillLevels.some(value => value === null)) && row.stats && <label className="model-check"><input type="checkbox" checked={partial}
                onChange={event => setPartial(event.target.checked)}/>이 캐릭터의 부분 결과 사용</label>}
            {row.stats && row.skillLevels.some(value => value === null) && <p className="notice">
                미확인 스킬 단계는 편성에서 실험값으로 정할 수 있습니다. 입력하지 않은 스킬의 기본 Lv 1은 계정 단계가 아닙니다.
            </p>}
            {missingStats.length > 0 && <p className="notice" role="note">편성에 필요한 조립 스탯이 없습니다: {missingStats.join(', ')}.</p>}
            <div className="builder-tools">
            <Button size="compact" variant="outline" disabled={disabled || exporting || !row.contentId || !row.progress || !row.stats ||
                row.skillLevels.some(value => value === null || value < 1 || value > 5)}
                onClick={() => void exportCard()}>선택 캐릭터 조립 카드 내보내기</Button>
            {addToSides.map(dest => <Button key={dest.side} size="compact" disabled={disabled || !dest.canAdd || missingStats.length > 0 || !row.contentId || !row.progress || !row.stats ||
                row.skillLevels.some(value => value !== null && (value < 1 || value > 5)) ||
                ((!row.complete || row.skillLevels.some(value => value === null)) && !partial)}
                onClick={() => dest.add(row, result.version, partial)}>{dest.side}에 보유 캐릭터 추가</Button>)}
            </div>
        </>}
    </details><GrowthCostPanel actor={selectedHidden ? undefined : row}/></>;
}
