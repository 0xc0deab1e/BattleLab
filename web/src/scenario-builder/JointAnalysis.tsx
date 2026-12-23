import { useRef, useState, type FormEvent, type ReactNode } from 'react';
import { jointRequest, type Catalog, type Document, type ImportRequest, type JointOptimizationRequest as Request,
    type JointOptimizationResult as Result, type OuterplaneImport } from '../contracts/protocol';
import { Button } from '../shared/ui';
import { exact } from '../simulator/model';
import { generateFighter, generateScenario, ownedParticipant, type Draft, type Participant } from './draft';
import { DamageObjectiveEditor, emptyDamage, validDamage } from './DamageMetric';
import { actionPolicy, integer, parseSeeds, partySlots, probability, sameDocuments } from './partyModel';
import { assignedInventory } from './gearApply';
import type { GearSession } from './GearAnalysis';
import type { GearGoal } from './GoalAnalysis';
import type { AnalysisLabels } from './analysisLabels';

type Row = Result['candidates'][number];
type Slot = Request['slots'][number];
type Props = {
    session?: GearSession; goal?: GearGoal; documents?: Document[]; draft: Draft; catalog?: Catalog; busy: boolean; accountConsent?: ReactNode;
    display: AnalysisLabels; openAccount: () => void; updateDraft: (draft: Draft) => void;
    loadContent: (entries: { definition: string; gear?: string[] }[]) => Promise<boolean>;
    run: (request: Request) => Promise<Result | undefined>;
    addBattle?: (request: Request, draft: Draft) => void;
    account: (request: ImportRequest) => Promise<OuterplaneImport | undefined>;
};
type Report = { response: Result; baseline?: Row; session: GearSession; request: Request; before: Draft; goalSignature: string };
const strategies = { joint: '통합', party_first: '편성 우선', gear_first: '장비 우선', alternating: '교대' } as const;
const fit = { rejected: '장착 위반', unconfirmed: '장착 미확인', evaluatable: '장착 평가 가능' } as const;
const verdicts = {success: '목표 충족', failure: '목표 불충족', undetermined: '목표 미확정', constraint_excluded: '목표 제약 제외'};
const gearSlots = { weapon: '무기', accessory: '장신구', helmet: '투구', armor: '갑옷', gloves: '장갑', boots: '신발', exclusive: '전용장비', talisman: '탈리스만' };
const slotName = (slot: string) => gearSlots[slot as keyof typeof gearSlots] ?? slot;
const normalizeSlot = (slot?: string | null) => slot === 'ooparts' ? 'talisman' : slot;
const toggle = <T,>(old: T[], item: T, on: boolean) => on ? [...new Set([...old, item])] : old.filter(row => row !== item);

function withInitialConditions(assembled: Participant, template: Participant, catalog: Catalog): Participant {
    const maximum = template.stats.max_hp || catalog.units.find(row => row.id === template.definition)?.defaults?.maxHp;
    const hp = template.stats.hp && Number(template.stats.hp) !== Number(maximum)
        ? String(Math.min(Number(template.stats.hp), Number(assembled.stats.max_hp))) : undefined;
    return { ...assembled, id: template.id, team: template.team, element: template.element,
        immunity: template.immunity, restrictions: template.restrictions, weaknessGauge: template.weaknessGauge,
        initialWeaknessGauge: template.initialWeaknessGauge,
        stats: { ...assembled.stats, hp, gauge: template.stats.gauge, ap: template.stats.ap,
            final_damage_increase: template.stats.final_damage_increase, final_damage_reduction: template.stats.final_damage_reduction } };
}

type EvaluationInput = NonNullable<NonNullable<Row['result']>['evaluationInputs']>[string];

