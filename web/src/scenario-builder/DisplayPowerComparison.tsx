import { useEffect, useState } from 'react';
import type { OuterplaneImport, OwnedCharacter } from '../contracts/protocol';
import { Button } from '../shared/ui';

type Version = OuterplaneImport['version'];
type Power = NonNullable<OwnedCharacter['displayPower']>;
type Entry = {
    label: string;
    progress: string;
    gear: string;
    attributes: string;
    power?: { value: number; complete: boolean; model: string };
};
type Snapshot = { version: Version; entries: Entry[] };
const limits = 4;
const statLabel = { ST_ATK: '공격력', ST_DEF: '방어력', ST_HP: '최대 HP' } as const;
const signed = (value: number) => value > 0 ? `+${value}` : String(value);
const total = (snapshot?: Snapshot) => snapshot?.entries.every(entry => entry.power)
    ? snapshot.entries.reduce((sum, row) => sum + row.power!.value, 0)
    : undefined;

function entry(row: OwnedCharacter, label: string): Entry {
    const gear = row.gear.map(item => `${item.name ?? item.slot ?? item.definitionId}${item.enhancement === null ? '' : ` +${item.enhancement}`}${item.breakthrough ? ` 돌파 ${item.breakthrough}` : ''}${item.singularity ? ` 특이점 ${item.singularity}` : ''}`);
    const power = row.displayPower;
    return {
        label,
        progress: row.progress
            ? `Lv. ${row.progress.effectiveLevel} · ${row.progress.displayStars}성${'+'.repeat(row.progress.plusSteps)} · 스킬 ${row.skillLevels.map(lv => lv ?? '?').join('/')}`
            : '성장 정보 확인 불가',
        gear: gear.length ? gear.join(' / ') : '확인된 장착 장비 없음',
        attributes: row.stats ? [['공격', 'attack'], ['방어', 'defense'], ['생명', 'max_hp'], ['속도', 'speed']]
            .map(([name, key]) => `${name} ${row.stats?.[key] ?? '?'}`).join(' · ') : '스탯 미산정',
        power: power && { value: power.value, complete: power.complete, model: power.model }
    };
}

