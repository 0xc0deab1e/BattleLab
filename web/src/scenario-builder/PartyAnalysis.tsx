import { DamageObjectiveEditor, DamageObjectiveSummary, emptyDamage, validDamage } from './DamageMetric';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Button } from '../shared/ui';
import { AnalysisConditionSummary } from './GoalConditions';
import type { AnalysisLabels } from './analysisLabels';
import { exact } from '../simulator/model';
import { readIndex } from '../content-library/library';
import type { Entry } from '../content-library/manifest';
import { partyRequest, type Catalog, type Document, type OuterplaneImport, type PartyOptimizationRequest as Request,
    type PartyOptimizationResult as Result } from '../contracts/protocol';
import { emptyParticipant, generateFighter, ownedParticipant, statFields, type Draft, type Participant } from './draft';
import type { GearGoal } from './GoalAnalysis';
import { actionPolicy, applyParty, integer, parseSeeds, partySlots, probability, redactParty, sameDocuments,
    type Candidate, type Slot } from './partyModel';
import './party-analysis.css';

type Props = {
    goal?: GearGoal; display: AnalysisLabels; documents?: Document[]; catalog?: Catalog; draft: Draft; busy: boolean;
    source?: Participant; roster?: OuterplaneImport;
    loadContent: (definition: string, gear?: string[]) => Promise<boolean>;
    loadPresetContent?: (entries: { definition: string; gear?: string[] }[]) => Promise<boolean>;
    run: (request: Request) => Promise<Result | undefined>; updateDraft: (draft: Draft) => void;
    runBattle: () => void; save: (file: string, source: string) => void; name: (id: string) => string;
};
type Report = { display: AnalysisLabels; result: Result; before: Draft; slots: Slot[]; signature: string; catalog: Catalog };
type CandidateResult = Result['baseline'];
const labels = { success: '충족', failure: '불충족', undetermined: '미확정', constraint_excluded: '제약 제외', execution_error: '실행 오류' };
const verdicts = { Yes: '예', No: '아니요', Unknown: '미확정' };
const stat = (p: Participant, key: 'speed' | 'attack' | 'defense' | 'max_hp', catalog: Catalog) => {
    const defaults = catalog.units.find(row => row.id === p.definition)?.defaults;
    return p.stats[key] || ((key === 'max_hp' ? defaults?.maxHp : defaults?.[key]) ?? '—');
};

function collectSkills(input: unknown, actor: string): string[] {
    if (Array.isArray(input)) return input.flatMap(row => collectSkills(row, actor));
    if (!input || typeof input !== 'object') return [];
    const row = input as Record<string, unknown>;
    return row.actorId === actor && typeof row.skillId === 'string' ? [row.skillId] :
        Object.values(row).flatMap(value => collectSkills(value, actor));
}

function Evidence({ row }: { row: CandidateResult }) {
    const e = row.evidence;
    return <>
        <p><strong>{labels[row.verdict]}</strong> · 목적함수 {row.objective ? exact(row.objective) : '미확정/순위 없음'}
            {e.kind !== 'error' && <> · 성공 확률 범위 {exact(e.successLowerBound)} ~ {exact(e.successUpperBound)}
                {' · '}{e.complete ? '평가 완료' : '평가 불완전'}</>}</p>
        {row.goalObservations.length > 0 && <ul>{row.goalObservations.map(({ name, observed }) =>
            <li key={name}>{name}: {observed.map(v => verdicts[v]).join(' / ') || '관측 없음'}</li>)}</ul>}
        {e.kind === 'error' && <p>{e.message}</p>}
        {e.kind === 'seed' && <p>Seed {e.samples.length}개 평가 · 미평가 Seed {e.unrunSeeds.length}개
            {' · 미확정 '}{e.samples.filter(x => x.status === 'undetermined').length}
            {' · 제약 제외 '}{e.samples.filter(x => x.status === 'constraint_excluded').length}
            {' · 정책 거부 '}{e.samples.filter(x => x.status === 'policy_rejected').length}
            {' · 실행 오류 '}{e.samples.filter(x => x.status === 'error').length}
            {e.samples.some(x => x.error) && <span> · {e.samples.find(x => x.error)?.error}</span>}</p>}
        {e.kind === 'exact' && <p>미확정 {exact(e.indeterminate)} · 제약 제외 {exact(e.constraintExcluded)}
            {' · 미탐색 '}{exact(e.unexplored)} · 실행 오류 {exact(e.error)}{e.errors[0] ? ' · ' + e.errors[0] : ''}</p>}
    </>;
}

