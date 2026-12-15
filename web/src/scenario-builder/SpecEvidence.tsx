import { useState, type FormEvent } from 'react';
import type { ImportRequest, OuterplaneImport } from '../contracts/protocol';
import type { SpecPreviewRequest, SpecPreviewResult } from '../contracts/specPreview';
import { Button } from '../shared/ui';
import type { Participant } from './draft';
import type { GearSession } from './GearAnalysis';

type Row = SpecPreviewResult['rows'][number];
export type ScopedSpec = { actorId: string; definition: string; session: GearSession; preview: SpecPreviewResult };
export const specStatuses = {
    SnapshotEquipped: '스냅샷의 현재 장착', SnapshotInventory: '보유 장비 구성 확인',
    CheckedGrowthProjection: '성장 선행 조건 확인 · 비용 미확인',
    ConformsToCheckedRules: '검사한 제약만 충족 · 도달 미확인',
    RejectedByCheckedRules: '확인된 제약 위반', Undetermined: '확인 자료 부족'
} satisfies Record<Row['status'], string>;
const kinds = {
    equipped: '현재 장착', reassignment: '선택 장비 재배정',
    ascension: '선택 장비 특이점 활성화', growth: '가상 캐릭터 성장'
};
const axes = [['speed', '속도'], ['attack', '공격력'], ['defense', '방어력'], ['max_hp', '최대 HP']] as const;
const numberOrUnset = (raw: string) => raw === '' ? undefined : Number(raw);

