import { memo, useState } from 'react';
import { ArrowRight, GitBranch, Pencil, PinOff, Trash2 } from 'lucide-react';
import { Badge, Button } from '../shared/ui';
import type { Unit } from '../contracts/protocol';
import { exact, type BranchSnapshot } from './model';
import { UnitDetails } from './battlefield';
import { ExecutionSource } from './provenance';

type Branch = BranchSnapshot & { simulation?: string };
type Props = {
    branches: Branch[]; pinActor?: string; busy: boolean;
    openPin: () => void; discard: () => void; select: (id: string) => void;
    rename: (id: string, name: string) => void; remove: (id: string) => void;
};
const cooldowns = (unit: Unit) => Object.entries(unit.cooldowns).map(([id, turns]) => `${id} ${turns}턴`).join(', ') || '–';
const statuses = (unit: Unit) => unit.statuses.map(status => `${status.id} ×${status.stacks}`).join(', ') || '–';

export const Branches = memo(function Branches({ branches, pinActor, busy, openPin, discard, select, rename, remove }: Props) {
    const [editing, setEditing] = useState<{ id: string; name: string } | null>(null);
    const knownUnits = branches[0]?.snapshot.state.units ?? [];
    return <section className="panel branch-panel" aria-label="행동 분기 비교">
        <div className="panel-head"><h2><GitBranch/>행동 분기 비교</h2>
            <div className="flex flex-wrap items-center gap-2">
                {pinActor && <><Badge tone="success">결정 고정 · {pinActor}</Badge>
                    <Button variant="outline" size="compact" disabled={busy} onClick={openPin}>고정 결정 열기</Button>
                    <Button variant="ghost" size="compact" disabled={busy} onClick={discard}><PinOff/>고정 해제</Button></>}
                <Badge>{branches.length} / 4</Badge>
            </div>
        </div>
        {!branches.length ? <div className="branch-empty"><GitBranch size={17}/>
            {pinActor ? '고정한 결정에서 스킬·대상을 선택하고 분기 실행을 누르세요.' : '행동 결정에서 결정 고정을 누르면 같은 상태에서 여러 선택을 비교할 수 있습니다.'}</div> :
            <div className="branch-scroll">
                <table className="branch-table">
                    <thead><tr><th scope="col">비교 항목</th>{branches.map(branch => <th scope="col" key={branch.id}>
                        {editing?.id === branch.id ? <form className="rename" onSubmit={event => {
                            event.preventDefault(); rename(branch.id, editing.name); setEditing(null);
                        }}><input aria-label="분기 이름" value={editing.name} onChange={e => setEditing({ id: branch.id, name: e.target.value })}/>
                            <Button type="submit" size="compact" disabled={busy || !editing.name.trim()}>저장</Button></form>
                            : <div className="branch-col-head"><strong>{branch.name}</strong>
                                <Button size="icon" variant="ghost" disabled={busy} aria-label={`${branch.name} 이름 변경`} onClick={() => setEditing({ id: branch.id, name: branch.name })}><Pencil/></Button>
                                <Button size="icon" variant="ghost" disabled={busy} aria-label={`${branch.name} 제거`} onClick={() => void remove(branch.id)}><Trash2/></Button>
                            </div>}
                        <code>{branch.skill}{branch.burstLevel ? ' · 버스트 ' + branch.burstLevel : ''}{branch.targets.length ? ' → ' + branch.targets.join(', ') : ''}</code>
                    </th>)}</tr></thead>
                    <tbody>
                        <tr><th scope="row">후속 진행</th>{branches.map(branch => <td key={branch.id}>
                            <Button size="compact" variant="outline" disabled={busy || !branch.simulation} onClick={() => void select(branch.id)}>이 분기에서 계속<ArrowRight/></Button>
                            {!branch.simulation && <p className="muted mt-1">조회 전용</p>}
                        </td>)}</tr>
                        {knownUnits.map(first => <tr key={first.id}><th scope="row">{first.id}<small>{first.definitionId}</small></th>
                            {branches.map(branch => {
                                const unit = branch.snapshot.state.units.find(item => item.id === first.id);
                                return <td key={branch.id} data-testid={`branch-${branch.id}-unit-${first.id}`}>{unit && <>
                                    <div><strong>HP {unit.hp}/{unit.maxHp}</strong> · {unit.isDead ? '사망' : '생존'}</div>
                                    <div className="muted">게이지 {exact(unit.gauge)} · SPD {exact(unit.effectiveStats.speed)}</div>
                                    <div>쿨타임 <code>{cooldowns(unit)}</code></div>
                                    <div>상태 <code>{statuses(unit)}</code></div>
                                    <details><summary>상세 스탯·상태</summary><UnitDetails unit={unit}/></details>
                                </>}</td>;
                            })}
                        </tr>)}
                        <tr><th scope="row">실행 원본</th>{branches.map(branch => <td key={branch.id}><ExecutionSource snapshot={branch.snapshot}/></td>)}</tr>
                        <tr><th scope="row">분기 사건</th>{branches.map(branch => {
                            const offset = branch.snapshot.eventOffset ?? 0;
                            const end = offset + branch.snapshot.events.length;
                            const first = Math.max(branch.origin?.start ?? offset, offset);
                            const events = branch.snapshot.events.slice(first - offset);
                            return <td key={branch.id}>
                                {branch.origin ? <p className="muted" title={branch.origin.group}>공통 결정 {branch.origin.turn}턴 · {branch.origin.actor} · 사건 #{branch.origin.start + 1}부터</p> :
                                    <p className="muted">이전 저장 형식 · 분기 시작 위치 미보존</p>}
                                {branch.origin && offset > branch.origin.start && <p className="muted">분기 앞부분은 저장 한도로 누락되었습니다.</p>}
                                <details><summary>{events.length ? `조회 범위 #${first + 1}~#${end} · ${events.length}건` : '보존된 분기 사건 없음'}</summary>
                                <ol className="branch-events">{events.map((event, index) => <li key={index}>
                                    <code>#{first + index + 1} {event.kind}</code><span>{String(event.data.targetId ?? event.data.actorId ?? '')}</span>
                                </li>)}</ol><details><summary>원본 DTO</summary><pre>{JSON.stringify(events, null, 2)}</pre></details>
                            </details></td>;
                        })}</tr>
                    </tbody>
                </table>
            </div>}
    </section>;
});
