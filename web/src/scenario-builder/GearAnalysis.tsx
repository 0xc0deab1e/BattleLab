import { DamageObjectiveEditor, DamageObjectiveSummary, emptyDamage, validDamage } from './DamageMetric';
import { useMemo, useState, type FormEvent } from 'react';
import { Button } from '../shared/ui';
import { AnalysisConditionSummary } from './GoalConditions';
import type { AnalysisLabels } from './analysisLabels';
import { exact } from '../simulator/model';
import type { Catalog, Document, GearOptimizationRequest as Request, GearOptimizationResult as Result, ImportRequest, OuterplaneImport } from '../contracts/protocol';
import { ownedParticipant, type Draft } from './draft';
import { activeAssembledOverrides, hasAssembledSkillOverrides } from './training';
import { assignedInventory, type GearCandidate } from './gearApply';
import { specStatuses } from './SpecEvidence';
import type { GearGoal } from './GoalAnalysis';

export type GearSession = { input: ImportRequest; result: OuterplaneImport };
type Item = NonNullable<OuterplaneImport['inventory']>['items'][number];
type Slot = Request['slots'][number];
type Report = { display: AnalysisLabels; response: Result; request: Request; session: GearSession; before: Draft };
type Props = { display: AnalysisLabels; openAccount?: () => void; session?: GearSession; goal?: GearGoal; documents?: Document[]; draft: Draft; units: Catalog['units']; busy: boolean;
    updateDraft: (draft: Draft) => void; run: (request: Request) => Promise<Result | undefined>;
    account: (request: ImportRequest) => Promise<OuterplaneImport | undefined>; runBattle: () => void;
    save: (file: string, source: string) => void };

const normalize = (slot?: string | null) => slot === 'ooparts' ? 'talisman' : slot ?? '';
const verbs = { success: '충족', failure: '불충족', undetermined: '미확정', constraint_excluded: '제약 제외' };
const amount = (value: GearCandidate['objective']) => value ? exact(value) : '미확정/순위 없음';
const parseIntRange = (value: string, lo: number, hi: number) => {
    if (!/^\d+$/.test(value) || +value < lo || +value > hi) throw new Error(`${lo}~${hi} 정수 범위를 확인하세요.`);
    return +value;
};
function percentage(value: string) {
    if (!/^\d+(\.\d{1,6})?$/.test(value) || +value <= 0 || +value > 100) throw new Error('성공 기준은 0 초과 100 이하입니다.');
    const [whole, decimals = ''] = value.split('.');
    return { numerator: BigInt(whole + decimals).toString(), denominator: (100n * 10n ** BigInt(decimals.length)).toString() };
}

