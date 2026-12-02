import { useState } from 'react';
import { Activity, ArrowRight, Copy, Plus, Trash2 } from 'lucide-react';
import type { Rational, TurnAnalysis, TurnParticipant } from '../contracts/protocol';
import { Badge, Button } from '../shared/ui';
import { decimal, exact } from '../simulator/model';

type Setup = { participants: TurnParticipant[]; count: string };
const initial: Setup = { count: '12', participants: [
    { id: 'a', team: 'blue', speed: '210', gauge: '0' },
    { id: 'b', team: 'blue', speed: '208', gauge: '0' },
    { id: 'c', team: 'red', speed: '190', gauge: '0' }
] };
const copy = (setup: Setup) => ({ count: setup.count, participants: setup.participants.map(row => ({ ...row })) });

function position(time: Rational, end: Rational) {
    if (end.numerator === '0') return 0;
    const ratio = 10000n * BigInt(time.numerator) * BigInt(end.denominator) /
        (BigInt(time.denominator) * BigInt(end.numerator));
    return Number(ratio) / 100;
}
function minus(left: Rational, right: Rational) {
    const n = BigInt(left.numerator) * BigInt(right.denominator) - BigInt(right.numerator) * BigInt(left.denominator);
    const d = BigInt(left.denominator) * BigInt(right.denominator);
    let a = n < 0n ? -n : n, b = d;
    while (b) [a,b] = [b,a % b];
    return { numerator: String(n / a), denominator: String(d / a) };
}
const eq = (a: Rational, b: Rational) => a.numerator === b.numerator && a.denominator === b.denominator;
const tail = (a: TurnAnalysis | undefined) => a?.turns.at(-1)?.time ?? { numerator: '0', denominator: '1' };

function Lanes({ result, end }: { result: TurnAnalysis; end: Rational }) {
    return <div className="analysis-chart">
        <div className="analysis-axis"><span>0</span><span title={exact(end)}>{decimal(end)}</span></div>
        {result.participants.map(row => <div className="analysis-lane" key={row.id}>
            <span><strong>{row.id}</strong> <small>{row.team}</small></span>
            <div className="lane-track">{result.turns.filter(turn => turn.actorId === row.id).map(turn =>
                <span className="lane-dot" key={turn.number} style={{ left: position(turn.time, end) + '%' }}
                    title={`#${turn.number} ${row.id} · 시각 ${exact(turn.time)}`}>{turn.number}</span>
            )}</div>
        </div>)}
    </div>;
}