export function DisplayPowerComparison({ roster, selected, label, busy, tryAffinity }: {
    roster: OuterplaneImport;
    selected?: OwnedCharacter;
    label: (row: OwnedCharacter) => string;
    busy: boolean;
    tryAffinity: (position: number) => Promise<Power | undefined>;
}) {
    const [positions, setPositions] = useState<number[]>([]);
    const [candidate, setCandidate] = useState('');
    const [before, setBefore] = useState<Snapshot>();
    const [after, setAfter] = useState<Snapshot>();
    const [trial, setTrial] = useState<{ row: OwnedCharacter; result?: Power }>();
    const [loading, setLoading] = useState(false);
    // Positions are import-local. A new roster can reuse a position for another hero.
    useEffect(() => { setPositions([]); setCandidate(''); setTrial(undefined); }, [roster]);

    const rosterRows = positions.flatMap(position => roster.characters.filter(row => row.position === position));
    const target = rosterRows.length ? rosterRows : selected ? [selected] : [];
    function save(write: (snapshot: Snapshot) => void) {
        if (target.length > 0) write({ version: { ...roster.version }, entries: target.map(row => entry(row, label(row))) });
    }
    const valueA = total(before);
    const valueB = total(after);
    const modelCount = new Set([before, after].flatMap(snapshot => snapshot?.entries.flatMap(row => row.power ? [row.power.model] : []) ?? [])).size;
    const versionMatches = before && after && before.version.schema === after.version.schema &&
        before.version.resource === after.version.resource && before.version.hash === after.version.hash;
    const canCompare = versionMatches && modelCount === 1 && valueA !== undefined && valueB !== undefined;
    const partial = !![before, after].some(snapshot => snapshot?.entries.some(item => item.power && !item.power.complete));

    async function runAffinity() {
        if (!selected || busy || loading) return;
        setLoading(true);
        try { setTrial({ row: selected, result: await tryAffinity(selected.position) }); }
        finally { setLoading(false); }
    }
    const currentTrial = selected && trial?.row === selected ? trial : undefined;
    const variants = currentTrial?.result?.affinityHypotheses;
    return <details><summary>개인·편성 전투력 비교</summary>
        <section aria-label="개인·편성 전투력 비교">
            <p>선택한 한 명, 또는 아래에 담은 최대 네 명을 A/B에 담으세요. 현재 편성은 바꾸지 않습니다.
                성장이나 장비 배정이 다른 계정 자료를 다시 불러오면 B에 담아 비교할 수 있습니다.
                기존 유효 레벨 적용으로도 같은 장비에서 성장 전후를 비교할 수 있습니다.</p>
            <div className="builder-tools">
                <label>비교 편성 캐릭터<select aria-label="비교 편성 캐릭터" value={candidate}
                    onChange={event => setCandidate(event.target.value)}>
                    <option value="">선택하세요</option>
                    {roster.characters.filter(row => !positions.includes(row.position))
                        .map(row => <option key={row.position} value={row.position}>{label(row)} · {row.displayPower?.value ?? '미산정'}</option>)}
                </select></label>
                <Button size="compact" variant="outline" type="button" disabled={!candidate || positions.length >= limits}
                    onClick={() => { setPositions([...positions, Number(candidate)]); setCandidate(''); }}>비교 편성에 추가</Button>
            </div>
            {rosterRows.length > 0 && <ul aria-label="비교 편성 구성">{rosterRows.map(row => <li key={row.position}>{label(row)}
                <Button size="compact" variant="outline" type="button" onClick={() => setPositions(positions.filter(x => x !== row.position))}
                    aria-label={`${label(row)} 비교 편성에서 빼기`}>빼기</Button></li>)}</ul>}
            {!rosterRows.length && selected && <p>현재 한 명 선택: {label(selected)}</p>}
            <div className="builder-tools">
                <Button size="compact" type="button" disabled={!target.length || busy} onClick={() => save(setBefore)}>구성 A에 담기</Button>
                <Button size="compact" type="button" disabled={!target.length || busy} onClick={() => save(setAfter)}>구성 B에 담기</Button>
            </div>
            <div className="overflow-auto"><table aria-label="A/B 전투력 결과">
                <thead><tr><th scope="col">구성</th><th scope="col">장착·성장</th><th scope="col">표시 전투력 추정</th></tr></thead>
                <tbody>{([{ key: 'A', snapshot: before }, { key: 'B', snapshot: after }]).map(({ key, snapshot }) =>
                    <tr key={key}><th scope="row">구성 {key}</th>
                        <td>{snapshot ? <><small>데이터 {snapshot.version.resource} · {snapshot.version.hash}</small>
                            <ul>{snapshot.entries.map((row, index) => <li key={index}>{row.label} · {row.progress}<br/>
                                {row.attributes}<br/>{row.gear}<br/>{row.power ? `${row.power.value}${row.power.complete ? '' : ' · 부분'}` : '전투력 미산정'}</li>)}</ul></> : '비어 있음'}</td>
                        <td>{snapshot ? total(snapshot) ?? '합계 미산정' : '—'}</td></tr>)}</tbody>
            </table></div>
            {canCompare && <p role="status">B − A: {signed(valueB - valueA)}{partial && ' · 부분 계산 포함'}</p>}
            {before && after && !versionMatches && <p>정적 데이터 버전이 달라 차이를 계산하지 않습니다.</p>}
            {before && after && versionMatches && !canCompare && <p>점수가 없거나 전투력 모델이 달라 차이를 계산하지 않습니다.</p>}
            <p>비교 구성은 이 화면에만 남습니다. 합계는 개인 전투력 추정값의 단순 합으로, 전투 성능이나 실게임 편성 화면 검증값이 아닙니다.</p>
            <details><summary>애정도 수치 민감도 · 가설</summary>
                <p>공개 표의 공격력·방어력·최대 HP 가산 행을 하나씩 조립이 끝난 스탯에 더한 조건의 점수입니다.
                    캐릭터별 적용 랭크, 실게임 적용 층 또는 수치 획득 가능성을 뜻하지 않습니다. 저장과 편성에 적용되지 않습니다.</p>
                <Button size="compact" variant="outline" type="button" disabled={!selected?.displayPower || busy || loading}
                    onClick={() => void runAffinity()}>선택 캐릭터 가설 계산</Button>
                {variants && variants.length > 0 && <ul aria-label="애정도 가설별 전투력">
                    {variants.map(row => <li key={row.stat + ':' + row.amount}>{statLabel[row.stat]} +{row.amount}: {row.value}
                        {' ('}{signed(row.value - currentTrial!.result!.value)}{')'}</li>)}</ul>}
                {currentTrial && !variants?.length && <p>현재 데이터에서 계산할 수 있는 공개 가산 행이 없습니다.</p>}
            </details>
        </section></details>;
}
