import { useState } from 'react';
import type { BattleBoundaryRequest, BattleBoundaryResult, Catalog, Rational } from '../contracts/protocol';
import { Button } from '../shared/ui';
import { actionOf, compare } from '../simulator/compare';
import { summarizeContributions } from '../simulator/contributions';
import { EventView, StateComparison } from '../simulator/RunComparison';
import type { AnalysisLabels } from './analysisLabels';
import type { GoalActor } from './GoalAnalysis';

const fields = {
    speed: '속도', attack: '공격력', defense: '방어력', initial_gauge: '초기 행동 게이지 (%p)',
    initial_ap: '초기 AP', initial_hp: '초기 HP', max_hp: '최대 HP', growth: '성장 단계',
    skill_level: '스킬 레벨', equipment: '장비 효과 켜기·끄기'
};
type Field = keyof typeof fields;
export type BoundaryAxis = { actorId: string; field: Field; skillId: string; equipmentId: string;
    mode: 'values' | 'range'; values: string; start: string; end: string; step: string };
export const emptyBoundaryAxis: BoundaryAxis = { actorId: '', field: 'speed', skillId: '', equipmentId: '',
    mode: 'values', values: '', start: '', end: '', step: '1' };

export function parseBoundaryAxis(axis: BoundaryAxis, actors: GoalActor[]) {
    const actor = actors.find(row => row.id === axis.actorId);
    if (!actor) throw new Error('변경할 참가자를 선택하세요.');
    const skill = actor.skills.find(row => row.id === axis.skillId);
    if (axis.field === 'skill_level' && !skill) throw new Error('변경할 스킬을 선택하세요.');
    const equipment = axis.equipmentId.trim();
    if (axis.field === 'equipment' && !equipment) throw new Error('장비 효과를 선택하거나 정의 ID를 입력하세요.');
    const integral = !['speed', 'initial_gauge'].includes(axis.field);
    const read = (raw: string, step = false) => {
        const s = raw.trim(), n = Number(s);
        const min = step || axis.field === 'speed' ? 0.000001 : axis.field === 'skill_level' ? 1 : 0;
        const max = step ? 2147483647 : skill && axis.field === 'skill_level' ? skill.maxLevel :
            axis.field === 'equipment' ? 1 : 2147483647;
        if (!/^\d+(?:\.\d{1,6})?$/.test(s) || n < min || n > max || (integral && !Number.isInteger(n)))
            throw new Error('축의 값과 간격을 확인하세요. 소수는 최대 6자리입니다.');
        return n;
    };
    const common = { actorId: axis.actorId, field: axis.field,
        ...(axis.field === 'skill_level' ? { skillId: axis.skillId } : {}),
        ...(axis.field === 'equipment' ? { equipmentId: equipment } : {}) };
    const checked = (count: number) => {
        if (count < 2 || count > 64) throw new Error('서로 다른 격자점을 2~64개 지정하세요.');
        return count;
    };
    if (axis.mode === 'values') {
        const values = axis.values.trim().split(/[\s,]+/).filter(Boolean).map(value => read(value));
        if (values.length > 64) throw new Error('후보는 최대 64개 입력할 수 있습니다.');
        return { variable: { ...common, values }, count: checked(new Set(values).size) };
    }
    const start = read(axis.start), end = read(axis.end), step = read(axis.step, true);
    const ticks = (value: number) => BigInt(value.toFixed(6).replace('.', ''));
    if (end < start) throw new Error('오름차순 범위를 지정하세요.');
    return { variable: { ...common, range: { start, end, step } },
        count: checked(Number((ticks(end) - ticks(start)) / ticks(step) + 1n)) };
}

