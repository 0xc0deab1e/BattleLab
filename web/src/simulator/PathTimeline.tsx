import { useState } from 'react';
import { Badge } from '../shared/ui';
import { lineFrom, observationsAt, root, type Kifu, type Observation } from './kifu';
import { Timeline, type TimelineDisplay } from './timeline';

const empty: [] = [];
export function PathTimeline({ record, path, cursor, onView, actorName, display }: {
    record: Kifu; path: string; cursor: Observation; onView: (owner: string) => void; actorName: (id: string) => string;
    display: TimelineDisplay;
}) {
    const [accordion, setAccordion] = useState({ owner: cursor.owner, closed: false });
    if (accordion.owner !== cursor.owner) setAccordion({ owner: cursor.owner, closed: false });
    const owners = [root, ...lineFrom(record, path).map(node => node.id)];
    let eventOffset = 0;
    let turnOffset = 0;
    return <>
        {owners.map(owner => {
            const node = record.nodes[owner];
            const frames = observationsAt(record, owner);
            const events = frames.flatMap(frame => frame.events);
            const startOffset = eventOffset;
            const startingTurn = turnOffset;
            eventOffset += events.length;
            turnOffset += events.filter(event => event.kind === 'turn_acquired').length;
            const active = cursor.owner === owner;
            const expanded = active && (accordion.owner !== owner || !accordion.closed);
            const index = cursor.index < 0 ? frames.length - 1 : cursor.index;
            const start = frames.slice(0, Math.max(0, index)).reduce((count, frame) => count + frame.events.length, 0);
            const end = start + (frames[index]?.events.length ?? 0);
            return <section className="timeline-node" key={owner} data-timeline-owner={owner}>
                <button className="timeline-node-toggle" type="button" aria-expanded={expanded}
                    aria-controls={`timeline-node-${owner}`} onClick={() => {
                        if (active) setAccordion({ owner, closed: expanded });
                        else onView(owner);
                    }}>
                    <span>{node ? `${node.action.turn}턴 · ${actorName(node.action.actor)} · ${node.action.displayName ?? node.action.skill}${node.action.burstLevel ? ' B' + node.action.burstLevel : ''}` : '전투 시작'}</span>
                    <Badge>{events.length}건</Badge>
                </button>
                {expanded && <div id={`timeline-node-${owner}`}>
                    <Timeline events={events} preview={empty} range={{ start, end }} eventOffset={startOffset} turnOffset={startingTurn} display={display}/>
                </div>}
            </section>;
        })}
    </>;
}
