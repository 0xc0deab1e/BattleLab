import { useId, useState } from 'react';
import { Button } from '../shared/ui';
import type { Entry } from '../content-library/manifest';
import type { Registered } from '../content-library/manifest';

export type Destination = {id: string; label: string; count: number; canAdd: boolean};
type Profile = NonNullable<Entry['profile']>;
const elements: Record<string, string> = {fire:'화염', water:'수속성', earth:'지속성', light:'빛', dark:'암흑'};
const variantNames = ['데미우르고스', '모나드', '그노시스', '코어 융합'];
type Filters = {name:string; element:string; role:string; subclass:string; stars:string; variant:string};
const initial: Filters = {name:'',element:'',role:'',subclass:'',stars:'',variant:''};
export type SearchCharacter = {name:string; profile?:Profile; variant?:string | null};

function variantOf(row: SearchCharacter) {
    return variantNames.find(label => row.name.startsWith(label + ' ') || row.variant === label) ?? '';
}

export function useCharacterFilters<T extends SearchCharacter>(rows: T[]) {
    const [filters, setFilters] = useState(initial);
    const id = useId();
    const fields = [
        ['element', '속성', rows.map(r => r.profile?.element), (v: string) => elements[v] ?? v],
        ['role', '직업', rows.map(r => r.profile?.battleType), String],
        ['subclass', '세부 직업', rows.map(r => r.profile?.subclass), String],
        ['stars', '태생 성급', rows.map(r => r.profile?.rarity?.toString()), (v: string) => v+'성'],
        ['variant', '특수 분류', rows.map(variantOf), String],
    ] as const;
    const term = filters.name.trim().toLocaleLowerCase();
    const matching = rows.filter(row => row.name.toLocaleLowerCase().includes(term)
        && (!filters.element || row.profile?.element === filters.element)
        && (!filters.role || row.profile?.battleType === filters.role)
        && (!filters.subclass || row.profile?.subclass === filters.subclass)
        && (!filters.stars || String(row.profile?.rarity) === filters.stars)
        && (!filters.variant || variantOf(row) === filters.variant));
    const controls = <div className="builder-fields character-search-fields">
        <label htmlFor={id}>이름 검색<input id={id} type="search" value={filters.name} onChange={event => setFilters(old => ({...old,name:event.target.value}))}/></label>
        {fields.map(([key,label,values,display]) => {
            const options = [...new Set(Array.from<string | undefined>(values).filter((x): x is string => Boolean(x)))].sort((a,b)=>display(a).localeCompare(display(b),'ko'));
            if (!options.length && !filters[key]) return null;
            return <label key={key}>{label}<select aria-label={label} value={filters[key]} onChange={event => setFilters(old => ({...old,[key]:event.target.value}))}>
                <option value="">전체</option>
                {filters[key] && !options.includes(filters[key]) && <option value={filters[key]}>{display(filters[key])}</option>}
                {options.map(value => <option key={value} value={value}>{display(value)}</option>)}
            </select></label>;
        })}
        {Object.values(filters).some(Boolean) && <Button size="compact" variant="ghost" onClick={() => setFilters(initial)}>검색 초기화</Button>}
    </div>;
    return {controls, matching};
}

export function CharacterChooser({ entries, busy, destinations, add }: {entries: Registered[]; busy:boolean; destinations: Destination[]; add:(ref:string,destination:string)=>void}) {
    const rows = entries.filter(row=>row.entry.kind==='unit').map(row=>({...row, name:row.entry.localizedNames?.ko??row.entry.name, profile:row.entry.profile}))
        .sort((a,b)=>a.name.localeCompare(b.name,'ko'));
    const {controls, matching} = useCharacterFilters(rows);
    return <section className="character-chooser" aria-label="도감 캐릭터 선택">
        {controls}
        <p className="muted" aria-live="polite">{matching.length}명</p>
        {!matching.length && <p>조건에 맞는 캐릭터가 없습니다.</p>}
        <ul className="character-choice-list">{matching.map(row=><li className="character-choice" key={row.ref}>
            <div><strong>{row.name}</strong>{row.profile && <small>
                {[elements[row.profile.element]??row.profile.element,row.profile.battleType,row.profile.subclass,row.profile.rarity+'성'].join(' · ')}
            </small>}</div>
            <div className="builder-tools">{destinations.map(side=><Button key={side.id} size="compact" variant="outline"
                disabled={busy||!side.canAdd} aria-label={row.name+' '+side.label+'에 추가'} onClick={()=>add(row.ref,side.id)}>{side.label}에 추가</Button>)}</div>
        </li>)}</ul>
    </section>;
}