export function BoundaryAxisEditor({ axis, change, actors, equipment, display }: {
    axis: BoundaryAxis; change: (next: BoundaryAxis) => void; actors: GoalActor[];
    equipment: Catalog['equipment']; display: AnalysisLabels;
}) {
    const patch = (row: Partial<BoundaryAxis>) => change({ ...axis, ...row });
    return <div className="builder-fields">
        <label>변곡점 참가자<select aria-label="변곡점 참가자" value={axis.actorId} onChange={event => patch({ actorId: event.target.value, skillId: '' })}>
            <option value="">선택</option>{actors.map(row => <option key={row.id} value={row.id}>{display.actor(row.id)}</option>)}
        </select></label>
        <label>경계 입력 축<select aria-label="경계 입력 축" value={axis.field} onChange={event => {
            const field = event.target.value as Field;
            patch(field === 'equipment' ? { field, mode: 'values', values: '0, 1' } : { field });
        }}>{Object.entries(fields).map(([key, label]) => <option value={key} key={key}>{label}</option>)}</select></label>
        {axis.field === 'skill_level' && <label>변곡점 스킬<select aria-label="변곡점 스킬" value={axis.skillId} onChange={event => patch({ skillId: event.target.value })}>
            <option value="">선택</option>{actors.find(row => row.id === axis.actorId)?.skills.map(skill =>
                <option key={skill.id} value={skill.id}>{display.skill(axis.actorId, skill.id)}</option>)}
        </select></label>}
        {axis.field === 'equipment' && <label>장비 효과 정의 ID<input list="boundary-equipment-list" value={axis.equipmentId}
            onChange={event => patch({ equipmentId: event.target.value })}/>
            <datalist id="boundary-equipment-list">{equipment.map(row => <option key={row.id} value={row.id}>{row.displayName}</option>)}</datalist>
        </label>}
        <label>경계 입력 방식<select aria-label="경계 입력 방식" value={axis.mode} onChange={event => patch({ mode: event.target.value as BoundaryAxis['mode'] })}>
            <option value="values">후보 목록</option><option value="range">최소·최대·간격</option>
        </select></label>
        {axis.mode === 'values' ? <label>경계 후보<input value={axis.values} placeholder="90, 99, 100, 110"
            onChange={event => patch({ values: event.target.value })}/></label> :
            (['start', 'end', 'step'] as const).map((key, index) => <label key={key}>경계 {['최소', '최대', '간격'][index]}
                <input inputMode="decimal" value={axis[key]} onChange={event => patch({ [key]: event.target.value })}/></label>)}
    </div>;
}

const fraction = (value: Rational) => value.denominator === '1' ? value.numerator : value.numerator + '/' + value.denominator;
type Point = BattleBoundaryResult['candidates'][number];
type Sample = Point['samples'][number];
type Replay = NonNullable<Sample['replay']>;
const verdict = { Yes: '충족', No: '불충족', Unknown: '미확정' };
const equal = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b);
const actions = (replay: Replay) => replay.events.filter(event => event.kind === 'action_started').map(actionOf);
const sameSequence = (a: Replay, b: Replay) => equal(actions(a), actions(b)) &&
    equal(a.decisions, b.decisions) && equal(a.events.map(row => row.kind), b.events.map(row => row.kind));
function categories(a: Point, b: Point) {
    let strategy = false, metrics = false, unknown = false;
    for (const first of a.samples) {
        const second = b.samples.find(row => row.seed === first.seed);
        if (!first.replay || !second?.replay) { unknown = true; continue; }
        strategy ||= !sameSequence(first.replay, second.replay);
        const x = first.replay, y = second.replay;
        unknown ||= x.end !== y.end;
        const contributions = (record: Replay) => summarizeContributions(record.events).totals.dealt;
        metrics ||= !equal(contributions(x), contributions(y));
        metrics ||= !equal(x.damageCoverage, y.damageCoverage) || !equal(x.state.teamChainPoints, y.state.teamChainPoints)
            || x.state.units.some(u => {
                const v = y.state.units.find(row => row.id === u.id);
                return v && !equal([u.hp, u.actionPoints, u.cooldowns], [v.hp, v.actionPoints, v.cooldowns]);
            });
    }
    const goalChange = a.samples.some(x => b.samples.some(y => x.seed === y.seed && x.goal !== y.goal));
    return [goalChange && '목표 판정 변화', strategy && '행동·선택지·사건 순서 변화',
        metrics && !strategy && !goalChange && !unknown && a.complete && b.complete && '수치 차이만 관측',
        metrics && (strategy || goalChange || unknown || !a.complete || !b.complete) && '종료 수치 차이',
        (!a.complete || !b.complete || unknown || !goalChange && !strategy && !metrics) && '일부 미확인'].filter(Boolean).join(' · ');
}

