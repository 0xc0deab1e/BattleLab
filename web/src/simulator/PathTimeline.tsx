import { useEffect, useMemo, useRef, useState } from 'react';
import { Badge, Button } from '../shared/ui';
import { lineFrom, observationsAt, root, type Kifu, type Observation } from './kifu';
import { Timeline, type TimelineDisplay } from './timeline';

const empty: [] = [];
const pageSize = 36;

export function PathTimeline({ record, path, cursor, onView, onCurrent, actorName, display }: {
    record: Kifu; path: string; cursor: Observation; onView: (owner: string) => void;
    onCurrent: () => void; actorName: (id: string) => string; display: TimelineDisplay;
}) {
    const [closedOwner, setClosedOwner] = useState<string>();
    const [browsingPage, setBrowsingPage] = useState<number>();
    const [requestedTurn, setRequestedTurn] = useState('');
    const list = useRef<HTMLDivElement>(null);
    const rows = useMemo(() => {
        let eventOffset = 0, turnOffset = 0;
        return [root, ...lineFrom(record, path).map(node => node.id)].map(owner => {
            const row = { owner, node: record.nodes[owner], count: 0, eventOffset, turnOffset };
            for (const frame of observationsAt(record, owner)) for (const event of frame.events) {
                row.count++;
                if (event.kind === 'turn_acquired') turnOffset++;
            }
            eventOffset += row.count;
            return row;
        });
    }, [record, path]);
    const activeIndex = Math.max(0, rows.findIndex(row => row.owner === cursor.owner));
    const active = rows[activeIndex];
    const last = Math.floor((rows.length - 1) / pageSize);
    const page = Math.min(last, browsingPage ?? Math.floor(activeIndex / pageSize));
    const atLive = cursor.owner === record.live.parent
        && cursor.index === observationsAt(record, cursor.owner).length - 1;
    const follow = browsingPage === undefined && atLive;
    const jumpIndex = requestedTurn.trim() && /^\d+$/.test(requestedTurn)
        ? rows.findIndex(row => String(row.node?.action.turn ?? 0) === String(Number(requestedTurn))) : -1;
    useEffect(() => {
        if (browsingPage !== undefined) return;
        const view = list.current;
        const selected = view?.querySelector<HTMLElement>('[aria-current="true"]');
        if (!view || !selected) return;
        const bounds = selected.getBoundingClientRect(), scroll = view.getBoundingClientRect();
        if (bounds.bottom > scroll.bottom) view.scrollTop += bounds.bottom - scroll.bottom;
        if (bounds.top < scroll.top) view.scrollTop -= scroll.top - bounds.top;
    }, [activeIndex, page, browsingPage]);

    function go(index: number) {
        setBrowsingPage(index);
        if (list.current) list.current.scrollTop = 0;
    }
    function open(owner: string, index: number) {
        setClosedOwner(owner === cursor.owner && closedOwner !== owner ? owner : undefined);
        if (owner !== cursor.owner) {
            setBrowsingPage(Math.floor(index / pageSize));
            onView(owner);
        }
    }
    function resume() {
        setBrowsingPage(undefined);
        setClosedOwner(undefined);
        onCurrent();
    }
    const frames = observationsAt(record, cursor.owner);
    const index = cursor.index < 0 ? frames.length - 1 : cursor.index;
    const start = frames.slice(0, Math.max(0, index)).reduce((count, frame) => count + frame.events.length, 0);
    const end = start + (frames[index]?.events.length ?? 0);
    const events = frames.flatMap(frame => frame.events);
    return <div className="path-timeline">
        <div className="timeline-nav">
            <span className="muted" data-testid="timeline-follow">{follow ? '현재 진행 추적 중' : '지난 기록 탐색 중'}</span>
            <Button variant="ghost" size="compact" onClick={resume} disabled={follow}>현재 진행 위치</Button>
            <form onSubmit={e => {
                e.preventDefault();
                if (jumpIndex < 0) return;
                go(Math.floor(jumpIndex / pageSize));
                setClosedOwner(undefined);
                onView(rows[jumpIndex].owner);
            }}>
                <input aria-label="이동할 턴" inputMode="numeric" placeholder="턴 번호" value={requestedTurn}
                    onChange={e => setRequestedTurn(e.target.value)}/>
                <Button variant="ghost" size="compact" type="submit" disabled={jumpIndex < 0}>이동</Button>
            </form>
        </div>
        <div className="timeline-turns" aria-label="턴 목록" tabIndex={0} ref={list}>
            {rows.slice(page * pageSize, (page + 1) * pageSize).map(({ owner, node, count }, i) => {
                const selected = cursor.owner === owner;
                return <section className="timeline-node" key={owner} data-timeline-owner={owner}>
                    <button className="timeline-node-toggle" type="button" aria-expanded={selected && closedOwner !== owner}
                        aria-current={selected ? 'true' : undefined} aria-controls="timeline-current-events"
                        onClick={() => open(owner, page * pageSize + i)}>
                        <span>{node ? `${node.action.turn}턴 · ${actorName(node.action.actor)} · ${node.action.displayName ?? node.action.skill}${node.action.burstLevel ? ' B' + node.action.burstLevel : ''}` : '전투 시작'}</span>
                        <Badge>{count}건</Badge>
                    </button>
                </section>;
            })}
        </div>
        {last > 0 && <div className="pagination">
            <Button variant="ghost" size="compact" disabled={page === 0} onClick={() => go(page - 1)}>이전 턴 목록</Button>
            <code>{page + 1} / {last + 1}</code>
            <Button variant="ghost" size="compact" disabled={page === last} onClick={() => go(page + 1)}>다음 턴 목록</Button>
        </div>}
        <section id="timeline-current-events" className="timeline-current-events" aria-label="선택한 행동의 사건" hidden={closedOwner === cursor.owner}>
            <Timeline key={cursor.owner} events={events} preview={empty} range={{ start, end }}
                eventOffset={active.eventOffset} turnOffset={active.turnOffset} display={display} actorName={actorName}/>
        </section>
    </div>;
}
