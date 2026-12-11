import { useState } from 'react';
import { type OuterplaneImport, type OwnedCharacter } from '../contracts/protocol';
import { readIndex } from '../content-library/library';
import { Badge, Button } from '../shared/ui';
import { compareStat, statFields } from './statObservation';
import { type AssembledCard, cardCharacter, maxAssembledCardBytes, parseAssembledCard } from './assembledCard';

async function cardDefinition(id: string) {
    const pack = (await readIndex()).packs.find(pack => pack.id === 'outerplane');
    const entry = pack?.entries.find(entry => entry.kind === 'unit' && entry.id === id);
    if (!pack || !entry) throw new Error('이 카드의 캐릭터 정의가 현재 OUTERPLANE 콘텐츠 도감에 없습니다.');
    return { name: entry.localizedNames?.ko ?? entry.name, contentVersion: pack.version };
}

export const assembledDefinition = cardDefinition;

export function downloadAssembledCard(card: AssembledCard) {
    const blob = new Blob([JSON.stringify(card, null, 2) + '\n'], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = `battlelab-card-${card.content.definition}.json`;
    anchor.click();
    setTimeout(() => URL.revokeObjectURL(url), 0);
}

type Preview = { card: AssembledCard; name: string; contentVersion: string };
export function AssembledCards({ busy, canAdd, side, add }: {
    busy: boolean;
    canAdd: boolean;
    side: string;
    add: (row: OwnedCharacter, version: OuterplaneImport['version'], allowPartial: boolean) => void;
}) {
    const [preview, setPreview] = useState<Preview>();
    const [cards, setCards] = useState<Preview[]>([]);
    const [selected, setSelected] = useState(0);
    const [allowPartial, setAllowPartial] = useState(false);
    const [allowVersion, setAllowVersion] = useState(false);
    const [message, setMessage] = useState('');
    const [error, setError] = useState('');
    const [loading, setLoading] = useState(false);
    const selectedCard = cards[selected];
    const current = preview ?? selectedCard;
    const missingSkills = current?.card.skillLevels.some(level => level === null);
    const partial = !!current && (!current.card.complete || missingSkills);

    async function read(file: File) {
        setLoading(true); setError(''); setMessage(''); setPreview(undefined);
        try {
            if (file.size > maxAssembledCardBytes) throw new Error('조립 카드는 32 KiB 이하의 JSON 파일이어야 합니다.');
            const card = parseAssembledCard(await file.text());
            setPreview({ card, ...await cardDefinition(card.content.definition) });
            setAllowPartial(false); setAllowVersion(false);
        } catch (error) {
            setError(error instanceof Error ? error.message : '조립 카드를 가져오지 못했습니다.');
        } finally {
            setLoading(false);
        }
    }

    function choose(index: number) {
        setSelected(index); setPreview(undefined); setAllowPartial(false); setAllowVersion(false);
        setMessage('');
    }

    return <details><summary>조립된 카드 가져오기</summary>
        <p className="muted">조립 카드는 BattleLab이 계산한 전투 스탯과 공개 효과 ID만 담습니다. 게임 화면 관측값이 아니며, 계정 원본·장비 인벤토리·가상 변경값을 복원하지 않습니다. 장비 최적화에는 계정 인벤토리가 별도로 필요합니다.</p>
        <label className="builder-file">조립 카드 JSON<input type="file" accept=".json,application/json"
            disabled={busy || loading} onChange={event => {
                const file = event.currentTarget.files?.[0];
                event.currentTarget.value = '';
                if (file) void read(file);
            }}/></label>
        {loading && <p role="status">카드를 읽는 중입니다.</p>}
        {error && <p className="notice" role="alert">{error}</p>}
        {message && <p className="notice" role="status">{message}</p>}
        {cards.length > 0 && <label>이 탭의 조립 카드<select value={selected} onChange={event => choose(Number(event.target.value))}>
            {cards.map((value, index) => <option key={index} value={index}>{value.name} · Lv. {value.card.progress.effectiveLevel} · 속도 {value.card.stats.speed}</option>)}
        </select></label>}
        {current && <section className="definition-detail" aria-label="조립 카드 정보">
            <div className="builder-tools"><strong>{current.name}</strong><Badge>계산값</Badge>
                <Badge tone={current.card.complete ? 'success' : 'warning'}>{current.card.complete ? '계산 완료' : '부분 계산'}</Badge></div>
            <p>Lv. {current.card.progress.effectiveLevel} · {current.card.progress.displayStars}성{'+'.repeat(current.card.progress.plusSteps)}
                {' · '}스킬 강화 {current.card.skillLevels.map(level => level ?? '미확인').join(' / ')}</p>
            <p>속도 {current.card.stats.speed} · 공격력 {current.card.stats.attack} · 최대 HP {current.card.stats.max_hp} · 방어력 {current.card.stats.defense}</p>
            <p className="muted">게임 데이터 {current.card.dataVersion.resource} · 콘텐츠 버전 {current.card.content.version}
                {' · '}원 조립 단계의 진단 {current.card.diagnosticCount}건</p>
            <details><summary>공개 전투 효과 및 계산 스탯</summary>
                <p>스탯 수치는 기존 BattleLab 입력 단위입니다. 치명 확률·피해 및 관통은 비율(0.5 = 50%)이고, 속도·HP·효과 적중/저항 등은 평탄 수치입니다.</p>
                <dl>{statFields.map(([key, label, percent]) => {
                    const value = compareStat(undefined, current.card.stats[key], percent).calculated;
                    return <div key={key}><dt>{label}</dt><dd>{value === undefined ? '미확인' : value + (percent ? '%' : '')}</dd></div>;
                })}</dl>
                {current.card.effects.length ? current.card.effects.map(effect => <p key={effect.id}>{effect.id}
                    {effect.rank?.stars !== undefined && ` · ${effect.rank.stars}성`}
                    {effect.rank?.enhancement !== undefined && ` · +${effect.rank.enhancement}`}</p>) : <p>연결된 장비 전투 효과가 없습니다.</p>}
            </details>
            {current.card.content.version !== current.contentVersion && <label className="model-check">
                <input type="checkbox" checked={allowVersion} onChange={event => setAllowVersion(event.target.checked)}/>
                현재 도감은 {current.contentVersion}입니다. 이전 버전과 동일한 실행 결과가 보장되지 않음을 확인했습니다.
            </label>}
            {preview ? <div className="builder-tools">
                <Button size="compact" disabled={busy || cards.length >= 100 || (current.card.content.version !== current.contentVersion && !allowVersion)}
                    onClick={() => {
                        setCards([...cards, preview]); setSelected(cards.length); setPreview(undefined);
                        setMessage(`${preview.name} 조립 카드를 이 탭에 추가했습니다.`);
                    }}>이 탭에 카드 추가</Button>
                <Button size="compact" variant="outline" onClick={() => choose(selected)}>미리보기 취소</Button>
                {cards.length >= 100 && <span>카드는 탭당 100개까지 보관할 수 있습니다.</span>}
            </div> : <>
                {partial && <label className="model-check">
                    <input type="checkbox" checked={allowPartial} onChange={event => setAllowPartial(event.target.checked)}/>이 카드의 부분 계산 사용{missingSkills ? ' · 미확인 스킬은 편성에서 실험용으로 설정할 수 있습니다.' : ''}
                </label>}
                <div className="builder-tools">
                    <Button size="compact" disabled={busy || !canAdd || (partial && !allowPartial) ||
                        (current.card.content.version !== current.contentVersion && !allowVersion)}
                        onClick={() => add(cardCharacter(current.card, current.name), current.card.dataVersion, allowPartial)}>
                        {side}에 조립 카드 추가
                    </Button>
                    <Button size="compact" variant="outline" onClick={() => downloadAssembledCard(current.card)}>선택 카드 내보내기</Button>
                </div>
            </>}
        </section>}
    </details>;
}
