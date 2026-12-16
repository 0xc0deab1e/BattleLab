import { memo, useState } from 'react';
import { Activity, ChevronDown, Skull, Zap } from 'lucide-react';
import type { Rational, State, Unit } from '../contracts/protocol';
import { Badge } from '../shared/ui';
import { decimal, exact, gaugeOverflow, gaugePercent } from './model';
import { PolicySelect, type SetPolicy } from './PolicySelect';
import { combatTeamName, combatTeams } from './presentation';
import type { Settings } from './kifu';

export const amount = (value: Rational | undefined) => value ? decimal(value) : '–';
export const percentHp = (unit: Unit) => Math.max(0, Math.min(100, unit.hp / unit.maxHp * 100));

export function UnitDetails({ unit }: { unit: Unit }) {
    return <div className="unit-details">
        <div className="detail-heading"><span>스탯</span><span>기본 → 유효</span></div>
        {Object.entries(unit.effectiveStats).map(([key, value]) => <div className="detail-row" key={key}>
            <span>{key}</span><code>{exact(unit.baseStats[key])} → {exact(value)}</code>
        </div>)}
        <div className="detail-heading">쿨타임</div>
        {Object.entries(unit.cooldowns).length ? Object.entries(unit.cooldowns).map(([key, value]) =>
            <div className="detail-row" key={key}><span>{key}</span><code>{value}턴</code></div>) : <p className="muted">대기 중인 스킬 없음</p>}
        <div className="detail-heading">활성 상태</div>
        {unit.statuses.length ? unit.statuses.map(status => <div className="detail-row" key={status.instanceId}>
            <span title={`부여자 ${status.sourceId} · 값 ${exact(status.value)} · #${status.instanceId}`}>{status.id} ×{status.stacks}</span>
            <code title={status.duration?.tick === 'SkipHolderGrantTurn' ? '부여된 보유자 턴의 경계 건너뜀' :
                status.duration?.tick === 'TickOnBoundary' ? '지정 경계에서 감소' : undefined}>
                {status.duration?.kind === 'until_event' ? ({
                    HolderDied: '보유자 사망까지', SourceDied: '부여자 사망까지', HolderRevived: '보유자 부활까지', ChainEnded: '체인 종료까지'
                }[status.duration.event!]) ?? '종료 사건 미보존' : status.duration?.kind === 'permanent' ? '영속' :
                    status.remainingTurns === null ? '지속 정책 미보존' :
                    status.remainingTurns + '턴' + (status.duration?.kind === 'owner_turn_start' ? ' · 턴 시작' :
                        status.duration?.kind === 'owner_turn_end' ? ' · 턴 종료' : '')}
            </code>
        </div>) : <p className="muted">활성 상태 없음</p>}
    </div>;
}

export const Battlefield = memo(function Battlefield({ state, actor, eligible, targets, onTarget, displayName, settings, setPolicy }: {
    state?: State; actor?: string; eligible?: string[]; targets: string[]; onTarget: (id: string) => void;
    displayName?: (id: string) => string;
    settings?: Settings; setPolicy: SetPolicy;
}) {
    const [expanded, setExpanded] = useState<string>();
    if (!state) return <div className="empty battle-empty"><Activity size={24}/><strong>전투 준비 대기</strong><p>시나리오 빌더에서 편성하거나 저장한 기보를 불러오세요.</p></div>;
    const grouped = new Map<string, Unit[]>();
    for (const unit of state.units) {
        const team = grouped.get(unit.team) ?? [];
        team.push(unit);
        grouped.set(unit.team, team);
    }
    return <div className="teams">
        {combatTeams(state.units).map((team, index) => {
            const units = grouped.get(team) ?? [];
            const teamName = combatTeamName(team);
            return <section key={team} className="team-group" data-team={team} data-side={team === 'blue' ? 0 : team === 'red' ? 1 : index}>
            <div className="team-heading"><span className="team-marker" />{teamName}<span className="muted ml-auto">{units.filter(x => !x.isDead).length}/{units.length} 생존</span></div>
            {(state.teamChainPoints?.[team] !== undefined || (state.teamChainPointLimits?.[team] ?? 0) > 0) &&
                <div className="meter-label"><span>팀 CP</span><code>{state.teamChainPoints?.[team] ?? 0}
                    {state.teamChainPointLimits?.[team] !== undefined && ' / ' + state.teamChainPointLimits[team]}</code></div>}
            {settings && <PolicySelect scope="teams" id={team} team={team} settings={settings} setPolicy={setPolicy} label={`${teamName} 행동 선택`}/>}
            {units.map(unit => {
                const name = displayName?.(unit.id) || unit.definitionId;
                const overflow = gaugeOverflow(unit.gauge);
                const gauge = gaugePercent(unit.gauge);
                const selected = targets.includes(unit.id);
                return <article className="unit" key={unit.id} data-actor={unit.id === actor} data-dead={unit.isDead}
                    data-selected={selected} data-testid={`unit-${unit.id}`}>
                    <div className="unit-top">
                        <span className="unit-avatar" title={unit.id}>{unit.isDead ? <Skull size={15}/> : name.slice(0, 2).toUpperCase()}</span>
                        <div className="min-w-0 flex-1"><strong className="block truncate" title={unit.definitionId}>{name}</strong></div>
                        <button type="button" aria-label={`${name} 상세 스탯`} aria-expanded={expanded === unit.id}
                            className="small-button" onClick={() => setExpanded(expanded === unit.id ? undefined : unit.id)}><ChevronDown size={15}/></button>
                    </div>
                    <div className="unit-badges">
                        {unit.id === actor && <Badge tone="success">행동자</Badge>}
                        {unit.isDead && <Badge tone="danger">사망</Badge>}
                        {state.extraTurn === unit.id && <Badge tone="warning"><Zap size={11}/>추가 턴</Badge>}
                    </div>
                    {settings && <PolicySelect scope="actors" id={unit.id} team={unit.team} settings={settings} setPolicy={setPolicy} label={`${name} 행동 선택`}/>}
                    <div className="meter-label"><span>HP</span><code>{unit.hp} / {unit.maxHp}</code></div>
                    <div className="meter hp" role="progressbar" aria-label={`${name} HP`} aria-valuenow={percentHp(unit)}><span style={{ width: percentHp(unit) + '%' }}/></div>
                    <div className="meter-label"><span>행동 게이지</span><code title={exact(unit.gauge)}>{amount(unit.gauge)}{overflow && <span className="gauge-overflow"> +{amount(overflow)} 초과</span>}</code></div>
                    <div className="meter gauge" data-ready={gauge === 100} role="progressbar" aria-label={`${name} 행동 게이지`}
                        aria-valuenow={gauge} aria-valuetext={exact(unit.gauge)}><span style={{ width: gauge + '%' }}/></div>
                    <div className="unit-foot"><span title={exact(unit.effectiveStats.speed)}>SPD <code>{amount(unit.effectiveStats.speed)}</code></span>
                        <span>AP <code>{unit.actionPoints}</code></span>
                        {unit.weaknessGauge && <span>WG <code>{unit.weaknessGauge.current} / {unit.weaknessGauge.maximum}</code></span>}
                        <span>{unit.statuses.length ? `상태 ${unit.statuses.length}` : ''}</span>
                        <button type="button" className="target-mini" aria-pressed={selected}
                            disabled={!eligible?.includes(unit.id)} onClick={() => onTarget(unit.id)}>대상 선택</button>
                    </div>
                    {expanded === unit.id && <UnitDetails unit={unit}/>}
                </article>;
            })}
        </section>;
        })}
    </div>;
});