export function TurnOrder({ busy, request }: { busy: boolean; request: (p: TurnParticipant[], count: number) => Promise<TurnAnalysis | undefined> }) {
    const [a, setA] = useState(initial);
    const [b, setB] = useState(() => copy(initial));
    const [results, setResults] = useState<Partial<Record<'A' | 'B', { input: Setup; data: TurnAnalysis }>>>({});
    const [notice, setNotice] = useState('');
    function config(side: 'A' | 'B') {
        const [setup, update] = side === 'A' ? [a, setA] : [b, setB];
        const result = results[side];
        return <section className="panel">
            <div className="panel-head"><h2><Activity/>구성 {side}</h2>{result && result.input !== setup && <Badge tone="warning">입력 수정됨</Badge>}</div>
            <div className="builder-body">
                <div className="builder-tools">
                    <label>분석 행동 수<input aria-label={`구성 ${side} 행동 수`} value={setup.count} onChange={e => update({ ...setup, count: e.target.value })}/></label>
                    <Button size="compact" disabled={busy} onClick={async () => {
                        if (!/^\d+$/.test(setup.count) || BigInt(setup.count) > 250n) {
                            setNotice('분석 행동 수는 0~250의 정수입니다.'); return;
                        }
                        setNotice('');
                        const response = await request(setup.participants, Number(setup.count));
                        if (response) setResults(old => ({ ...old, [side]: { input: setup, data: response } }));
                    }}>구성 {side} 분석</Button>
                    <Button size="compact" variant="outline" onClick={() => (side === 'A' ? setB : setA)(copy(setup))}><Copy/>{side === 'A' ? 'B' : 'A'}로 복제</Button>
                </div>
                <div className="analysis-input">{setup.participants.map((row, index) => <div key={index} className="analysis-input-row">
                    {([['id','ID'],['team','그룹'],['speed','속도'],['gauge','초기 게이지']] as const).map(([key,label]) =>
                        <label key={key}>{label}<input aria-label={`${side} ${index + 1} ${label}`} value={row[key]} onChange={e =>
                            update({ ...setup, participants: setup.participants.map((item,i) => i === index ? { ...item, [key]: e.target.value } : item) })}/></label>)}
                    <Button size="icon" variant="ghost" aria-label={`${side} 참가자 ${index + 1} 제거`} disabled={setup.participants.length <= 1}
                        onClick={() => update({ ...setup, participants: setup.participants.filter((_,i) => i !== index) })}><Trash2/></Button>
                </div>)}</div>
                <Button size="compact" variant="outline" disabled={setup.participants.length >= 8} onClick={() => {
                    let id = setup.participants.length + 1;
                    while (setup.participants.some(row => row.id === 'p' + id)) id++;
                    update({ ...setup, participants: [...setup.participants, { id: 'p' + id, team: 'blue', speed: '100', gauge: '0' }] });
                }}><Plus/>참가자 추가</Button>
            </div>
        </section>;
    }
    const ra = results.A?.data, rb = results.B?.data;
    const at = tail(ra), bt = tail(rb);
    const end = BigInt(at.numerator) * BigInt(bt.denominator) > BigInt(bt.numerator) * BigInt(at.denominator) ? at : bt;
    return <div className="analysis">
        <p className="notice">속도와 초기 게이지만으로 계산합니다. 스킬, 상태, 피해, 전투 중 스탯 변화는 이 분석에 반영되지 않습니다.</p>
        {notice && <p role="alert" className="notice">{notice}</p>}
        <div className="analysis-grid">{config('A')}{config('B')}</div>
        {(ra || rb) && <section className="panel builder-output">
            <div className="panel-head"><h2><ArrowRight/>행동 순서 비교</h2><Badge>공통 시간축</Badge></div>
            <div className="builder-body">
                <div className="analysis-grid">{([['A',ra],['B',rb]] as const).map(([side,data]) => <div key={side}>
                    <h3>구성 {side}</h3>{data && <>
                        <Lanes result={data} end={end}/>
                        <p className="muted">마지막 소비 직후의 누적 행동과 다음 준비까지의 시간</p>
                        <ul className="analysis-summary">{data.participants.map(row =>
                            <li key={row.id}><strong>{row.id}</strong><span>{row.actions}회</span><code>{exact(row.gauge)} AG</code><code>+{exact(row.nextIn)}</code></li>)}</ul>
                    </>}
                </div>)}</div>
                <div className="analysis-tables"><table className="branch-table"><thead><tr><th>순서</th><th>구성 A</th><th>구성 B</th><th>시각 차이 B−A</th></tr></thead>
                    <tbody>{Array.from({ length: Math.max(ra?.turns.length ?? 0, rb?.turns.length ?? 0) }, (_, i) => {
                        const left = ra?.turns[i], right = rb?.turns[i];
                        const changed = left && right && (left.actorId !== right.actorId || !eq(left.time, right.time));
                        return <tr key={i} data-changed={Boolean(changed)}><th>{i + 1}</th>
                            {[left,right].map((turn,column) => <td key={column}>{turn && <details>
                                <summary><strong>{turn.actorId}</strong> · t={exact(turn.time)} · Δ {exact(turn.elapsed)}</summary>
                                {turn.before.map((row,index) => <div className="detail-row" key={row.id}>
                                    <span>{row.id}</span><code>{exact(row.gauge)} → {exact(turn.after[index]?.gauge)}</code></div>)}
                            </details>}</td>)}
                            <td><code>{left && right ? exact(minus(right.time,left.time)) : '–'}</code></td></tr>;
                    })}</tbody>
                </table></div>
            </div>
        </section>}
    </div>;
}