function sameEvaluationInput(p: Participant, expected: EvaluationInput): boolean {
    const decimal = (text: string) => {
        const [whole, fraction] = text.replace(/^\+/, '').split('.');
        const suffix = fraction?.replace(/0+$/, '');
        return BigInt(whole).toString() + (suffix ? '.' + suffix : '');
    };
    const levels = Object.entries(p.levels).filter(([,level]) => level !== '');
    return Number(p.stats.growth) === expected.growth && Number(p.stats.hp || p.stats.max_hp) === expected.hp &&
        Number(p.stats.ap || 0) === expected.ap && decimal(p.stats.gauge || '0') === decimal(expected.gauge) &&
        levels.length === Object.keys(expected.levels).length &&
        levels.every(([id,level]) => Object.hasOwn(expected.levels,id) && expected.levels[id] === Number(level)) &&
        p.equipment.length === Object.keys(expected.equipment).length &&
        p.equipment.every(id => Object.hasOwn(expected.equipment,id) &&
            expected.equipment[id].stars === (p.equipmentRanks?.[id]?.stars ?? null) &&
            expected.equipment[id].enhancement === (p.equipmentRanks?.[id]?.enhancement ?? null) &&
            expected.equipment[id].breakthrough === p.equipmentRanks?.[id]?.breakthrough);
}

export async function assembleJointCandidate(request: Request, draft: Draft, session: GearSession, chosen: Row,
    catalog: Catalog, account: Props['account']) {
    if (chosen.loadoutStatus !== 'evaluatable' || !chosen.result)
        throw new Error('장착과 전투 입력이 확인된 후보만 전투로 보낼 수 있습니다.');
    const result = chosen.result;
    const assembled = await account(assignedInventory(session.input, result));
    if (!assembled) throw new Error('장비 배정을 다시 조립하지 못했습니다.');
    const participants = draft.participants.map(slot => {
        if (slot.team !== request.party.teamId) return slot;
        const identity = chosen.party.find(row => row.actorId === slot.id);
        const owner = session.result.characters.find(character => character.position ===
            session.result.inventory?.characters.find(owner => owner.characterId === identity?.instanceId)?.position);
        const row = assembled.characters.find(row => row.position === owner?.position);
        const stats = result.stats[slot.id];
        if (!row?.stats || row.contentId !== identity?.definitionId || !stats ||
            Object.entries(stats).some(([field,value]) => row.stats?.[field] !== value))
            throw new Error(slot.id + '의 재조립 결과가 평가와 다릅니다.');
        const expected = result.evaluationInputs?.[slot.id];
        const baseline = request.party.baselineInstances?.[slot.id];
        const searched = request.party.slots.find(entry => entry.actorId === slot.id)?.candidates
            .find(entry => entry.id === identity.candidateId);
        if (!expected || (!searched && identity.instanceId !== baseline) ||
            (searched && (searched.instanceId !== identity.instanceId || searched.definitionId !== identity.definitionId)))
            throw new Error(slot.id + '의 평가 입력을 확인할 수 없습니다.');
        const template = identity.instanceId === baseline ? slot : owner &&
            withInitialConditions(ownedParticipant(owner,session.result.version,slot.team,true),slot,catalog);
        if (!template || searched && generateFighter(template,catalog,false,draft.mode) !== searched.fighter)
            throw new Error(slot.id + '의 원래 평가 입력이 바뀌었습니다.');
        const built = withInitialConditions(ownedParticipant(row,assembled.version,slot.team,true),template,catalog);
        const appliedUnit = {...built, levels:template.levels, missingImportedSkillSlots:template.missingImportedSkillSlots};
        if (!sameEvaluationInput(appliedUnit, expected))
            throw new Error(slot.id + '의 장비 효과·스킬 강화 또는 시작 상태가 평가와 다릅니다.');
        return appliedUnit;
    });
    const after = {...draft,participants};
    generateScenario(after,catalog);
    return after;
}