export function GearAnalysis({ session, goal, display, documents, draft, units, busy, updateDraft, run, account, runBattle, save, openAccount }: Props) {
    const [mapping, map] = useState<Record<string, string>>({});
    const [slots, setSlots] = useState<Slot[]>([]);
    const [editor, setEditor] = useState(0);
    const [reassign, setReassign] = useState(false);
    const [fixed, setFixed] = useState<string[]>([]);
    const [presetLimit, setPresetLimit] = useState('8');
    const [preserveSet, setPreserveSet] = useState(true);
    const [filter, setFilter] = useState({ set: '', stars: '', rank: '', option: '', owner: '' });
    const [policy, setPolicy] = useState<'first_legal' | 'recorded' | 'priorities'>('first_legal');
    const [extraConstraints, setExtraConstraints] = useState<GearGoal['goals']>([]);
    const activeConstraints = [...(goal?.constraints ?? []), ...extraConstraints];
    const [mode, setMode] = useState<'seed' | 'exact'>('seed');
    const [objective, setObjective] = useState<Request['objective']['kind']>('speed');
    const damageActors = draft.participants.map(actor => ({ id: actor.id, team: actor.team,
        name: display.actor(actor.id), skills: units.find(unit => unit.id === actor.definition)?.skills ?? [] }));
    const [damage, setDamage] = useState(emptyDamage);
    const [objectiveActor, setObjectiveActor] = useState('');
    const [seedList, setSeeds] = useState('');
    const [minimum, setMinimum] = useState('100');
    const [limit, setLimit] = useState('32');
    const [nodes, setNodes] = useState('100');
    const [attempts, setAttempts] = useState('64');
    const [splits, setSplits] = useState('64');
    const [show, setShow] = useState(60);
    const [message, setMessage] = useState('');
    const [pending, setPending] = useState(false);
    const [result, setResult] = useState<Report>();
    const [index, pick] = useState<number>();
    const [applied, setApplied] = useState<{ before: Draft; after: Draft }>();
    const [exportRaw, setExportRaw] = useState(false);
    const inventory = session?.result.inventory;
    const optionStats = useMemo(() => {
        try {
            const file = session?.input.files.find(row => row.file === 'options.json');
            return file ? JSON.parse(file.source) as Record<string, {st?: string}> : {};
        } catch { return {}; }
    }, [session]);
    const optionLabel = (id: number) => typeof optionStats?.[id]?.st === 'string' ? optionStats[id].st + ' (#' + id + ')' : String(id);
    const items = inventory?.items ?? [];
    const characters = inventory?.characters ?? [];
    const byId = (id: string) => session?.result.characters.find(row => row.position === characters.find(row => row.characterId === id)?.position);
    const actors = draft.participants.flatMap(actor => {
        const id = mapping[actor.id];
        return id && byId(id)?.contentId === actor.definition ? [{ actorId: actor.id, characterId: id }] : [];
    });
    const overriddenActors = draft.participants.filter(actor => mapping[actor.id] && activeAssembledOverrides(actor).length);
    const experimentalEquipment = draft.participants.some(actor => mapping[actor.id] && actor.equipmentBaseline);
    const experimentalSkills = draft.participants.some(actor => mapping[actor.id] && hasAssembledSkillOverrides(actor));
    const ownerName = (id: string | null) => id ? byId(id)?.name ?? '보유 캐릭터' : '미장착';
    const itemLabel = (id: string | null) => {
        if (!id) return '빈 슬롯';
        const item = items.find(row => row.itemId === id);
        return item ? `장비 ${items.indexOf(item)+1} · 정의 ${item.definitionId}` : '장비 인스턴스';
    };
    const owner = (slot: Slot) => mapping[slot.actorId];
    const installed = (slot: Slot) => items.find(item => item.equippedTo === owner(slot) && normalize(item.slot) === slot.slot);
    const equippedInMovableSlot = (item: Item) => slots.some(slot => owner(slot) === item.equippedTo && slot.slot === normalize(item.slot));
    const eligible = (item: Item, slot: Slot) => !fixed.includes(item.itemId) && normalize(item.slot) === slot.slot &&
        (slot.slot !== 'exclusive' || byId(owner(slot))?.effectiveDefinitionId === item.definitionId ||
            (byId(owner(slot))?.contentId === 'core-fusion-lisha' && item.definitionId === 2000005)) &&
        (!item.equippedTo || item.equippedTo === owner(slot) || (reassign && equippedInMovableSlot(item)));
    const target = slots[editor];
    const inFilter = (item: Item) => (!filter.set || item.set === filter.set) &&
        (!filter.stars || String(item.stars) === filter.stars) && (!filter.rank || String(item.enhancement) === filter.rank) &&
        (!filter.option || item.mainOptions?.some(id => optionLabel(id).toLowerCase().includes(filter.option.trim().toLowerCase()))) &&
        (!filter.owner || (filter.owner === 'unequipped' ? !item.equippedTo : item.equippedTo === filter.owner));
    const filtered = target ? items.filter(item => eligible(item, target) && inFilter(item)) : [];
    const currentGear = target && installed(target);
    const targetItems = target ? items.filter(item => normalize(item.slot) === target.slot) : [];
    const eligibleItems = target ? targetItems.filter(item => eligible(item, target)) : [];
    const setAllowed = (item: Item) => !preserveSet || !currentGear?.set || item.set === currentGear.set;
    const matched = filtered.filter(item => item !== currentGear && setAllowed(item)).sort((a, b) =>
        Number(!!a.equippedTo) - Number(!!b.equippedTo) || (b.stars ?? 0) - (a.stars ?? 0) ||
        (b.enhancement ?? 0) - (a.enhancement ?? 0));
    const presetBaseline = currentGear ? [currentGear.itemId] : [null];
    const fixedTarget = !!currentGear && fixed.includes(currentGear.itemId);
    const permittedLimit = /^([1-9]|[1-2][0-9]|3[0-2])$/.test(presetLimit) ? Number(presetLimit) : 0;
    const othersProduct = slots.reduce((count, slot, i) => count * (i === editor ? 1 : Math.max(slot.candidates.length, 1)), 1);
    const previewLimit = Math.min(permittedLimit, Math.floor(4096 / othersProduct));
    const preset = target && !fixedTarget && previewLimit > 0
        ? [...presetBaseline, ...matched.slice(0, previewLimit - 1).map(item => item.itemId)] : [];
    const product = slots.length ? slots.reduce((count, slot) => count * BigInt(slot.candidates.length), 1n) : 0n;
    const chosen = result && index !== undefined ? result.response.candidates[index] : undefined;
    const stale = !!result && (result.session !== session || JSON.stringify(result.before) !== JSON.stringify(draft) ||
        JSON.stringify(result.request.actors) !== JSON.stringify(actors) ||
        JSON.stringify(result.request.slots) !== JSON.stringify(slots) ||
        JSON.stringify(result.request.documents) !== JSON.stringify(documents) ||
        JSON.stringify(result.request.goals) !== JSON.stringify(goal?.goals) ||
        JSON.stringify(result.request.constraints) !== JSON.stringify(activeConstraints) ||
        JSON.stringify(result.request.horizon) !== JSON.stringify(goal?.horizon) ||
        (result.request.objective.kind === 'damage' || objective === 'damage') &&
        JSON.stringify(result.request.objective) !== JSON.stringify(objective === 'damage' ? damage : undefined));
    const canUndo = applied && JSON.stringify(applied.after) === JSON.stringify(draft);
    const disabled = busy || pending;

    function openSlot(actorId = actors[0]?.actorId, slot = 'weapon') {
        if (!actorId) return;
        const next = { actorId, slot, candidates: [] } as Slot;
        const first = installed(next);
        return { ...next, candidates: first ? [first.itemId] : [null] };
    }
    function slotPatch(i: number, actorId: string, slot: string) {
        const next = openSlot(actorId, slot);
        if (next) setSlots(slots.map((row, index) => i === index ? next : row));
    }
    function toggle(candidate: string | null, enabled: boolean) {
        setSlots(slots.map((row, index) => index === editor ? {
            ...row, candidates: enabled ? [...new Set([...row.candidates, candidate])] : row.candidates.filter(value => value !== candidate)
        } : row));
    }

    async function submit(event: FormEvent) {
        event.preventDefault();
        if (!goal || !documents || !session || disabled || overriddenActors.length || experimentalEquipment) return;
        setMessage(''); setResult(undefined); pick(undefined); setExportRaw(false);
        try {
            if (!actors.length || new Set(actors.map(row => row.characterId)).size !== actors.length)
                throw new Error('중복되지 않는 보유 캐릭터를 참가자에 연결하세요.');
            const keys = slots.map(row => JSON.stringify([row.actorId, row.slot]));
            if (!slots.length || new Set(keys).size !== slots.length) throw new Error('서로 다른 교체 슬롯을 하나 이상 추가하세요.');
            for (const row of slots) {
                if (!actors.some(actor => actor.actorId === row.actorId)) throw new Error('교체 참가자 연결을 확인하세요.');
                if (fixed.some(id => id === installed(row)?.itemId)) throw new Error('고정 장비가 있는 슬롯을 교체 목록에서 제거하세요.');
                if (!row.candidates.length || row.candidates.length > 32) throw new Error('슬롯당 후보는 1~32개입니다.');
                if (row.candidates.some(id => id !== null && !items.some(item => item.itemId === id && eligible(item, row))))
                    throw new Error('재배정·고정 정책과 맞지 않는 후보가 있습니다. 해당 후보의 선택을 해제하세요.');
            }
            if (slots.reduce((count, row) => count * row.candidates.length, 1) > 4096) throw new Error('후보 곱을 4096 이하로 줄이세요.');
            const { files, version, overrides } = session.input;
            const actorId = objectiveActor || actors[0].actorId;
            if (objective === 'damage' && !validDamage(damage.metric, damageActors, draft.teams)) throw new Error('피해 목적함수의 출처·대상과 구간을 확인하세요.');
            if ((objective === 'attack' || objective === 'speed') && !actors.some(actor => actor.actorId === actorId)) throw new Error('목적함수 참가자를 확인하세요.');
            const actionPolicy = policy === 'priorities' ? { kind: policy, actors:
                [...new Set(draft.actions.map(row => row.actor))].map(actorId => ({ actorId,
                    choices: draft.actions.filter(row => row.actor === actorId).map(row => ({ skillId: row.skill,
                        burstLevel: +row.burst, targets: row.targets.trim().split(/\s+/).filter(Boolean) })) })) } : { kind: policy };
            if (actionPolicy.kind === 'priorities' && (!actionPolicy.actors?.length || actionPolicy.actors.some(row => row.choices.length > 16)))
                throw new Error('우선순위로 활용할 빌더 행동 계획이 필요합니다. 참가자별 최대 16개입니다.');
            if (activeConstraints.length > 16) throw new Error('장비 제약은 최대 16개입니다.');
            const common = { ...goal, constraints: activeConstraints, op: 'optimize_gear' as const, documents, actors, slots,
                inventory: { files, version, overrides }, minSuccess: percentage(minimum), policy: actionPolicy as Request['policy'],
                objective: objective === 'damage' ? damage : objective === 'attack' || objective === 'speed' ? { kind: objective, actorId } : { kind: objective } };
            const budget = { maxCombinations: parseIntRange(limit, 1, 128), maxNodes: parseIntRange(nodes, 1, 5000) };
            const seeds = (mode === 'seed' ? seedList || draft.seed : '0').trim().split(/[\s,]+/).map(seed => {
                if (!/^\d+$/.test(seed) || BigInt(seed) > 18446744073709551615n) throw new Error('Seed는 64비트 부호 없는 정수입니다.');
                return BigInt(seed).toString();
            });
            if (mode === 'seed' && (seeds.length > 64 || new Set(seeds).size !== seeds.length)) throw new Error('서로 다른 Seed 1~64개를 입력하세요.');
            const request = (mode === 'seed' ? { ...common, mode, seeds, budget } : { ...common, mode,
                budget: { ...budget, maxAttempts: parseIntRange(attempts, 1, 5000), maxSplits: parseIntRange(splits, 0, 1000) } }) as Request;
            setPending(true);
            const response = await run(request);
            if (!response) throw new Error('최적화 요청을 실행하지 못했습니다. Runtime 오류를 확인하세요.');
            setResult({ response, request, before: draft, session, display });
            pick(response.bestIndex ?? (response.candidates.length ? 0 : undefined));
        } catch (error) { setMessage((error as Error).message); }
        finally { setPending(false); }
    }

    async function apply() {
        if (!result || !chosen || stale || applied || disabled) return;
        setMessage(''); setPending(true);
        try {
            const output = await account(assignedInventory(result.session.input, chosen));
            if (!output) throw new Error('추천 장비의 스탯을 다시 조립하지 못했습니다.');
            const participants = draft.participants.map(actor => {
                const id = result.request.actors.find(row => row.actorId === actor.id)?.characterId;
                if (!id) return actor;
                const row = output.characters.find(row => row.position === characters.find(x => x.characterId === id)?.position);
                const captured = chosen.stats[actor.id];
                if (!row?.stats || !captured || Object.entries(captured).some(([key, value]) => row.stats![key] !== value))
                    throw new Error(`${actor.id}의 적용 후 스탯이 최적화 결과와 다릅니다.`);
                const assembled = ownedParticipant(row, output.version, actor.team, true);
                const beforeMax = Number(actor.stats.max_hp || units.find(unit => unit.id === actor.definition)?.defaults?.maxHp);
                const afterMax = Number(assembled.stats.max_hp);
                const hp = actor.stats.hp && Number(actor.stats.hp) !== beforeMax ? String(Math.min(Number(actor.stats.hp), afterMax)) : undefined;
                return { ...actor, assembledBaseline: undefined, equipmentBaseline: undefined, stats: { ...actor.stats, break_damage_bonus: undefined, team_talisman: undefined, armor_entry_ap: undefined,
                    armor_entry_immunity: undefined, lifesteal: undefined, armor_damage_reduction: undefined,
                    revenge_set_tier: undefined, patience_set_tier: undefined, swiftness_set_tier: undefined, fortification_charges: undefined, weakness_damage_bonus: undefined, augmentation_damage_bonus: undefined, ...assembled.stats, hp }, equipment: assembled.equipment,
                    equipmentRanks: assembled.equipmentRanks, sharedEquipment: assembled.sharedEquipment, imported: assembled.imported };
            });
            const after = { ...draft, participants };
            setApplied({ before: draft, after }); updateDraft(after);
        } catch (error) { setMessage((error as Error).message); }
        finally { setPending(false); }
    }

    function exportResult(raw: boolean) {
        if (!result) return;
        const { inventory: _raw, ...lean } = result.request;
        const actorAliases = new Map(result.request.actors.map((row, index) => [row.characterId, String(index + 1)]));
        const itemAliases = new Map<string, string>();
        const redact = (value: unknown, key = ''): unknown => {
            if (key === 'characterId' && typeof value === 'string') return actorAliases.get(value);
            if (['itemId', 'before', 'after', 'candidates'].includes(key) && typeof value === 'string') {
                if (!itemAliases.has(value)) itemAliases.set(value, String(itemAliases.size + 1));
                return itemAliases.get(value);
            }
            if (key === 'errors') return [];
            if (key === 'message' || key === 'error') return value ? '비공개 실행 진단' : value;
            if (Array.isArray(value)) return value.map(row => redact(row, key));
            if (value && typeof value === 'object') return Object.fromEntries(Object.entries(value).map(([k, row]) => [k, redact(row, k)]));
            return value;
        };
        save(raw ? 'gear-analysis-with-account.json' : 'gear-analysis.json', JSON.stringify({
            format: 'battlelab-gear-optimization', version: 1, redacted: !raw,
            request: raw ? result.request : redact(lean), result: raw ? result.response : redact(result.response)
        }, null, 2));
    }

    const slotNames = [...new Set(['weapon', ...items.map(item => normalize(item.slot)).filter(Boolean)])];
    const sets = [...new Set(items.map(item => item.set).filter((set): set is string => !!set))];
    return <details className="mt-4"><summary>장비 배정 최적화</summary>
        <section aria-label="장비 배정 최적화">
            <p>기존 분석 목표와 제약을 재사용합니다. 계정 기준 장착과 비교하며, 적용하면 수동으로 수정한 조립 스탯도 다시 조립합니다. 선택한 후보만 조립·평가하며, 필터로 제외한 전체 장비의 최적성은 보장하지 않습니다.</p>
            <p>장비 추천은 이 편성에서만 적용됩니다. 게임이나 원본 계정 파일은 바뀌지 않습니다.</p>
            {!inventory && <div className="builder-tools"><p>장비 인벤토리가 없습니다. 가져올 때 장비 인벤토리도 선택하세요.</p>
                {openAccount && <Button size="compact" variant="outline" onClick={openAccount}>장비 가져오기</Button>}</div>}
            <form onSubmit={submit}>
                <fieldset disabled={disabled || !inventory}>
                    <legend>최적화 참가자</legend>
                    {draft.participants.map(actor => <label key={actor.id}>{actor.id} 보유 캐릭터<select value={mapping[actor.id] ?? ''} aria-label={actor.id + ' 보유 캐릭터'}
                        onChange={event => { map({ ...mapping, [actor.id]: event.target.value }); setSlots(slots.filter(row => row.actorId !== actor.id)); }}>
                        <option value="">최적화하지 않음</option>
                        {characters.filter(row => byId(row.characterId)?.contentId === actor.definition).map(row =>
                            <option key={row.characterId} value={row.characterId}>{ownerName(row.characterId)} · 보유 {row.position}번</option>)}
                    </select></label>)}
                    <label><input type="checkbox" checked={reassign} onChange={event => setReassign(event.target.checked)}/>다른 캐릭터의 장착 장비 재배정 허용</label>
                    <p className="muted">재배정하려면 원래 소유자의 슬롯도 교체 대상으로 추가해야 합니다. 추가하지 않은 슬롯은 고정됩니다. 편성에 연결하지 않은 보유 캐릭터의 장착 장비는 이동할 수 없습니다.</p>
                    <label>고정할 장비<select multiple aria-label="고정할 장비" value={fixed}
                        onChange={event => setFixed(Array.from(event.target.selectedOptions, option => option.value))}>
                        {items.filter(item => item.equippedTo && actors.some(actor => actor.characterId === item.equippedTo)).map(item =>
                            <option key={item.itemId} value={item.itemId}>{ownerName(item.equippedTo)} · {item.slot} · {itemLabel(item.itemId)}</option>)}
                    </select></label>
                    {slots.map((row, i) => <div className="builder-tools" key={i}>
                        <label>슬롯 {i+1} 참가자<select aria-label={`슬롯 ${i+1} 참가자`} value={row.actorId} onChange={event => slotPatch(i, event.target.value, row.slot)}>
                            {actors.map(actor => <option key={actor.actorId}>{actor.actorId}</option>)}</select></label>
                        <label>슬롯 {i+1} 종류<select aria-label={`슬롯 ${i+1} 종류`} value={row.slot} onChange={event => slotPatch(i, row.actorId, event.target.value)}>
                            {slotNames.map(slot => <option key={slot}>{slot}</option>)}</select></label>
                        <Button type="button" size="compact" variant="outline" onClick={() => { setEditor(i); setShow(60); }}>슬롯 {i+1} 후보 {row.candidates.length}개</Button>
                        <Button type="button" size="compact" variant="ghost" onClick={() => { setSlots(slots.filter((_, j) => i !== j)); setEditor(0); }}>슬롯 {i+1} 제거</Button>
                    </div>)}
                    <Button type="button" size="compact" variant="outline" disabled={!actors.length || slots.length >= 12}
                        onClick={() => { const next = openSlot(); if (next) { setEditor(slots.length); setSlots([...slots, next]); setShow(60); } }}>교체 슬롯 추가</Button>
                    {target && <div>
                        <h4>슬롯 {editor + 1} 후보 선택 · 현재 {itemLabel(installed(target)?.itemId ?? null)}</h4>
                        <div className="builder-tools">
                            <label>세트<select value={filter.set} onChange={event => setFilter({ ...filter, set: event.target.value })}>
                                <option value="">전체</option>{sets.map(set => <option key={set}>{set}</option>)}</select></label>
                            <label>성급<input type="number" min={1} value={filter.stars} onChange={event => setFilter({ ...filter, stars: event.target.value })}/></label>
                            <label>강화<input type="number" min={0} value={filter.rank} onChange={event => setFilter({ ...filter, rank: event.target.value })}/></label>
                            <label>주옵션 스탯·ID<input type="search" value={filter.option} onChange={event => setFilter({ ...filter, option: event.target.value })}/></label>
                            <label>현재 장착자<select aria-label="현재 장착자" value={filter.owner} onChange={event => setFilter({ ...filter, owner: event.target.value })}>
                                <option value="">전체</option><option value="unequipped">미장착</option>
                                {characters.map(row => <option key={row.characterId} value={row.characterId}>{ownerName(row.characterId)} · {row.position}번</option>)}</select></label>
                        </div>
                        <details>
                            <summary>장비 후보 자동 제안</summary>
                            <p>현재 장착 또는 빈 슬롯을 포함합니다. 필터를 통과한 미장착 장비부터, 같은 우선순위에서는 성급·강화 높은 순으로 제안합니다. 실제 스탯은 평가 전에는 알 수 없습니다.</p>
                            <label>장비 제안 상한<input type="number" min={1} max={32} value={presetLimit} onChange={event => setPresetLimit(event.target.value)}/></label>
                            <label><input type="checkbox" checked={preserveSet} onChange={event => setPreserveSet(event.target.checked)}/>현재 장착 장비의 세트 종류 유지</label>
                            <p>같은 슬롯 {targetItems.length}개 · 고정/소유/전용 조건 제외 {targetItems.length - eligibleItems.length}개 · 세트·필터 제외 {eligibleItems.filter(item => item !== currentGear).length - matched.length}개 · 상한 밖 {Math.max(0, matched.length - Math.max(0, previewLimit - 1))}개</p>
                            {fixedTarget ? <p>현재 장비가 고정되어 있습니다. 이 슬롯을 제거하거나 장비 고정을 해제하세요.</p> : null}
                            {!permittedLimit ? <p>제안 상한은 1~32개입니다.</p> : null}
                            {permittedLimit > 0 && !previewLimit ? <p>다른 슬롯의 후보를 줄여야 이 슬롯을 포함해 4096개 이하가 됩니다.</p> : null}
                            {!!preset.length && <ul aria-label="장비 제안 미리보기">{preset.map(id => <li key={id ?? 'empty'}>{itemLabel(id)}</li>)}</ul>}
                            <Button type="button" variant="outline" size="compact" disabled={!preset.length}
                                onClick={() => setSlots(rows => rows.map((row, i) => i === editor ? { ...row, candidates: preset } : row))}>
                                이 슬롯의 선택을 제안으로 교체
                            </Button>
                            <p className="muted">적용 뒤에도 자유롭게 선택·해제할 수 있습니다. 같은 세트 종류는 세트 효과를 보장하지 않습니다. 최적성은 실제 선택한 후보와 평가 설정에만 해당합니다.</p>
                        </details>
                        <p className="muted">필터로 숨겨진 선택은 유지됩니다. 실제 탐색 후보는 아래 선택 목록으로 확인하세요. 정적 테이블에 표시명이 없는 주옵션은 원본 ID로 표시합니다.</p>
                        <ul>{target.candidates.map(id => <li key={id ?? 'empty'}>{itemLabel(id)}{' '}
                            <Button type="button" size="compact" variant="ghost" onClick={() => toggle(id, false)}>선택 해제</Button></li>)}</ul>
                        <label><input type="checkbox" checked={target.candidates.includes(null)} onChange={event => toggle(null, event.target.checked)}/>빈 슬롯 후보</label>
                        <div>{filtered.slice(0, show).map(item => <label key={item.itemId} className="model-check"><input type="checkbox"
                            aria-label={itemLabel(item.itemId)} checked={target.candidates.includes(item.itemId)}
                            onChange={event => toggle(item.itemId, event.target.checked)}/>{itemLabel(item.itemId)} · {ownerName(item.equippedTo)}
                            {' · '}{item.set ?? '세트 없음'} · {item.stars ?? '–'}성 +{item.enhancement ?? '–'} · 주옵션 {item.mainOptions?.map(optionLabel).join(', ') || '–'}</label>)}</div>
                        {filtered.length > show && <Button type="button" size="compact" variant="ghost" onClick={() => setShow(show+60)}>후보 더 보기</Button>}
                    </div>}
                </fieldset>
                <fieldset disabled={disabled || !inventory}>
                    <legend>분석 설정</legend>
                    <p>후보 곱 {product.toString()}/4096 · 평가 예산 {limit}/128 (합법 배정 수와 미탐색 수는 실행 후 표시)</p>
                    {product > 4096n && <p role="status">후보 선택을 해제하거나 슬롯별 제안 상한을 줄이세요.</p>}
                    <Button type="button" size="compact" variant="outline" disabled={!goal || activeConstraints.length >= 16}
                        onClick={() => goal && setExtraConstraints([...extraConstraints, ...goal.goals.map((row, i) => ({
                            ...row, name: `장비 제약 ${extraConstraints.length+i+1} · ${row.name}`
                        }))])}>현재 목표를 장비 제약으로 복사</Button>
                    <ul>{extraConstraints.map((row, i) => <li key={i}>{row.name}{' '}
                        <Button type="button" size="compact" variant="ghost"
                            onClick={() => setExtraConstraints(extraConstraints.filter((_, index) => index !== i))}>장비 제약 {i+1} 제거</Button></li>)}</ul>
                    <label>장비 목적함수<select aria-label="장비 목적함수" value={objective} onChange={event => setObjective(event.target.value as typeof objective)}>
                        <option value="speed">속도 최대화</option><option value="attack">공격력 최대화</option><option value="success_probability">성공 확률 하한 최대화</option>
                        <option value="min_changes">목표 충족 장비 교체 슬롯 최소화</option>
                        <option value="damage">누적 정산 피해</option></select></label>
                    {objective === 'damage' && <DamageObjectiveEditor value={damage} change={setDamage} actors={damageActors} teams={draft.teams} labels={display}/>}
                    {(objective === 'attack' || objective === 'speed') && <label>목적함수 참가자<select value={objectiveActor || actors[0]?.actorId || ''}
                        onChange={event => setObjectiveActor(event.target.value)}>{actors.map(actor => <option key={actor.actorId}>{actor.actorId}</option>)}</select></label>}
                    <label>장비 분석 방식<select aria-label="장비 분석 방식" value={mode} onChange={event => setMode(event.target.value as typeof mode)}>
                        <option value="seed">Seed 표본</option><option value="exact">정확 확률</option></select></label>
                    <label>장비 행동 정책<select aria-label="장비 행동 정책" value={policy} onChange={event => setPolicy(event.target.value as typeof policy)}>
                        <option value="first_legal">첫 합법 선택</option><option value="recorded">빌더 행동 계획</option><option value="priorities">빌더 계획을 참가자별 우선순위로 사용</option>
                    </select></label>
                    <label>장비 성공 기준 (%)<input value={minimum} onChange={event => setMinimum(event.target.value)}/></label>
                    <label>배정 평가 한도<input value={limit} onChange={event => setLimit(event.target.value)}/></label>
                    <label>장비 노드 한도<input value={nodes} onChange={event => setNodes(event.target.value)}/></label>
                    {mode === 'seed' ? <label>장비 Seed 목록<input value={seedList} placeholder={draft.seed} onChange={event => setSeeds(event.target.value)}/></label> :
                        <><label>정확 시도 한도<input value={attempts} onChange={event => setAttempts(event.target.value)}/></label>
                        <label>확률 분기 한도<input value={splits} onChange={event => setSplits(event.target.value)}/></label></>}
                    {overriddenActors.length > 0 && <p className="notice" role="status">연결된 참가자에 가상 스탯이 있습니다. 장비 탐색은 조립값을 다시 계산하므로, 편성에서 가상값을 원복하거나 해당 참가자의 보유 캐릭터 연결을 해제하세요.</p>}
                    {experimentalEquipment && <p className="notice" role="status">연결된 참가자에 실험용 장비 효과가 설정되어 있습니다. 실제 장비를 다시 조립하려면 장비 조건을 원복하거나 보유 캐릭터 연결을 해제하세요.</p>}
                    {experimentalSkills && <p className="muted">실험용 스킬 강화는 전투 효과에만 사용합니다. 장비 재조립은 계정 원본의 강화 정보를 사용하며, 실험 강화에 따른 상시 스탯을 다시 계산하지 않습니다.</p>}
                    <Button type="submit" disabled={!goal || !documents || !slots.length || overriddenActors.length > 0 || experimentalEquipment}>장비 배정 탐색</Button>
                </fieldset>
            </form>
            {message && <p role="alert">{message}</p>}
            {result && <>
                <AnalysisConditionSummary goals={result.request.goals} constraints={result.request.constraints} labels={result.display}/>
                <p>합법 배정 {result.response.legalAssignments} · 평가 {result.response.candidates.length} · 미탐색 {result.response.untested.length}
                    {' · '}중복 배정 제외 {result.response.duplicateAssignmentsExcluded}</p>
                <DamageObjectiveSummary objective={result.request.objective} labels={result.display}/>
                {result.request.objective.kind === 'min_changes' && <p>점수는 현재 장착 배정에서 장비가 달라지는 슬롯 수입니다. 장비를 옮기면 출발 슬롯과 도착 슬롯의 변경을 각각 셉니다.</p>}
                <p>{result.response.isProvenOptimal ? '선택한 후보 범위에서 최적성 증명' : '최적성 미증명'} · {result.response.bestIndex === null ?
                    '목표 충족 추천 없음' : `추천 배정 ${result.response.bestIndex+1}`}</p>
                <details><summary>계정의 현재 장착 배정 · {verbs[result.response.baseline.verdict]}</summary>
                    <Candidate candidate={result.response.baseline} baseline={result.response.baseline} itemLabel={itemLabel} ownerName={ownerName}/></details>
                <label>평가 배정<select aria-label="평가 배정" value={index ?? ''} onChange={event => pick(+event.target.value)}>
                    {result.response.candidates.map((row, i) => <option key={i} value={i}>
                        배정 {i+1} · {verbs[row.verdict]} · 목적함수 {amount(row.objective)}</option>)}</select></label>
                {chosen && <Candidate candidate={chosen} baseline={result.response.baseline} itemLabel={itemLabel} ownerName={ownerName}/>}
                <Button size="compact" disabled={disabled || stale || !!applied || !chosen || !Object.keys(chosen.stats).length}
                    onClick={() => void apply()}>선택한 장비 배정 적용</Button>
                {stale && !applied && <p>편성, 목표 또는 후보가 바뀌었습니다. 적용하려면 다시 탐색하세요.</p>}
                <Button size="compact" variant="outline" disabled={disabled || !canUndo} onClick={runBattle}>적용 편성으로 전투 실행</Button>
                <Button size="compact" variant="outline" disabled={disabled || !canUndo} onClick={() => {
                    if (applied) { updateDraft(applied.before); setApplied(undefined); }
                }}>원래 장비 편성으로 복귀</Button>
                <p className="muted">적용 결과와 원래 편성을 각각 실행하여 시뮬레이터의 전투 실행 비교 A/B에 담으세요. 빌더 전투 실행은 빌더 Seed와 계획을 사용합니다.</p>
                <Button size="compact" variant="outline" onClick={() => exportResult(false)}>장비 결과 JSON 내보내기</Button>
                <label className="model-check"><input type="checkbox" checked={exportRaw} onChange={event => setExportRaw(event.target.checked)}/>
                    계정 원본·전체 인벤토리·실제 인스턴스 ID가 포함된 재현 파일의 민감성을 확인했습니다.</label>
                <Button size="compact" variant="outline" disabled={!exportRaw} onClick={() => exportResult(true)}>계정 원본 포함 재현 JSON 내보내기</Button>
            </>}
        </section>
    </details>;
}

