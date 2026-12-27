import { useState } from 'react';
import type { GrowthEdit, SpecPreviewResult } from '../contracts/specPreview';
import { Button } from '../shared/ui';
import { boundedGrowthCandidates, growthAxes, growthSlotNames, type GrowthItem } from './gearGrowthCandidates';

type Row = SpecPreviewResult['rows'][number];
type Report = { candidates: GrowthEdit[][]; total: bigint; output: SpecPreviewResult };
const mechanisms = { enhancement: '강화', breakthrough: '돌파', reforge: '기존 부옵션 재련', activate: '특이점 활성화' };

export function GearGrowthSearch({ items, busy, run, stage, canStage }: {
    items: GrowthItem[]; busy: boolean;
    run: (edits: GrowthEdit[][]) => Promise<SpecPreviewResult | undefined>;
    stage: (row: Row, preview: SpecPreviewResult, name: string) => void;
    canStage: (row: Row, preview: SpecPreviewResult) => boolean;
}) {
    const [slots, setSlots] = useState<string[]>([]);
    const [switches, setSwitches] = useState({ enhancement: true, breakthrough: true, reforge: false, activate: false });
    const [axis, setAxis] = useState<typeof growthAxes[number][0]>('speed');
    const [minimum, setMinimum] = useState('1');
    const [maximum, setMaximum] = useState('');
    const [budget, setBudget] = useState('16');
    const [pending, setPending] = useState(false);
    const [report, setReport] = useState<Report>();
    const [error, setError] = useState('');
    const selected = items.filter(item => item.slot && slots.includes(item.slot));
    const invalidate = () => { setReport(undefined); setError(''); };
    const min = Number(minimum);
    const max = maximum === '' ? Infinity : Number(maximum);
    const valid = minimum !== '' && Number.isSafeInteger(min) && min >= 0 && max >= min &&
        (max === Infinity || Number.isSafeInteger(max)) && Number.isInteger(Number(budget)) &&
        Number(budget) >= 1 && Number(budget) <= 32;
    const space = valid ? boundedGrowthCandidates(selected, switches, Number(budget), { axis, min, max }) : undefined;
    async function search() {
        if (!space?.candidates.length || pending || busy) return;
        setPending(true); invalidate();
        try {
            const output = await run(space.candidates);
            if (!output || output.growthCandidates?.length !== space.candidates.length)
                throw new Error('성장 후보를 계산하지 못했습니다. 계정 자료와 실행 위치를 확인하세요.');
            setReport({ ...space, output });
        } catch (failure) { setError((failure as Error).message); }
        finally { setPending(false); }
    }
    const baseline = report?.output.rows.find(row => row.kind === 'equipped')?.stats?.[axis];
    const initial = baseline === undefined ? NaN : Number(baseline);
    const rows = (report?.output.growthCandidates ?? []).map((row, i) => {
        const value = row.stats?.[axis];
        const delta = value === undefined ? NaN : Number(value) - initial;
        const distance = Number.isFinite(delta) ? Math.max(0, min - delta, delta - max) : Infinity;
        return { row, i, value, delta, distance };
    }).sort((a, b) => a.distance - b.distance || Number(b.row.growth?.battleReady) - Number(a.row.growth?.battleReady) || a.i - b.i);
    const axisName = growthAxes.find(([value]) => value === axis)?.[1];
    const changeName = (edits: GrowthEdit[]) => edits.map(({ itemId, growth }) => {
        const item = items.find(x => x.itemId === itemId);
        return [growthSlotNames[item?.slot ?? ''] ?? item?.slot ?? '장비',
            growth.enhancement !== undefined && '+' + growth.enhancement,
            growth.breakthrough !== undefined && '돌파 ' + growth.breakthrough,
            growth.reforge?.map(re => re.row + '번 재련 +' + re.increments).join(', '),
            growth.activate && '특이점 활성화'].filter(Boolean).join(' ');
    }).join(' / ');
    if (!items.length) return null;
    return <details aria-label="장비 성장 대안 찾기">
        <summary>장비 성장 대안 찾기</summary>
        <fieldset disabled={busy || pending}>
            <legend>성장을 검토할 현재 장착 부위</legend>
            {items.map(item => item.slot && <label key={item.itemId}><input type="checkbox"
                checked={slots.includes(item.slot)} onChange={e => {
                    const slot = item.slot!;
                    setSlots(e.target.checked ? [...slots, slot] : slots.filter(x => x !== slot)); invalidate();
                }}/>{growthSlotNames[item.slot] ?? item.slot} +{item.enhancement ?? '?'}</label>)}
            <div className="builder-fields">
                {Object.entries(mechanisms).map(([key, label]) => {
                    const mechanism = key as keyof typeof mechanisms;
                    return <label key={key}><input type="checkbox" checked={switches[mechanism]}
                        onChange={e => { setSwitches({ ...switches, [mechanism]: e.target.checked }); invalidate(); }}/>{label}</label>;
                })}
                <label>목표 스탯<select aria-label="목표 스탯" value={axis} onChange={e => { setAxis(e.target.value as typeof axis); invalidate(); }}>
                    {growthAxes.map(([value, label]) => <option key={value} value={value}>{label}</option>)}
                </select></label>
                <label>최소 증가량<input type="number" min={0} value={minimum} onChange={e => { setMinimum(e.target.value); invalidate(); }}/></label>
                <label>최대 증가량<input type="number" min={0} placeholder="제한 없음" value={maximum} onChange={e => { setMaximum(e.target.value); invalidate(); }}/></label>
                <label>평가할 후보 수<input type="number" min={1} max={32} value={budget} onChange={e => { setBudget(e.target.value); invalidate(); }}/></label>
            </div>
            {!valid && <p role="alert">증가량 범위와 평가 수(1~32개)를 확인하세요.</p>}
            {switches.reforge && <p>증가 목표가 있으면 해당 스탯의 증가 방향이 확인된 재련 한 칸을 먼저 시도합니다. 실제 증가량은 조립 후 확인합니다.</p>}
            {space && <p>생성 범위 {space.total.toLocaleString()}개 · 평가 {space.candidates.length}개 · 미탐색 {(space.total - BigInt(space.candidates.length)).toLocaleString()}개.</p>}
            {!!space?.unresolved.length && <details><summary>일부 성장 범위 확인 자료 부족</summary>
                {space.unresolved.join(' · ')}</details>}
            <Button type="button" size="compact" disabled={!space?.candidates.length} onClick={() => void search()}>성장 대안 찾기</Button>
        </fieldset>
        {error && <p role="alert">{error}</p>}
        {report && <section aria-label="장비 성장 탐색 결과" aria-live="polite">
            <p>목표 범위 {rows.filter(r => r.distance === 0 && r.row.complete).length}개 · 제약 위반 {rows.filter(r => r.row.status === 'RejectedByCheckedRules').length}개
                {' · '}불명확 {rows.filter(r => r.row.status !== 'RejectedByCheckedRules' && (r.row.status === 'Undetermined' || !r.row.complete || !Number.isFinite(r.delta))).length}개.
                전체 최적성이나 획득 가능성을 증명하지 않습니다.</p>
            <table className="run-compare-table"><thead><tr><th>성장 조합</th><th>{axisName}</th><th>판정</th><th>전투 대안</th></tr></thead><tbody>
                {rows.map(({ row, i, value, delta, distance }) => {
                    const name = changeName(report.candidates[i]);
                    return <tr key={i}><th>{name}</th><td>{value === undefined ? '미산정' : baseline + ' → ' + value + ' (' + (delta >= 0 ? '+' : '') + delta + ')'}</td>
                        <td>{row.status === 'RejectedByCheckedRules' ? '제약 위반' :
                            value === undefined ? '계산 미확인' : !row.complete ? '부분 조립' : distance === 0 ? '목표 충족' : '목표 밖'}
                            {row.diagnostics.includes('gear-growth-breakthrough-transition-not-established') && ' · 돌파 도달 미확인'}
                            {!!row.diagnostics.length && <details><summary>진단</summary>{row.diagnostics.join(' · ')}</details>}</td>
                        <td>{canStage(row, report.output) ? <Button type="button" size="compact" disabled={busy} onClick={() =>
                            stage(row, report.output, name)}>전투 비교로 보내기</Button> : row.growth?.battleReady ? '현재 편성과 원본 조립 불일치' : '전투 적용 불가'}</td>
                    </tr>;
                })}
            </tbody></table>
        </section>}
    </details>;
}