export function JointAnalysis({ session, goal, documents, draft, catalog, busy, accountConsent, display, openAccount, updateDraft, loadContent, run, account, addBattle }: Props) {
    const [teamChoice, setTeam] = useState('');
    const team = draft.teams.includes(teamChoice) ? teamChoice : draft.teams[0];
    const allies = draft.participants.filter(actor => actor.team === team);
    const inventory = session?.result.inventory;
    const items = inventory?.items ?? [];
    const [mapping, setMapping] = useState<Record<string,string>>({});
    const [replacements, setReplacements] = useState<Record<string,string[]>>({});
    const [slots, setSlots] = useState<Slot[]>([]);
    const [characterSearch, setCharacterSearch] = useState('');
    const [itemSearch, setItemSearch] = useState('');
    const [slotActor, setSlotActor] = useState('');
    const [gearSlot, setGearSlot] = useState<keyof typeof gearSlots>('weapon');
    const [strategy, setStrategy] = useState<keyof typeof strategies>('joint');
    const [duplicates, setDuplicates] = useState<'definition' | 'instance'>('instance');
    const [mode, setMode] = useState<'seed' | 'exact'>('seed');
    const [seeds, setSeeds] = useState('');
    const [minimum, setMinimum] = useState('100');
    const [combinations, setCombinations] = useState('32');
    const [nodes, setNodes] = useState('100');
    const [attempts, setAttempts] = useState('64');
    const [splits, setSplits] = useState('64');
    const [policy, setPolicy] = useState<Request['policy']['kind']>('first_legal');
    const [objective, setObjective] = useState<Request['objective']['kind']>('success_probability');
    const [objectiveActor, setObjectiveActor] = useState('');
    const [damage, setDamage] = useState(emptyDamage);
    const [report, setReport] = useState<Report>();
    const [selected, setSelected] = useState<number>();
    const [applied, setApplied] = useState<{ before: Draft; after: Draft }>();
    const [pending, setPending] = useState(false);
    const [message, setMessage] = useState('');
    const current = useRef({draft,session});
    current.current = {draft,session};
    const blocked = busy || pending;
    const owners = (inventory?.characters ?? []).flatMap(({position,characterId}) => {
        const owner = session?.result.characters.find(row => row.position === position);
        return owner?.contentId ? [{ ...owner, id: characterId }] : [];
    });
    const ownerFor = (id?: string | null) => owners.find(row => row.id === id);
    const label = (id?: string | null) => {
        const owner = ownerFor(id);
        return owner ? (owner.name ?? owner.contentId) + ' · 보유 ' + owner.position : '—';
    };
    const labelItem = (id: string | null) => {
        if (id === null) return '비우기';
        const item = items.find(row => row.itemId === id);
        return item ? [`장비 ${items.indexOf(item) + 1}`, item.set, item.stars ? item.stars + '★' : undefined,
            item.enhancement === null ? undefined : '+' + item.enhancement, item.equippedTo ? label(item.equippedTo) : '미장착']
            .filter(Boolean).join(' · ') : '장비 인스턴스';
    };
    const candidateSlots = allies.filter(row => replacements[row.id]?.length).map(row => ({
        actorId: row.id, choices: replacements[row.id]
    }));
    const definitions = catalog?.units ?? [];
    const damageActors = draft.participants.map(row => ({id:row.id, team:row.team, name:display.actor(row.id),
        skills:definitions.find(unit => unit.id === row.definition)?.skills ?? []}));
    const available = owners.filter(row => (label(row.id) ?? '').toLocaleLowerCase('ko').includes(characterSearch.trim().toLocaleLowerCase('ko')));
    const actorOfSlot = slotActor && allies.some(row => row.id === slotActor) ? slotActor : allies[0]?.id;
    const chosen = report?.response.candidates.find(row => row.index === selected);
    const goalSignature = JSON.stringify(goal);
    const stale = report && (report.before !== draft || report.session !== session || !sameDocuments(report.request.documents,documents) || report.goalSignature !== goalSignature);
    const undo = applied?.after === draft;
    const invalidate = () => { setReport(undefined); setSelected(undefined); setMessage(''); };
    function configure(action: () => void) { invalidate(); action(); }
    function requiredContent() {
        return [...new Set(candidateSlots.flatMap(row => row.choices))].map(id => {
            const owner = ownerFor(id);
            if (!owner?.contentId) throw new Error('현재 인벤토리의 보유 캐릭터를 선택하세요.');
            return { definition: owner.contentId, gear: owner.sharedEquipment?.filter(id => owner.equipment.includes(id)) };
        });
    }
    async function prepareContent() {
        if (!session || blocked) return;
        setPending(true);
        try {
            if (!await loadContent(requiredContent())) throw new Error('후보 콘텐츠를 준비하지 못했습니다.');
            setMessage('후보 콘텐츠를 확인했습니다.');
        } catch (error) { setMessage((error as Error).message); }
        finally { setPending(false); }
    }
    async function submit(event?: FormEvent) {
        event?.preventDefault();
        if (!goal || !documents || !session || !catalog || blocked) return;
        invalidate();
        try {
            if (!allies.length || allies.some(row => ownerFor(mapping[row.id])?.contentId !== row.definition) ||
                new Set(allies.map(row => mapping[row.id])).size !== allies.length)
                throw new Error('비교 기준의 모든 아군을 서로 다른 보유 인스턴스와 연결하세요.');
            if (slots.some(slot => !allies.some(actor => actor.id === slot.actorId))) throw new Error('장비 교체 슬롯의 참가자를 확인하세요.');
            if (objective === 'damage' && !validDamage(damage.metric,damageActors,draft.teams)) throw new Error('피해 목적함수의 출처·대상과 구간을 확인하세요.');
            const build = (id: string, actor: Participant) => {
                const owner = ownerFor(id);
                if (!owner) throw new Error('현재 인벤토리의 보유 캐릭터를 선택하세요.');
                return withInitialConditions(ownedParticipant(owner, session.result.version, team, true), actor, catalog);
            };
            const baselineInstances = Object.fromEntries(allies.map(actor => [actor.id,mapping[actor.id]]));
            const baseActor = allies[0];
            // The Runtime requires a party slot, even for an unchanged party or a gear-only comparison.
            const party = (baseOnly: boolean): Request['party'] => ({
                teamId: team, duplicates: baseOnly ? 'instance' : duplicates, baselineInstances,
                slots: partySlots(draft,team,baseOnly || candidateSlots.length === 0
                    ? [{actorId:baseActor.id,candidates:[{id:'baseline',instance:mapping[baseActor.id],participant:baseActor,label:'기준'}]}]
                    : candidateSlots.map(row => ({actorId:row.actorId,candidates:row.choices.map((id,i) => ({
                        id:'candidate-'+(i+1),instance:id,label:label(id) ?? '후보',
                        participant:id === mapping[row.actorId] ? allies.find(actor => actor.id === row.actorId)! :
                            build(id,allies.find(actor => actor.id === row.actorId)!)
                    }))})),catalog,true)
            });
            const { files,version,overrides } = session.input;
            const budget = {maxCombinations:integer(combinations,1,128),maxNodes:integer(nodes,1,5000)};
            const actorId = objectiveActor || baseActor.id;
            const shared = { ...goal, op:'optimize_joint',documents, strategy, slots, party:party(false),
                evidenceDetail:'summary', minSuccess:probability(minimum), policy:actionPolicy(policy,draft),
                objective:objective === 'damage' ? damage : objective === 'success_probability' ? {kind:objective} : {kind:objective,actorId} };
            const parsed = jointRequest.parse(mode === 'seed' ? { ...shared, mode, budget, seeds:parseSeeds(seeds || draft.seed) }
                : { ...shared,mode,budget:{...budget,maxAttempts:integer(attempts,1,5000),maxSplits:integer(splits,0,1000)} });
            const request: Request = {...parsed,inventory:{files,version,overrides}};
            if (!event) { addBattle?.(request,draft); return; }
            setPending(true);
            const response = await run(request);
            if (!response) throw new Error('통합 최적화 실행에 실패했습니다. Runtime 오류를 확인하세요.');
            const baseline = await run({...request,party:party(true),slots:[],strategy:'joint',
                budget:{...request.budget,maxCombinations:1}});
            setReport({ response,baseline:baseline?.candidates[0],session,request,before:draft,goalSignature });
            setSelected(response.bestIndex ?? response.candidates[0]?.index);
        } catch (error) { setMessage((error as Error).message); }
        finally { setPending(false); }
    }
    async function apply() {
        if (!report || !chosen || chosen.loadoutStatus !== 'evaluatable' || !chosen.result || stale || undo || blocked || !catalog) return;
        setPending(true);
        setMessage('');
        try {
            const after = await assembleJointCandidate(report.request,report.before,report.session,chosen,catalog,account);
            if (current.current.draft !== report.before || current.current.session !== report.session)
                throw new Error('재조립 중 편성 또는 인벤토리가 바뀌었습니다. 다시 평가하세요.');
            updateDraft(after); setApplied({before:report.before,after});
        } catch (error) { setMessage((error as Error).message); }
        finally { setPending(false); }
    }
    function summary(row?: Row) {
        if (!row) return '비교 불가';
        const result = row.result;
        const evidence = result?.evidence;
        return [fit[row.loadoutStatus], result && verdicts[result.verdict],
            result?.objective && '목적값 ' + exact(result.objective),
            evidence && evidence.kind !== 'error' && '성공률 ' + exact(evidence.successLowerBound) + '–' + exact(evidence.successUpperBound)]
            .filter(Boolean).join(' · ');
    }
    return <details className="growth-battle">
        <summary>파티·장비 통합 최적화</summary>
        {accountConsent}
        {!inventory ? <p>보유 캐릭터와 장비 인벤토리가 필요합니다. <Button size="compact" type="button" onClick={openAccount}>내 계정 자료 열기</Button></p> : <>
        <form onSubmit={event => void submit(event)}>
            <fieldset disabled={blocked}>
                <label>탐색 진영<select aria-label="통합 탐색 진영" value={team} onChange={e => configure(() => {
                    setTeam(e.target.value);setSlots([]);setSlotActor('');setObjectiveActor('');
                })}>{draft.teams.map(id => <option key={id} value={id}>{display.team(id)}</option>)}</select></label>
                <label>보유 캐릭터 검색<input aria-label="보유 캐릭터 검색" type="search" value={characterSearch} onChange={e=>setCharacterSearch(e.target.value)}/></label>
                {allies.map(actor => <fieldset key={actor.id}>
                    <legend>{display.actor(actor.id)}</legend>
                    <label>비교 기준<select aria-label={actor.id+' 기준 보유 인스턴스'} value={mapping[actor.id] ?? ''} onChange={e=>configure(() => setMapping({...mapping,[actor.id]:e.target.value}))}>
                        <option value="">인스턴스 선택</option>{owners.filter(row=>row.contentId===actor.definition).map(row=><option key={row.id} value={row.id}>{label(row.id)}</option>)}
                    </select></label>
                    <p>{replacements[actor.id]?.length || 0}개 교체 후보 · 선택하지 않으면 유지</p>
                    <ul>{available.map(row => <li key={row.id}><label><input type="checkbox" checked={replacements[actor.id]?.includes(row.id) ?? false}
                        onChange={event => configure(() => setReplacements({...replacements,[actor.id]:toggle(replacements[actor.id] ?? [],row.id,event.target.checked)}))}/>
                        {label(row.id)}{!row.complete && ' (부분 조립)'}</label></li>)}</ul>
                </fieldset>)}
                <Button type="button" size="compact" variant="outline" onClick={() => void prepareContent()}>교체 후보 콘텐츠 준비</Button>
                <label>중복 제한<select aria-label="중복 제한" value={duplicates} onChange={e=>configure(()=>setDuplicates(e.target.value as typeof duplicates))}>
                    <option value="instance">보유 인스턴스별</option><option value="definition">캐릭터 정의별</option></select></label>
                <p>추가한 슬롯만 교체합니다. 나머지 장비는 원래 소유자에 고정됩니다.</p>
                <label>장비 참가자<select aria-label="장비 참가자" value={actorOfSlot ?? ''} onChange={e=>setSlotActor(e.target.value)}>
                    {allies.map(row=><option key={row.id} value={row.id}>{display.actor(row.id)}</option>)}</select></label>
                <label>장비 슬롯<select aria-label="장비 슬롯" value={gearSlot} onChange={e=>setGearSlot(e.target.value as typeof gearSlot)}>
                    {Object.entries(gearSlots).map(([id,title])=><option key={id} value={id}>{title}</option>)}</select></label>
                <Button type="button" size="compact" disabled={!actorOfSlot || slots.length>=12 || slots.some(row=>row.actorId===actorOfSlot&&row.slot===gearSlot)}
                    onClick={()=>configure(()=>{ if(actorOfSlot) setSlots([...slots,{actorId:actorOfSlot,slot:gearSlot,candidates:[null]}]); })}>장비 교체 슬롯 추가</Button>
                <label>장비 후보 검색<input aria-label="장비 후보 검색" type="search" value={itemSearch} onChange={e=>setItemSearch(e.target.value)}/></label>
                {slots.map((slot,i) => {
                    const id = slot.actorId + ':' + slot.slot;
                    const change = (item: string | null,value: boolean) => configure(() => setSlots(slots.map((row,j) => i===j?{...row,candidates:toggle(row.candidates,item,value)}:row)));
                    return <fieldset key={id}><legend>{display.actor(slot.actorId)} · {slotName(slot.slot)}</legend>
                        <Button type="button" size="compact" variant="ghost" onClick={()=>configure(()=>setSlots(slots.filter((_,j)=>i!==j)))}>슬롯 고정</Button>
                        <ul><li><label><input type="checkbox" checked={slot.candidates.includes(null)} onChange={e=>change(null,e.target.checked)}/> 비우기</label></li>
                        {items.filter(item=>normalizeSlot(item.slot)===slot.slot && labelItem(item.itemId).toLocaleLowerCase('ko').includes(itemSearch.trim().toLocaleLowerCase('ko')))
                            .map(item=><li key={item.itemId}><label><input type="checkbox" checked={slot.candidates.includes(item.itemId)}
                                onChange={e=>change(item.itemId,e.target.checked)}/>{labelItem(item.itemId)}</label></li>)}</ul>
                    </fieldset>;
                })}
                <label>탐색 방식<select aria-label="탐색 방식" value={strategy} onChange={e=>configure(()=>setStrategy(e.target.value as typeof strategy))}>{Object.entries(strategies).map(([id,name])=><option key={id} value={id}>{name}</option>)}</select></label>
                <label>평가 방식<select aria-label="평가 방식" value={mode} onChange={e=>configure(()=>setMode(e.target.value as typeof mode))}><option value="seed">Seed</option><option value="exact">Exact</option></select></label>
                {mode==='seed' && <label>Seed 목록<input aria-label="Seed 목록" value={seeds} placeholder={draft.seed} onChange={e=>configure(()=>setSeeds(e.target.value))}/></label>}
                <label>행동 정책<select aria-label="행동 정책" value={policy} onChange={e=>configure(()=>setPolicy(e.target.value as typeof policy))}>
                    <option value="first_legal">첫 합법 행동</option><option value="recorded">기록 행동</option><option value="priorities">빌더 행동 우선순위</option></select></label>
                <label>목적함수<select aria-label="목적함수" value={objective} onChange={e=>configure(()=>setObjective(e.target.value as typeof objective))}>
                    <option value="success_probability">목표 성공률</option><option value="attack">공격력</option><option value="speed">속도</option><option value="damage">누적 피해</option></select></label>
                {(objective==='attack'||objective==='speed') && <label>목적함수 참가자<select aria-label="목적함수 참가자" value={objectiveActor || allies[0]?.id || ''} onChange={e=>configure(()=>setObjectiveActor(e.target.value))}>
                    {allies.map(row=><option key={row.id} value={row.id}>{display.actor(row.id)}</option>)}</select></label>}
                {objective==='damage' && <DamageObjectiveEditor value={damage} change={value=>configure(()=>setDamage(value))} actors={damageActors} teams={draft.teams} labels={display}/>}
                <label>최소 성공률 (%)<input aria-label="최소 성공률 (%)" type="number" min="0.000001" max="100" step="any" value={minimum} onChange={e=>configure(()=>setMinimum(e.target.value))}/></label>
                <label>최대 후보 평가<input aria-label="최대 후보 평가" type="number" min="1" max="128" value={combinations} onChange={e=>configure(()=>setCombinations(e.target.value))}/></label>
                <details><summary>실행 예산</summary>
                    <label>최대 탐색 노드<input type="number" min="1" max="5000" value={nodes} onChange={e=>configure(()=>setNodes(e.target.value))}/></label>
                    {mode==='exact' && <><label>최대 시도<input type="number" min="1" max="5000" value={attempts} onChange={e=>configure(()=>setAttempts(e.target.value))}/></label>
                        <label>최대 분기<input type="number" min="0" max="1000" value={splits} onChange={e=>configure(()=>setSplits(e.target.value))}/></label></>}
                </details>
                {!goal && <p>목표·제약은 위의 분석 설정을 사용합니다.</p>}
                <Button type="submit" size="compact" disabled={!goal || !documents}>통합 최적화 실행</Button>{addBattle && <Button type="button" size="compact" disabled={!goal || !documents}
                    onClick={() => void submit()}>현재 시나리오를 공동 배정에 추가</Button>}
            </fieldset>
        </form>
        {message && <p role="status">{message}</p>}
        {report && <section aria-label="통합 최적화 결과">
            <p>전체 {report.response.candidateAssignments} · 평가 {report.response.evaluatedCount} · 미평가 {report.response.untested.length}
                {report.response.budgetExhausted ? ' · 예산 소진' : ''} · {report.response.isProvenOptimal ? '지정 범위에서 최적성 증명' : '최적성 미증명'}</p>
            <p>기준 편성 (계정 장착으로 조립): {summary(report.baseline)}</p>
            {report.response.bestIndex !== null && <p>최선 #{report.response.bestIndex+1}: {summary(report.response.candidates.find(row=>row.index===report.response.bestIndex))}
                {report.response.candidates.find(row=>row.index===report.response.bestIndex)?.loadoutStatus==='unconfirmed' && ' · 잠정 결과'}</p>}
            <label>평가 후보<select aria-label="평가 후보" value={selected ?? ''} onChange={e=>setSelected(Number(e.target.value))}>
                {report.response.candidates.map(row=><option key={row.index} value={row.index}>#{row.index+1} · {summary(row)}</option>)}</select></label>
            {chosen && <>
                <ul>{chosen.party.filter(row=>row.teamId===report.request.party.teamId).map(row=><li key={row.actorId}>
                    {display.actor(row.actorId)}: {label(report.request.party.baselineInstances?.[row.actorId])} → {label(row.instanceId)}
                </li>)}</ul>
                <ul>{chosen.gear.map(row=><li key={row.actorId+':'+row.slot}>{display.actor(row.actorId)} · {slotName(row.slot)}:{' '}
                    {labelItem(items.find(item=>item.equippedTo===report.request.party.baselineInstances?.[row.actorId] && normalizeSlot(item.slot)===row.slot)?.itemId ?? null)}
                    {' → '}{labelItem(row.itemId)}</li>)}</ul>
                {chosen.result && <ul>{Object.entries(chosen.result.stats).map(([actor,stats])=><li key={actor}>{display.actor(actor)}:{' '}
                    {(['attack','speed','max_hp','defense'] as const).map(field => `${field} ${report.baseline?.result?.stats[actor]?.[field] ?? '—'} → ${stats[field] ?? '—'}`).join(' · ')}
                </li>)}</ul>}
                <details><summary>검증 근거</summary>
                    <ul>{Object.entries(chosen.result ? chosen.result.specEvidence ?? {} : chosen.specEvidence).map(([actor,row])=><li key={actor}>
                        {display.actor(actor)} · {row.status} {row.diagnostics.join(', ')}</li>)}</ul>
                    {chosen.result?.evidence.kind==='error' && <p>{chosen.result.evidence.message}</p>}
                </details>
                {chosen.loadoutStatus!=='evaluatable' ? <p>위반 또는 미확인 조합은 적용하지 않습니다.</p> :
                    !chosen.result || chosen.result.evidence.kind==='error' ? <p>실행 오류가 있는 후보는 적용하지 않습니다.</p> :
                    !chosen.result.evaluationInputs ? <p>평가 입력 확인 정보가 없는 후보는 적용하지 않습니다.</p> :
                    !undo && <Button type="button" size="compact" disabled={blocked || !!stale} onClick={()=>void apply()}>후보를 빌더 편성에 적용</Button>}
                {stale && !undo && <p>현재 편성이나 콘텐츠가 바뀌었습니다. 다시 평가하세요.</p>}
            </>}
            {report.response.untested.length>0 && <details><summary>미평가 후보 보기</summary><ul>{report.response.untested.map(row=><li key={row.index}>
                #{row.index+1} · {row.party.filter(unit=>unit.teamId===report.request.party.teamId).map(unit=>label(unit.instanceId)).join(' / ')}
                {' · '}{row.gear.map(item=>slotName(item.slot)+': '+labelItem(item.itemId)).join(' / ')}
            </li>)}</ul></details>}
        </section>}
        {undo && <Button type="button" size="compact" disabled={blocked} onClick={()=>{if(applied) updateDraft(applied.before);setApplied(undefined);}}>통합 적용 원복</Button>}
        </>}
    </details>;
}
