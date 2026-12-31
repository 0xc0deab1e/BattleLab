import type { InverseProps } from './InverseAnalysis';
import type { OpponentWitness } from '../contracts/protocol';
import { useEffect, useMemo, useRef, useState } from 'react';
import { ArrowDown, ArrowUp, Copy, ListChecks, Plus, Trash2 } from 'lucide-react';
import { maxDslDocuments, type Catalog, type Document, type GearOptimizationRequest, type GearOptimizationResult, type ImportRequest, type InverseSearchRequest, type InverseSearchResult, type OuterplaneImport, type PartyOptimizationRequest, type PartyOptimizationResult } from '../contracts/protocol';
import { Badge, Button } from '../shared/ui';
import { checkDefinitions, libraryUse, readIndex, resolveLibrary, type LibraryUse } from '../content-library/library';
import { documentName, mergeDocuments, registry, type Registered } from '../content-library/manifest';
import { LibraryPicker } from '../content-library/Picker';
import { chainParticipants, draftSchema, emptyDraft, emptyParticipant, generateFighter, generateScenario, modeLibraryRoots, ownedParticipant, pveChainOpener, statFields, type BattleMode, type Draft, type Participant } from './draft';
import { GoalAnalysis, type GoalRequest, type GoalResult, type GoalSheet, type AnalysisTool } from './GoalAnalysis';
import { OwnedRoster } from './OwnedRoster';
import { JointAnalysis } from './JointAnalysis';
import { MultiPartyAnalysis } from './MultiPartyAnalysis';
import type { BattleInput } from './multiPartyModel';
import type { JointOptimizationRequest, JointOptimizationResult, MultiPartyOptimizationRequest, MultiPartyOptimizationResult } from '../contracts/protocol';
import { GearAnalysis, type GearSession } from './GearAnalysis';
import { PartyAnalysis } from './PartyAnalysis';
import { exact } from '../simulator/model';
import { notifyFailure } from '../shared/FailureToasts';
import { StatusRules } from './StatusRules';
import { analysisLabels, type StatusCategory } from './analysisLabels';
import { trainingDummy, trainingDummyDocument, trainingDummyId, trainingDummyName } from './training';
import { VirtualStats } from './VirtualStats';
import { SpecEvidence, type ScopedSpec } from './SpecEvidence';
import { ExperimentalSkills } from './ExperimentalSkills';
import { ExperimentalEquipment } from './ExperimentalEquipment';
import { BulkSkillLevels } from './BulkSkillLevels';
import { WorkbenchDrawer, type Resource } from './WorkbenchDrawer';
import { CharacterChooser, type Destination } from './CharacterChooser';

import {cardCharacter} from './assembledCard';
import { GrowthBattle, type BattleCandidate, type ComparisonBattle } from './GrowthBattle';
import type { Comparison } from '../workspace/model';
import { OpponentAnalysis } from './OpponentAnalysis';
import type { PvpArchive } from './pvpRecord';
import { PvpLobbyAnalysis } from './PvpLobbyAnalysis';
import type { OpponentEvaluationRequest, OpponentEvaluationResult, OpponentTeamSpecRequest, OpponentTeamSpecResult } from '../contracts/protocol';
import { OpponentLineup } from './OpponentLineup';
import { PveOpenings } from './PveOpenings';
import { effectiveWeaknessGauge } from './draft';
import { ScenarioMatrix } from './ScenarioMatrix';
import type {CardBatch} from './AssembledCards';

type Props = {
    documents: Document[]; busy: boolean;
    draft: Draft; setDraft: React.Dispatch<React.SetStateAction<Draft>>; draftWarning?: string;
    screen: 'builder' | 'analysis' | Resource | 'none'; loadedWorkspace?: { draft: Draft };
    sheet: GoalSheet; setSheet: React.Dispatch<React.SetStateAction<GoalSheet>>;
    enterAnalysis: () => void; accountConsent?: React.ReactNode;
    validation: string; validated: Document[] | null;
    catalogRequest: (documents: Document[]) => Promise<Catalog | undefined>;
    analyze: (request: GoalRequest) => Promise<GoalResult | undefined>;
    evaluateOpponents: (request: OpponentEvaluationRequest) => Promise<OpponentEvaluationResult | undefined>;
    evaluateLobby: (request: OpponentTeamSpecRequest) => Promise<OpponentTeamSpecResult | undefined>;
    recordLobby: (record: PvpArchive) => void;
    openOpponentWitness: (witness: OpponentWitness) => void;
    compareBatch: (documents: Document[]) => Promise<ComparisonBattle>;
    compareGoal: (request: GoalRequest) => Promise<GoalResult | undefined>;
    openComparison: (value: Comparison) => void;
    battleBoundaries: InverseProps['boundaryRun'];
    invert: (request: InverseSearchRequest) => Promise<InverseSearchResult | undefined>;
    optimizeMultiParty: (request: MultiPartyOptimizationRequest) => Promise<MultiPartyOptimizationResult | undefined>;
    optimizeJoint: (request: JointOptimizationRequest) => Promise<JointOptimizationResult | undefined>;
    optimizeGear: (request: GearOptimizationRequest) => Promise<GearOptimizationResult | undefined>;
    optimizeParty: (request: PartyOptimizationRequest) => Promise<PartyOptimizationResult | undefined>;
    accountRequest: (request: ImportRequest) => Promise<OuterplaneImport | undefined>;
    execute: (documents: Document[], op: 'validate' | 'prepare' | 'batch', library?: LibraryUse) => void;
    openSource: (location: Catalog['units'][number]['location'], source?: Document) => void;
    importContent: (documents: Document[]) => string;
    importGenerated: (documents: Document[], library?: LibraryUse) => void;
};
export function download(file: string, source: string | Blob) {
    try {
        const href = URL.createObjectURL(typeof source === 'string' ? new Blob([source], { type: 'text/plain;charset=utf-8' }) : source);
        setTimeout(() => URL.revokeObjectURL(href), 1000);
        const link = document.createElement('a');
        link.href = href; link.download = file; link.click();
        return '';
    } catch {
        const message = `${file}을 내보내지 못했습니다. 브라우저의 다운로드 설정을 확인하세요.`;
        notifyFailure(message);
        return message;
    }
}
const labels = { none: '대상 입력 없음', select: '대상 선택', unrestricted: '자유 선택', conditional: '전투 상태에 따라 결정' } as const;