export function BattleBoundaryReport({ report, request, save, display }: { report: BattleBoundaryResult; request: BattleBoundaryRequest;
    save: (file: string, source: string) => void; display: AnalysisLabels }) {
    const [selected, choose] = useState(0);
    const [seed, chooseSeed] = useState('');
    const edge = report.boundaries[selected];
    const points = new Map(report.candidates.map(point => [point.index, point]));
    const a = edge && points.get(edge.beforeIndex), b = edge && points.get(edge.afterIndex);
    const paired = (a?.samples ?? []).filter(row => row.replay && b?.samples.some(other => other.seed === row.seed && other.replay));
    const current = paired.find(row => row.seed === seed) ?? paired[0];
    const second = b?.samples.find(row => row.seed === current?.seed);
    const firstDifference = edge?.firstEventDifferences.find(row => row.seed === current?.seed)?.event ?? null;
    const observation = (sample: Sample & { replay: Replay }) => ({
        // These are Runtime traces, not persistable (or regenerated) batch runs.
        documents: request.documents, seed: sample.seed, events: sample.replay.events,
        checkpoints: [{ after: sample.replay.events.length, kind: 'final', state: sample.replay.state }]
    });
    const comparison = current?.replay && second?.replay ? compare(observation({ ...current, replay: current.replay }),
        observation({ ...second, replay: second.replay })) : undefined;
    return <section aria-label="변곡점 탐색 결과">
        <h3>전투 결과 변곡점</h3>
        <p>{display.actor(request.variable.actorId)} · {fields[request.variable.field as Field] ?? request.variable.field}
            {request.variable.skillId && ' · ' + display.skill(request.variable.actorId, request.variable.skillId)}
            {request.variable.equipmentId && ' · ' + request.variable.equipmentId}</p>
        <p>{report.strategy === 'uniform' ? '균등' : '적응형'} 탐색 · 평가 {report.evaluatedCount}/{report.grid.length}점
            {' · '}{report.complete ? '평가 완료' : '평가 미완료'}</p>
        <p className="muted">증명은 요청한 Seed·정책에서 평가를 완료한 인접 격자점에만 적용됩니다. 관측하지 않은 내부 구간이나 전투 원인을 확정하지 않습니다.</p>
        <details><summary>격자점 성공률 범위와 미탐색</summary><ul>{report.grid.map((value, i) => {
            const point = points.get(i);
            return <li key={i}>{value}: {point ? fraction(point.successLowerBound) + ' ~ ' + fraction(point.successUpperBound)
                + (point.complete ? '' : ' · 일부 미확정') : '미탐색'}</li>;
        })}</ul></details>
        {report.unresolved.length > 0 && <details><summary>추가 검사 구간 {report.unresolved.length}개</summary>
            <ul>{report.unresolved.map(row => <li key={row.beforeIndex}>{report.grid[row.beforeIndex]} ↔ {report.grid[row.afterIndex]}</li>)}</ul>
        </details>}
        {report.boundaries.length ? <div className="overflow-auto"><table aria-label="관측한 경계">
            <thead><tr><th>격자점</th><th>확인 상태</th><th>성공률 변화</th><th>관측 변화</th></tr></thead>
            <tbody>{report.boundaries.map((row, i) => <tr key={row.beforeIndex}>
                <th><Button size="compact" type="button" variant="outline" aria-pressed={i === selected}
                    onClick={() => { choose(i); chooseSeed(''); }}>{report.grid[row.beforeIndex]} ↔ {report.grid[row.afterIndex]}</Button></th>
                <td>{row.provenOnGrid ? '인접 경계 확인' : '추가 검사 필요'}</td><td>{row.successDelta ? fraction(row.successDelta) : '미확정'}</td>
                <td>{categories(points.get(row.beforeIndex)!, points.get(row.afterIndex)!)}</td>
            </tr>)}</tbody></table></div> : <p>평가한 지점 사이에 차이가 관측되지 않았습니다.</p>}
        {edge && <details key={selected}><summary>경계 전후 A/B 사건 비교</summary>
            {comparison && current && second ? <>
                <label>비교 Seed<select aria-label="비교 Seed" value={current.seed} onChange={event => chooseSeed(event.target.value)}>
                    {paired.map(row => <option key={row.seed} value={row.seed}>{row.seed}</option>)}
                </select></label>
                <p>목표: A {verdict[current.goal]} / B {verdict[second.goal]}</p>
                <p>Runtime 최초 사건 차이 (관측): {firstDifference ? '#' + (firstDifference.index + 1) : '없음'}</p>
                {firstDifference && <div className="run-compare-panes">
                    <EventView item={firstDifference.before ? { index: firstDifference.index, value: firstDifference.before } : undefined}/>
                    <EventView item={firstDifference.after ? { index: firstDifference.index, value: firstDifference.after } : undefined}/>
                </div>}
                <StateComparison title="최종 관측 상태 비교" points={comparison.final}/>
                <details><summary>양쪽 관측 기록 · A {current.replay?.events.length}건 / B {second.replay?.events.length}건</summary>
                    {comparison.groups.map((row, i) => <details key={i}>
                        <summary>{row.kind === 'entry' ? '입장' : '행동 ' + i} · {row.events.length}쌍</summary>
                        {row.events.map((item, j) => <div className="run-compare-panes" key={j}>
                            <EventView item={item.left}/><EventView item={item.right}/>
                        </div>)}
                    </details>)}
                </details>
            </> : <p>같은 Seed에서 양쪽 기록이 확보되지 않았습니다.</p>}
        </details>}
        <Button type="button" size="compact" variant="outline" onClick={() => save('battlelab-boundaries.json',
            JSON.stringify({ request, result: report }, null, 2))}>변곡점 요청과 결과 내보내기</Button>
    </section>;
}