export function SpecEvidence({ actor, session, run, busy, onResult }: { actor: Participant; session?: GearSession;
    run: (request: ImportRequest) => Promise<OuterplaneImport | undefined>; busy: boolean;
    onResult: (result: ScopedSpec | undefined) => void }) {
    const [positionChoice, setPosition] = useState('');
    const [swap, setSwap] = useState('');
    const [ascend, setAscend] = useState(false);
    const [level, setLevel] = useState('');
    const [rank, setRank] = useState('');
    const [report, setReport] = useState<ScopedSpec>();
    const [message, setMessage] = useState('');
    const [pending, setPending] = useState(false);
    const owned = session?.result.characters.filter(row => row.contentId === actor.definition) ?? [];
    const position = owned.find(row => String(row.position) === positionChoice)?.position ?? owned[0]?.position;
    const items = session?.result.inventory?.items.filter(row => !!row.slot) ?? [];
    const differentVersion = actor.imported && session && (
        actor.imported.version.resource !== session.result.version.resource ||
        actor.imported.version.hash !== session.result.version.hash ||
        actor.imported.version.schema !== session.result.version.schema);
    const present = report?.session === session && report?.actorId === actor.id && report?.definition === actor.definition &&
        report?.preview.position === position ? report?.preview : undefined;
    const selectedItem = items.find(item => item.itemId === swap);
    function clearReport() { setReport(undefined); onResult(undefined); }
    async function inspect(event: FormEvent) {
        event.preventDefault();
        if (!session || !position || busy || pending || differentVersion) return;
        setPending(true);
        setMessage('');
        clearReport();
        try {
            const request: ImportRequest & { specPreview: SpecPreviewRequest } = {
                ...session.input, includeInventory: false, specPreview: {
                position, swapItemId: selectedItem?.itemId, previewAscension: !!selectedItem && ascend,
                projectedEffectiveLevel: numberOrUnset(level), projectedRank: numberOrUnset(rank)
            } };
            const reply = await run(request);
            if (!reply?.specPreview) { setMessage('스펙 비교를 완료하지 못했습니다. 가져온 자료와 실행 상태를 확인하세요.'); return; }
            const scoped = { actorId: actor.id, definition: actor.definition, session, preview: reply.specPreview };
            setReport(scoped);
            onResult(scoped);
        } catch { setMessage('가져온 계정과 선택한 성장 값을 확인하세요.'); }
        finally { setPending(false); }
    }
    return <details aria-label="유효 스펙 비교">
        <summary>유효 스펙 비교 (계정 기준)</summary>
        <p className="muted">현재 장착·보유 장비 한 부위·선택 성장만 비교합니다. 가상 편성 수치나 스탯별 최댓값은 획득 가능성을 증명하지 않습니다.</p>
        {!session?.result.inventory ? <p>내 계정에서 인벤토리를 포함해 가져오세요.</p> :
            differentVersion ? <p>이 편성과 계정 자료의 데이터 버전이 다릅니다. 같은 버전에서 다시 가져오세요.</p> :
            !owned.length ? <p>이 참가자와 일치하는 보유 캐릭터가 없습니다.</p> : <form onSubmit={event => void inspect(event)}>
                <fieldset disabled={busy || pending}>
                <div className="builder-fields">
                    <label>계정 캐릭터<select aria-label="스펙 비교 계정 캐릭터" value={position}
                        onChange={e => { setPosition(e.target.value); clearReport(); }}>
                        {owned.map(row => <option key={row.position} value={row.position}>{row.name ?? actor.definition} · 계정 순서 {row.position}</option>)}
                    </select></label>
                    <label>교체할 보유 장비<select aria-label="스펙 비교 교체할 보유 장비" value={selectedItem?.itemId ?? ''} onChange={e => { setSwap(e.target.value); clearReport(); }}>
                        <option value="">변경 없음</option>
                        {items.map((row, i) => <option key={row.itemId} value={row.itemId}>
                            {row.slot} · 정의 {row.definitionId} · +{row.enhancement ?? '?'} · 장비 {i + 1}
                        </option>)}
                    </select></label>
                    <label>가상 유효 레벨<input aria-label="스펙 비교 가상 유효 레벨" type="number" min={1} max={120}
                        value={level} onChange={e => { setLevel(e.target.value); clearReport(); }}/></label>
                    <label>가상 내부 초월 단계<input aria-label="스펙 비교 가상 내부 초월 단계" type="number" min={0} max={100}
                        value={rank} onChange={e => { setRank(e.target.value); clearReport(); }}/></label>
                </div>
                <label className="model-check"><input type="checkbox" disabled={!selectedItem} checked={!!selectedItem && ascend}
                    onChange={e => { setAscend(e.target.checked); clearReport(); }}/> 선택 장비의 특이점 활성화 선행 조건과 직후 스탯 비교</label>
                <Button size="compact" type="submit" disabled={busy || pending}>계정과 가상 스펙 비교</Button>
                </fieldset>
            </form>}
        {message && <p role="alert">{message}</p>}
        {present && <section aria-label="유효 스펙 비교 결과" aria-live="polite">
            <p>현재 조립과 입력 후보 비교 · {present.rows.length}개 구성</p>
            <p>조립 상한 {present.levelCaps.map(cap => '돌파 ' + cap.limitBreak + ': Lv.' + cap.maximumLevel).join(' · ') || '미확인'}</p>
            <p>조립 표의 내부 초월 단계 {present.ranks.map(value => value.internalRank).join(', ') || '미확인'}</p>
            <ul>{present.rows.map(row => <li key={row.kind}>
                <strong>{kinds[row.kind]} · {specStatuses[row.status]}</strong>
                {row.stats && <p>{row.complete ? '' : '부분 조립 · '}{axes.map(([key,label]) =>
                    label + ' ' + (row.stats?.[key] ?? '–') + ' (편성 ' + (actor.stats[key] || '기본값') + ')').join(' · ')}</p>}
                <details><summary>구성 증인과 진단</summary>
                    <ul>{row.gear.map((item, j) => <li key={j}>{item.slot ?? '미확인'} · {item.name ?? item.definitionId}
                        {' · '}강화 {item.enhancement ?? '미확인'} · 돌파 {item.breakthrough ?? '미확인'}</li>)}</ul>
                    {!!row.diagnostics.length && <p>{row.diagnostics.join(' · ')}</p>}
                </details>
            </li>)}</ul>
            <p className="muted">가상 조건은 이 화면에서 비교만 하며 기존 편성과 계정 자료는 바꾸지 않습니다.</p>
        </section>}
    </details>;
}
