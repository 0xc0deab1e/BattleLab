import { useState } from 'react';
import type { Catalog } from '../contracts/protocol';
import { Button } from '../shared/ui';
import { maxAssembledCardBytes, parseAssembledCard } from './assembledCard';
import type { Participant } from './draft';
import { buildPublicSpec, emptyPublicSpec, parsePublicSpec, type PublicSpec, type SpecCandidate } from './publicOpponentSpecModel';

type Preview = ReturnType<typeof buildPublicSpec>;
const profileNames = ['속도 중심', '공격 중심', '내구 중심'] as const;
function formatRange(rows: SpecCandidate[], axis: keyof SpecCandidate['values']) {
    const values = rows.map(row => row.values[axis]).filter(Number.isFinite);
    return values.length ? Math.min(...values) + '–' + Math.max(...values) : '미확인';
}
export function PublicOpponentSpec({ opponents, catalog, room, versionOf, add }: {
    opponents: Participant[]; catalog: Catalog; room: number; versionOf: (id: string) => string | undefined;
    add: (actor: Participant, candidates: SpecCandidate[]) => void;
}) {
    const [actorId, setActorId] = useState('');
    const actor = opponents.find(row => row.id === actorId) ?? opponents[0];
    const [saved, setSpec] = useState<PublicSpec>();
    const [report, setReport] = useState<{ actor: Participant; catalog: Catalog; spec: PublicSpec; preview: Preview }>();
    const [message, setMessage] = useState('');
    if (!actor) return null;
    const spec = saved?.definition === actor.definition ? saved : emptyPublicSpec(actor.definition);
    const preview = report?.actor === actor && report.catalog === catalog && report.spec === spec ? report.preview : undefined;
    function edit(patch: Partial<PublicSpec>) { setSpec({ ...spec, ...patch }); setReport(undefined); setMessage(''); }
    function project() {
        try {
            setReport({ actor, catalog, spec, preview: buildPublicSpec(actor, catalog, spec, versionOf(actor.definition)) });
            setMessage('');
        } catch (error) { setReport(undefined); setMessage((error as Error).message); }
    }
    const availableGear = [...new Set([...catalog.equipment.map(row => row.id), ...actor.equipment])].sort();
    return <details aria-label="공개 상대 스펙 후보" className="builder-tools">
        <summary>공개 정보로 상대 가설 만들기</summary>
        <p>한 번에 상대 한 자리의 스펙을 바꿉니다. 나머지 편성은 그대로 두며 가설의 실제 등장 확률은 정하지 않습니다.</p>
        <div className="builder-fields">
            <label>상대 자리<select aria-label="상대 자리" value={actor.id} onChange={event => {
                setActorId(event.target.value); setSpec(undefined); setReport(undefined); setMessage('');
            }}>{opponents.map(row => <option key={row.id} value={row.id}>{row.id} · {row.definition}</option>)}</select></label>
            <label>공개 정보 출처<select aria-label="공개 정보 출처" value={spec.source} onChange={event => edit({ source: event.target.value as PublicSpec['source'] })}>
                <option value="unconfirmed">미확인 / 가정</option><option value="game-screen">사용자가 확인한 게임 화면</option>
                <option value="published">공식 공개 자료</option>
            </select></label>
            <label>공개 유효 레벨<input inputMode="numeric" maxLength={10} value={spec.level} onChange={event => edit({ level: event.target.value })}/></label>
            <label>공개 성급<input inputMode="numeric" maxLength={10} value={spec.stars} onChange={event => edit({ stars: event.target.value })}/></label>
            <label>공개 장비 효과<select aria-label="공개 장비 효과" value={spec.equipment} onChange={event => edit({
                equipment: event.target.value, equipmentEnhancement: ''
            })}><option value="">미확인</option>{availableGear.map(id => <option key={id}>{id}</option>)}</select></label>
            {spec.equipment && <label>공개 장비 강화<input inputMode="numeric" maxLength={10}
                value={spec.equipmentEnhancement} onChange={event => edit({ equipmentEnhancement: event.target.value })}/></label>}
            <label>후보 생성 한도<input type="number" min="1" max="12" value={spec.budget}
                onChange={event => edit({ budget: Math.min(12, Math.max(1, Number(event.target.value))) })}/></label>
        </div>
        <p className="muted">확인한 조건만 입력하세요. 속도·공격·내구의 독립 최댓값을 한 후보에 합치지 않습니다.</p>
        <label>비교용 조립 카드 가져오기<input type="file" accept=".json,application/json" multiple
            onChange={async event => {
                const files = Array.from(event.currentTarget.files ?? []);
                event.currentTarget.value = '';
                try {
                    if (files.length > 12) throw new Error('조립 카드는 최대 12장입니다.');
                    const cards = await Promise.all(files.map(async file => {
                        if (file.size > maxAssembledCardBytes) throw new Error('조립 카드 크기를 확인하세요.');
                        return parseAssembledCard(await file.text());
                    }));
                    edit({ cards });
                } catch (error) { setMessage((error as Error).message); }
            }}/></label>
        {!!spec.cards.length && <p>조립 카드 {spec.cards.length}장 <Button type="button" size="compact" variant="outline"
            onClick={() => edit({ cards: [] })}>카드 비우기</Button></p>}
        <details><summary>가상 스탯 조합 직접 입력</summary>
            <p>조립 카드가 없거나 숨은 스탯을 실험할 때 사용합니다. 입력값은 스탯 대체이며 재조립이 아닙니다.</p>
            {spec.rows.map((row, index) => <fieldset key={index}><legend>{row.name}</legend>
                {([['speed', '속도'], ['attack', '공격력'], ['maxHp', '최대 HP']] as const).map(([key, label]) =>
                    <label key={key}>{label}<input inputMode="decimal" maxLength={18} value={row[key]} onChange={event =>
                        edit({ rows: spec.rows.map((item, i) => i === index ? { ...item, [key]: event.target.value } : item) })}/></label>)}
                <Button size="compact" type="button" variant="outline" onClick={() =>
                    edit({ rows: spec.rows.filter((_, i) => i !== index) })}>이 조합 삭제</Button>
            </fieldset>)}
            {profileNames.map(name => <Button key={name} size="compact" type="button" variant="outline" disabled={spec.rows.length >= 12}
                onClick={() => edit({ rows: [...spec.rows, { name, speed: '', attack: '', maxHp: '' }] })}>{name} 조합 추가</Button>)}
        </details>
        <Button type="button" size="compact" onClick={project} disabled={!spec.rows.length && !spec.cards.length}>공개 조건으로 후보 확인</Button>
        {preview && <section aria-label="공개 상대 후보 결과" aria-live="polite">
            <p>비교 후보 {preview.candidates.length} · 한도 밖 {preview.remaining} · 중복 {preview.duplicate} · 제외 {preview.rejected.length}</p>
            <p>선택된 후보의 범위 (게임 전체 상·하한 아님): 속도 {formatRange(preview.candidates, 'speed')} · 공격력 {formatRange(preview.candidates, 'attack')} · HP {formatRange(preview.candidates, 'maxHp')}</p>
            <ul>{preview.candidates.map((row, index) => <li key={index}>{row.name} · {row.type === 'assembled' ? '조립 프로필' : '가상 스탯'} ·
                속도 {row.values.speed} / 공격력 {row.values.attack} / HP {row.values.maxHp}
                {!!row.unknown.length && <small> · {row.unknown.join(' · ')}</small>}</li>)}</ul>
            {!!preview.rejected.length && <ul>{preview.rejected.map((reason, index) => <li key={index}>{reason}</li>)}</ul>}
            <Button type="button" size="compact" disabled={!preview.candidates.length || preview.candidates.length > room}
                onClick={() => add(actor, preview.candidates)}>선택된 후보를 평가 가설로 추가</Button>
            {preview.candidates.length > room && <p>평가에 남은 가설 자리 {room}개에 맞춰 후보 생성 한도를 줄이세요.</p>}
        </section>}
        <details><summary>공개 조건 저장·복원</summary>
            <Button type="button" size="compact" variant="outline" onClick={() => {
                const url = URL.createObjectURL(new Blob([JSON.stringify(spec, null, 2)], { type: 'application/json' }));
                const link = document.createElement('a'); link.href = url; link.download = 'public-opponent-spec.json'; link.click();
                setTimeout(() => URL.revokeObjectURL(url), 500);
            }}>공개 상대 조건 JSON 내보내기</Button>
            <label>공개 상대 조건 JSON 열기<input type="file" accept=".json,application/json" onChange={async event => {
                const file = event.currentTarget.files?.[0]; event.currentTarget.value = '';
                if (!file) return;
                try {
                    if (file.size > 400 * 1024) throw new Error('공개 상대 조건 파일이 너무 큽니다.');
                    const value = parsePublicSpec(await file.text());
                    if (value.definition !== actor.definition) throw new Error('먼저 같은 캐릭터의 상대 자리를 선택하세요.');
                    setSpec(value); setReport(undefined); setMessage('');
                } catch (error) { setMessage((error as Error).message); }
            }}/></label>
        </details>
        {message && <p role="alert">{message}</p>}
    </details>;
}
