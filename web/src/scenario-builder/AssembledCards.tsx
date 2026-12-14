import { missingAssembledStats } from './draft';
import { useEffect, useRef, useState } from 'react';
import { type OuterplaneImport, type OwnedCharacter } from '../contracts/protocol';
import { readIndex } from '../content-library/library';
import { Badge, Button } from '../shared/ui';
import { compareStat, statFields } from './statObservation';
import { assembleCard, type AssembledCard, cardCharacter } from './assembledCard';
import { listCards, readCardFiles, removeCard, saveCards, watchCards, type SavedCard } from './cardRegistry';

type Definition = { name: string; contentVersion: string };

async function cardDefinitions() {
    const pack = (await readIndex()).packs.find(pack => pack.id === 'outerplane');
    return new Map(pack?.entries.filter(entry => entry.kind === 'unit').map(entry => [
        entry.id, { name: entry.localizedNames?.ko ?? entry.name, contentVersion: pack.version }
    ] as const));
}

export async function assembledDefinition(id: string) {
    const entry = (await cardDefinitions()).get(id);
    if (!entry) throw new Error('이 카드의 캐릭터 정의가 현재 OUTERPLANE 콘텐츠 도감에 없습니다.');
    return entry;
}

/** Save the portable public subset from a fresh account import; never store the account input or inventory. */
export async function registerAccountCards(account: OuterplaneImport): Promise<{ saved: number; skipped: number }> {
    const definitions = await cardDefinitions();
    const cards = account.characters.flatMap(row => {
        const version = row.contentId && definitions.get(row.contentId)?.contentVersion;
        if (!version) return [];
        try { return [assembleCard(row, account.version, version)]; } catch { return []; }
    });
    const result = await saveCards(cards);
    return { saved: result.saved, skipped: account.characters.length - cards.length + result.overflow };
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

type AddAction = (row: OwnedCharacter, version: OuterplaneImport['version'], allowPartial: boolean) => void;
type Destination = { side: string; canAdd: boolean; add: AddAction };
const readError = (error: unknown) => error instanceof Error ? error.message : '카드 목록을 처리하지 못했습니다.';

export function AssembledCards({ busy, canAdd, side, add, addToSides }: Destination & {
    busy: boolean;
    addToSides?: Destination[];
}) {
    const [cards, setCards] = useState<SavedCard[]>([]);
    const [catalog, setCatalog] = useState<ReadonlyMap<string, Definition>>(new Map());
    const [selected, setSelected] = useState('');
    const [partialConsent, setPartialConsent] = useState('');
    const [versionConsent, setVersionConsent] = useState('');
    const [issues, setIssues] = useState<string[]>([]);
    const [loadError, setLoadError] = useState('');
    const [loading, setLoading] = useState(false);
    const [ready, setReady] = useState(false);
    const active = useRef(false);
    const current = cards.find(row => row.id === selected) ?? cards[0];
    const currentDefinition = current && catalog.get(current.card.content.definition);
    const missingSkills = current?.card.skillLevels.some(level => level === null);
    const missingStats = current ? missingAssembledStats(current.card.stats) : [];
    const partial = !!current && (!current.card.complete || missingSkills);
    const mismatch = current && currentDefinition && current.card.content.version !== currentDefinition.contentVersion;
    const partialKey = current ? current.id + ':' + current.card.complete + ':' + current.card.skillLevels.join() : '';
    const versionKey = current && currentDefinition ? current.id + ':' + current.card.content.version + ':' + currentDefinition.contentVersion : '';
    const allowPartial = partialKey !== '' && partialConsent === partialKey;
    const allowVersion = versionKey !== '' && versionConsent === versionKey;
    const destinations = addToSides ?? [{ side, canAdd, add }];

    useEffect(() => {
        let mounted = true;
        let sequence = 0;
        async function refresh() {
            const revision = ++sequence;
            try {
                const saved = await listCards();
                if (mounted && revision === sequence) { setCards(saved); setLoadError(''); }
            } catch (error) {
                if (mounted && revision === sequence) setLoadError('이 브라우저의 카드 목록을 읽지 못했습니다. ' + readError(error));
            }
        }
        void refresh();
        void cardDefinitions().then(map => { if (mounted) setCatalog(map); })
            .catch(() => { /* Cards remain downloadable when the content catalog cannot load. */ })
            .finally(() => { if (mounted) setReady(true); });
        const unwatch = watchCards(() => { if (!active.current) void refresh(); });
        return () => { mounted = false; unwatch(); };
    }, []);

    function choose(id: string) {
        setSelected(id); setPartialConsent(''); setVersionConsent('');
    }

    async function importCards(files: File[], replaceId?: string) {
        if (active.current || !files.length) return;
        active.current = true; setLoading(true); setIssues([]);
        try {
            const { cards: loaded, failed } = await readCardFiles(files);
            const definitions = await cardDefinitions();
            setCatalog(definitions);
            const valid = loaded.filter(({ source, card }) => {
                if (definitions.has(card.content.definition)) return true;
                failed.push(source + ': 현재 도감에 없는 캐릭터입니다.');
                return false;
            });
            if (replaceId && (valid.length !== 1 || failed.length)) throw new Error('갱신에는 올바른 카드 한 장이 필요합니다.');
            if (valid.length) {
                const outcome = await saveCards(valid.map(row => row.card), replaceId);
                const next = await listCards();
                setCards(next);
                if (outcome.overflow) failed.push(`저장 한도(100장) 초과로 ${outcome.overflow}장은 등록하지 못했습니다.`);
                if (outcome.ids[0] && (replaceId || !current)) choose(outcome.ids[0]);
            }
            setIssues(failed);
        } catch (error) { setIssues([readError(error)]); }
        finally { active.current = false; setLoading(false); }
    }
    async function erase(id: string) {
        if (active.current) return;
        active.current = true; setLoading(true); setIssues([]);
        try {
            await removeCard(id); setCards(await listCards()); choose('');
        } catch (error) { setIssues([readError(error)]); }
        finally { active.current = false; setLoading(false); }
    }
    const readFiles = (input: HTMLInputElement, replaceId?: string) => {
        const files = Array.from(input.files ?? []);
        input.value = '';
        if (files.length) void importCards(files, replaceId);
    };

    return <details><summary>조립된 카드 가져오기{cards.length > 0 && ` · ${cards.length}장`}</summary>
        <p className="muted">등록한 조립 카드는 이 브라우저에만 저장됩니다. 계정 원본과 장비 인벤토리는 저장하지 않습니다.</p>
        <label className="builder-file">조립 카드 JSON<input type="file" accept=".json,application/json" multiple
            disabled={busy || loading} onChange={event => readFiles(event.currentTarget)}/></label>
        {loading && <p role="status">카드 목록을 처리하는 중입니다.</p>}
        {loadError && <p className="notice" role="alert">{loadError}</p>}
        {!!issues.length && <section className="notice" role="alert"><strong>등록하지 못한 카드</strong>
            <ul>{issues.map((issue, index) => <li key={index}>{issue}</li>)}</ul></section>}
        {cards.length > 0 && <label>등록한 조립 카드<select aria-label="등록한 조립 카드" value={current?.id ?? ''} onChange={event => choose(event.target.value)}>
            {cards.map(({ id, card }) => <option key={id} value={id}>{catalog.get(card.content.definition)?.name ?? card.content.definition}
                {' · '}Lv. {card.progress.effectiveLevel} · 속도 {card.stats.speed} · 공격력 {card.stats.attack}</option>)}
        </select></label>}
        {current && <section className="definition-detail" aria-label="조립 카드 정보">
            <div className="builder-tools"><strong>{currentDefinition?.name ?? current.card.content.definition}</strong><Badge>계산값</Badge>
                <Badge tone={current.card.complete ? 'success' : 'warning'}>{current.card.complete ? '계산 완료' : '부분 계산'}</Badge></div>
            <p>Lv. {current.card.progress.effectiveLevel} · {current.card.progress.displayStars}성{'+'.repeat(current.card.progress.plusSteps)}
                {' · '}스킬 강화 {current.card.skillLevels.map(level => level ?? '미확인').join(' / ')}</p>
            <p>속도 {current.card.stats.speed} · 공격력 {current.card.stats.attack} · 최대 HP {current.card.stats.max_hp} · 방어력 {current.card.stats.defense}</p>
            <details><summary>세부 스탯 및 장비 효과</summary>
                <p className="muted">게임 데이터 {current.card.dataVersion.resource} · 콘텐츠 버전 {current.card.content.version}
                    {' · '}조립 단계 진단 {current.card.diagnosticCount}건</p>
                <dl>{statFields.map(([key, label, percent]) => {
                    const value = compareStat(undefined, current.card.stats[key], percent).calculated;
                    return <div key={key}><dt>{label}</dt><dd>{value === undefined ? '미확인' : value + (percent ? '%' : '')}</dd></div>;
                })}</dl>
                {current.card.effects.length ? current.card.effects.map(effect => <p key={effect.id}>{effect.id}
                    {effect.rank?.stars !== undefined && ` · ${effect.rank.stars}성`}
                    {effect.rank?.enhancement !== undefined && ` · +${effect.rank.enhancement}`}</p>) : <p>연결된 장비 전투 효과가 없습니다.</p>}
            </details>
            {ready && !currentDefinition && <p className="notice">현재 도감에서 캐릭터 정의를 찾지 못했습니다. 카드를 파일로 내보낼 수는 있지만 편성에 추가할 수 없습니다.</p>}
            {mismatch && <label className="model-check">
                <input type="checkbox" checked={allowVersion} onChange={event => setVersionConsent(event.target.checked ? versionKey : '')}/>
                현재 도감은 {currentDefinition.contentVersion}입니다. 이전 버전과 동일한 실행 결과가 보장되지 않음을 확인했습니다.
            </label>}
            {missingStats.length > 0 && <p className="notice" role="note">전투에 필요한 조립 스탯이 없습니다: {missingStats.join(', ')}. 카드를 다시 조립해 주세요.</p>}
            {partial && <label className="model-check">
                <input type="checkbox" checked={allowPartial} onChange={event => setPartialConsent(event.target.checked ? partialKey : '')}/>이 카드의 부분 계산 사용{missingSkills ? ' · 미확인 스킬은 편성에서 실험용으로 설정할 수 있습니다.' : ''}
            </label>}
            <div className="builder-tools">
                {destinations.map(destination => <Button key={destination.side} size="compact"
                    disabled={busy || loading || !destination.canAdd || !currentDefinition || missingStats.length > 0 || (partial && !allowPartial) || (mismatch && !allowVersion)}
                    onClick={() => currentDefinition && destination.add(cardCharacter(current.card, currentDefinition.name), current.card.dataVersion, allowPartial)}>
                    {destination.side}에 조립 카드 추가
                </Button>)}
            </div>
            <details><summary>카드 관리</summary>
                <div className="builder-tools">
                    <Button size="compact" variant="outline" onClick={() => downloadAssembledCard(current.card)}>선택 카드 내보내기</Button>
                    <Button size="compact" variant="outline" disabled={busy || loading} onClick={() => void erase(current.id)}>선택 카드 삭제</Button>
                </div>
                <label className="builder-file">같은 캐릭터 카드로 갱신
                    <input type="file" accept=".json,application/json" disabled={busy || loading}
                        onChange={event => readFiles(event.currentTarget, current.id)}/>
                </label>
            </details>
        </section>}
    </details>;
}
