import { useState } from 'react';
import type { Decision } from '../contracts/protocol';
import { Button } from '../shared/ui';
import { displayOptions } from './automatic';
import type { Choice } from './kifu';

type Skill = NonNullable<Decision['presentation']>[number];
type TargetOption = Decision['options'][number];
const slots = [1, 2, 3];
const unavailable = {
    cooldown: '쿨타임', locked: '초월 조건 미충족', ap: 'AP 부족', cp: 'CP 부족', targets: '유효 대상 부족', condition: '스킬 발동 조건 미충족'
};

function skillRows(input: Decision | undefined) {
    const bySkill = new Map<string, Skill[]>();
    for (const row of input ? displayOptions(input) : []) {
        const skill = bySkill.get(row.skillId) ?? [];
        skill.push(row);
        bySkill.set(row.skillId, skill);
    }
    const rows: (Skill[] | undefined)[] = slots.map(() => undefined);
    const extra: Skill[][] = [];
    for (const group of bySkill.values()) {
        const slot = group[0].slot;
        if (slot && !rows[slot - 1]) rows[slot - 1] = group;
        else extra.push(group);
    }
    // A slotless skill can use an empty row. Keep duplicate slots distinct.
    for (const index of rows.keys()) {
        if (rows[index]) continue;
        const unslotted = extra.findIndex(group => !group[0].slot);
        if (unslotted >= 0) rows[index] = extra.splice(unslotted, 1)[0];
    }
    return { rows, extra };
}

function SkillCell({ row, choice, onSelect }: { row: Skill; choice: Choice; onSelect: (row: Skill) => void }) {
    const skillName = row.name ?? (row.skillId === 'outerplane-pve-chain-open' ? '체인 공격' : row.skillId);
    const name = row.burstLevel ? `${skillName} · 버스트 ${row.burstLevel} · AP ${row.apCost}` : skillName;
    const status = row.reason ? unavailable[row.reason] : '사용 가능';
    const description = [row.cpCost ? `CP ${row.cpCost}` : `AP ${row.apCost}`, row.cooldown ? `남은 쿨타임 ${row.cooldown}턴` : '', status].filter(Boolean).join(' · ');
    const shortStatus = row.reason === 'locked' ? '잠김' : row.reason === 'targets' ? '대상 없음' : status;
    return <label className="skill-cell" data-burst={row.burstLevel > 0}
        data-active={choice.skillId === row.skillId && choice.burstLevel === row.burstLevel}
        data-unavailable={!row.available} title={`${skillName}${row.burstLevel ? ` · B${row.burstLevel}` : ''} · ${description}`}>
        <input type="radio" name="skill" aria-label={name} aria-description={description}
            checked={choice.skillId === row.skillId && choice.burstLevel === row.burstLevel}
            disabled={!row.available} onChange={() => onSelect(row)}/>
        <span className="skill-cell-text">
            <strong>{row.burstLevel ? `B${row.burstLevel}` : skillName}</strong>
            <small>{row.cpCost ? `CP ${row.cpCost} · ` : row.burstLevel > 0 && `AP ${row.apCost}`}
                {row.cooldown > 0 ? `${row.burstLevel ? ' · ' : ''}CT ${row.cooldown}`
                    : row.reason ? `${row.burstLevel ? ' · ' : ''}${shortStatus}`
                    : !row.burstLevel && status}</small>
        </span>
    </label>;
}

export function ActionChoices({ input, option, choice, busy, onChoose, onTarget, actorDisplayName, pvpResources }: {
    input?: Decision; option?: TargetOption; choice: Choice; busy: boolean;
    onChoose: (choice: Choice) => void; onTarget: (id: string) => void; actorDisplayName: (id: string) => string | undefined; pvpResources?: boolean;
}) {
    const [showExtraFor, setShowExtraFor] = useState<Decision>();
    const { rows, extra } = skillRows(input);
    const showExtra = Boolean(input && showExtraFor === input && extra.length);
    const selectedExtra = extra.find(group => group[0].skillId === choice.skillId)?.[0];
    function select(row: Skill) {
        onChoose({ skillId: row.skillId, burstLevel: row.burstLevel, targets: [] });
    }
    function skillRow(group: Skill[] | undefined, placeholderSlot?: number) {
        const slot = group ? group[0].slot : placeholderSlot;
        return <div className="skill-grid-row" key={group?.[0].skillId ?? `slot-${placeholderSlot}`}>
            <span className="skill-slot">{slot ? `S${slot}` : '—'}</span>
            {[0, ...slots].map(level => {
                const row = group?.find(item => item.burstLevel === level);
                return row ? <SkillCell key={level} row={row} choice={choice} onSelect={select}/>
                    : <span className="skill-empty" key={level} aria-hidden="true">—</span>;
            })}
        </div>;
    }
    const targets = option && option.policy !== 'none' ? option.eligibleTargets : [];
    return <>
        <fieldset className="skill-options" disabled={busy || !input} onKeyDown={event => {
            if (event.key === 'Escape' && showExtra) setShowExtraFor(undefined);
        }}>
            <legend>스킬 선택</legend>
            <div className="skill-grid">{rows.map((group, index) => skillRow(group, slots[index]))}</div>
            <div className="extra-skills" onBlur={event => {
                if (!event.currentTarget.contains(event.relatedTarget)) setShowExtraFor(undefined);
            }}>
                <Button variant="ghost" size="compact" disabled={!extra.length || busy} aria-expanded={showExtra}
                    aria-controls="extra-skill-list" onClick={() => setShowExtraFor(showExtra ? undefined : input)}>추가 스킬{extra.length ? ` ${extra.length}` : ''}</Button>
                {selectedExtra && <small title={selectedExtra.name ?? selectedExtra.skillId}>
                    {selectedExtra.name ?? selectedExtra.skillId}{choice.burstLevel > 0 ? ` · B${choice.burstLevel}` : ''}
                </small>}
                {showExtra && <div id="extra-skill-list" className="skill-grid extra-skill-list">{extra.map(group => skillRow(group))}</div>}
            </div>
        </fieldset>
        {!pvpResources && !input?.presentation?.some(row => row.cpCost) && <div className="chain-options" role="group" aria-label="체인 공격">
            <Button variant="outline" size="compact" disabled aria-describedby="chain-status">체인 공격</Button>
            <small id="chain-status" className="muted">미구현</small>
        </div>}
        <fieldset className="target-options" disabled={busy || !targets.length}>
            <legend>{targets.length ? `대상 ${choice.targets.length} / ${option?.count ?? '자유'}` : '대상 선택'}</legend>
            <div className="target-grid" data-overflow={targets.length > 8}>
                {targets.map(id => {
                    const name = actorDisplayName(id);
                    const order = choice.targets.indexOf(id) + 1;
                    return <label key={id} title={name ? `${name} · ${id}` : id} data-active={order > 0}>
                        <input type="checkbox" checked={order > 0} aria-label={name ?? id} data-target-id={id} onChange={() => onTarget(id)}/>
                        <span className="target-name"><strong>{name ?? id}</strong></span>
                        {order > 0 && <code aria-label={`선택 순서 ${order}`}>{order}</code>}
                    </label>;
                })}
                {!targets.length && <p className="muted">{option ? '대상이 자동으로 결정됩니다.' : '선택할 대상이 없습니다.'}</p>}
            </div>
        </fieldset>
    </>;
}
