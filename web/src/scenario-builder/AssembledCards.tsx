import { useEffect, useRef, useState } from 'react';
import { readIndex } from '../content-library/library';
import type { Entry } from '../content-library/manifest';
import { Badge, Button } from '../shared/ui';
import { type AssembledCard } from './assembledCard';
import { type Destination, useCharacterFilters } from './CharacterChooser';
import { missingAssembledStats } from './draft';
import { listCards, readCardFiles, removeCard, saveCards, watchCards, type SavedCard } from './cardRegistry';
import { compareStat, statFields } from './statObservation';

type Definition = { name: string; contentVersion: string; profile?: Entry['profile'] };
type CardRow = SavedCard & { source?: string };
export type CardBatch = (cards: readonly AssembledCard[], team: string) => Promise<{ added: number[]; failures: string[] }>;

async function cardDefinitions() {
    const pack = (await readIndex()).packs.find(pack => pack.id === 'outerplane');
    return new Map(pack?.entries.filter(entry => entry.kind === 'unit').map(entry => [
        entry.id, { name: entry.localizedNames?.ko ?? entry.name, contentVersion: pack.version, profile: entry.profile }
    ] as const));
}
export async function assembledDefinition(id: string) {
    const entry = (await cardDefinitions()).get(id);
    if (!entry) throw new Error('이 카드의 캐릭터 정의가 현재 OUTERPLANE 콘텐츠 도감에 없습니다.');
    return entry;
}

