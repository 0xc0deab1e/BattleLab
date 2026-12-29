import { useState, type FormEvent } from 'react';
import type { ImportRequest, OuterplaneImport } from '../contracts/protocol';
import type { SpecPreviewRequest, SpecPreviewResult } from '../contracts/specPreview';
import { Button } from '../shared/ui';
import { ownedParticipant, type Participant } from './draft';
import { assignedInventory } from './gearApply';
import type { BattleCandidate } from './GrowthBattle';
import { confirmedSpecialInvestments, type SpecialInvestment, type SkillInvestment } from './growthCost';
import type { GearSession } from './GearAnalysis';
import { GearGrowthSearch } from './GearGrowthSearch';

type Row = SpecPreviewResult['rows'][number];
export type ScopedSpec = { actorId: string; definition: string; session: GearSession; preview: SpecPreviewResult };
export const specStatuses = {
    SnapshotEquipped: '스냅샷의 현재 장착', SnapshotInventory: '보유 장비 구성 확인',
    CheckedGrowthProjection: '성장 선행 조건 확인 · 비용 미확인',
    ConformsToCheckedRules: '검사한 제약만 충족 · 도달 미확인',
    RejectedByCheckedRules: '확인된 제약 위반', Undetermined: '확인 자료 부족'
} satisfies Record<Row['status'], string>;
const kinds = {
    equipped: '현재 장착', reassignment: '선택 장비 재배정',
    ascension: '선택 장비 특이점 활성화', growth: '가상 캐릭터 성장',
    growth_reassignment: '가상 성장 + 미장착 일반 장비 교체', equipment_growth: '선택 장비 가상 성장'
};
const axes = [['speed', '속도'], ['attack', '공격력'], ['defense', '방어력'], ['max_hp', '최대 HP'], ['critical_damage', '치명 피해']] as const;
const skillFields = [['first', 'S1'], ['second', 'S2'], ['ultimate', 'S3']] as const;
const skillValues = (levels: Participant['levels']) => Object.entries(levels).sort(([a], [b]) => a.localeCompare(b));
const numberOrUnset = (raw: string) => raw === '' ? undefined : Number(raw);
const hasOnlyInvestmentGrowth = (request: SpecPreviewRequest) =>
    Object.entries(request).every(([key, value]) =>
        ['position', 'projectedSkills', 'projectedExclusiveEnhancement', 'projectedTalismanEnhancement'].includes(key)
        || value === undefined || (key === 'previewAscension' && value === false));

