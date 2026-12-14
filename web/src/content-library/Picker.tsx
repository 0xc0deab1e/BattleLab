import { useEffect, useRef, useState } from 'react';
import { Library } from 'lucide-react';
import { Badge, Button } from '../shared/ui';
import { notifyFailure } from '../shared/FailureToasts';
import { readIndex } from './library';
import type { Entry, LibraryIndex } from './manifest';

const kindLabels = { unit: '캐릭터', status: '상태', equipment: '공통 장비', rules: '자원 규칙', chain_opener: '체인 개시' } satisfies Record<Entry['kind'], string>;

export function LibraryPicker({ busy, selected, select, remove, equipmentShortcut }: {
    busy: boolean; selected: string[]; equipmentShortcut?: number;
    select: (ref: string, add: boolean) => void;
    remove: (ref: string) => void;
}) {
    const picker = useRef<HTMLDetailsElement>(null);
    const [index, setIndex] = useState<LibraryIndex>();
    const [loading, setLoading] = useState(false);
    const [error, setError] = useState('');
    const [pack, setPack] = useState('');
    const [search, setSearch] = useState('');
    const [kind, setKind] = useState<Entry['kind']>('unit');
    async function open() {
        if (index || loading) return;
        setLoading(true); setError('');
        try { setIndex(await readIndex()); }
        catch (problem) {
            const message = problem instanceof Error ? problem.message : String(problem);
            setError(message);
            notifyFailure(message);
        }
        finally { setLoading(false); }
    }
    useEffect(() => {
        if (!equipmentShortcut || !picker.current) return;
        setKind('equipment'); setSearch('');
        picker.current.open = true;
        void open();
    }, [equipmentShortcut]);
    const query = search.trim().toLocaleLowerCase();
    const rows = index?.packs.filter(row => !pack || row.id === pack).flatMap(row => row.entries
        .filter(entry => entry.kind === kind && [entry.id, entry.name, ...Object.values(entry.localizedNames ?? {})]
            .some(label => label.toLocaleLowerCase().includes(query)))
        .map(entry => ({ pack: row, entry }))) ?? [];

    return <details ref={picker} className="library-picker" onToggle={event => { if (event.currentTarget.open) void open(); }}>
        <summary><Library size={15}/> 콘텐츠 라이브러리</summary>
        {loading && <p role="status">패키지 목록을 불러오는 중</p>}
        {error && <div role="alert"><p>{error}</p><Button size="compact" variant="outline" onClick={() => void open()}>패키지 다시 읽기</Button></div>}
        {index && <>
            <div className="builder-fields">
                <label>패키지<select aria-label="콘텐츠 패키지" value={pack} onChange={event => setPack(event.target.value)}>
                    <option value="">모든 패키지</option>{index.packs.map(item => <option key={item.id} value={item.id}>{item.name} · {item.version}</option>)}
                </select></label>
                <label>콘텐츠 유형<select value={kind} onChange={event => setKind(event.target.value as Entry['kind'])}>
                    {Object.entries(kindLabels).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
                </select></label>
                <label>{kindLabels[kind]} 검색<input aria-label={kindLabels[kind] + ' 검색'} value={search} onChange={event => setSearch(event.target.value)}/></label>
            </div>
            {!rows.length && <p className="muted">조건에 맞는 등록 문서가 없습니다.</p>}
            <div className="library-rows">{rows.map(({ pack, entry }) => {
                const ref = pack.id + '/' + entry.id;
                return <article className="definition-detail library-entry" key={ref}>
                    <strong>{entry.localizedNames?.ko ?? entry.name}</strong><details><summary>정의 식별자 및 버전</summary><p><code>{entry.id}</code> · {pack.id}@{pack.version}</p></details>
                    {entry.profile && <p>{entry.profile.element} · {entry.profile.battleType} · {entry.profile.subclass} · {entry.profile.rarity}★ · 초월 {entry.profile.growth.join('~')} · {entry.profile.released}</p>}
                    <div className="builder-tools"><Badge tone={entry.implementation === 'Implemented' ? 'success' : 'warning'}>{entry.implementation}</Badge>
                        <Badge>{entry.verification}</Badge></div>
                    <details><summary>출처 및 구현 범위</summary><p>{entry.baseline} · {entry.scope}</p>
                        {entry.limitations.length > 0 && <p className="library-warning">{entry.limitations.join(' ')}</p>}
                        <ul>{entry.sources.map(source => <li key={source}>{source}</li>)}</ul>
                        {entry.observations?.map(record => <p key={record}>관측 기록 · {record}</p>)}
                        {entry.evidence.map(({ rule, level }) => <p key={rule}>{rule} · {level}</p>)}
                        {entry.omissions.map(omission => <div key={omission.subject}>
                            <strong>{omission.subject}</strong><p>{omission.specification}</p><p>미구현 · {omission.missing}</p>
                            <p>필요 내용 · {omission.required}</p><p>영향 · {omission.impact}</p><p>추가 관측 · {omission.observation}</p>
                        </div>)}
                    </details>
                    <div className="builder-tools">
                        <Button variant="outline" size="compact" disabled={busy} onClick={() => select(ref, false)}>
                            {entry.kind === 'unit' ? '라이브러리 정의 조회' : '문서 선택'}
                        </Button>
                    </div>
                </article>;
            })}</div>
        </>}
        {selected.length > 0 && <div className="library-selection"><strong>빌더에 불러올 정의</strong>{selected.map(ref =>
            <div className="detail-row" key={ref}><code>{ref}</code><Button size="compact" variant="ghost" disabled={busy}
                aria-label={ref + ' 분리'} onClick={() => remove(ref)}>분리</Button></div>)}</div>}
    </details>;
}
