import { useId, useMemo, useState } from 'react';
import type { State } from '../contracts/protocol';
import { contributionPath, summarizeContributions, timeFraction, type Metric } from './contributions';
import { exact, decimal, type Snapshot } from './model';
import type { Kifu, Observation } from './kifu';
import { combatTeamName, combatTeams } from './presentation';
import './combat-contributions.css';

const metrics: Record<Metric, string> = { dealt: '가한 피해량', healed: '가한 회복량', received: '받은 피해량' };
const frameNames = { entry: '입장', action: '행동 완료', settled: '정산', decision: '행동 직전',
    victory: '전투 종료', limit: '안전 한도' };
const colors = ['var(--contribution-1)', 'var(--contribution-2)', 'var(--contribution-3)', 'var(--contribution-4)',
    'var(--contribution-5)', 'var(--contribution-6)', 'var(--contribution-7)', 'var(--contribution-8)'];
const dashes = ['', '8 4', '2 3', '8 3 2 3'];

const left = 54, right = 334, top = 13, bottom = 111;
const emptyPath = { points: [], gap: false };
const amount = new Intl.NumberFormat('ko-KR');
const compactAmount = new Intl.NumberFormat('ko-KR', { notation: 'compact', maximumFractionDigits: 1 });

export function CombatContributions({ state, record, path, cursor, snapshot, busy, name, onSeek }: {
    state: State; record: Kifu | null; path: string; cursor?: Observation; snapshot?: Snapshot | null;
    name: (id: string) => string; onSeek: (observation: Observation) => void; busy: boolean;
}) {
    const id = useId();
    const [metric, setMetric] = useState<Metric>('dealt');
    const [hidden, setHidden] = useState<Set<string>>(new Set());
    const selection = useMemo(() => record ? contributionPath(record, path) : emptyPath, [record, path]);
    const batch = useMemo(() => !record && snapshot && summarizeContributions(snapshot.events), [record, snapshot]);
    const selected = selection.points.findIndex(point =>
        point.observation.owner === cursor?.owner && point.observation.index === cursor.index);
    const prefix = selected < 0 ? [] : selection.points.slice(0, selected + 1);
    const totals = prefix.at(-1) || batch || undefined;
    const end = prefix.at(-1)?.time;
    const teams = combatTeams(state.units);
    const truncated = !record && Boolean(snapshot?.eventOffset);
    const max = Math.max(1, ...state.units.map(unit => totals?.totals[metric][unit.id] ?? 0));
    const unquantified = metric !== 'healed' && (totals?.unquantified ?? 0) > 0;
    const unmapped = metric !== 'healed' && (totals?.unmappedDamage ?? 0) > 0;
    const missingHeals = metric === 'healed' ? totals?.unattributedHeal ?? 0 : 0;
    const lowerBound = truncated || unmapped || unquantified || missingHeals > 0;
    function observationLabel(point: typeof selection.points[number]) {
        return `시각 ${decimal(point.time)} · 동시각 #${point.sameTimeOrder} · ${frameNames[point.kind]}` +
            (point.action ? ` · ${name(point.action.actor)} / ${point.action.skill}` : '');
    }
    function changeVisibility(unit: string) {
        setHidden(previous => {
            const next = new Set(previous);
            if (!next.delete(unit)) next.add(unit);
            return next;
        });
    }

    return <details className="combat-contributions" data-testid="combat-contributions">
        <summary><strong>전투 기여도</strong></summary>
        <div className="contribution-controls">
            <label htmlFor={id + '-metric'}>공통 지표</label>
            <select id={id + '-metric'} value={metric} onChange={e => setMetric(e.target.value as Metric)}>
                {Object.entries(metrics).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
            </select>
            {record && selection.points.length > 0 && <>
                <label htmlFor={id + '-position'}>기보 관측 지점</label>
                <select id={id + '-position'} disabled={busy} value={selected < 0 ? '' : selected}
                    onChange={e => onSeek(selection.points[Number(e.target.value)].observation)}>
                    {selected < 0 && <option value="" disabled>관측 대기</option>}
                    {selection.points.map((point, i) => <option value={i} key={i}>{observationLabel(point)}</option>)}
                </select>
            </>}
        </div>
        <p className="muted">
            {record ? '선택한 분기에서 현재 기보 위치까지 누적합니다. 같은 시각의 행동은 세로로 겹치며 관측 지점에서 따로 선택할 수 있습니다.'
                : '일괄 실행에는 중간 시각이 없어 누적 합계만 표시합니다. 시간 그래프를 보려면 전투 준비로 기보를 기록하세요.'}
        </p>
        {selection.gap && <p className="muted">기보 일부가 복원되지 않았습니다. 관측이 연속된 구간만 표시합니다.</p>}
        {truncated && <p className="muted">앞부분 사건이 생략된 저장 결과입니다. 남은 사건만 집계합니다.</p>}
        {unquantified && <p className="contribution-warning">미산정 공격 접촉 {amount.format(totals!.unquantified)}건. 0으로 집계하지 않았으며 그래프와 합계는 확인된 HP 피해만 표시합니다.</p>}
        {unmapped && <p className="contribution-warning">정산값 또는 출처를 읽을 수 없는 피해 사건 {amount.format(totals!.unmappedDamage)}건이 있습니다.</p>}
        {missingHeals > 0 && <p className="contribution-warning">출처 미확정 회복 {amount.format(missingHeals)} HP는 캐릭터별 합계에서 제외했습니다.</p>}
        {!totals && <p className="muted">현재 기보 위치의 누적량을 아직 확인할 수 없습니다.</p>}

        <div className="contribution-grid">
            {teams.map(team => {
                const units = state.units.filter(unit => unit.team === team);
                return <section key={team} className="contribution-team" aria-label={`${combatTeamName(team)} 기여도`}>
                    <h3>{combatTeamName(team)}</h3>
                    {end && <svg viewBox="0 0 344 144" role="img" aria-label={`${combatTeamName(team)} ${metrics[metric]} 누적 그래프`}
                        data-max-hp={max} data-end-time={exact(end)}>
                        <title>{`${combatTeamName(team)} · ${metrics[metric]} · 확인된 수치`}</title>
                        {[0, .5, 1].map(fraction => {
                            const y = bottom - fraction * (bottom - top);
                            return <g key={fraction}>
                                <line className="contribution-gridline" x1={left} y1={y} x2={right} y2={y}/>
                                <text x={left - 5} y={y + 4} textAnchor="end">{compactAmount.format(max * fraction)}</text>
                            </g>;
                        })}
                        <line className="contribution-gridline" x1={left} y1={top} x2={left} y2={bottom}/>
                        <text x={left} y={bottom + 13}>0</text>
                        {end.numerator !== '0' && <text x={right} y={bottom + 13} textAnchor="end"><title>{exact(end)}</title>{decimal(end)}</text>}
                        <text x={(left + right) / 2} y={bottom + 28} textAnchor="middle">전투 경과 시각</text>
                        {units.map((unit, i) => {
                            if (hidden.has(unit.id)) return null;
                            let previous = 0;
                            const y = (hp: number) => bottom - hp / max * (bottom - top);
                            const segments = prefix.flatMap(point => {
                                const x = left + (right - left) * timeFraction(point.time, end);
                                const value = point.totals[metric][unit.id] ?? 0;
                                if (previous === value) return [];
                                previous = value;
                                return [`H${x}V${y(value)}`];
                            });
                            const endX = end.numerator === '0' ? left : right;
                            return <g key={unit.id} style={{ color: colors[i % colors.length] }} data-series={unit.id}>
                                <path d={`M${left},${bottom}${segments.join('')}H${endX}`} fill="none"
                                    stroke="currentColor" strokeWidth="2" strokeDasharray={dashes[i % dashes.length]}/>
                                <circle cx={endX} cy={y(previous)} r="3" fill="currentColor">
                                    <title>{`${name(unit.id)}: ${amount.format(previous)} HP`}</title>
                                </circle>
                            </g>;
                        })}
                    </svg>}
                    <ul>
                        {units.map((unit, i) => {
                            const unknown = metric === 'healed' ? 0 : totals?.unknown[metric][unit.id] ?? 0;
                            return <li key={unit.id} data-contribution-actor={unit.id}>
                                <label title={name(unit.id)}>
                                    <input type="checkbox" checked={!hidden.has(unit.id)} aria-label={`${name(unit.id)} 그래프 표시`}
                                        onChange={() => changeVisibility(unit.id)}/>
                                    <span className="contribution-swatch" style={{ color: colors[i % colors.length] }} aria-hidden="true">●</span>
                                    <span className="contribution-name">{name(unit.id)}</span>
                                </label>
                                <strong>{totals ? `${lowerBound ? '≥ ' : ''}${amount.format(totals.totals[metric][unit.id] ?? 0)}` : '–'}</strong>
                                {unknown > 0 && <small>미산정 {amount.format(unknown)}건</small>}
                            </li>;
                        })}
                    </ul>
                </section>;
            })}
        </div>
        <p className="muted contribution-note">{metric === 'healed'
            ? '스킬 실행에서 확인한 실제 HP 증가만 집계합니다. 초과 회복·부활·HP 비용은 제외합니다.'
            : '실제로 감소한 HP만 집계합니다. 보호막 흡수·초과 피해는 제외하고, 분담으로 잃은 HP는 실제 피해를 받은 대상에게 계산합니다.'}</p>
    </details>;
}