export function PartyAnalysis({ goal, display, documents, catalog, draft, busy, source, roster, loadContent, loadPresetContent, run, updateDraft, runBattle, save, name }: Props) {
    const [open, setOpen] = useState(false);
    const [searchTeam, setSearchTeam] = useState('');
    const team = draft.teams.includes(searchTeam) ? searchTeam : draft.teams[0];
    const allies = draft.participants.filter(unit => unit.team === team);
    const [replace, setReplace] = useState<string[]>([]);
    const [assignments, setAssignments] = useState<Record<string, string[]>>({});
    const [pool, setPool] = useState<Candidate[]>([]);
    const [manual, editManual] = useState<Participant>();
    const [library, setLibrary] = useState<{ id: string; name: string; profile?: Entry['profile'] }[]>([]);
    const [libraryGear, setLibraryGear] = useState<string[]>([]);
    const [libraryChoice, setLibraryChoice] = useState('');
    const [ownerPosition, setOwnerPosition] = useState('');
    const [presetSlots, choosePresetSlots] = useState<string[]>([]);
    const [presetCurrent, setPresetCurrent] = useState(true);
    const [presetLimit, setPresetLimit] = useState('4');
    const previousPreset = useRef(new Set<string>());
    const [presetSearch, setPresetSearch] = useState('');
    const [presetElement, setPresetElement] = useState('');
    const [presetRole, setPresetRole] = useState('');
    const [presetSkill, setPresetSkill] = useState('');
    const [partial, setPartial] = useState(false);
    const [identities, setIdentities] = useState<Record<string, string>>({});
    const [duplicates, setDuplicates] = useState<Request['duplicates']>('definition');
    const [mode, setMode] = useState<Request['mode']>('seed');
    const [policy, setPolicy] = useState<Request['policy']['kind']>('first_legal');
    const [objective, setObjective] = useState<Request['objective']['kind']>('success_probability');
    const damageActors = draft.participants.map(actor => ({ id: actor.id, team: actor.team,
        name: display.actor(actor.id), skills: (catalog?.units ?? []).find(unit => unit.id === actor.definition)?.skills ?? [] }));
    const [damage, setDamage] = useState(emptyDamage);
    const [objectiveActor, setObjectiveActor] = useState('');
    const [seeds, setSeeds] = useState('');
    const [minimum, setMinimum] = useState('100');
    const [combinations, setCombinations] = useState('32');
    const [nodes, setNodes] = useState('100');
    const [attempts, setAttempts] = useState('64');
    const [splits, setSplits] = useState('64');
    const [pending, setPending] = useState(false);
    const [message, setMessage] = useState('');
    const [report, setReport] = useState<Report>();
    const [selected, choose] = useState<number>();
    const [applied, setApplied] = useState<{ before: Draft; after: Draft }>();
    const disabled = busy || pending;
    const latestRoster = useRef(roster);
    latestRoster.current = roster;
    const rosterRows = roster?.characters.filter(row => row.contentId && row.progress && row.stats &&
        row.skillLevels.every(lv => lv !== null && lv >= 1 && lv <= 5)) ?? [];
    const owned = rosterRows.find(row => String(row.position) === ownerPosition);
    // No account instance ID enters the request, even when inventory was also imported.
    const ownedAlias = (position: number) => 'owned-' + (rosterRows.findIndex(row => row.position === position) + 1);
    const fixedAlias = (id: string) => 'baseline-' + (draft.participants.findIndex(p => p.id === id) + 1);
    const instance = (id: string) => identities[id] || fixedAlias(id);
    const candidates = pool.filter(row => !row.instance.startsWith('owned-') || rosterRows.some(x => ownedAlias(x.position) === row.instance));
    const slots: Slot[] = replace.filter(id => allies.some(p => p.id === id)).map(actorId => ({
        actorId, candidates: (assignments[actorId] ?? []).flatMap(id => candidates.filter(row => row.id === id))
            .map(row => row.instance.startsWith('copy:')
                ? { ...row, instance: instance(row.instance.slice(5)) } : row)
    }));
    const product = slots.length ? slots.reduce((value, slot) => value * slot.candidates.length, 1) : 0;
    const signature = JSON.stringify([team, slots, identities, mode, policy, duplicates, objective, objectiveActor, damage, seeds, minimum, combinations, nodes, attempts, splits, goal]);
    const chosen = selected === undefined ? undefined : report?.result.candidates[selected];
    const stale = !!report && (report.before !== draft || report.signature !== signature || !catalog ||
        !sameDocuments(report.result.input.documents, documents));
    const canUndo = applied?.after === draft;
    const manualDef = catalog?.units.find(row => row.id === manual?.definition);

    useEffect(() => {
        if (!open) return;
        let current = true;
        readIndex().then(index => {
            if (!current) return;
            const entries = index.packs.flatMap(pack => pack.entries);
            setLibrary(entries.filter(row => row.kind === 'unit')
                .map(row => ({ id: row.id, name: row.localizedNames?.ko ?? row.name, profile: row.profile })));
            setLibraryGear(entries.filter(row => row.kind === 'equipment').map(row => row.id));
        }).catch(() => { /* Locally loaded catalog candidates still work. */ });
        return () => { current = false; };
    }, [open]);
    useEffect(() => {
        setPool(rows => rows.filter(row => !row.instance.startsWith('owned-') && !(row.instance.startsWith('copy:') && row.participant.imported)));
        setIdentities({});
        setOwnerPosition('');
    }, [roster]);

    function add(p: Participant, label: string, instanceId?: string) {
        const id = 'candidate-' + crypto.randomUUID();
        setPool(list => [...list, { id, instance: instanceId ?? id, participant: structuredClone(p), label }]);
    }
    async function useOwned() {
        if (!owned || !roster || disabled) return;
        setPending(true); setMessage('');
        try {
            const p = ownedParticipant(owned, roster.version, team, partial);
            if (!await loadContent(p.definition, p.sharedEquipment?.filter(id => p.equipment.includes(id)))) throw new Error('후보의 콘텐츠 정의를 불러올 수 없습니다.');
            if (latestRoster.current !== roster) throw new Error('보유 캐릭터 자료가 바뀌었습니다. 후보를 다시 선택하세요.');
            add(p, `${owned.name ?? name(p.definition)} · 보유 ${ownedAlias(owned.position).slice(6)}`, ownedAlias(owned.position));
        } catch (error) { setMessage((error as Error).message); }
        finally { setPending(false); }
    }
    async function loadManual() {
        if (!libraryChoice || disabled) return;
        setPending(true); setMessage('');
        try {
            if (!await loadContent(libraryChoice)) throw new Error('후보 콘텐츠를 불러올 수 없습니다.');
            editManual(emptyParticipant('', libraryChoice, team));
        } catch (error) { setMessage((error as Error).message); }
        finally { setPending(false); }
    }
    const actionWarnings = slots.flatMap(slot => slot.candidates.flatMap(row => {
        const skills = catalog?.units.find(unit => unit.id === row.participant.definition)?.skills ?? [];
        const missingRecords = draft.actions.filter(action => action.actor === slot.actorId && !skills.some(skill => skill.id === action.skill))
            .map(action => `${slot.actorId} → ${row.label}: 기록 행동 ${action.skill} 없음`);
        const missingGoals = [...new Set(collectSkills([goal?.goals, goal?.constraints], slot.actorId))]
            .filter(id => !skills.some(skill => skill.id === id))
            .map(id => `${slot.actorId} → ${row.label}: 목표·제약 스킬 ${id} 없음`);
        return [...missingRecords, ...missingGoals];
    }));

    const presetTargets = allies.filter(row => presetSlots.includes(row.id));
    const fixedDefinitions = new Set(allies.filter(row => !presetSlots.includes(row.id)).map(row => row.definition));
    const slotsCap = /^[1-9]$|^1[0-6]$/.test(presetLimit) && presetTargets.length > 0
        ? Math.min(Number(presetLimit), Math.floor(256 ** (1 / presetTargets.length) + 1e-10)) : 0;
    const complete = rosterRows.filter(row => row.complete);
    const requirements = (row: typeof complete[number]) =>
        (row.sharedEquipment ?? []).filter(id => row.equipment.includes(id));
    const loadedUnits = new Set(catalog?.units.map(unit => unit.id));
    const loadedGear = new Set(catalog?.equipment.map(item => item.id));
    const libraryProfiles = new Map(library.map(row => [row.id, row]));
    const gearIndex = new Set(libraryGear);
    const ready = complete.filter(row => (loadedUnits.has(row.contentId!) || (loadPresetContent && libraryProfiles.has(row.contentId!))) &&
        requirements(row).every(id => loadedGear.has(id) || (loadPresetContent && gearIndex.has(id))));
    const elements = [...new Set(library.flatMap(row => row.profile ? [row.profile.element] : []))].sort();
    const roles = [...new Set(library.flatMap(row => row.profile ? [row.profile.battleType] : []))].sort();
    const profileOf = (row: typeof complete[number]) => libraryProfiles.get(row.contentId!)?.profile;
    const searchKey = presetSearch.trim().toLocaleLowerCase('ko');
    const baseMatches = ready.filter(row => (!searchKey || (row.name ?? row.contentId ?? '').toLocaleLowerCase('ko').includes(searchKey)) &&
        (!presetElement || profileOf(row)?.element === presetElement) &&
        (!presetRole || profileOf(row)?.battleType === presetRole) &&
        (!presetSkill || catalog?.units.find(unit => unit.id === row.contentId)?.skills.some(skill => skill.id === presetSkill)));
    const available = baseMatches.filter(row => duplicates !== 'definition' || !fixedDefinitions.has(row.contentId!));
    const sortedOptions = [...available].sort((a, b) => (a.name ?? a.contentId ?? '').localeCompare(b.name ?? b.contentId ?? '', 'ko') ||
        a.position - b.position);
    const presetRows = presetTargets.map(row => ({ row, options: sortedOptions.slice(0, Math.max(0, slotsCap - Number(presetCurrent))) }));
    const presetCounts = presetRows.map(({ options }) => options.length + Number(presetCurrent));
    const presetProduct = presetCounts.length ? presetCounts.reduce((a, b) => a * b, 1) : 0;

    async function assignPreset() {
        if (!roster || !presetProduct || !slotsCap || !complete.length || disabled) return;
        setPending(true);
        setMessage('');
        try {
            const unique = [...new Map(presetRows.flatMap(({ options }) =>
                options.map(row => [row.position, row] as const))).values()];
            const builds = unique.map(row => ({ row, participant: ownedParticipant(row, roster.version, team, false) }));
            if (loadPresetContent && !await loadPresetContent(builds.map(({ row, participant }) =>
                ({ definition: participant.definition, gear: requirements(row) })))) throw new Error('후보 콘텐츠를 불러올 수 없습니다.');
            if (latestRoster.current !== roster) throw new Error('보유 캐릭터 자료가 바뀌었습니다. 후보를 다시 제안하세요.');
            const byPosition = new Map(builds.map(({ row, participant }) => [row.position, {
                id: 'candidate-' + crypto.randomUUID(), instance: ownedAlias(row.position), participant,
                label: `${row.name ?? name(participant.definition)} · 보유 ${ownedAlias(row.position).slice(6)}`
            }]));
            const kept = presetCurrent ? presetTargets.map(row => ({
                id: 'candidate-' + crypto.randomUUID(), instance: 'copy:' + row.id, participant: structuredClone(row),
                label: name(row.definition) + ' · 현재 설정'
            })) : [];
            const previous = previousPreset.current;
            const next = [...byPosition.values(), ...kept];
            previousPreset.current = new Set(next.map(row => row.id));
            setPool(list => [...list.filter(row => !previous.has(row.id)), ...next]);
            setReplace(presetTargets.map(row => row.id));
            setAssignments(Object.fromEntries(presetRows.map(({ row, options }, index) =>
                [row.id, [...(kept[index] ? [kept[index].id] : []), ...options.map(option => byPosition.get(option.position)!.id)]])));
            setMessage('선택한 슬롯에 후보를 배정했습니다. 후보를 추가하거나 제외한 뒤 실행하세요.');
        } catch (error) { setMessage((error as Error).message); }
        finally { setPending(false); }
    }

    async function submit(event: FormEvent) {
        event.preventDefault();
        if (!goal || !documents || !catalog || disabled) return;
        setMessage(''); setPending(true);
        try {
            const actorId = objectiveActor || allies[0]?.id;
            if (objective === 'damage' && !validDamage(damage.metric, damageActors, draft.teams)) throw new Error('피해 목적함수의 출처·대상과 구간을 확인하세요.');
            if (objective !== 'damage' && objective !== 'success_probability' && !allies.some(row => row.id === actorId)) throw new Error('목적함수 참가자를 선택하세요.');
            if (duplicates === 'instance' && allies.some(row => row.imported && (!roster || !identities[row.id])))
                throw new Error('조립된 기준 참가자는 같은 계정의 보유 인스턴스와 연결하세요.');
            const common = { ...goal, op: 'optimize_party', teamId: team, duplicates, documents,
                slots: partySlots(draft, team, slots, catalog, duplicates === 'instance'),
                ...(duplicates === 'instance' && { baselineInstances: Object.fromEntries(allies.map(row => [row.id, instance(row.id)])) }),
                policy: actionPolicy(policy, draft), minSuccess: probability(minimum),
                objective: objective === 'damage' ? damage : objective === 'success_probability' ? { kind: objective } : { kind: objective, actorId } };
            const budget = { maxCombinations: integer(combinations, 1, 128), maxNodes: integer(nodes, 1, 5000) };
            const request = partyRequest.parse(mode === 'seed' ? { ...common, mode, budget, seeds: parseSeeds(seeds || draft.seed) }
                : { ...common, mode, budget: { ...budget, maxAttempts: integer(attempts, 1, 5000), maxSplits: integer(splits, 0, 1000) } });
            const result = await run(request);
            if (!result) throw new Error('파티 최적화 요청이 실패했습니다. Runtime 메시지를 확인하세요.');
            setReport({ result, before: draft, slots, signature, catalog, display });
            choose(result.bestIndex ?? (result.candidates.length ? 0 : undefined));
        } catch (error) { setMessage((error as Error).message); }
        finally { setPending(false); }
    }
    function apply() {
        if (!report || !chosen || stale || disabled || canUndo) return;
        try {
            const after = applyParty(report.before, report.catalog, report.result.input, report.slots, chosen);
            setApplied({ before: draft, after });
            updateDraft(after);
            setMessage('평가한 후보를 편성에 적용했습니다. 별도 전투는 빌더의 Seed·행동 설정을 사용합니다.');
        } catch (error) { setMessage((error as Error).message); }
    }

    return <details className="party-analysis" onToggle={event => setOpen(event.currentTarget.open)}>
        <summary>파티 구성 최적화</summary>
        <section aria-label="파티 구성 최적화">
            <p>현재 목표·제약과 D33 실행 위치를 사용합니다. 지정한 진영의 체크된 슬롯만 교체합니다. 나머지 참가자와 양 팀의 배치 순서는 고정됩니다.</p>
            {!goal || !documents ? <p className="muted">콘텐츠를 검증하고 유효한 편성과 공통 분석 목표를 준비하세요.</p> : null}
            <fieldset disabled={disabled}>
                <legend>후보 만들기</legend>
                <p className="muted">기존 참가자 편집기에서 만든 설정을 복사하거나, 라이브러리·보유 캐릭터로 후보를 만듭니다. 후보를 추가한 뒤 원하는 슬롯에 배정하세요.</p>
                <div className="builder-tools">
                    <Button type="button" size="compact" variant="outline" disabled={!source} onClick={() => source &&
                        add(source, `${name(source.definition)} · ${source.id} 복사`, 'copy:' + source.id)}>선택한 참가자 설정을 후보로 복사</Button>
                    <label>후보 정의<select aria-label="후보 정의" value={libraryChoice} onChange={event => setLibraryChoice(event.target.value)}>
                        <option value="">선택</option>{[...new Map([...library, ...(catalog?.units.map(row => ({ id: row.id, name: name(row.id) })) ?? [])]
                            .map(row => [row.id, row])).values()].map(row => <option key={row.id} value={row.id}>{row.name}</option>)}
                    </select></label>
                    <Button type="button" size="compact" variant="outline" disabled={!libraryChoice} onClick={() => void loadManual()}>직접 후보 설정</Button>
                </div>
                {manual && <div className="builder-fields" aria-label="직접 후보 편집">
                    <p><strong>{name(manual.definition)}</strong> · 공란은 기존 DSL 기본값</p>
                    {statFields.map(([key, label]) => <label key={key}>후보 {label}<input aria-label={'후보 ' + label} value={manual.stats[key] ?? ''}
                        onChange={event => editManual({ ...manual, stats: { ...manual.stats, [key]: event.target.value } })}/></label>)}
                    {manualDef?.skills.filter(skill => skill.maxLevel > 1).map(skill => <label key={skill.id}>후보 {skill.id} 강화
                        <select aria-label={'후보 ' + skill.id + ' 강화'} value={manual.levels[skill.id] ?? ''} onChange={event =>
                            editManual({ ...manual, levels: { ...manual.levels, [skill.id]: event.target.value } })}>
                            <option value="">기본 Lv 1</option>{Array.from({ length: skill.maxLevel - 1 }, (_, i) => <option key={i}>{i + 2}</option>)}
                        </select></label>)}
                    <details><summary>후보 장비 및 강화</summary>
                        {[...new Set([...(manualDef?.unlocks.filter(gate => gate.kind === 'equipment').map(g => g.value) ?? []),
                            ...(catalog?.equipment.map(row => row.id) ?? [])])].map(id => <div className="builder-tools" key={id}>
                            <label><input type="checkbox" checked={manual.equipment.includes(id)} onChange={event =>
                                editManual({ ...manual, equipment: event.target.checked ? [...manual.equipment, id] : manual.equipment.filter(item => item !== id) })}/>{id}</label>
                            {manual.equipment.includes(id) && (['stars','enhancement'] as const).map(key => <label key={key}>{key === 'stars' ? '성급' : '강화'}
                                <input type="number" min="0" value={manual.equipmentRanks?.[id]?.[key] ?? ''} onChange={event =>
                                    editManual({ ...manual, equipmentRanks: { ...manual.equipmentRanks,
                                        [id]: { ...manual.equipmentRanks?.[id], [key]: event.target.value === '' ? undefined : Number(event.target.value) } } })}/></label>)}
                        </div>)}
                    </details>
                    <Button type="button" size="compact" onClick={() => {
                        if (!catalog) return;
                        try {
                            generateFighter({ ...manual, id: 'candidate' }, catalog);
                            add(manual, name(manual.definition)); editManual(undefined); setMessage('');
                        } catch (error) { setMessage((error as Error).message); }
                    }}>직접 후보 추가</Button>
                </div>}
                <div className="builder-tools">
                    <label>파티용 보유 캐릭터<select aria-label="파티용 보유 캐릭터" value={ownerPosition} onChange={event => { setOwnerPosition(event.target.value); setPartial(false); }}>
                        <option value="">{rosterRows.length ? '선택' : '계정 스탯을 먼저 조립하세요'}</option>
                        {rosterRows.map(row => <option key={row.position} value={row.position}>
                            {row.name ?? row.contentId} · 보유 {ownedAlias(row.position).slice(6)}{row.complete ? '' : ' · 부분 조립'}</option>)}
                    </select></label>
                    {owned && !owned.complete && <label><input type="checkbox" checked={partial}
                        onChange={event => setPartial(event.target.checked)}/>부분 조립 사용</label>}
                    <Button type="button" size="compact" variant="outline" disabled={!owned || !owned.complete && !partial}
                        onClick={() => void useOwned()}>보유 후보 추가</Button>
                </div>
                <details>
                    <summary>보유 파티 후보 자동 제안</summary>
                    <p>교체할 슬롯만 선택하세요. 나머지는 고정합니다. 완전 조립된 보유 캐릭터만 이름순으로 제안하며 목표와 행동 계획은 바꾸지 않습니다.</p>
                    {!roster && <p>계정 가져오기에서 보유 캐릭터의 스탯을 먼저 조립하세요.</p>}
                    <div className="builder-tools">
                        {allies.map(row => <label key={row.id}><input type="checkbox" checked={presetSlots.includes(row.id)}
                            onChange={event => choosePresetSlots(list => event.target.checked ? [...list, row.id] : list.filter(id => id !== row.id))}/>
                            {name(row.definition)} ({row.id}) 제안 슬롯</label>)}
                    </div>
                    <div className="builder-tools">
                        <label><input type="checkbox" checked={presetCurrent} onChange={event => setPresetCurrent(event.target.checked)}/>현재 편성을 후보에 포함</label>
                        <label>후보 이름<input type="search" value={presetSearch} onChange={event => setPresetSearch(event.target.value)}/></label>
                        <label>후보 속성<select value={presetElement} onChange={event => setPresetElement(event.target.value)}>
                            <option value="">전체</option>{elements.map(value => <option key={value}>{value}</option>)}
                        </select></label>
                        <label>후보 역할<select value={presetRole} onChange={event => setPresetRole(event.target.value)}>
                            <option value="">전체</option>{roles.map(value => <option key={value}>{value}</option>)}
                        </select></label>
                        <label>후보 보유 스킬<select value={presetSkill} onChange={event => setPresetSkill(event.target.value)}>
                            <option value="">전체</option>
                            {[...new Set(catalog?.units.flatMap(unit => unit.skills.map(skill => skill.id)) ?? [])].sort()
                                .map(skill => <option key={skill}>{skill}</option>)}
                        </select></label>
                        <label>슬롯별 파티 제안 상한<input type="number" min={1} max={16} value={presetLimit} onChange={event => setPresetLimit(event.target.value)}/></label>
                    </div>
                    {presetSkill && <p className="muted">보유 스킬은 불러온 콘텐츠 정의에서만 확인합니다. 현재 편성 후보에는 이 필터를 적용하지 않습니다.</p>}
                    <p>보유 {roster?.characters.length ?? 0}명 · 불완전/미지원 제외 {(roster?.characters.length ?? 0) - complete.length}명 · 정의 미등록/미로딩 제외 {complete.length - ready.length}명 · 필터 제외 {ready.length - baseMatches.length}명 · 고정 슬롯과 정의 중복 제외 {baseMatches.length - available.length}명</p>
                    <p>제안 후보 곱 {presetProduct}/256 · 슬롯당 최대 {slotsCap}개 · 평가 예산 {combinations}/128</p>
                    {!!presetRows.length && <ul aria-label="파티 제안 미리보기">{presetRows.map(({ row, options }) =>
                        <li key={row.id}>{name(row.definition)} ({row.id}): {[...(presetCurrent ? ['현재 설정'] : []),
                            ...options.map(option => option.name ?? option.contentId)].join(', ') || '후보 없음'} · 상한 밖 {available.length - options.length}명</li>)}</ul>}
                    <Button type="button" variant="outline" size="compact" disabled={!presetProduct || !complete.length}
                        onClick={() => void assignPreset()}>선택한 슬롯과 후보를 제안으로 교체</Button>
                    <p className="muted">제안 적용 뒤 개별 후보를 수정할 수 있습니다. 장비·스탯의 조립값을 유지합니다. 합법 배정 수와 최적성은 선택한 후보의 실행 결과에만 해당합니다.</p>
                </details>
                {candidates.length > 0 && <ul>{candidates.map((row, i) => <li key={row.id}>
                    <span>후보 {i + 1} · {row.label} · SPD {row.participant.stats.speed || '기본값'} · 성장 {row.participant.stats.growth || '기본값'}</span>{' '}
                    <Button type="button" size="compact" variant="ghost" onClick={() => setPool(list => list.filter(candidate => candidate.id !== row.id))}>후보 {i + 1} 제거</Button>
                </li>)}</ul>}
            </fieldset>
            <form onSubmit={submit}>
                <fieldset disabled={disabled}>
                    <legend>교체 슬롯과 탐색 설정</legend>
                    <div className="builder-tools">
                        <label>탐색 진영<select aria-label="탐색 진영" value={team} onChange={event => { setSearchTeam(event.target.value); setReplace([]); setAssignments({}); choosePresetSlots([]); }}>
                            {draft.teams.map(side => <option key={side}>{side}</option>)}
                        </select></label>
                        <label>중복 정책<select aria-label="중복 정책" value={duplicates} onChange={event => setDuplicates(event.target.value as Request['duplicates'])}>
                            <option value="definition">같은 캐릭터 정의 금지</option><option value="instance">같은 인스턴스 금지</option><option value="allow">중복 허용</option>
                        </select></label>
                    </div>
                    {allies.map(row => <div key={row.id} className="party-slot">
                        <label><input type="checkbox" checked={replace.includes(row.id)} onChange={event =>
                            setReplace(list => event.target.checked ? [...list, row.id] : list.filter(id => id !== row.id))}/>
                            슬롯 {row.id} 교체 · {name(row.definition)}</label>
                        {duplicates === 'instance' && <label>기준 {row.id} 인스턴스<select value={identities[row.id] ?? ''}
                            onChange={event => setIdentities({ ...identities, [row.id]: event.target.value })}>
                            <option value="">{row.imported ? '보유 인스턴스 선택' : '이 참가자의 별도 인스턴스'}</option>
                            {rosterRows.filter(owner => owner.contentId === row.definition).map(owner =>
                                <option value={ownedAlias(owner.position)} key={owner.position}>보유 {ownedAlias(owner.position).slice(6)} · {owner.name}</option>)}
                        </select></label>}
                        {replace.includes(row.id) && <div className="builder-fields" role="group" aria-label={row.id + ' 슬롯 후보'}>
                            {candidates.map((option, i) => <label key={option.id}>
                                <input type="checkbox" checked={assignments[row.id]?.includes(option.id) ?? false} onChange={event =>
                                    setAssignments(values => ({ ...values, [row.id]: event.target.checked ? [...(values[row.id] ?? []), option.id] :
                                        (values[row.id] ?? []).filter(id => id !== option.id) }))}/>
                                후보 {i + 1} · {option.label}</label>)}
                        </div>}
                    </div>)}
                    {!!slots.length && <details><summary>슬롯·후보 평가 순서</summary>
                        <ol>{slots.map(slot => <li key={slot.actorId}>{slot.actorId}: {slot.candidates.map(x => x.label).join(' → ') || '후보 없음'}</li>)}</ol>
                        <p className="muted">선택한 순서로 선언하며 마지막 슬롯의 후보가 가장 먼저 바뀝니다.</p>
                    </details>}
                    <p>후보 곱 <strong>{product}</strong>/256 · 교체 슬롯 {slots.length}/6 · 슬롯당 최대 16명 · 편성 예산 {combinations}/128 (기준 편성은 별도 평가)</p>
                    <p className="muted">기준 편성은 자동으로 후보가 되지 않습니다. 교체 후보가 목표의 스킬이나 기록 행동을 갖지 못할 수 있습니다. 조건과 행동 계획은 자동 변경하지 않습니다.</p>
                    {!!actionWarnings.length && <details><summary>스킬·행동 계획 참조 주의 {actionWarnings.length}건</summary>
                        <ul>{actionWarnings.map((warning, i) => <li key={i}>{warning}</li>)}</ul></details>}
                    <div className="builder-fields">
                        <label>파티 평가 방식<select aria-label="파티 평가 방식" value={mode} onChange={event => setMode(event.target.value as Request['mode'])}>
                            <option value="seed">Seed 표본</option><option value="exact">Exact</option></select></label>
                        <label>파티 행동 정책<select aria-label="파티 행동 정책" value={policy} onChange={event => setPolicy(event.target.value as Request['policy']['kind'])}>
                            <option value="first_legal">첫 합법 행동</option><option value="recorded">기록 행동 계획</option><option value="priorities">참가자별 기록 행동 우선순위</option></select></label>
                        <label>파티 목적함수<select aria-label="파티 목적함수" value={objective} onChange={event => setObjective(event.target.value as Request['objective']['kind'])}>
                            <option value="success_probability">성공 확률 하한 최대화</option><option value="speed">참가자 속도 최대화</option><option value="attack">참가자 공격력 최대화</option><option value="damage">누적 정산 피해</option></select></label>
                        {objective === 'damage' && <DamageObjectiveEditor value={damage} change={setDamage} actors={damageActors} teams={draft.teams} labels={display}/>}
                        {objective !== 'damage' && objective !== 'success_probability' && <label>목적함수 참가자<select aria-label="목적함수 참가자" value={objectiveActor || allies[0]?.id} onChange={event => setObjectiveActor(event.target.value)}>
                            {allies.map(row => <option key={row.id}>{row.id}</option>)}</select></label>}
                        {mode === 'seed' && <label>파티 Seed<input aria-label="파티 Seed" value={seeds} placeholder={draft.seed} onChange={event => setSeeds(event.target.value)}/></label>}
                        <label>파티 성공 확률 기준 (%)<input aria-label="파티 성공 확률 기준 (%)" value={minimum} onChange={event => setMinimum(event.target.value)}/></label>
                        <label>편성 평가 예산<input aria-label="편성 평가 예산" value={combinations} onChange={event => setCombinations(event.target.value)}/></label>
                        <label>파티 전투 노드 한도<input aria-label="파티 전투 노드 한도" value={nodes} onChange={event => setNodes(event.target.value)}/></label>
                        {mode === 'exact' && <><label>파티 전투 시도 한도<input aria-label="파티 전투 시도 한도" value={attempts} onChange={event => setAttempts(event.target.value)}/></label>
                            <label>파티 확률 분할 한도<input aria-label="파티 확률 분할 한도" value={splits} onChange={event => setSplits(event.target.value)}/></label></>}
                    </div>
                    <Button type="submit" disabled={!goal || !documents || !catalog || product < 1 || product > 256 ||
                        slots.length > 6 || slots.some(slot => slot.candidates.length > 16)}>파티 최적화 실행</Button>
                </fieldset>
            </form>
            {message && <p role="status">{message}</p>}
            {report && <section aria-label="파티 최적화 결과">
                <p className="muted">조건의 참가자 이름은 탐색을 시작한 기준 편성입니다. 실제 교체 결과는 후보별로 확인하세요.</p>
                <AnalysisConditionSummary goals={report.result.input.goals} constraints={report.result.input.constraints} labels={report.display}/>
                <h3>파티 최적화 결과</h3>
                <p>전체 {report.result.slotProduct} · 합법 {report.result.legalAssignments} · 평가 {report.result.evaluatedCount}
                    {' · 완료 '}{report.result.completedCount} · 미탐색 {report.result.untestedCount}
                    {report.result.budgetExhausted ? ' · 편성 평가 예산 소진' : ''}</p>
                <DamageObjectiveSummary objective={report.result.input.objective} labels={report.display}/>
                <p>확인된 최선: {report.result.bestIndex === null ? '없음' : '후보 편성 ' + (report.result.bestIndex + 1)}
                    {' · 최적성 '}{report.result.isProvenOptimal ? '증명됨' : '미증명'} (제공한 후보·정책·평가 설정에 한함)</p>
                <details open><summary>기준 편성 평가</summary><Evidence row={report.result.baseline}/></details>
                <ol className="party-results">{report.result.candidates.map((row, i) => <li key={i}>
                    <button type="button" aria-pressed={selected === i} onClick={() => choose(i)}>
                        후보 편성 {i + 1} · {labels[row.verdict]} · {row.changes.map(change => change.actorId + ': ' + name(change.afterDefinitionId)).join(', ')}
                    </button>
                </li>)}</ol>
                {report.result.untestedCount > 0 && <details><summary>미탐색 편성 (실패로 계산하지 않음)</summary>
                    <ol>{report.result.untested.map((assignment, i) => <li key={i}>{assignment.filter(actor => actor.candidateId !== null)
                        .map(actor => `${actor.actorId} → ${name(actor.definitionId)}`).join(', ')}</li>)}</ol></details>}
                {chosen && <div data-testid="party-selected">
                    <Evidence row={chosen}/>
                    <ul>{chosen.changes.map(change => {
                        const from = report.before.participants.find(p => p.id === change.actorId);
                        const to = report.slots.find(slot => slot.actorId === change.actorId)?.candidates.find(row => row.id === change.candidateId)?.participant;
                        if (!from || !to) return null;
                        return <li key={change.actorId}>{change.actorId}: {name(from.definition)} → {name(to.definition)}
                            {' · '}{(['speed','attack','defense','max_hp'] as const).map(key =>
                                `${key} ${stat(from, key, report.catalog)} → ${stat(to, key, report.catalog)}`).join(' · ')}
                            {' · 설정 수치 기준 (전투 보정 전)'}
                            <br/>성장 {from.stats.growth || '기본'} → {to.stats.growth || '기본'}
                            {' · 장비 '}{to.equipment.map(id => {
                                const rank = to.equipmentRanks?.[id];
                                return `${id}${rank?.stars === undefined ? '' : ' ' + rank.stars + '성'}${rank?.enhancement === undefined ? '' : ' +' + rank.enhancement}`;
                            }).join(', ') || '없음'}
                            {' · 스킬 '}{Object.entries(to.levels).filter(([, lv]) => lv).map(([id, lv]) => id + ' Lv' + lv).join(', ') || '기본'}</li>;
                    })}</ul>
                    <Button type="button" size="compact" disabled={disabled || stale || canUndo || chosen.verdict === 'execution_error'}
                        onClick={apply}>선택한 파티 적용</Button>
                </div>}
                {stale && !canUndo && <p>편성·후보·목표 또는 평가 설정이 바뀌었습니다. 현재 편성에 적용하려면 다시 평가하세요.</p>}
                {canUndo && <div className="builder-tools">
                    <Button type="button" size="compact" variant="outline" disabled={disabled} onClick={() => {
                        updateDraft(applied.before); setApplied(undefined); setMessage('기존 편성을 복원했습니다.');
                    }}>파티 적용 원복</Button>
                    <Button type="button" size="compact" disabled={disabled} onClick={runBattle}>적용한 파티로 전투</Button>
                </div>}
                <Button type="button" size="compact" variant="outline" onClick={() =>
                    save('battlelab-party-optimization.json', JSON.stringify({ format: 'battlelab-party-optimization',
                        version: 1, result: redactParty(report.result) }, null, 2))}>파티 요청과 결과 내보내기</Button>
            </section>}
        </section>
    </details>;
}