export function Builder(props: Props) {
    const { draft, setDraft, screen, loadedWorkspace } = props;
    const [warning, setWarning] = useState(props.draftWarning ?? '');
    const [drawer, setDrawer] = useState<Resource>();
    const [preferredDestination, setPreferredDestination] = useState<string>();
    const [equipmentShortcut, setEquipmentShortcut] = useState(0);
    const advanced = useRef<HTMLDetailsElement>(null);
    useEffect(() => {
        if(equipmentShortcut && advanced.current) {
            advanced.current.open = true;
            const link = advanced.current.querySelector('summary');
            link?.scrollIntoView({block:'start'});
        }
    }, [equipmentShortcut]);
    const [tool, setTool] = useState<AnalysisTool>('goal');
    const origin = useRef<HTMLElement | null>(null);
    function openResource(resource: Resource, preferred?: string) {
        setPreferredDestination(preferred);
        origin.current = document.activeElement instanceof HTMLElement ? document.activeElement : null;
        setDrawer(resource);
    }
    function closeResource() {
        setDrawer(undefined);
        requestAnimationFrame(() => {
            if (origin.current?.isConnected) origin.current.focus();
            else document.querySelector<HTMLElement>('.analysis-workbench nav [aria-pressed="true"]')?.focus();
        });
    }
    function reportFailure(message: string) { setWarning(message); notifyFailure(message); }
    function inspectSource(location: Catalog['units'][number]['location'], source?: Document) {
        setDrawer(undefined);
        props.openSource(location, source);
    }
    const [roster, setRoster] = useState<OuterplaneImport>();
    const [gearSession, setGearSession] = useState<GearSession>();
    const [multiBattles, setMultiBattles] = useState<BattleInput[]>([]);
    const [gearRevision, setGearRevision] = useState(0);
    const [projected, setProjected] = useState<BattleCandidate>();
    const [comparedOwned, setComparedOwned] = useState<Participant>();
    const [specReport, setSpecReport] = useState<ScopedSpec>();
    const [catalog, setCatalog] = useState<Catalog>();
    const [publicEntries, setPublicEntries] = useState<Map<string, Registered>>();
    useEffect(() => {
        let active = true;
        void readIndex().then(index => {
            if (active) setPublicEntries(new Map([...registry(index.packs).registered.values()]
                .map(record => [record.entry.kind + '/' + record.entry.id, record])));
        }).catch(() => { /* The picker reports discovery failures; manual definitions still work. */ });
        return () => { active = false; };
    }, []);
    const [from, setFrom] = useState<Document[]>();
    const [library, setLibrary] = useState<LibraryUse>();
    const [libraryDocuments, setLibraryDocuments] = useState<Document[]>([]);
    const [loadedRoots, setLoadedRoots] = useState('');
    const [loadedDummy, setLoadedDummy] = useState(false);
    const [loading, setLoading] = useState(false);
    const [opening, setOpening] = useState(false);
    const inFlight = useRef(false);
    const openAccount = () => openResource('account');
    const openCatalog = () => openResource('catalog');
    const latest = useRef(draft);
    latest.current = draft;
    const latestDocuments = useRef(props.documents);
    latestDocuments.current = props.documents;
    const roots = draft.libraryRoots ?? [];
    const supply = JSON.stringify(modeLibraryRoots(draft.mode, roots));
    const hasDummy = draft.participants.some(row => row.preset === 'training-dummy-v1');
    const busy = props.busy || loading || opening;
    const [definition, setDefinition] = useState('');
    const [selected, setSelected] = useState(0);
    const teams = draft.teams.length === 1 ? [...draft.teams, draft.teams[0] === 'red' ? 'blue' : 'red'] : draft.teams;
    const unsupported = draft.teams.length > 2 || draft.participants.some(row => !draft.teams.includes(row.team) ||
        draft.participants.filter(other => other.team === row.team).length > 4);
    const current = draft.participants[selected];
    const detail = catalog?.units.find(unit => unit.id === definition);
    const config = catalog?.units.find(unit => unit.id === current?.definition);
    const stale = !from || from.length !== props.documents.length || !from.every((doc, index) =>
        doc.file === props.documents[index].file && doc.source === props.documents[index].source) || loadedRoots !== supply || loadedDummy !== hasDummy;
    const projection = useMemo(() => {
        if (!catalog) return {};
        try {
            const reserved = props.documents.map(doc => doc.file);
            const doc = generateScenario({ ...draft, actions: [] }, catalog, reserved);
            if (!draft.actions.length) return { doc };
            try { return { doc, plan: generateScenario(draft, catalog, reserved) }; }
            catch (error) { return { doc, planProblem: (error as Error).message }; }
        } catch (error) { return { problem: (error as Error).message }; }
    }, [draft, catalog, props.documents]);
    const generated = projection.plan ?? projection.doc;
    const exceedsGeneratedLimit = Boolean(catalog && catalog.documents.length + 1 > maxDslDocuments);
    const canGenerate = catalog && !stale && !exceedsGeneratedLimit;
    const executionSet = canGenerate && projection.doc ? [...catalog.documents, projection.doc] : undefined;
    const planSet = canGenerate && projection.plan ? [...catalog.documents, projection.plan] : undefined;
    const isValidated = executionSet && props.validated?.length === executionSet.length && executionSet.every((row, i) =>
        row.file === props.validated?.[i].file && row.source === props.validated?.[i].source);

    useEffect(() => {
        if (loadedWorkspace) { setSelected(0); setWarning('저장한 편성을 열었습니다. 참가자와 시작 조건을 확인하세요.'); }
    }, [loadedWorkspace]);
    useEffect(() => { if (props.draftWarning) setWarning(props.draftWarning); }, [props.draftWarning]);

    async function refresh(nextRoots = roots, selectedRef?: string, addParticipant = false, source?: Participant, retainRoots = false, synthetic?: Participant, ready?: (catalog: Catalog, provenance?: LibraryUse) => void, destination?: string) {
        if (inFlight.current || props.busy) return false;
        inFlight.current = true; setLoading(true); setWarning('');
        const documents = props.documents;
        try {
            const suppliedRoots = modeLibraryRoots(draft.mode, nextRoots);
            const resolved = suppliedRoots.length ? await resolveLibrary(suppliedRoots) : undefined;
            const includeDummy = hasDummy || synthetic?.preset === 'training-dummy-v1';
            const suppliedDocuments = [...(resolved?.documents ?? []), ...(includeDummy ? [trainingDummyDocument] : [])];
            const combined = mergeDocuments(documents, suppliedDocuments);
            const reply = await props.catalogRequest(combined);
            if (!reply) return false;
            if (resolved) checkDefinitions(reply, resolved.entries);
            if (latestDocuments.current !== documents || JSON.stringify(latest.current.libraryRoots ?? []) !== JSON.stringify(roots)
                || (latest.current.mode ?? 'custom') !== (draft.mode ?? 'custom')
                || latest.current.participants.some(row => row.preset === 'training-dummy-v1') !== hasDummy) {
                reportFailure('편성에 사용할 자료가 바뀌었습니다. 다시 추가하세요.');
                return false;
            }
            const selectedUnit = resolved?.entries.find(item => item.ref === selectedRef && item.entry.kind === 'unit');
            if (addParticipant && selectedRef && !selectedUnit) {
                reportFailure('이 캐릭터의 전투 정의를 찾지 못했습니다.');
                return false;
            }
            setCatalog(reply);
            setFrom(documents);
            setLoadedRoots(JSON.stringify(suppliedRoots));
            setLoadedDummy(includeDummy);
            setLibrary(resolved && libraryUse(resolved.index, resolved.entries));
            setLibraryDocuments(resolved?.documents ?? []);
            setDefinition(selectedUnit?.entry.id ?? (reply.units.some(unit => unit.id === definition) ? definition :
                reply.units.find(unit => !includeDummy || unit.id !== trainingDummyId)?.id ?? ''));
            if (selectedRef) {
                const updated = { ...latest.current, libraryRoots: nextRoots };
                if (addParticipant && selectedUnit) append(updated, selectedUnit.entry.id, source,
                    reply.units.find(unit => unit.id === selectedUnit.entry.id)?.growthRange?.[0], destination);
                else setDraft(updated);
            } else if (synthetic) {
                const base = latest.current;
                if (base.participants.filter(row => row.team === synthetic.team).length >= 4) {
                    reportFailure('진영마다 최대 네 명까지 편성할 수 있습니다.'); return false;
                }
                append(base, synthetic.definition, synthetic);
            } else if (retainRoots) setDraft({ ...latest.current, libraryRoots: nextRoots });
            ready?.(reply, resolved && libraryUse(resolved.index, resolved.entries));
            return true;
        } catch (error) { reportFailure(error instanceof Error ? error.message : String(error)); return false; }
        finally { inFlight.current = false; setLoading(false); }
    }
    function loadPartyContent(definition: string, gear: string[] = []) {
        return loadPartyPresetContent([{ definition, gear }]);
    }
    async function loadPartyPresetContent(builds: { definition: string; gear?: string[] }[]) {
        const units = new Set(catalog?.units.map(unit => unit.id));
        const gear = new Set(catalog?.equipment.map(item => item.id));
        const missing = [...new Set(builds.map(build => build.definition))].filter(id => !units.has(id))
            .map(id => ({ kind: 'unit', id })).concat(
                [...new Set(builds.flatMap(build => build.gear ?? []))].filter(id => !gear.has(id)).map(id => ({ kind: 'equipment', id })));
        if (missing.length === 0) return stale ? refresh() : true;
        const index = await readIndex();
        const entries = [...registry(index.packs).registered.values()];
        const refs = missing.map(row => {
            const entry = entries.find(found => found.entry.kind === row.kind && found.entry.id === row.id);
            if (!entry) throw new Error(`콘텐츠 라이브러리에 ${row.id} 정의가 없습니다.`);
            return entry.ref;
        });
        return refresh([...new Set([...roots, ...refs])], undefined, false, undefined, true);
    }
    async function prepareGrowthReplacement(definitionId: string) {
        const before = latest.current;
        const actor = before.participants[selected];
        if (!actor || actor.preset) return;
        const ref = publicEntries?.get('unit/' + definitionId)?.ref;
        const nextRoots = [...new Set([...(before.libraryRoots ?? []), ...(ref ? [ref] : [])])];
        await refresh(nextRoots, undefined, false, undefined, false, undefined, compiled => {
            const unit = compiled.units.find(row => row.id === definitionId);
            if (!unit || latest.current !== before) {
                reportFailure('교체할 캐릭터의 정의나 편성이 바뀌었습니다. 다시 선택하세요.');
                return;
            }
            const replacement = { ...emptyParticipant(actor.id, unit.id, actor.team),
                weaknessGauge: actor.weaknessGauge, initialWeaknessGauge: actor.initialWeaknessGauge };
            if (unit.growthRange) replacement.stats.growth = String(unit.growthRange[0]);
            setDraft({ ...before, libraryRoots: nextRoots,
                participants: before.participants.map(row => row === actor ? replacement : row) });
        });
    }
    function startBattle() {
        if (executionSet) { props.execute(executionSet, 'prepare', library); return; }
        const captured = draft;
        void refresh(roots, undefined, false, undefined, false, undefined, (compiled, provenance) => {
            if (latest.current !== captured || latestDocuments.current !== props.documents) { reportFailure('편성 또는 콘텐츠가 바뀌었습니다. 현재 입력으로 다시 시작하세요.'); return; }
            const scenario = generateScenario({ ...captured, actions: [] }, compiled, props.documents.map(doc => doc.file));
            if (compiled.documents.length + 1 > maxDslDocuments) throw new Error('전투에 사용할 콘텐츠 문서가 너무 많습니다.');
            props.execute([...compiled.documents, scenario], 'prepare', provenance);
        });
    }
    function runPartyBattle() {
        if (planSet) props.execute(planSet, 'batch', library);
        else if (executionSet) props.execute(executionSet, 'prepare', library);
    }
    function patch(next: Partial<Participant>) {
        setDraft(old => ({ ...old, participants: old.participants.map((p, i) => i === selected ? { ...p, ...next } : p) }));
    }
    function append(base: Draft, definitionId: string, source?: Participant, minimumGrowth?: number, target?: string) {
        const destination = source?.team ?? target ?? teams[0];
        if (unsupported || base.participants.filter(row => row.team === destination).length >= 4) {
            reportFailure('진영마다 최대 네 명까지 편성할 수 있습니다.'); return;
        }
        const used = new Set(base.participants.map(p => p.id));
        let n = 1;
        while (used.has('fighter-' + n)) n++;
        const id = 'fighter-' + n;
        setSelected(base.participants.length);
        const participant = emptyParticipant(id, definitionId, destination);
        if (minimumGrowth !== undefined) participant.stats.growth = String(minimumGrowth);
        setDraft({ ...base, teams, participants: [...base.participants, source ? { ...source, id } : participant] });
    }
    function add(source?: Participant, destination?: string) {
        if (source || detail) append(draft, definition, source, detail?.growthRange?.[0], destination);
    }
    function addFromCatalog(ref: string, destination: string) {
        if (inFlight.current || props.busy) return;
        const entry = [...(publicEntries?.values() ?? [])].find(row => row.ref === ref)?.entry;
        if (!entry) { reportFailure('이 캐릭터의 전투 정의를 찾지 못했습니다.'); return; }
        const compiled = !stale && roots.includes(ref) ? catalog?.units.find(unit => unit.id === entry.id) : undefined;
        if (compiled) append(latest.current, entry.id, undefined, compiled.growthRange?.[0], destination);
        else void refresh([...new Set([...roots, ref])], ref, true, undefined, false, undefined, undefined, destination);
    }
    const addCardBatch = async (cards: Parameters<CardBatch>[0], destination: string, opponent = false): ReturnType<CardBatch> => {
        const result: Awaited<ReturnType<CardBatch>> = {added:[],failures:[]};
        if(inFlight.current||props.busy)return {added:[],failures:['다른 작업이 끝난 뒤 다시 추가하세요.']};
        if(unsupported||!teams.slice(0,2).includes(destination)) return {added:[],failures:['선택한 진영을 사용할 수 없습니다.']};
        const index = await readIndex();
        const content = registry(index.packs).registered;
        if (opponent && latest.current.participants.some(row => row.team === destination))
            return {added:[],failures:['적군 편성을 먼저 비우세요.']};
        const candidates = cards.flatMap((card,index)=>{
            const unit=content.get('outerplane/'+card.content.definition);
            const name=unit?.entry.localizedNames?.ko??unit?.entry.name??card.content.definition;
            try {
                if(unit?.entry.kind!=='unit')throw new Error('현재 도감에 없는 캐릭터입니다.');
                if (opponent && unit.pack.version !== card.content.version)
                    throw new Error('상대 카드의 콘텐츠 버전이 현재 도감과 일치하지 않습니다.');
                const participant=ownedParticipant(cardCharacter(card,name),card.dataVersion,destination,true);
                const shared=(participant.sharedEquipment??[]).map(id=>'outerplane/'+id);
                if(shared.some(ref=>content.get(ref)?.entry.kind!=='equipment'))throw new Error('필요한 공통 장비 정의를 찾지 못했습니다.');
                return [{participant,name,index,refs:[unit.ref,...shared]}];
            } catch(error){result.failures.push(name+': '+(error instanceof Error?error.message:String(error)));return [];}
        });
        if(!candidates.length || (opponent && result.failures.length))return result;
        const remaining=(base:Draft)=>4-base.participants.filter(row=>row.team===destination).length;
        if(candidates.length>remaining(latest.current)){
            result.failures.push('선택한 진영에 자리가 부족합니다. 편성할 카드를 줄이세요.');
            return result;
        }
        const before=latest.current;
        const nextRoots=[...new Set([...(before.libraryRoots??[]),...candidates.flatMap(c=>c.refs)])];
        function commit(compiled:Catalog) {
            const base=latest.current;
            if(base!==before || remaining(base)<candidates.length){
                result.failures.push('편성이 바뀌었습니다. 선택한 카드를 다시 추가하세요.');
                return;
            }
            if(compiled.documents.length+1>maxDslDocuments){
                result.failures.push('전투에 사용할 콘텐츠 문서가 너무 많습니다.');
                return;
            }
            const used=new Set(base.participants.map(p=>p.id));
            const added:Participant[]=[];
            let n=1;
            for(const {participant,name,index} of candidates){
                try {
                    while(used.has('fighter-'+n))n++;
                    const next={...participant,id:'fighter-'+n};
                    // Check the full per-character execution input, not just card-file shape.
                    generateFighter(next,compiled);
                    used.add(next.id);added.push(next);result.added.push(index);
                } catch(error){result.failures.push(name+': '+(error instanceof Error?error.message:String(error)));}
            }
            if (opponent && result.failures.length) { result.added = []; return; }
            if(added.length){
                setSelected(base.participants.length);
                const updated={...base,teams,participants:[...base.participants,...added],libraryRoots:nextRoots};
                latest.current=updated;
                setDraft(updated);
            }
        }
        if(catalog&&!stale&&JSON.stringify(roots)===JSON.stringify(nextRoots))commit(catalog);
        else if(!await refresh(nextRoots,undefined,false,undefined,false,undefined,commit)){
            result.failures.push('편성에 필요한 콘텐츠를 확인하지 못했습니다. 기존 편성은 변경하지 않았습니다.');
        }
        return result;
    };
    function move(delta: number) {
        const list = [...draft.participants];
        let destination = selected + delta;
        while (list[destination] && list[destination].team !== current?.team) destination += delta;
        if (!list[destination]) return;
        [list[selected], list[destination]] = [list[destination], list[selected]];
        setDraft({ ...draft, participants: list }); setSelected(destination);
    }
    function updateAction(index: number, field: 'actor' | 'skill' | 'targets' | 'burst', value: string) {
        setDraft({ ...draft, actions: draft.actions.map((action, i) =>
            index === i ? { ...action, [field]: value, ...(field === 'actor' ? { skill: '' } : {}) } : action) });
    }
    const defaults = config?.defaults;
    const defaultStats: Partial<Record<typeof statFields[number][0], string>> = {
        speed: defaults?.speed, max_hp: defaults?.maxHp.toString(), hp: current?.stats.max_hp || defaults?.maxHp.toString(),
        attack: defaults?.attack.toString() ?? '0', defense: defaults?.defense.toString() ?? '0', gauge: '0', ap: '0', growth: String(config?.growthRange?.[0] ?? 0),
        effectiveness: exact(defaults?.effectiveness), resilience: exact(defaults?.resilience),
        critical_rate: exact(defaults?.criticalRate), critical_damage: exact(defaults?.criticalDamage),
        penetration: exact(defaults?.penetration), damage_increase: exact(defaults?.damageIncrease),
        damage_reduction: exact(defaults?.damageReduction), critical_damage_reduction: exact(defaults?.criticalDamageReduction),
        final_damage_increase: exact(defaults?.finalDamageIncrease), final_damage_reduction: exact(defaults?.finalDamageReduction)
    };
    const baselineFields = new Set(['speed', 'max_hp', 'hp', 'attack', 'defense', 'gauge', 'ap', 'growth']);
    function statField([key, label]: typeof statFields[number]) {
        if (!current) return null;
        const inherited = defaultStats[key];
        const required = !inherited && (key === 'speed' || key === 'max_hp');
        if (key === 'growth' && config?.growthRange) {
            const [minimum, maximum] = config.growthRange;
            const value = current.stats.growth || String(minimum);
            const chooseGrowth = (growth: string) => patch({ stats: { ...current.stats, growth } });
            if (maximum - minimum > 30) {
                return <label key={key}>{label}<input aria-label={label} type="number" min={minimum} max={maximum}
                    disabled={!!current.imported} value={value} onChange={e => chooseGrowth(e.target.value)}/><small>편성 범위 {minimum}~{maximum}성</small></label>;
            }
            const choices = Array.from({ length: maximum - minimum + 1 }, (_, index) => String(minimum + index));
            return <label key={key}>{label}<select aria-label={label} disabled={!!current.imported} value={value} aria-invalid={!choices.includes(value)}
                onChange={e => chooseGrowth(e.target.value)}>
                {!choices.includes(value) && <option value={value} disabled>{value} · 범위 초과</option>}
                {choices.map(level => <option key={level} value={level}>{level}성</option>)}
            </select><small>태생 {minimum}성</small></label>;
        }
        return <label key={key}>{label}<input required={required} value={current.stats[key] ?? ''} placeholder={required ? '필수' : inherited ?? '생략'}
            disabled={!!current.imported && !['gauge', 'ap'].includes(key)}
            onChange={e => patch({ stats: { ...current.stats, [key]: e.target.value } })}/>
            <small>{required ? '직접 입력' : `선택 · 적용 ${current.stats[key] || inherited || '기본값'}`}</small></label>;
    }
    const sideLabel = (id: string) => (id === teams[0] ? '아군' : id === teams[1] ? '적군' : id);
    const destinations: Destination[] = teams.slice(0,2).map(id => {
        const count = draft.participants.filter(row => row.team === id).length;
        return {id, label:sideLabel(id), count, canAdd:!unsupported && count < 4};
    });
    const chooserDestinations = drawer && preferredDestination && destinations[1]?.id === preferredDestination
        ? [destinations[1], destinations[0]] : destinations;
    const capacity = <div className="builder-tools lineup-capacity" aria-label="진영별 편성 인원">
        {destinations.map(side => <Badge key={side.id}>{side.label} {side.count}/4</Badge>)}
    </div>;
    const nameOf = (id: string) => id === trainingDummyId ? trainingDummyName
        : publicEntries?.get('unit/' + id)?.entry.localizedNames?.ko ?? publicEntries?.get('unit/' + id)?.entry.name ?? library?.entries.find(row => row.kind === 'unit' && row.id === id)?.name ?? id;
    const actorName = (row: Participant) => nameOf(row.definition);
    // Require the loaded registered document as well as the validated definition and ID.
    // A custom document reusing a public ID must not inherit its presentation metadata.
    const publicDefinition = (kind: 'unit' | 'status', id: string, file?: string) => {
        const record = publicEntries?.get(kind + '/' + id);
        return record && documentName(record.pack, record.entry.file) === file
            && libraryDocuments.some(source => source.file === file) ? record.entry : undefined;
    };
    const statusNames = new Map<string, string>();
    const statusCategories = new Map<string, StatusCategory>();
    for (const status of catalog?.statuses ?? []) {
        const entry = publicDefinition('status', status.id, status.location.file);
        const name = entry?.localizedNames?.ko;
        if (name) statusNames.set(status.id, name);
        if (entry?.statusCategory) statusCategories.set(status.id, entry.statusCategory);
    }
    const goalActors = draft.participants.map(row => {
        const unit = catalog?.units.find(unit => unit.id === row.definition);
        return { id: row.id, team: row.team, name: nameOf(row.definition), skills: unit?.skills ?? [],
            skillNames: publicDefinition('unit', row.definition, unit?.location.file)?.skillNames };
    });
    const skillName = (id: string) => (current && publicDefinition('unit', current.definition, config?.location.file)?.skillNames?.[id]) ?? id;
    const goalLabels = analysisLabels(goalActors, statusNames, draft.teams);
    const chainAvailable = !!catalog && !stale && chainParticipants(draft, catalog).length > 0;
    const supplied = stale ? [] : libraryDocuments.filter(doc => !props.documents.some(row => row.file === doc.file));
    return <div className="builder">
        <div hidden={screen === 'none' || !!drawer}>
            {warning && <p className="notice" role="status">{warning}</p>}
        </div>
        <div hidden={screen !== 'builder'}>
        <div className="kifu-controls"><Button size="compact" variant="outline" disabled={busy} onClick={() => {
            if (draft.participants.length && !window.confirm('현재 편성을 지우고 새 편성을 시작하시겠습니까?')) return;
            setDraft(emptyDraft); setSelected(0); setWarning('');
        }}>새 편성</Button>
            <Button size="compact" variant="outline" onClick={openCatalog}>도감에서 추가</Button>
            <Button size="compact" variant="outline" onClick={openAccount}>보유에서 추가</Button>
            <Button size="compact" variant="outline" disabled={busy} onClick={() => void refresh()}>콘텐츠 검증</Button>
            <Button size="compact" variant="outline" onClick={props.enterAnalysis}>현재 편성 분석</Button>
        </div>
        {screen === 'builder' && <PveOpenings busy={busy} execute={props.execute} openEditor={props.importGenerated} analyze={props.analyze}
            owned={{ draft, catalog: canGenerate ? catalog : undefined, analyze: props.compareGoal, simulate: props.compareBatch,
                openComparison: props.openComparison, restore: setDraft }}/>}
        <ScenarioMatrix draft={draft} catalog={executionSet ? catalog : undefined}
            documents={projection.planProblem ? undefined : planSet ?? executionSet} editorDocuments={props.documents} sheet={props.sheet} busy={busy}
            simulate={props.compareBatch} analyze={props.compareGoal} open={props.openComparison}
            restore={setDraft} openEditor={props.importGenerated} replay={input => props.execute(input, 'batch')}/>
        {unsupported && <p className="notice" role="alert">기본 편성은 두 진영과 진영당 최대 네 명을 지원합니다. 원래 팀과 참가자는 보존됩니다.</p>}
        <div className="builder-grid">
            <section className="panel">
                <div className="panel-head"><h2><ListChecks/>전투 편성</h2><Badge>{draft.participants.length}명</Badge></div>
                <div className="builder-body">
                    {[...new Set([...teams, ...draft.participants.map(row => row.team)])].map((id, index) => <section className="roster-side" key={id}>
                    <div className="builder-tools"><h3>{sideLabel(id)} · {draft.participants.filter(row => row.team === id).length}/4</h3>
                        {index === 1 && <Button size="compact" variant="outline" disabled={busy || unsupported || draft.participants.filter(row => row.team === id).length >= 4}
                            onClick={() => void refresh(roots, undefined, false, undefined, false, trainingDummy(id))}>고체력 더미 추가</Button>}
                        {index < 2 && <Button size="compact" variant="outline" disabled={unsupported || draft.participants.filter(row => row.team === id).length >= 4}
                            onClick={() => openResource('catalog',id)}><Plus/>{sideLabel(id)} 캐릭터 추가</Button>}</div>
                    {index === 1 && <OpponentLineup team={id} nameOf={nameOf}
                        canAdd={!busy && !unsupported && !draft.participants.some(row => row.team === id)}
                        addBatch={(cards, side) => addCardBatch(cards, side, true)}/>}
                    <ol className="participant-order">{draft.participants.map((p, i) => p.team === id && <li key={i}>
                        <button type="button" data-current={selected === i} onClick={() => setSelected(i)}>
                            <span title={p.id}>{actorName(p)}</span>
                            {catalog && !catalog.units.some(unit => unit.id === p.definition) && <Badge tone="danger">정의 누락</Badge>}
                        </button>
                    </li>)}</ol></section>)}
                    {current && <div className="builder-tools">
                        <Button size="icon" variant="outline" aria-label="한 칸 위" disabled={!draft.participants.slice(0, selected).some(row => row.team === current.team)} onClick={() => move(-1)}><ArrowUp/></Button>
                        <Button size="icon" variant="outline" aria-label="한 칸 아래" disabled={!draft.participants.slice(selected + 1).some(row => row.team === current.team)} onClick={() => move(1)}><ArrowDown/></Button>
                        <Button size="compact" variant="outline" disabled={unsupported || draft.participants.filter(row => row.team === current.team).length >= 4} onClick={() => add(current)}><Copy/>객체 복제</Button>
                        <Button size="icon" variant="ghost" aria-label="참가 객체 제거" onClick={() => {
                            setSelected(Math.max(0, selected - 1));
                            setDraft({ ...draft, dailyGiftActor: draft.dailyGiftActor === current.id ? undefined : draft.dailyGiftActor,
                                participants: draft.participants.filter((_, i) => i !== selected) });
                        }}><Trash2/></Button>
                    </div>}
                </div>
            </section>
            <section className="panel">
                <div className="panel-head"><h2>참가 객체 설정</h2>{current && <Badge>{actorName(current)}</Badge>}</div>
                <div className="builder-body">{!current ? <p className="muted">참가 객체를 선택하세요.</p> : <>
                    <div className="builder-fields">

                        <label>진영<select value={current.team} disabled={unsupported} onChange={e => {
                            const destination = e.target.value;
                            setDraft({ ...draft, teams, participants: draft.participants.map((row, i) => i === selected ? { ...row, team: destination } : row) });
                        }}>{teams.map(id => <option key={id} value={id} disabled={id !== current.team && draft.participants.filter(row => row.team === id).length >= 4}>{sideLabel(id)}</option>)}</select></label>
                        <label>캐릭터 (필수)<select disabled={!!current.imported || !!current.preset} value={current.definition} onChange={e => patch({ definition: e.target.value, levels: {}, equipment: [], equipmentBaseline: undefined, equipmentRanks: undefined, sharedEquipment: undefined })}>
                            {!config && <option>{current.definition}</option>}
                            {catalog?.units.filter(unit => !!current.preset || !hasDummy || unit.id !== trainingDummyId).map(unit => <option key={unit.id} value={unit.id}>{nameOf(unit.id)}</option>)}</select></label>
                        {draft.mode === 'pve-observed' && <>
                            <label>최대 WG<input inputMode="numeric" placeholder="없음" value={effectiveWeaknessGauge(current)}
                                onChange={e => patch({ weaknessGauge: e.target.value, ...(!e.target.value && { initialWeaknessGauge: '' }) })}/></label>
                            {current.weaknessGauge !== undefined && <button type="button" onClick={() => patch({ weaknessGauge: undefined, initialWeaknessGauge: undefined })}>기본 WG로 복원</button>}
                            {(effectiveWeaknessGauge(current) || current.initialWeaknessGauge) && <label>초기 WG<input inputMode="numeric" placeholder="최대치에서 시작"
                                value={current.initialWeaknessGauge ?? ''} onChange={e => patch({ initialWeaknessGauge: e.target.value })}/></label>}
                        </>}
                        <label>속성<select value={current.element} onChange={e => patch({ element: e.target.value })}>
                            <option value="">기본값</option>{['neutral','fire','water','earth','light','dark'].map(x => <option key={x}>{x}</option>)}</select></label>
                    </div>
                    <details><summary>참가자 식별자와 고급 입력</summary>
                        <label>참가자 ID (필수)<input required value={current.id} onChange={e => patch({ id: e.target.value })}/></label>
                    </details>
                    {!config && <div className="builder-tools"><p className="muted">이 참가자에 사용할 전투 정의가 필요합니다.</p>
                        <Button size="compact" variant="outline" disabled={busy} onClick={openCatalog}>정의 불러오기</Button></div>}
                    {current.imported ? <details><summary>가져온 스탯과 성장 정보</summary>
                        <p>데이터 {current.imported.version.resource} · {current.imported.evidence} · {current.imported.complete ? '계산 완료' : '부분 결과 사용'}</p>
                        <p>Lv. {current.imported.progress.effectiveLevel} · {current.imported.progress.displayStars}성 · 내부 단계 {current.imported.progress.transcendence}</p>
                        {current.imported.gear.map((gear, i) => <p key={i}>{gear.name ?? gear.slot ?? gear.definitionId} · 강화 {gear.enhancement ?? '미확인'}</p>)}
                        {[...current.imported.diagnostics, ...current.imported.assumptions, ...current.imported.unsupported].map((note, i) => <p key={i}>{note}</p>)}
                    </details> : <div className="builder-tools"><Button size="compact" variant="outline" onClick={() => patch({ stats: {}, element: '' })}>스탯 기본값 복원</Button></div>}
                    {current.preset === 'training-dummy-v1' && <p className="muted">실험용 중립 상대입니다. 기본 최대 HP 100,000, 속도 1, 대상 없는 대기 스킬을 사용합니다. 실제 보스, 무한 HP 또는 턴 건너뛰기가 아닙니다.</p>}
                    {current.imported && <VirtualStats participant={current} patch={patch}/>}
                    {!current.preset && <SpecEvidence key={current.id + ':spec:' + gearRevision} actor={current}
                        session={gearSession} run={props.accountRequest} busy={busy} onResult={setSpecReport}
                        projectForBattle={setProjected} replace={(before, after) => {
                            if (latest.current.participants[selected] !== before) return false;
                            setComparedOwned(after);
                            setDraft(old => ({ ...old, participants: old.participants.map(p => p === before ? after : p) }));
                            return true;
                        }}/>}
                    {!current.preset && <GrowthBattle key={current.id + ':' + current.team} actor={current} draft={draft}
                        catalog={catalog} reserved={props.documents.map(doc => doc.file)} busy={busy} sheet={props.sheet}
                        simulate={props.compareBatch} analyze={props.compareGoal} open={props.openComparison}
                        useCandidate={lineup => { setDraft(lineup); props.enterAnalysis(); }}
                        projected={projected?.actor.id === current.id && projected.actor.definition === current.definition ? projected : undefined}
                        owned={comparedOwned} actorName={row => nameOf(row.definition)}
                        replacements={[...new Set([...(catalog?.units.map(row => row.id) ?? []),
                            ...[...(publicEntries?.values() ?? [])].filter(row => row.entry.kind === 'unit').map(row => row.entry.id)])]
                            .filter(id => id !== trainingDummyId).map(id => ({ id, name: nameOf(id) }))}
                        prepareReplacement={prepareGrowthReplacement} restore={setDraft}
                        knownRoster={roster ? new Set(roster.characters.flatMap(row => row.contentId ?? [])) : undefined}
                        draftReady={!!executionSet && !unsupported}
                        skillName={(actor, skill) => goalLabels.skill(actor, skill)}
                        contentReady={!!executionSet && !projection.planProblem && !unsupported}
                        versionCompatible={!current.imported || !gearSession || (current.imported.version.hash === gearSession.result.version.hash &&
                            current.imported.version.resource === gearSession.result.version.resource)}/>}
                    <div className="builder-fields">{statFields.filter(([key]) => baselineFields.has(key)).map(statField)}</div>
                    <details><summary>고급 전투 스탯</summary>
                        <div className="builder-fields">{statFields.filter(([key]) => !baselineFields.has(key)).map(statField)}</div>
                    </details>
                    <p className="muted">빈 값은 DSL 기본값을 사용합니다. 게이지는 100 기준 수치, 치명·피해 보정은 DSL 비율입니다.</p>
                    <details open><summary>강화·조건</summary>
                        {current.imported ? (config && <ExperimentalSkills key={current.id + ':' + config.id} participant={current} unit={config} nameOf={skillName}
                            patch={patch} notify={setWarning}/>) : <>
                        {config && <BulkSkillLevels key={current.id + ':' + config.id} participant={current} unit={config} nameOf={skillName} apply={(levels, count) => {
                            patch({ levels }); setWarning(`스킬 강화 ${count}개를 변경했습니다.`);
                        }}/>}
                        <div className="builder-fields">{config?.skills.filter(skill => skill.maxLevel > 1).map(skill => <label key={skill.id}>{skillName(skill.id)} 강화
                            <select aria-label={skillName(skill.id) + ' 강화'} disabled={!!current.imported} value={current.levels[skill.id] ?? ''} onChange={e => patch({ levels: { ...current.levels, [skill.id]: e.target.value } })}>
                                <option value="">기본 Lv 1</option>{Array.from({ length: skill.maxLevel - 1 }, (_, i) => <option key={i}>{i + 2}</option>)}
                            </select></label>)}</div>
                        </>}
                        <ExperimentalEquipment participant={current} unit={config} catalog={catalog?.equipment ?? []}
                            registeredOuterplane={!!publicDefinition('unit', current.definition, config?.location.file) && publicEntries?.get('unit/' + current.definition)?.pack.id === 'outerplane'}
                            patch={patch} openCatalog={() => { openCatalog(); setEquipmentShortcut(n => n+1); }}/>
                        {config?.unlocks.filter(gate => gate.kind === 'growth').map((gate,i) => <p className="muted" key={i}>{gate.value}성 스킬 효과 조건 <span title={gate.skillId}>({skillName(gate.skillId)})</span></p>)}
                    </details>
                    <StatusRules key={current.id} statuses={catalog?.statuses ?? []} names={statusNames} categories={statusCategories} immunity={current.immunity}
                        restrictions={current.restrictions} change={patch}/>
                </>}</div>
            </section>
        </div>
        <section className="panel builder-output">
            <div className="panel-head"><h2>시나리오 설정과 생성 DSL</h2><Badge>{generated?.file ?? '초안'}</Badge></div>
            <div className="builder-body">
                <div className="builder-tools">
                    <label>전투 모드<select aria-label="전투 모드" value={draft.mode ?? 'custom'} disabled={busy} onChange={e => {
                        const selectedMode = e.target.value as BattleMode;
                        setDraft(before => ({ ...before, mode: selectedMode }));
                    }}>
                        <option value="custom">사용자 정의</option><option value="pvp">OUTERPLANE PvP</option>
                        <option value="pve-observed">OUTERPLANE PvE · 관측 규칙 예시</option>
                    </select></label>
                    {draft.mode === 'pve-observed' && <label>아군 초기 CP<input inputMode="numeric" value={draft.pveInitialCp ?? '0'}
                        onChange={e => setDraft({ ...draft, pveInitialCp: e.target.value })}/></label>}
                    {draft.mode === 'pve-observed' && <label>PvE 종류<select value={draft.pveStageMode ?? ''}
                        onChange={e => setDraft({ ...draft, pveStageMode: (e.target.value || undefined) as Draft['pveStageMode'] })}>
                        <option value="">일반 PvE</option><option value="monad_gate">일반 모나드 게이트</option>
                        <option value="dimensional_singularity">차원 특이점</option>
                    </select></label>}
                    {draft.mode !== 'pvp' && draft.participants.some(p => p.stats.daily_gift_eligible) &&
                        <label>일일 교감<select value={draft.dailyGiftActor ?? ''}
                            onChange={e => setDraft({ ...draft, dailyGiftActor: e.target.value || undefined })}>
                            <option value="">활성 대상 미지정</option>
                            {draft.participants.filter(p => p.stats.daily_gift_eligible).map(p =>
                                <option key={p.id} value={p.id}>{actorName(p)}</option>)}
                        </select></label>}
                    <label>Seed<input value={draft.seed} onChange={e => setDraft({ ...draft, seed: e.target.value })}/></label></div>
                {draft.mode === 'pve-observed' && <p className="muted">기존 단독 속성 CP 모델과 50 CP 체인 예시만 적용합니다. 네 명 모두 체인 스킬을 보유해야 체인을 선택할 수 있습니다.</p>}
                <details><summary>일괄 실행용 행동 계획 {draft.actions.length}개</summary>
                    {draft.actions.map((action,i) => <div className="builder-tools" key={i}>
                        <select aria-label={`행동 ${i + 1} 객체`} value={action.actor} onChange={e => updateAction(i, 'actor', e.target.value)}>
                            <option value="">행동자</option>{draft.participants.map((p,index) => <option key={index} value={p.id}>{actorName(p)} · {sideLabel(p.team)}</option>)}</select>
                        {chainAvailable && action.actor && draft.participants.some(p => p.team === draft.teams[0] && p.id === action.actor) &&
                            <Button type="button" variant="outline" size="compact" onClick={() => setDraft(before => ({
                                ...before, actions: before.actions.map((a, index) => index !== i ? a :
                                    { ...a, skill: pveChainOpener, burst: '0', targets: '' })
                            }))}>체인 공격 선택</Button>}
                        <input aria-label={`행동 ${i + 1} 스킬`} placeholder="스킬 ID" value={action.skill} onChange={e => updateAction(i, 'skill', e.target.value)}/>
                        <select aria-label={`행동 ${i + 1} 버스트 단계`} value={action.burst} onChange={e => updateAction(i, 'burst', e.target.value)}>
                            <option value="0">일반</option><option value="1">버스트 1</option><option value="2">버스트 2</option><option value="3">버스트 3</option>
                        </select>
                        <input aria-label={`행동 ${i + 1} 대상`} placeholder="대상 ID (공백 구분)" value={action.targets} onChange={e => updateAction(i, 'targets', e.target.value)}/>
                        <Button variant="ghost" size="icon" aria-label={`행동 ${i + 1} 제거`} onClick={() => setDraft({ ...draft, actions: draft.actions.filter((_, j) => j !== i) })}><Trash2/></Button>
                    </div>)}
                    <Button size="compact" variant="outline" disabled={draft.actions.length === 250}
                        onClick={() => setDraft({ ...draft, actions: [...draft.actions, { actor: '', skill: '', burst: '0', targets: '' }] })}>행동 추가</Button>
                    {projection.planProblem && <p className="notice" role="status">{projection.planProblem} · 일괄 실행에 필요한 행동을 완성하거나 지우세요. 현재 DSL에는 편성만 포함됩니다.</p>}
                    {!draft.actions.length && <p className="muted">일괄 실행에는 행동 계획이 필요합니다.</p>}
                </details>
                {busy && <p className="muted">요청 처리 중입니다. 완료 후 다시 조작할 수 있습니다.</p>}
                {stale && <p className="muted">콘텐츠 검증을 실행하거나 라이브러리에서 정의를 불러오세요.</p>}
                {projection.problem && <p className="muted">{projection.problem}</p>}
                {exceedsGeneratedLimit && <p className="notice">생성 시나리오를 포함해 전체 DSL 문서를 {maxDslDocuments}개 이하로 줄이세요.</p>}
                {!stale && library?.entries.some(row => row.implementation !== 'Implemented' || row.limitations.length) &&
                    <p className="library-warning" role="note">이 시나리오에는 구현 제약이 있는 정의가 포함됩니다. 실행 결과의 콘텐츠 정보를 확인할 수 있습니다.</p>}
                {isValidated && <p className="notice" role="status">{props.validation}</p>}
                {generated && <details><summary>생성 DSL 보기</summary><pre data-testid="generated-dsl">{generated.source}</pre></details>}
                <div className="builder-tools">
                    <Button variant="outline" size="compact" disabled={busy || !executionSet} onClick={() => executionSet && props.execute(executionSet, 'validate', library)}>편성 검증</Button>
                    <Button size="compact" disabled={busy || (!stale && !executionSet) || unsupported || new Set(draft.participants.map(row => row.team)).size !== 2}
                        onClick={startBattle}>전투 시작</Button>
                    <Button variant="outline" size="compact" disabled={busy || !planSet} onClick={() => planSet && props.execute(planSet, 'batch', library)}>계획 일괄 실행</Button>
                    <Button variant="outline" size="compact" disabled={!generated || !canGenerate} onClick={() => generated && setWarning(download(generated.file, generated.source))}>DSL 내보내기</Button>
                    <Button variant="outline" size="compact" disabled={busy || !executionSet} onClick={() => executionSet && props.importGenerated(planSet ?? executionSet, library)}>DSL 편집기로 열기</Button>
                    <Button variant="ghost" size="compact" onClick={() => setWarning(download('scenario-draft.json', JSON.stringify(draft, null, 2)) || '편성 초안 다운로드를 시작했습니다.')}>초안 저장</Button>
                    <label className="builder-file">초안 열기<input aria-label="초안 파일" type="file" accept=".json" disabled={busy} onChange={async e => {
                        const file = e.currentTarget.files?.[0]; e.currentTarget.value = '';
                        if (!file) return;
                        setOpening(true); setWarning('');
                        try {
                            if (file.size > 1_000_000) throw new Error('oversized');
                            const opened = draftSchema.parse(JSON.parse(await file.text()));
                            setDraft(opened); setSelected(0); setWarning(`초안을 열었습니다. 참가자 ${opened.participants.length}명의 시작 조건을 확인하세요.`);
                        } catch { reportFailure('지원되는 빌더 초안 파일을 선택하세요.'); }
                        finally { setOpening(false); }
                    }}/></label>
                </div>
                <p className="muted">빌더 실행은 검증한 콘텐츠와 생성한 DSL을 사용합니다. DSL 편집기로 연 문서는 독립적으로 편집됩니다.</p>
            </div>
        </section>
        </div>
        <WorkbenchDrawer notice={drawer ? warning : undefined} screen={screen === 'account' || screen === 'catalog' ? screen : undefined} request={drawer} close={closeResource} switchResource={setDrawer}
            catalog={<section className="panel" aria-label="콘텐츠 정의">
                <div className="builder-body">
                    {capacity}
                    {publicEntries ? <CharacterChooser entries={[...publicEntries.values()]} busy={busy} destinations={chooserDestinations} add={addFromCatalog}/>
                        : <p className="muted">등록 도감을 불러올 수 없는 경우 고급 콘텐츠 관리에서 직접 정의를 열 수 있습니다.</p>}
                    <details className="advanced-content" ref={advanced}><summary>고급 콘텐츠 관리</summary>
                    <div className="builder-tools">
                        <Button size="compact" disabled={busy} onClick={() => void refresh()}>선택 정의 검증</Button>
                        <label className="builder-file">콘텐츠 불러오기<input aria-label="콘텐츠 파일" type="file" multiple accept=".battle,.txt" onChange={async e => {
                            const files = Array.from(e.currentTarget.files ?? []);
                            e.currentTarget.value = '';
                            if (files.reduce((sum, f) => sum + f.size, 0) > 1_000_000) { reportFailure('콘텐츠 파일 합계는 1 MB까지 가져올 수 있습니다.'); return; }
                            try {
                                const problem = props.importContent(await Promise.all(files.map(async file => ({ file: file.name, source: await file.text() }))));
                                if (problem) reportFailure(problem); else setWarning(`콘텐츠 파일 ${files.length}개를 열었습니다. 콘텐츠 검증으로 편성에 사용할 수 있는지 확인하세요.`);
                            } catch { reportFailure('콘텐츠 파일을 읽을 수 없습니다.'); }
                        }}/></label>
                    </div>
                    <LibraryPicker busy={busy} selected={roots} equipmentShortcut={equipmentShortcut} select={(ref) =>
                        void refresh([...new Set([...roots, ref])], ref)} remove={ref => {
                        const remaining = roots.filter(item => item !== ref);
                        setDraft({ ...draft, libraryRoots: remaining });
                        void refresh(remaining);
                    }}/>
                    {supplied.length > 0 && <Button size="compact" variant="outline" disabled={busy} onClick={() => {
                        const problem = props.importContent(supplied);
                        if (problem) reportFailure(problem);
                        else setFrom(mergeDocuments(props.documents, supplied));
                    }}>선택한 문서를 DSL 편집기에 추가</Button>}

                    {catalog && stale && <Badge tone="warning">편집 이후 콘텐츠 재검증 필요</Badge>}
                    {catalog && <><label>객체 정의<select aria-label="객체 정의" value={definition} onChange={e => setDefinition(e.target.value)}>
                        {catalog.units.filter(unit => !hasDummy || unit.id !== trainingDummyId)
                            .map(unit => <option key={unit.id} value={unit.id}>{nameOf(unit.id)}</option>)}</select></label>
                        {detail && <>
                            <Button size="compact" variant="outline" disabled={stale} onClick={() => inspectSource(detail.location, catalog.documents.find(doc => doc.file === detail.location.file))}>원본 정의 열기</Button>
                            <div className="definition-detail">
                                <strong title={detail.id}>{nameOf(detail.id)}</strong>
                                <p>{detail.defaults ? `SPD ${detail.defaults.speed} · HP ${detail.defaults.maxHp} · ATK ${detail.defaults.attack} · DEF ${detail.defaults.defense}` : '기본 SPD·최대 HP 없음'}</p>
                                {detail.skills.map(skill => <div key={skill.id}><code>{skill.id}</code> · 쿨타임 {skill.cooldown} · 최대 Lv {skill.maxLevel} · {labels[skill.policy]}{skill.policy === 'select' ? ' ' + skill.count : ''}</div>)}
                                {detail.unlocks.map((gate, i) => <div key={i}>{gate.kind === 'growth' ? gate.value + '성 스킬 효과 조건' : '장비 효과 조건: ' + gate.value} <code>{gate.skillId}</code></div>)}
                            </div>
                            <div className="builder-tools">{destinations.map(side => <Button key={side.id} size="compact" disabled={busy || stale || !side.canAdd}
                                onClick={() => add(undefined,side.id)}><Plus/>{side.label}에 추가</Button>)}</div>
                        </>}
                        <details><summary>상태 정의 {catalog.statuses.length}개</summary>{catalog.statuses.map(status =>
                            <Button variant="ghost" size="compact" key={status.id} disabled={stale} onClick={() => inspectSource(status.location, catalog.documents.find(doc => doc.file === status.location.file))}>{status.id}</Button>)}</details>
                    </>}
                    </details>
                </div>
            </section>} account={<div className="builder-body">
                    {props.accountConsent}
                    {capacity}
                    <details><summary>계정 파일을 어디서 구하나요?</summary>
                        <p>호환되는 정적 키트(version.json 포함)는 스탯 계산용입니다. user_character.json과 user_item.json은 적법하게 확보한 로컬 계정 스냅샷에서 선택하세요. 성장에 따라 선물·도감·동기화 자료가 더 필요할 수 있습니다.</p>
                        <p><a href="https://github.com/0xc0deab1e/BattleLab/blob/main/docs/OUTERPLANE_D25_LOCAL_SNAPSHOT.md">호환성 및 준비 절차</a> · 파일이 없으면 라이브러리에서 수동으로 편성할 수 있습니다. 수집기는 자동으로 실행하지 않습니다.</p>
                    </details>
                    <OwnedRoster busy={busy} destinations={chooserDestinations} profiles={publicEntries} addBatch={addCardBatch}
                        request={props.accountRequest} rosterChanged={setRoster} inventoryChanged={value => { setGearSession(value); setMultiBattles([]); setGearRevision(n => n + 1); }} fail={reportFailure}
                        add={(row, version, allowPartial, destination) => {
                            try {
                                if (inFlight.current || props.busy) return;
                                const source = ownedParticipant(row, version, destination, allowPartial);
                                const ref = 'outerplane/' + source.definition;
                                const sharedRefs = (source.sharedEquipment ?? []).map(id => 'outerplane/' + id);
                                if (!stale && [ref,...sharedRefs].every(key=>roots.includes(key))) append(latest.current,source.definition,source);
                                else void refresh([...new Set([...roots, ref, ...sharedRefs])], ref, true, source);
                            } catch (error) { reportFailure((error as Error).message); }
                        }}/></div>}/>
        <div hidden={screen !== 'analysis'} className="analysis-workbench">
        {stale && <div className="builder-tools"><p>분석에 사용할 편성의 캐릭터를 불러와 주세요.</p>
            <Button size="compact" variant="outline" disabled={busy} onClick={() => void refresh()}>분석용 콘텐츠 검증</Button>
            <Button size="compact" variant="outline" onClick={openCatalog}>콘텐츠 정의 가져오기</Button></div>}
        <nav aria-label="분석 도구" className="builder-tools">
            {([['goal','목표 분석'],['inverse','스탯 역탐색'],['gear','장비 최적화'],['party','파티 최적화']] as const)
                .map(([key, label]) => <Button size="compact" key={key} variant={tool === key ? 'default' : 'outline'}
                    aria-pressed={tool === key} onClick={() => setTool(key)}>{label}</Button>)}
            <Button size="compact" variant="ghost" onClick={openAccount}>내 계정 자료 열기</Button>
        </nav>
        <div hidden={tool !== 'goal'}><PvpLobbyAnalysis draft={draft} catalog={stale ? undefined : catalog} busy={busy} session={gearSession}
            accountConsent={props.accountConsent} account={props.accountRequest} catalogRequest={props.catalogRequest}
            updateDraft={setDraft}
            recordEvaluation={props.recordLobby}
            run={props.evaluateLobby} open={docs=>props.execute(docs,'prepare')} openWitness={props.openOpponentWitness}
            save={(file,source)=>setWarning(download(file,source))}/></div>
        <GoalAnalysis sheet={props.sheet} setSheet={props.setSheet} tool={tool} actors={goalActors} statuses={catalog?.statuses ?? []} statusNames={statusNames} display={goalLabels}
            documents={!unsupported && new Set(draft.participants.map(row => row.team)).size === 2 && !projection.planProblem
                ? planSet ?? executionSet : undefined}
            planned={!!planSet} busy={busy}
            afterAnalysis={(goal, documents, disabled) => <><div hidden={tool !== 'gear'}><MultiPartyAnalysis battles={multiBattles} setBattles={setMultiBattles}
                busy={busy} session={gearSession} accountConsent={props.accountConsent} run={props.optimizeMultiParty}
                catalog={props.catalogRequest} account={props.accountRequest} execute={props.execute}
                compareBatch={props.compareBatch} openComparison={props.openComparison}
                openAccount={openAccount} save={download}/><JointAnalysis key={'joint:'+gearRevision} openAccount={openAccount} session={gearSession} goal={goal} display={goalLabels}
                documents={documents} busy={disabled} accountConsent={props.accountConsent} draft={draft} catalog={catalog} updateDraft={setDraft} run={props.optimizeJoint}
                account={props.accountRequest} loadContent={loadPartyPresetContent} addBattle={multiBattles.length < 8 ? ({inventory: _, ...request}, draft) =>
                    setMultiBattles(rows => {
                        let next = rows.length + 1;
                        while (rows.some(row => row.id === '전투 '+next)) next++;
                        return [...rows,{id:'전투 '+next, request, draft}];
                    }) : undefined}/><GearAnalysis openAccount={openAccount} key={gearRevision} session={gearSession} goal={goal} display={goalLabels} documents={documents} busy={disabled}
                draft={draft} units={catalog?.units ?? []} updateDraft={setDraft} run={props.optimizeGear} account={props.accountRequest}
                save={(file, source) => setWarning(download(file, source))} runBattle={() => {
                    if (planSet) props.execute(planSet, 'batch', library);
                    else if (executionSet) props.execute(executionSet, 'prepare', library);
                }}/></div>
                <div hidden={tool !== 'party'}><PartyAnalysis goal={goal} display={goalLabels} documents={documents} busy={disabled} catalog={catalog} draft={draft}
                    source={current} roster={roster} name={nameOf} loadContent={loadPartyContent} loadPresetContent={loadPartyPresetContent} updateDraft={setDraft}
                    run={props.optimizeParty} runBattle={runPartyBattle} save={(file, source) => setWarning(download(file, source))}/></div>
                <div hidden={tool !== 'goal'}><OpponentAnalysis draft={draft} catalog={catalog} documents={executionSet}
                    goal={goal} busy={disabled} run={props.evaluateOpponents}
                    versionOf={id => publicEntries?.get('unit/' + id)?.pack.version}
                        openWitness={props.openOpponentWitness}
                    open={docs => props.execute(docs, 'prepare')}/></div>
            </>}
            inverse={{ draft, boundaryRun: props.battleBoundaries, equipment: catalog?.equipment ?? [], units: catalog?.units ?? [], run: props.invert, updateDraft: setDraft,
                spec: specReport?.session === gearSession ? specReport : undefined,
                runBattle: () => {
                    if (planSet) props.execute(planSet, 'batch', library);
                    else if (executionSet) props.execute(executionSet, 'prepare', library);
                } }} run={props.analyze} save={(file, source) => setWarning(download(file, source))}/>
        </div>
    </div>;
}
