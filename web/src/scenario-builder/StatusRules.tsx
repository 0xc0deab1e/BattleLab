import { useState } from 'react';
import type { Catalog } from '../contracts/protocol';
import { Button } from '../shared/ui';

type Props = {
    statuses: Catalog['statuses'];
    immunity: string[];
    restrictions: string[];
    change: (next: { immunity?: string[]; restrictions?: string[] }) => void;
};
const toggle = (values: string[], id: string) => values.includes(id)
    ? values.filter(value => value !== id) : [...values, id];
export function StatusRules({ statuses, immunity, restrictions, change }: Props) {
    const [query, setQuery] = useState('');
    const [showAll, setShowAll] = useState(false);
    const selected = [...new Set([...immunity.filter(id => id !== 'debuff'), ...restrictions])];
    const matching = statuses.filter(status => status.id.toLowerCase().includes(query.trim().toLowerCase()));
    const rows = showAll ? matching : query.trim() ? matching.slice(0, 20) : [];
    return <details>
        <summary>면역 및 적용 제한{selected.length ? ` · 상태 ${selected.length}개 설정` : ''}</summary>
        <p className="muted">면역은 해당 상태를 막습니다. 적용 제한은 별도 전투 규칙이며 면역과 동일하지 않습니다.</p>
        <label className="model-check"><input type="checkbox" checked={immunity.includes('debuff')}
            onChange={() => change({ immunity: toggle(immunity, 'debuff') })}/>약화 효과 면역</label>
        {selected.length > 0 && <div className="builder-tools" aria-label="선택한 상태 규칙">
            {selected.flatMap(id => [
                ...(immunity.includes(id) ? [<Button key={id + ':i'} size="compact" variant="outline" onClick={() => change({ immunity: toggle(immunity, id) })}>{id} 면역 해제</Button>] : []),
                ...(restrictions.includes(id) ? [<Button key={id + ':r'} size="compact" variant="outline" onClick={() => change({ restrictions: toggle(restrictions, id) })}>{id} 제한 해제</Button>] : [])
            ])}
        </div>}
        <div className="builder-tools">
            <label>상태 검색<input type="search" value={query} onChange={event => setQuery(event.target.value)} placeholder="상태 이름 또는 식별자"/></label>
            <Button type="button" size="compact" variant="ghost" aria-pressed={showAll} onClick={() => setShowAll(!showAll)}>
                {showAll ? '전체 보기 닫기' : '전체 보기'}
            </Button>
        </div>
        {!statuses.length ? <p className="muted">콘텐츠를 불러오면 검색할 수 있습니다.</p> :
            query.trim() && !matching.length ? <p role="status">일치하는 상태가 없습니다.</p> : null}
        {rows.length < matching.length && query.trim() && <p className="muted">{matching.length}개 중 {rows.length}개 표시</p>}
        {rows.map(({ id }) => <div className="builder-tools" key={id}>
            <span>{id}</span>
            <label className="model-check"><input type="checkbox" checked={immunity.includes(id)} aria-label={id + ' 면역'}
                onChange={() => change({ immunity: toggle(immunity, id) })}/>면역</label>
            <label className="model-check"><input type="checkbox" checked={restrictions.includes(id)} aria-label={id + ' 적용 제한'}
                onChange={() => change({ restrictions: toggle(restrictions, id) })}/>적용 제한</label>
        </div>)}
    </details>;
}