export function SpecEvidence({ actor, session, run, busy, onResult, replace, projectForBattle }: { actor: Participant; session?: GearSession;
    run: (request: ImportRequest) => Promise<OuterplaneImport | undefined>; busy: boolean;
    projectForBattle: (candidate: BattleCandidate | undefined) => void;
    onResult: (result: ScopedSpec | undefined) => void; replace: (before: Participant, after: Participant) => boolean }) {
    const [positionChoice, setPosition] = useState('');
    const [swap, setSwap] = useState('');
    const [ascend, setAscend] = useState(false);
    const [editGear, setEditGear] = useState(false);
    const [enhancement, setEnhancement] = useState('');
    const [breakthrough, setBreakthrough] = useState('');
    const [activate, setActivate] = useState(false);
    const [reforge, setReforge] = useState<Record<number, string>>({});
    const [level, setLevel] = useState('');
    const [rank, setRank] = useState('');
    const [fusionLevel, setFusionLevel] = useState('');
    const [exclusiveEnhancement, setExclusiveEnhancement] = useState('');
    const [talismanEnhancement, setTalismanEnhancement] = useState('');
    const [skillEdits, setSkillEdits] = useState<Partial<Record<typeof skillFields[number][0], string>>>({});
    const [report, setReport] = useState<ScopedSpec & { projectionSource: Participant; request: SpecPreviewRequest }>();
    const [message, setMessage] = useState('');
    const [pending, setPending] = useState(false);
    const [applied, setApplied] = useState<{ before: Participant; after: Participant }>();
    const owned = session?.result.characters.filter(row => row.contentId === actor.definition) ?? [];
    const position = owned.find(row => String(row.position) === positionChoice)?.position ?? owned[0]?.position;
    const items = session?.result.inventory?.items.filter(row => !!row.slot) ?? [];
    const differentVersion = actor.imported && session && (
        actor.imported.version.resource !== session.result.version.resource ||
        actor.imported.version.hash !== session.result.version.hash ||
        actor.imported.version.schema !== session.result.version.schema);
    const present = report?.session === session && report?.actorId === actor.id && report?.definition === actor.definition &&
        report?.preview.position === position ? report?.preview : undefined;
    const selectedItem = items.find(item => item.itemId === swap);
    const baseline = present?.rows.find(row => row.kind === 'equipped');
    const candidate = present?.rows.find(row => row.kind === 'reassignment');
    const sourceActor = owned.find(row => row.position === position);
    const accountId = session?.result.inventory?.characters.find(row => row.position === position)?.characterId;
    const occupied = new Set(['weapon', 'accessory', 'helmet', 'armor', 'gloves', 'boots']);
    const canGrow = !!accountId && selectedItem?.equippedTo === accountId && selectedItem.stars === 6 &&
        !!selectedItem.slot && occupied.has(selectedItem.slot);
    const reforgeRows = selectedItem?.subOptions?.flatMap((option, index) =>
        option.id > 0 && option.level !== null && option.baseLevel !== null && option.level < 5
            ? [{ row: index + 1, visible: option.level + 1, id: option.id }] : []) ?? [];
    const matchesSnapshot = (preview: SpecPreviewResult | undefined) => {
        const source = preview?.rows.find(row => row.kind === 'equipped');
        return Boolean(preview?.position === position && preview?.definitionId === sourceActor?.definitionId && actor.imported && sourceActor?.progress
        && actor.imported.progress.transcendence === sourceActor.progress.transcendence
        && actor.imported.progress.effectiveLevel === sourceActor.progress.effectiveLevel && source?.stats && Object.entries(source.stats).every(([key,value]) => actor.stats[key as keyof Participant['stats']] === value)
        && JSON.stringify(skillValues(actor.levels)) === JSON.stringify(skillValues(
            Object.fromEntries(Object.entries(sourceActor.levels).map(([id, value]) => [id, String(value)]))))
        && JSON.stringify(actor.equipment) === JSON.stringify(sourceActor.equipment)
        && JSON.stringify(actor.equipmentRanks ?? {}) === JSON.stringify(sourceActor.equipmentRanks ?? {})
        && JSON.stringify(actor.sharedEquipment ?? []) === JSON.stringify(sourceActor.sharedEquipment ?? [])
        && !differentVersion && !actor.assembledBaseline && !actor.equipmentBaseline && !actor.assembledSkillBaseline && accountId);
    };
    const sameSnapshot = matchesSnapshot(present);
    const canApply = sameSnapshot && Boolean(candidate?.stats && candidate.complete && candidate.status === 'SnapshotInventory'
        && selectedItem?.equippedTo === null && selectedItem.slot && occupied.has(selectedItem.slot) && !applied);
    function project(row: Row, preview = present, name?: string): BattleCandidate | undefined {
        if (!matchesSnapshot(preview) || !actor.imported || !preview || !row.complete || !row.stats ||
            !['growth', 'growth_reassignment', 'ascension', 'equipment_growth'].includes(row.kind)) return;
        if (row.kind === 'equipment_growth' && !row.growth?.battleReady) return;
        const imported = actor.imported;
        const isGrowth = row.kind === 'growth' || row.kind === 'growth_reassignment';
        const authored = row.characterGrowth;
        const equipment = isGrowth ? authored : row;
        if (isGrowth && (!authored?.battleReady || !authored.levels || Object.keys(authored.levels).length !== 3 ||
            !authored.equipment || !authored.equipmentRanks || !authored.sharedEquipment)) return;
        if (row.kind === 'growth_reassignment' && (!selectedItem?.slot || !occupied.has(selectedItem.slot) ||
            selectedItem.equippedTo !== null)) return;
        // Ascension evidence here supplies static stats only, not a new combat
        // effect for a special item. Restrict to the ordinary gear slot path.
        if (row.kind === 'ascension' && (!selectedItem?.slot || !occupied.has(selectedItem.slot)
            || selectedItem.equippedTo !== null && selectedItem.equippedTo !== accountId)) return;
        const progress = row.characterGrowth?.progress ?? imported.progress;
        const changed = Object.entries(row.characterGrowth?.levels ?? {}).filter(([id, value]) =>
            actor.levels[id] !== String(value));
        const levels = { ...actor.levels,
            ...Object.fromEntries(changed.map(([id, value]) => [id, String(value)])) };
        // A fixed initial HP is part of the experiment's initial condition.
        const hp = actor.stats.hp || undefined;
        if (hp && Number(hp) > Number(row.stats.max_hp)) return;
        const projected = { ...actor, levels,
            ...(equipment?.equipment && equipment.equipmentRanks && equipment.sharedEquipment ? {
                equipment: equipment.equipment, equipmentRanks: equipment.equipmentRanks,
                sharedEquipment: equipment.sharedEquipment
            } : {}),
            stats: { ...actor.stats, break_damage_bonus: undefined, team_talisman: undefined, exclusive_kill_ap: undefined, exclusive_hit_ap: undefined, armor_entry_ap: undefined,
                    armor_entry_immunity: undefined, lifesteal: undefined, counter_rate: undefined, armor_damage_reduction: undefined,
                    revenge_set_tier: undefined, patience_set_tier: undefined, swiftness_set_tier: undefined, fortification_charges: undefined, weakness_damage_bonus: undefined, augmentation_damage_bonus: undefined, ...row.stats, hp,
            growth: isGrowth ? String(progress.displayStars) : actor.stats.growth },
            imported: { ...imported, progress, gear: row.gear.map(g => ({ ...g, singularity: g.singularity ?? null })), complete: false } };
        // Only verified forward investment on the very same snapshot is priced.
        // Unsupported or mixed-with-unrelated growth remains an experiment.
        const skillInvestment: SkillInvestment[] = changed.map(([id, to]) => ({
            id, from: actor.levels[id] ? Number(actor.levels[id]) : undefined, to,
        }));
        const request = preview === present ? report?.request : undefined;
        const specialRequested = request?.projectedExclusiveEnhancement !== undefined || request?.projectedTalismanEnhancement !== undefined;
        const pricedBaseline = row.kind === 'growth' && !!request && report?.projectionSource === actor &&
            preview.effectiveDefinitionId === imported.effectiveDefinitionId &&
            progress.earnedLevel === imported.progress.earnedLevel && progress.effectiveLevel === imported.progress.effectiveLevel &&
            progress.maximumLevel === imported.progress.maximumLevel && progress.transcendence === imported.progress.transcendence &&
            progress.displayStars === imported.progress.displayStars && progress.plusSteps === imported.progress.plusSteps &&
            JSON.stringify(projected.sharedEquipment ?? []) === JSON.stringify(actor.sharedEquipment ?? []);
        const targets: { kind: SpecialInvestment['kind']; target: number }[] = [];
        if (request?.projectedExclusiveEnhancement !== undefined) targets.push({ kind: 'ee', target: request.projectedExclusiveEnhancement });
        if (request?.projectedTalismanEnhancement !== undefined) targets.push({ kind: 'talisman', target: request.projectedTalismanEnhancement });
        const requestedSkills = skillFields.flatMap(([slot], index) => {
            const to = request?.projectedSkills?.[slot];
            return to === undefined ? [] : [{ from: sourceActor?.skillLevels[index] ?? undefined, to }];
        });
        const stepKey = ({ from, to }: { from?: number; to: number }) => JSON.stringify([from, to]);
        const validSkills = requestedSkills.every(({ from, to }) => from !== undefined && Number.isInteger(from) && from >= 1 && to > from)
            && JSON.stringify(requestedSkills.map(stepKey).sort()) === JSON.stringify(skillInvestment.map(stepKey).sort());
        const specials = pricedBaseline && hasOnlyInvestmentGrowth(request) && validSkills && baseline?.complete
            ? confirmedSpecialInvestments(targets, items.filter(item => item.equippedTo === accountId), baseline.gear, row.gear,
                actor.equipmentRanks ?? {}, projected.equipmentRanks ?? {}, actor.sharedEquipment ?? [], actor.equipment, projected.equipment)
            : undefined;
        const priced = specials !== undefined && (skillInvestment.length > 0 || specials.length > 0);
        return { ...(priced && skillInvestment.length > 0 && { skillInvestment }),
            ...(priced && specials.length > 0 && { specialInvestments: specials }),
            ...(priced && { projectionBase: actor }),
            ...(specialRequested && !priced && { unpricedSpecial: true }), name: isGrowth
            ? 'Lv.' + progress.effectiveLevel + ' · ' + progress.displayStars + '성' + '+'.repeat(progress.plusSteps) + (changed.length ? ' · 스킬 강화 변경' : '') + (row.kind === 'growth_reassignment' ? ' + 장비 교체' : '')
            : row.kind === 'equipment_growth' ? (name ?? '장비 성장 후보') : '특이점 직후 스탯', actor: projected, evidence: 'projection' };
    }
    async function applyGear() {
        if (!canApply || !session || !candidate?.stats || !selectedItem?.slot || !accountId || pending || busy) return;
        setPending(true); setMessage('');
        try {
            const slot = selectedItem.slot;
            const oldItem = items.find(item => item.equippedTo === accountId && item.slot === slot);
            const assignment = { characterId: accountId, slot, itemId: selectedItem.itemId };
            const output = await run(assignedInventory(session.input, {
                assignment:[assignment], changes:[{ characterId:accountId, slot, before:oldItem?.itemId ?? null, after:selectedItem.itemId }]
            }));
            const row = output?.characters.find(r => r.position === position && r.contentId === actor.definition);
            if (!row?.stats || !row.complete || !output ||
                Object.entries(candidate.stats).some(([key, value]) => row.stats![key] !== value))
                throw new Error('다시 조립한 결과가 비교 후보와 일치하지 않습니다.');
            const assembled = ownedParticipant(row, output.version, actor.team, false);
            const hp = actor.stats.hp && actor.stats.hp !== actor.stats.max_hp
                ? String(Math.min(Number(actor.stats.hp), Number(assembled.stats.max_hp))) : undefined;
            const after = { ...actor, stats: { ...actor.stats, break_damage_bonus: undefined, team_talisman: undefined, exclusive_kill_ap: undefined, exclusive_hit_ap: undefined, armor_entry_ap: undefined,
                    armor_entry_immunity: undefined, lifesteal: undefined, counter_rate: undefined, armor_damage_reduction: undefined,
                    revenge_set_tier: undefined, patience_set_tier: undefined, swiftness_set_tier: undefined, fortification_charges: undefined, weakness_damage_bonus: undefined, augmentation_damage_bonus: undefined, ...assembled.stats, hp },
                equipment: assembled.equipment, equipmentRanks: assembled.equipmentRanks,
                sharedEquipment: assembled.sharedEquipment, imported: assembled.imported };
            if (!replace(actor, after)) throw new Error('재조립 중 편성이 바뀌었습니다. 다시 비교하세요.');
            clearReport();
            setApplied({ before:actor, after });
        } catch (error) { setMessage((error as Error).message); }
        finally { setPending(false); }
    }
    function resetGrowth() {
        setEditGear(false); setEnhancement(''); setBreakthrough(''); setActivate(false); setReforge({});
    }
    function clearReport() { setReport(undefined); onResult(undefined); projectForBattle(undefined); }
    async function inspect(event: FormEvent) {
        event.preventDefault();
        if (!session || !position || busy || pending || differentVersion) return;
        setPending(true);
        setMessage('');
        clearReport();
        try {
            const projectedSkills = Object.fromEntries(Object.entries(skillEdits)
                .filter(([, value]) => value !== '').map(([slot, value]) => [slot, Number(value)]));
            const request: ImportRequest & { specPreview: SpecPreviewRequest } = {
                ...session.input, includeInventory: false, specPreview: {
                position, swapItemId: selectedItem?.itemId, previewAscension: !!selectedItem && ascend,
                projectedEffectiveLevel: numberOrUnset(level), projectedRank: numberOrUnset(rank),
                projectedSkills: Object.keys(projectedSkills).length ? projectedSkills : undefined,
                projectedFusionLevel: numberOrUnset(fusionLevel),
                projectedExclusiveEnhancement: numberOrUnset(exclusiveEnhancement),
                projectedTalismanEnhancement: numberOrUnset(talismanEnhancement),
                equipmentGrowth: canGrow && editGear ? {
                    enhancement: numberOrUnset(enhancement), breakthrough: numberOrUnset(breakthrough), activate,
                    reforge: reforgeRows.flatMap(({row}) => Number(reforge[row]) > 0
                        ? [{row, increments: Number(reforge[row])}] : [])
                } : undefined
            } };
            const reply = await run(request);
            if (!reply?.specPreview) { setMessage('스펙 비교를 완료하지 못했습니다. 가져온 자료와 실행 상태를 확인하세요.'); return; }
            const scoped = { actorId: actor.id, definition: actor.definition, session, preview: reply.specPreview,
                projectionSource: actor, request: request.specPreview };
            setReport(scoped);
            onResult({ actorId: scoped.actorId, definition: scoped.definition, session, preview: scoped.preview });
        } catch { setMessage('가져온 계정과 선택한 성장 값을 확인하세요.'); }
        finally { setPending(false); }
    }
    return <details aria-label="유효 스펙 비교">
        <summary>유효 스펙 비교 (계정 기준)</summary>
        <p className="muted">현재 장착·보유 장비 한 부위·선택 성장만 비교합니다. 가상 편성 수치나 스탯별 최댓값은 획득 가능성을 증명하지 않습니다.</p>
        {!session?.result.inventory ? <p>내 계정에서 인벤토리를 포함해 가져오세요.</p> :
            differentVersion ? <p>이 편성과 계정 자료의 데이터 버전이 다릅니다. 같은 버전에서 다시 가져오세요.</p> :
            !owned.length ? <p>이 참가자와 일치하는 보유 캐릭터가 없습니다.</p> : <form onSubmit={event => void inspect(event)}>
                <fieldset disabled={busy || pending}>
                <div className="builder-fields">
                    <label>계정 캐릭터<select aria-label="스펙 비교 계정 캐릭터" value={position}
                        onChange={e => { setPosition(e.target.value); setSkillEdits({}); setFusionLevel(''); setExclusiveEnhancement(''); setTalismanEnhancement(''); resetGrowth(); clearReport(); }}>
                        {owned.map(row => <option key={row.position} value={row.position}>{row.name ?? actor.definition} · 계정 순서 {row.position}</option>)}
                    </select></label>
                    <label>교체할 보유 장비<select aria-label="스펙 비교 교체할 보유 장비" value={selectedItem?.itemId ?? ''} onChange={e => { setSwap(e.target.value); resetGrowth(); clearReport(); }}>
                        <option value="">변경 없음</option>
                        {items.map((row, i) => <option key={row.itemId} value={row.itemId}>
                            {sourceActor?.gear.find(gear => gear.definitionId === row.definitionId)?.name ?? row.slot}
                            {' · 정의 '}{row.definitionId} · +{row.enhancement ?? '?'} · 장비 {i + 1}
                            {!!accountId && row.equippedTo === accountId && ' · 현재 장착'}
                        </option>)}
                    </select></label>
                    <label>가상 유효 레벨<input aria-label="스펙 비교 가상 유효 레벨" type="number" min={1} max={120}
                        value={level} onChange={e => { setLevel(e.target.value); clearReport(); }}/></label>
                    <label>가상 내부 초월 단계<input aria-label="스펙 비교 가상 내부 초월 단계" type="number" min={0} max={100}
                        value={rank} onChange={e => { setRank(e.target.value); clearReport(); }}/></label>
                    {skillFields.map(([slot, label], index) => <label key={slot}>가상 {label} 강화
                        <select aria-label={'스펙 비교 가상 ' + label + ' 강화'} value={skillEdits[slot] ?? ''}
                            onChange={e => { setSkillEdits({ ...skillEdits, [slot]: e.target.value }); clearReport(); }}>
                            <option value="">유지 (Lv.{sourceActor?.skillLevels[index] ?? '?'})</option>
                            {[1,2,3,4,5].map(value => <option key={value} value={value}>Lv.{value}</option>)}
                        </select></label>)}
                    {sourceActor?.gear.some(g => g.slot === 'exclusive') &&
                        <label>현재 전용장비의 목표 강화<input aria-label="전용장비 성장 목표 강화" type="number" min={0} max={10}
                            value={exclusiveEnhancement} onChange={e => { setExclusiveEnhancement(e.target.value); clearReport(); }}/></label>}
                    {sourceActor?.gear.some(g => g.slot === 'talisman' || g.slot === 'ooparts') &&
                        <label>현재 탈리스만의 목표 강화<input aria-label="탈리스만 성장 목표 강화" type="number" min={0} max={10}
                            value={talismanEnhancement} onChange={e => { setTalismanEnhancement(e.target.value); clearReport(); }}/></label>}
                    {sourceActor?.fusionDefinitionId != null && <label>보유 융합형의 가상 융합 단계<input
                        aria-label="가상 코어 융합 단계" type="number" min={0} max={100} value={fusionLevel}
                        onChange={e => { setFusionLevel(e.target.value); clearReport(); }}/></label>}
                </div>
                <label className="model-check"><input type="checkbox" disabled={!selectedItem} checked={!!selectedItem && ascend}
                    onChange={e => { setAscend(e.target.checked); clearReport(); }}/> 선택 장비의 특이점 활성화 선행 조건과 직후 스탯 비교</label>
                {canGrow && <div>
                    <label className="model-check"><input type="checkbox" checked={editGear}
                        onChange={e => { setEditGear(e.target.checked); clearReport(); }}/> 선택 장비 성장 후보</label>
                    {editGear && <div className="builder-fields">
                        {(selectedItem.enhancement ?? 10) < 10 && <label>목표 강화 (+{selectedItem.enhancement} 기준)
                            <input aria-label="장비 성장 목표 강화" type="number" min={(selectedItem.enhancement ?? 0) + 1} max={10}
                                value={enhancement} onChange={e => { setEnhancement(e.target.value); clearReport(); }}/></label>}
                        {(selectedItem.breakthrough ?? 4) < 4 && <label>목표 돌파 ({selectedItem.breakthrough} 기준 · 전이 미확인)
                            <input aria-label="장비 성장 목표 돌파" type="number" min={(selectedItem.breakthrough ?? 0) + 1} max={4}
                                value={breakthrough} onChange={e => { setBreakthrough(e.target.value); clearReport(); }}/></label>}
                        {(selectedItem.enhancement ?? 15) <= 10 && <label className="model-check"><input type="checkbox" checked={activate}
                            onChange={e => { setActivate(e.target.checked); clearReport(); }}/> 후보에서 특이점 활성화 (최대 강화·재련 필요)</label>}
                        {!!reforgeRows.length && <details><summary>기존 부옵션의 재련 결과 지정</summary>
                            {reforgeRows.map(({row,id,visible}) => <label key={row}>{row}번 부옵션 (#{id}, Lv.{visible}) 증가량
                                <input aria-label={'장비 성장 부옵션 ' + row + ' 증가량'} type="number" min={0} max={6 - visible}
                                    value={reforge[row] ?? ''} onChange={e => { setReforge({ ...reforge, [row]: e.target.value }); clearReport(); }}/></label>)}
                            <p className="muted">줄 추가·변환은 제외합니다. 지정한 재련 결과의 확률이나 필요한 자원은 계산하지 않습니다.</p>
                        </details>}
                    </div>}
                </div>}
                <Button size="compact" type="submit" disabled={busy || pending}>계정과 가상 스펙 비교</Button>
                </fieldset>
            </form>}
        {session && !differentVersion && position && <GearGrowthSearch key={position}
            items={items.filter(item => accountId && item.equippedTo === accountId &&
                item.slot && occupied.has(item.slot))}
            busy={busy || pending}
            run={async growthCandidates => {
                const request: ImportRequest & { specPreview: SpecPreviewRequest } = {
                    ...session.input, includeInventory: false, specPreview: { position, growthCandidates }
                };
                return (await run(request))?.specPreview;
            }}
            canStage={(row, preview) => !!project(row, preview)}
            stage={(row, preview, name) => projectForBattle(project(row, preview, name))}
        />}
        {applied && actor === applied.after && <Button type="button" size="compact" disabled={busy || pending}
            onClick={() => { if (replace(applied.after, applied.before)) setApplied(undefined); }}>장비 적용 원복</Button>}
        {message && <p role="alert">{message}</p>}
        {present && <section aria-label="유효 스펙 비교 결과" aria-live="polite">
            <p>현재 조립과 입력 후보 비교 · {present.rows.length}개 구성</p>
            <p>조립 상한 {present.levelCaps.map(cap => '돌파 ' + cap.limitBreak + ': Lv.' + cap.maximumLevel).join(' · ') || '미확인'}</p>
            <p>조립 표의 내부 초월 단계 {present.ranks.map(value => value.internalRank).join(', ') || '미확인'}</p>
            {!!present.fusionStatRows?.length && <p>보유 융합형의 정적 스탯 표 단계: {present.fusionStatRows.join(', ')}</p>}
            <ul>{present.rows.map(row => <li key={row.kind}>
                <strong>{kinds[row.kind]} · {specStatuses[row.status]}</strong>
                {row.stats && <p>{row.complete ? '' : '부분 조립 · '}{axes.map(([key,label]) =>
                    label + ' ' + (baseline?.stats?.[key] ?? '–') + ' → ' + (row.stats?.[key] ?? '–')).join(' · ')}</p>}
                {row.characterGrowth?.levels && <p>스킬 강화 {Object.entries(row.characterGrowth.levels).map(([id, value], index) =>
                    'S' + (index + 1) + ' Lv.' + (sourceActor?.levels[id] ?? '?') + ' → ' + value).join(' · ')}</p>}
                {row.characterGrowth?.fusionLevel != null && <p>융합 단계 {row.characterGrowth.fusionLevel} · 해금 및 도달 경로 미확인</p>}
                {row.characterGrowth?.equipmentRanks && !!Object.keys(row.characterGrowth.equipmentRanks).length &&
                    <p>전투 장비 등급 {Object.entries(row.characterGrowth.equipmentRanks).map(([id, rank]) =>
                        id + ' · ' + (rank.stars ?? '?') + '성 +' + (rank.enhancement ?? '?') +
                        (rank.breakthrough === undefined ? '' : ' T' + rank.breakthrough)).join(' / ')}</p>}
                {row.characterGrowth && <p>{row.characterGrowth.battleReady
                    ? '현재 모델에서 전투 실행 가능 · 실제 게임 검증과 별개'
                    : '조립과 별개로 성장 후 전투 효과를 확인하지 못했습니다. 전투 비교에 사용하지 않습니다.'}</p>}
                {row.characterGrowth?.battleReady && actor.stats.hp && row.stats &&
                    Number(actor.stats.hp) > Number(row.stats.max_hp) &&
                    <p>설정한 초기 HP가 후보 최대 HP를 초과합니다. 초기 조건을 유지할 수 없어 전투 비교할 수 없습니다.</p>}
                <p>표시 전투력 추정: {baseline?.displayPower?.value.toLocaleString() ?? '미확인'} → {row.displayPower?.value.toLocaleString() ?? '미확인'}
                    {row.displayPower && (!baseline?.displayPower?.complete || !row.displayPower.complete) && ' · 부분 추정'}</p>
                {row.growth && row.diagnostics.includes('gear-growth-breakthrough-transition-not-established') &&
                    <p>돌파 도달 경로 미확인</p>}
                {row.growth && <p>{row.growth.activated ? '특이점 활성화 직후 · ' : ''}
                    {row.growth.reforge.map(edit => edit.row + '번 부옵션 +' + edit.increments).join(' · ')}
                    {!row.growth.battleReady && ' · 이 후보는 전투에 적용할 수 없습니다.'}</p>}
                {project(row) && <Button type="button" size="compact" variant="outline"
                    onClick={() => projectForBattle(project(row))}>전투 비교로 보내기</Button>}
                <details><summary>구성 증인과 진단</summary>
                    <ul>{row.gear.map((item, j) => <li key={j}>{item.slot ?? '미확인'} · {item.name ?? item.definitionId}
                        {' · '}강화 {item.enhancement ?? '미확인'} · 돌파 {item.breakthrough ?? '미확인'}</li>)}</ul>
                    {!!row.diagnostics.length && <p>{row.diagnostics.join(' · ')}</p>}
                </details>
            </li>)}</ul>
            <p className="muted">이 비교는 한 참가자만 기준으로 합니다. 팀 전체의 장비 중복·재배정은 장비 최적화에서 검증하세요. 가상 성장·특이점 및 다른 캐릭터가 쓰는 장비는 계정을 바꾸지 않습니다. 성장 비용은 내 계정 → 성장 재료·골드 계산에서 별도로 확인하세요.</p>
            {canApply && <Button type="button" size="compact" disabled={busy || pending} onClick={() => void applyGear()}>미장착 장비를 이 편성에 적용</Button>}
        </section>}
    </details>;
}