function Candidate({ candidate, baseline, itemLabel, ownerName }: { candidate: GearCandidate; baseline: GearCandidate;
    itemLabel: (id: string | null) => string; ownerName: (id: string | null) => string }) {
    const evidence = candidate.evidence;
    return <div>
        <p>목표 {verbs[candidate.verdict]} · 목적함수 {amount(candidate.objective)}</p>
        {evidence.kind !== 'error' ? <p>{evidence.kind === 'seed' ?
            `Seed 성공 ${evidence.samples.filter(row => row.status === 'success').length}/${evidence.samples.length + evidence.unrunSeeds.length}` :
            evidence.kind === 'seed_summary' ?
                `Seed 성공 ${evidence.groups.find(row => row.status === 'success')?.count ?? 0}/${evidence.sampleCount + evidence.unrunSeedCount} (요약)` :
            `Exact 성공 질량 ${exact(evidence.success)}`} · 성공 범위 {exact(evidence.successLowerBound)}~{exact(evidence.successUpperBound)}
            {' · '}{evidence.complete ? '실행 완결' : '실행 불완전'}</p> : <p role="alert">{evidence.message}</p>}
        {candidate.goalObservations.map(row => <p key={row.name}>{row.name}: {row.observed.map(v => v === 'Yes' ? '충족' : v === 'No' ? '불충족' : '미확정').join(' / ')}</p>)}
        <ul>{candidate.assignment.map(row => {
            const old = baseline.assignment.find(x => x.characterId === row.characterId && x.slot === row.slot)?.itemId ?? null;
            return <li key={row.characterId + row.slot}>{ownerName(row.characterId)} · {row.slot} · {itemLabel(old)} → {itemLabel(row.itemId)}</li>;
        })}</ul>
        {Object.entries(candidate.stats).map(([id, stats]) => <details key={id}><summary>{id} 조립 스탯 (이전 → 이후)</summary>
            <ul>{Object.entries(stats).map(([key, value]) => <li key={key}>{key}: {baseline.stats[id]?.[key] ?? '–'} → {value}</li>)}</ul>
            {candidate.specEvidence?.[id] && <p>스펙 근거: {specStatuses[candidate.specEvidence[id].status]}
                {!!candidate.specEvidence[id].diagnostics.length && ' · ' + candidate.specEvidence[id].diagnostics.join(', ')}</p>}
            {!!candidate.deferred[id]?.length && <p>미지원 효과: {candidate.deferred[id].join(', ')}</p>}
        </details>)}
    </div>;
}
