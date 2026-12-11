import { Badge, Button } from '../shared/ui';
import { activeAssembledOverrides, assembledStatBaseline, basicVirtualStats, changeAssembledStat, startAtMaximumHp, virtualStatFields } from './training';
import type { Participant } from './draft';

export function VirtualStats({ participant, patch }: { participant: Participant; patch: (next: Partial<Participant>) => void }) {
    const active = activeAssembledOverrides(participant);
    const original = assembledStatBaseline(participant);
    const invalidHp = Number(participant.stats.hp || participant.stats.max_hp) > Number(participant.stats.max_hp);
    const renderFields = (basic: boolean) => <div className="builder-fields">{virtualStatFields.filter(([key]) => basicVirtualStats.has(key) === basic).map(([key, label]) => {
            const baseline = original[key] || (key === 'hp' ? (original.max_hp ? `${original.max_hp} (최대 HP)` : '최대 HP') : '정의 기본값');
            const applied = participant.stats[key] || (key === 'hp' ? participant.stats.max_hp || '최대 HP' : '정의 기본값');
            return <div key={key}><label>가상 {label}<input aria-label={`가상 ${label}`}
                value={active.includes(key) ? participant.stats[key] ?? '' : ''}
                placeholder={participant.stats[key] || String(baseline)} onChange={e => patch(changeAssembledStat(participant, key, e.target.value))}/>
                <small>원본 {baseline} → 적용 {applied}</small>
            </label>
                {active.includes(key) && <Button type="button" size="compact" variant="outline"
                    onClick={() => patch(changeAssembledStat(participant, key))}>가상 {label} 원복</Button>}
            </div>;
        })}</div>;
    const advancedCount = active.filter(key => !basicVirtualStats.has(key)).length;
    return <details key={participant.id} open={active.length || invalidHp ? true : undefined}>
        <summary>가상 스탯 변경 {active.length > 0 && <Badge>변경 {active.length}개</Badge>}</summary>
        <p className="muted">이 전투에서만 입력값을 대체합니다. 계정의 조립 원본, 장비와 초월의 전투 효과는 유지하며 장비 스탯을 다시 계산하지 않습니다.</p>
        {renderFields(true)}
        <details open={advancedCount ? true : undefined}>
            <summary>고급 가상 스탯 {advancedCount > 0 && <Badge>변경 {advancedCount}개</Badge>}</summary>
            <p className="muted">치명·관통·피해 보정은 DSL 비율입니다. 예: 25% 또는 0.25. 효과 적중·저항은 전투 입력 수치를 사용합니다.</p>
            {renderFields(false)}
        </details>
        {invalidHp && <p className="notice" role="status">초기 HP가 최대 HP보다 높습니다. 초기 HP를 직접 수정하거나 최대 HP로 시작하세요.</p>}
        {participant.stats.hp && <Button type="button" size="compact" variant="outline"
            onClick={() => patch(startAtMaximumHp(participant))}>최대 HP로 시작</Button>}
    </details>;
}
