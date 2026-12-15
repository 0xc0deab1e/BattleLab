import { useRef, useState } from 'react';
import { growthTable, projectGrowth, remainingCost, type GrowthKind, type GrowthTable } from './growthCost';
import type { OwnedCharacter } from '../contracts/protocol';

const source = 'https://raw.githubusercontent.com/Sevih/outerpedia/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/data/generated/hero-growth.json';
const labels: Record<GrowthKind, string> = { level:'캐릭터 레벨 경험치', affinity:'애정도 경험치', limit:'레벨 상한 돌파',
    skill:'스킬 한 개 강화', ee:'전용장비 강화', talisman:'탈리스만 강화', fusion:'코어 융합' };
const starts: Record<GrowthKind, [number,number]> = { level:[1,100], affinity:[1,20], limit:[100,105], skill:[1,5], ee:[0,1], talisman:[0,1], fusion:[0,1] };

export function GrowthCostPanel({ actor }: { actor?: OwnedCharacter }) {
    const [table, setTable] = useState<GrowthTable>();
    const [fileName, setFileName] = useState('');
    const [error, setError] = useState('');
    const [kind, setKind] = useState<GrowthKind>('skill');
    const [range, setRange] = useState(['1','5']);
    const [rarity, setRarity] = useState<'1'|'2'|'3'>('3');
    const [hero, setHero] = useState('');
    const [held, setHeld] = useState<Record<string,string>>({});
    const load = useRef(0);
    const actorId = actor ? String(actor.definitionId) : '';
    const id = hero || actorId;
    let totals: ReturnType<typeof projectGrowth> | undefined, rangeError = '';
    if (table && range.every(v => /^\d+$/.test(v))) try {
        totals = projectGrowth(table,kind,Number(range[0]),Number(range[1]),rarity,id);
    } catch (reason) { rangeError = (reason as Error).message; }
    return <details>
        <summary>성장 재료·골드 계산</summary>
        <p><a href={source} download>Outerpedia 기준 파일 (GV 1.11.802)</a>을 저장해 아래에 여세요. 파일 버전은 직접 확인해야 하며 파일·수량은 서버에 보내거나 저장하지 않습니다.</p>
        <label>성장 표 JSON<input type="file" accept=".json,application/json" onChange={async e => {
            const file = e.currentTarget.files?.[0];
            if (!file) return;
            const ticket = ++load.current;
            setError('');setTable(undefined);setFileName('');
            try {
                if (file.size > 512 * 1024) throw new Error();
                const parsed = growthTable.parse(JSON.parse(await file.text()));
                if (ticket === load.current) { setTable(parsed); setFileName(file.name); }
            } catch { if (ticket === load.current) setError('성장 표를 읽지 못했습니다. 파일 형식과 크기를 확인하세요.'); }
        }}/></label>
        {error && <p role="alert">{error}</p>}
        {table && <>
            <p>입력 파일: {fileName}</p>
            <div className="builder-fields">
                <label>성장 종류<select value={kind} onChange={e => {
                    const next = e.target.value as GrowthKind; setKind(next); setRange(starts[next].map(String)); setHeld({});
                }}>{Object.entries(labels).map(([value,label]) => <option key={value} value={value}>{label}</option>)}</select></label>
                <label>현재 단계<input type="number" min="0" max="120" value={range[0]} onChange={e => setRange([e.target.value,range[1]])}/></label>
                <label>목표 단계<input type="number" min="0" max="120" value={range[1]} onChange={e => setRange([range[0],e.target.value])}/></label>
                {(kind === 'limit' || kind === 'skill') && <label>{kind === 'skill' ? '스킬 비용 표 등급 (직접 지정)' : '기본 성급 (직접 지정)'}
                    <select value={rarity} onChange={e => setRarity(e.target.value as typeof rarity)}>
                        {[1,2,3].map(v => <option key={v} value={v}>{v}</option>)}
                    </select></label>}
                {kind === 'fusion' && <label>캐릭터 원본 정의 ID<input value={id} onChange={e => setHero(e.target.value)}/></label>}
            </div>
            {rangeError && <p role="status">{rangeError}</p>}
            {totals && <ul>{totals.map(({id,name,count}) => <li key={id}>
                {name} {count.toLocaleString()} 필요 · <label>{name} 보유량<input type="number" min="0" step="1" value={held[id] ?? ''}
                    onChange={e => setHeld({...held,[id]:e.target.value})}/></label>
                {' · 부족량 '}{remainingCost(count,held[id] ?? '')?.toLocaleString() ?? '미입력'}
            </li>)}</ul>}
            {kind === 'fusion' && <p>표의 융합 전 기본 별 조건: {table.fusion.find(r => r.baseId === id || r.fusionId === id)?.requiredStar ?? '미확인'}성. 실제 충족 여부와 다른 해금 조건은 확인하지 않습니다.</p>}
            <p>표에 있는 단계 비용만 합산합니다. 같은 레벨 안에서 쌓은 경험치, 성장 할인·추가 해금 비용, 애정도 보상 및 초월·일반 장비 성장은 계산하지 않습니다. 스탯과 전투력은 내 계정의 개인·편성 전투력 비교에서 확인하세요.</p>
        </>}
    </details>;
}