export function downloadAssembledCard(card: AssembledCard) {
    const blob = new Blob([JSON.stringify(card, null, 2) + '\n'], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = `battlelab-card-${card.content.definition}.json`;
    anchor.click();
    setTimeout(() => URL.revokeObjectURL(url), 0);
}

const readError = (error: unknown) => error instanceof Error ? error.message : '카드 목록을 처리하지 못했습니다.';
const versionKey = (row: CardRow, definition?: Definition) =>
    JSON.stringify([row.id, row.card.content.version, definition?.contentVersion]);
const problemFor = (row: CardRow, definition?: Definition, accepted?: Set<string>) => {
    if (!definition) return '현재 도감에 없는 캐릭터';
    const missing = missingAssembledStats(row.card.stats);
    if (missing.length) return '필수 스탯 누락: ' + missing.join(', ');
    if (row.card.content.version !== definition.contentVersion && !accepted?.has(versionKey(row,definition))) return '콘텐츠 버전 불일치';
    return '';
};

export function AssembledCards({ busy, destinations, addBatch }: {
    busy: boolean; destinations: Destination[]; addBatch: CardBatch;
}) {
    const [saved, setSaved] = useState<SavedCard[]>([]);
    const [staged, setStaged] = useState<CardRow[]>([]);
    const [catalog, setCatalog] = useState<ReadonlyMap<string, Definition>>(new Map());
    const [openDetails,setOpenDetails]=useState(new Set<string>());
    const [accepted, setAccepted] = useState(new Set<string>());
    const [stagedSelection, setStagedSelection] = useState(new Set<string>());
    const [savedSelection, setSavedSelection] = useState(new Set<string>());
    const [fileIssues,setFileIssues]=useState<string[]>([]);
    const [issues, setIssues] = useState<string[]>([]);
    const [loadError, setLoadError] = useState('');
    const [loading, setLoading] = useState(false);
    const active = useRef(false);

    const view = (row: CardRow) => ({...row,
        name:catalog.get(row.card.content.definition)?.name ?? row.card.content.definition,
        profile:catalog.get(row.card.content.definition)?.profile});
    const {controls, matching} = useCharacterFilters(saved.map(view));

    useEffect(() => {
        let mounted = true;
        let sequence = 0;
        async function refresh() {
            const revision = ++sequence;
            try {
                const next = await listCards();
                if (mounted && revision === sequence) { setSaved(next); setLoadError(''); }
            } catch (error) {
                if (mounted && revision === sequence) setLoadError('이 브라우저의 카드 목록을 읽지 못했습니다. ' + readError(error));
            }
        }
        void refresh();
        void cardDefinitions().then(map => { if (mounted) setCatalog(map); })
            .catch(() => { if (mounted) setLoadError('도감 연결을 확인할 수 없어 카드의 편성 가능 여부를 확인하지 못했습니다.'); });
        const unwatch = watchCards(() => { if (!active.current) void refresh(); });
        return () => { mounted = false; unwatch(); };
    }, []);

    async function operation(action: () => Promise<string[] | void>) {
        if (busy || active.current) return;
        active.current = true; setLoading(true); setIssues([]);
        try { setIssues(await action() ?? []); }
        catch (error) { setIssues([readError(error)]); }
        finally { active.current = false; setLoading(false); }
    }

    function importCards(files: File[], replaceId?: string) {
        return operation(async () => {
            if (!replaceId) setFileIssues([]);
            const {cards,failed} = await readCardFiles(files);
            const definitions = await cardDefinitions();
            setCatalog(definitions);
            if (replaceId) {
                if (cards.length !== 1 || failed.length || !definitions.has(cards[0].card.content.definition))
                    throw new Error('갱신에는 도감에서 확인할 수 있는 카드 한 장이 필요합니다.');
                await saveCards([cards[0].card],replaceId);
                setSaved(await listCards());
            } else if (cards.length) {
                const batch = cards.map(({source,card})=>({source,card,id:'upload-'+crypto.randomUUID()}));
                setStaged(batch);
                setStagedSelection(new Set(batch.filter(row=>!problemFor(row,definitions.get(row.card.content.definition))).map(row=>row.id)));
            }
            if (!replaceId) setFileIssues(failed);
            else return failed;
        });
    }

    function filesFrom(input: HTMLInputElement, replaceId?: string) {
        const files = Array.from(input.files ?? []);
        input.value = '';
        if(files.length) void importCards(files,replaceId);
    }

    async function persist(rows: readonly CardRow[]) {
        const {overflow} = await saveCards(rows.map(row=>row.card));
        setSaved(await listCards());
        return overflow ? [`저장 한도에 도달해 ${overflow}장은 목록에 등록하지 못했습니다.`] : [];
    }

    function recordOnly() {
        return operation(async () => {
            const failures = await persist(staged);
            if(!failures.length){setStaged([]);setStagedSelection(new Set());}
            return failures;
        });
    }

    function addRows(team: string, rows: CardRow[], fromUpload: boolean) {
        return operation(async () => {
            const outcome = await addBatch(rows.map(row=>row.card),team);
            if (!outcome.added.length) return outcome.failures;
            const added = outcome.added.map(i=>rows[i]);
            if (fromUpload) {
                const ids = new Set(added.map(row=>row.id));
                setStagedSelection(old=>new Set([...old].filter(id=>!ids.has(id))));
                try {
                    const failed = await persist(added);
                    if(!failed.length) setStaged(old=>old.filter(row=>!ids.has(row.id)));
                    return [...outcome.failures,...failed];
                } catch(error){
                    return [...outcome.failures,'편성에는 추가했지만 카드 목록에 저장하지 못했습니다: '+readError(error)];
                }
            }
            return outcome.failures;
        });
    }

    function rowDetails(row: CardRow) {
        const {card}=row, d=catalog.get(card.content.definition);
        return <details className="card-management" onToggle={event=>{
            const opened=event.currentTarget.open;
            setOpenDetails(old=>{const next=new Set(old);if(opened)next.add(row.id);else next.delete(row.id);return next;});
        }}><summary>카드 상세 및 관리</summary>
            {openDetails.has(row.id)&&<section aria-label="조립 카드 정보" className="definition-detail">
                <strong>{d?.name??card.content.definition}</strong>
                <p>Lv. {card.progress.effectiveLevel} · {card.progress.displayStars}성{'+'.repeat(card.progress.plusSteps)}
                    {' · '}스킬 강화 {card.skillLevels.map(level=>level??'미확인').join(' / ')}</p>
                <p>속도 {card.stats.speed} · 공격력 {card.stats.attack} · 최대 HP {card.stats.max_hp} · 방어력 {card.stats.defense}</p>
                <details><summary>세부 스탯 및 장비 효과</summary>
                    <p className="muted">게임 데이터 {card.dataVersion.resource} · 콘텐츠 버전 {card.content.version} · 조립 진단 {card.diagnosticCount}건</p>
                    <dl>{statFields.map(([key,label,percent])=> {
                        const value=compareStat(undefined,card.stats[key],percent).calculated;
                        return <div key={key}><dt>{label}</dt><dd>{value===undefined?'미확인':value+(percent?'%':'')}</dd></div>;
                    })}</dl>
                    {card.effects.length?card.effects.map(effect=><p key={effect.id}>{effect.id}
                        {effect.rank?.stars!==undefined&&` · ${effect.rank.stars}성`}
                        {effect.rank?.enhancement!==undefined&&` · +${effect.rank.enhancement}`}</p>):<p>연결된 장비 전투 효과가 없습니다.</p>}
                </details>
                <div className="builder-tools">
                    <Button size="compact" variant="outline" onClick={()=>downloadAssembledCard(card)}>선택 카드 내보내기</Button>
                    {row.account && <Button size="compact" variant="outline" disabled={busy||loading}
                        onClick={()=>void operation(async()=>persist([row]))}>실험용 카드로 보존</Button>}
                    {!row.source && <Button size="compact" variant="outline" disabled={busy||loading} onClick={()=>void operation(async()=>{
                        await removeCard(row.id);setSaved(await listCards());
                    })}>선택 카드 삭제</Button>}
                </div>
                {!row.source&&!row.account&&<label className="builder-file">같은 캐릭터 카드로 갱신
                    <input type="file" accept=".json,application/json" disabled={busy||loading} onChange={event=>filesFrom(event.currentTarget,row.id)}/>
                </label>}
            </section>}
        </details>;
    }

    function selectionList(rows: CardRow[], selected: Set<string>, change: (set: Set<string>) => void, fromUpload: boolean) {
        const enabled = (row: CardRow) => !problemFor(row,catalog.get(row.card.content.definition),accepted);
        const picked = (fromUpload?rows:saved).filter(row=>selected.has(row.id)&&enabled(row));
        return <>
            <div className="builder-tools">
                <span aria-live="polite">{picked.length}장 선택</span>
                <Button size="compact" variant="ghost" disabled={busy||loading||!rows.some(enabled)} onClick={()=>change(new Set([...selected,...rows.filter(enabled).map(row=>row.id)]))} title={fromUpload?undefined:'현재 검색 결과 전체 선택'}>전체 선택</Button>
                <Button size="compact" variant="ghost" disabled={busy||loading||!selected.size} onClick={()=>change(new Set())}>선택 해제</Button>
            </div>
            <div className="builder-tools">
                {destinations.map(side=><Button key={side.id} size="compact" disabled={busy||loading||!side.canAdd||!picked.length||picked.length>4-side.count}
                    onClick={()=>void addRows(side.id,picked,fromUpload)}>{side.label}에 일괄 추가</Button>)}
                {fromUpload&&<Button size="compact" variant="outline" disabled={busy||loading} onClick={()=>void recordOnly()}>목록에만 등록</Button>}
            </div>
            {destinations.filter(side=>picked.length>4-side.count).map(side=><p key={side.id} className="muted">{side.label}에 {4-side.count}자리 남았습니다. 선택을 줄이세요.</p>)}
            <ul className="character-choice-list">{rows.map((row,index)=>{
                const {card}=row, def=catalog.get(card.content.definition);
                const reason=problemFor(row,def,accepted);
                const mismatch=def&&def.contentVersion!==card.content.version;
                const name=(def?.name??card.content.definition);
                const kind=row.source??row.account?.label??'별도 등록';
                return <li key={row.id} className="card-choice">
                    <label className="model-check"><input type="checkbox" disabled={busy||loading||!!reason} checked={selected.has(row.id)&&!reason}
                        onChange={event=>{const next=new Set(selected);if(event.target.checked)next.add(row.id);else next.delete(row.id);change(next);}}/>
                        <span><strong>{name}</strong> <small>· {index+1}번 · {kind}</small><br/>
                            <small>{card.progress.displayStars}성 · Lv. {card.progress.effectiveLevel} · 속도 {card.stats.speed} · 공격력 {card.stats.attack}</small></span>
                    </label>
                    {(!card.complete||card.skillLevels.includes(null))&&<Badge tone="warning">부분 계산{card.skillLevels.includes(null)?' · 스킬 강화 미확인':''}</Badge>}
                    {reason&&<p className="notice" role="note">{reason}</p>}
                    {mismatch&&<label className="model-check"><input type="checkbox" checked={accepted.has(versionKey(row,def))}
                        onChange={event=>setAccepted(old=>{const next=new Set(old), key=versionKey(row,def);if(event.target.checked)next.add(key);else next.delete(key);return next;})}/>
                        이전 버전 카드 사용 · 현재는 {def.contentVersion}. 동일한 실행 결과가 보장되지 않습니다.</label>}
                    {rowDetails(row)}
                </li>;
            })}</ul>
        </>;
    }

    return <details><summary>조립된 카드 가져오기{saved.length>0&&` · ${saved.length}장`}</summary>
        <label className="builder-file">조립 카드 JSON<input type="file" accept=".json,application/json" multiple disabled={busy||loading}
            onChange={event=>filesFrom(event.currentTarget)}/></label>
        {loading&&<p role="status">카드를 처리하는 중입니다.</p>}
        {loadError&&<p role="alert" className="notice">{loadError}</p>}
        {(issues.length>0||fileIssues.length>0)&&<section className="notice" role="alert"><strong>처리하지 못한 항목</strong>
            <ul>{[...fileIssues,...issues].map((issue,index)=><li key={index}>{issue}</li>)}</ul></section>}
        {staged.length>0&&<section aria-label="가져온 조립 카드">
            <div className="builder-tools"><h3>가져온 조립 카드</h3><Button size="compact" variant="ghost" disabled={loading}
                onClick={()=>{setStaged([]);setStagedSelection(new Set());setIssues([]);setFileIssues([]);}}>가져온 목록 닫기</Button></div>
            {selectionList(staged,stagedSelection,setStagedSelection,true)}
        </section>}
        {!staged.length&&saved.length>0&&<section aria-label="등록된 조립 카드">
            <h3>등록된 조립 카드</h3>{controls}
            {!matching.length&&<p className="muted">조건에 맞는 카드가 없습니다.</p>}{selectionList(matching,savedSelection,setSavedSelection,false)}
        </section>}
    </details>;
}
