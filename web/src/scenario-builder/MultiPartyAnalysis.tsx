import { useRef, useState } from 'react';
import { Button } from '../shared/ui';
import { exact } from '../simulator/model';
import { multiPartyRequest, type Catalog, type Document, type ImportRequest, type MultiPartyOptimizationRequest, type MultiPartyOptimizationResult, type OuterplaneImport } from '../contracts/protocol';
import { assembleJointCandidate } from './JointAnalysis';
import { generateScenario } from './draft';
import type { GearSession } from './GearAnalysis';
import type { ComparisonBattle } from './GrowthBattle';
import type { Comparison } from '../workspace/model';
import { defaults, inventoryInput, openMultiPlan, reuseConflicts, saveMultiPlan, type Assignment, type BattleInput, type MultiSettings } from './multiPartyModel';

const statusLabels: Record<Assignment['status'],string> = {
    scored:'평가 완료', goal_failed:'목표 미충족', character_reuse:'캐릭터 재사용 위반', equipment_reuse:'장비 재사용 위반',
    loadout_rejected:'장착 불가', indeterminate:'미확정', unexplored_battle:'전투 후보 미탐색', unexplored_assignment:'공동 조합 미탐색'
};
const verdictLabels = { success:'충족', failure:'미충족', undetermined:'미확정', constraint_excluded:'제약 제외' };
type Props = {
    battles: BattleInput[]; setBattles: (rows: BattleInput[]) => void; session?: GearSession; busy: boolean;
    accountConsent?: React.ReactNode; run: (request: MultiPartyOptimizationRequest) => Promise<MultiPartyOptimizationResult | undefined>;
    account: (request: ImportRequest) => Promise<OuterplaneImport | undefined>;
    catalog: (documents: Document[]) => Promise<Catalog | undefined>;
    execute: (documents: Document[], op: 'prepare' | 'batch') => void;
    compareBatch: (docs: Document[]) => Promise<ComparisonBattle>; openComparison: (value: Comparison) => void;
    save: (file: string, source: string) => string; openAccount: () => void;
};
type Report = { settings: MultiSettings; battles: BattleInput[]; session: GearSession; result: MultiPartyOptimizationResult };

export function MultiPartyAnalysis(props: Props) {
    const { battles, setBattles, session } = props;
    const [settings,setSettings] = useState<MultiSettings>(defaults);
    const [report,setReport] = useState<Report>();
    const [picked,setPicked] = useState<number>();
    const [pending,setPending] = useState(false);
    const [message,setMessage] = useState('');
    const currentSession = useRef(session);
    currentSession.current = session;
    const locked = props.busy || pending;
    const valid = report && report.battles === battles && report.session === session && report.settings === settings ? report : undefined;
    const result = valid?.result;
    const choice = picked === -1 ? result?.independentBest : result?.assignments.find(row => row.index === picked);
    const conflicts = result && choice ? reuseConflicts(result,choice,battles) : undefined;
    const replace = (i: number, update: Partial<BattleInput>) => setBattles(battles.map((row,index) => index === i ? {...row,...update} : row));
    const policy = (field: 'characterReuse' | 'equipmentReuse', title: string) => <label>{title}
        <select aria-label={title} value={settings[field]} onChange={event => setSettings({...settings,[field]:event.target.value as MultiSettings[typeof field]})}>
            <option value="forbid">금지</option><option value="allow">허용</option>
        </select></label>;
    async function work(action: () => Promise<void>) {
        if (locked) return;
        setMessage(''); setPending(true);
        try { await action(); }
        catch (error) { setMessage((error as Error).message); }
        finally { setPending(false); }
    }
    async function submit() {
        if (!session || battles.length < 2) return;
        setReport(undefined);
        const setup = { ...settings, op: 'optimize_multi_party' as const, battles: battles.map(({draft: _, ...row}) => row) };
        if (new Set(battles.map(row => row.id.trim())).size !== battles.length || battles.some(row => row.id.trim() === ''))
            throw new Error('전투 이름을 비우거나 중복할 수 없습니다.');
        const checked = multiPartyRequest.parse(setup);
        const request = { ...checked, battles: checked.battles.map(row => ({
            ...row, request: { ...row.request, inventory: inventoryInput(session) }
        })) };
        const result = await props.run(request);
        if (!result) throw new Error('공동 배정 실행에 실패했습니다. 실행 오류를 확인하세요.');
        setReport({settings,battles,session,result});
        setPicked(result.bestIndex ?? (result.independentBest ? -1 : result.assignments[0]?.index));
    }
    const ownedLabel = (id: string) => {
        const position = session?.result.inventory?.characters.find(row => row.characterId === id)?.position;
        const character = session?.result.characters.find(row => row.position === position);
        return character ? (character.name ?? character.contentId) + ' · 보유 ' + character.position : '보유 캐릭터';
    };
    const itemLabel = (id: string) => {
        const index = session?.result.inventory?.items.findIndex(row => row.itemId === id) ?? -1;
        return index >= 0 ? '장비 ' + (index + 1) : '장비';
    };
    async function replay(battle: BattleInput, candidateIndex: number, compare: boolean) {
        if (!valid || !session) return;
        const candidate = valid.result.battles.find(row => row.id === battle.id)?.candidates.find(row => row.index === candidateIndex);
        if (!candidate || candidate.loadoutStatus !== 'evaluatable') throw new Error('평가 완료된 장착 후보를 선택하세요.');
        const content = battle.request.documents.slice(0,-1);
        const original = battle.request.documents[battle.request.documents.length-1];
        const catalog = await props.catalog(content);
        if (!catalog) throw new Error('보관한 콘텐츠를 검증할 수 없습니다.');
        const checked = await assembleJointCandidate({...battle.request, inventory: inventoryInput(session)},battle.draft,session,candidate,catalog,props.account);
        const docs = [...content,{...generateScenario(checked,catalog),file:original.file}];
        if (currentSession.current !== session) throw new Error('재조립 중 인벤토리가 바뀌었습니다.');
        if (compare) {
            const before = await props.compareBatch(battle.request.documents);
            const after = await props.compareBatch(docs);
            if (!before.run || !after.run) throw new Error(before.error ?? after.error ?? '행동 계획을 실행할 수 없습니다.');
            props.openComparison({kind:'comparison',runs:[before.run,after.run]});
        } else props.execute(docs, checked.actions.length ? 'batch' : 'prepare');
    }
    return <details className="growth-battle">
        <summary>복수 전투 공동 편성·장비 배정</summary>
        <section aria-label="복수 전투 공동 배정">
            <p>아래 통합 최적화 설정에서 현재 편성을 등록하세요. 작업공간에서 다른 편성을 열어 같은 방법으로 추가할 수 있습니다.
                전투마다 저장된 목표·제약, Seed/Exact, 후보와 예산으로 평가합니다.</p>
            {!session?.result.inventory ? <Button type="button" size="compact" onClick={props.openAccount}>내 계정 인벤토리 열기</Button> : <>
                {props.accountConsent}
                <fieldset disabled={locked}>
                    <legend>공동 배정에 등록한 전투 · {battles.length}/8</legend>
                    {battles.map((row,i) => <fieldset key={i}>
                        <legend>전투 {i+1}</legend>
                        <label>전투 이름<input aria-label={'전투 '+(i+1)+' 이름'} value={row.id} maxLength={100} onChange={event=>replace(i,{id:event.target.value})}/></label>
                        <span> {row.request.mode === 'seed' ? 'Seed' : 'Exact'} · 목표 {row.request.goals.length} · 제약 {row.request.constraints?.length ?? 0} · 장비 교체 슬롯 {row.request.slots.length}
                            {' · 전투별 조합 예산 '}{row.request.budget?.maxCombinations ?? '기본값'}</span>
                        {settings.goal === 'sum' && <label>가중치<input aria-label={'전투 '+(i+1)+' 가중치'} type="number" step="any" value={row.weight ?? 1}
                            onChange={event=>replace(i,{weight:Number.isFinite(event.target.valueAsNumber) ? event.target.valueAsNumber : undefined})}/></label>}
                        <Button type="button" size="compact" variant="outline" onClick={()=>setBattles(battles.filter((_,index)=>index!==i))}>제거</Button>
                    </fieldset>)}
                    <label>공동 목표<select aria-label="공동 목표" value={settings.goal} onChange={e=>setSettings({...settings,goal:e.target.value as MultiSettings['goal']})}>
                        <option value="all_success">모든 전투 목표 달성</option><option value="success_count">달성 전투 수 최대</option>
                        <option value="sum">모든 전투 목표 달성 및 목적값 가중합 최대</option>
                    </select></label>
                    {policy('characterReuse','전투 간 캐릭터 재사용')}{policy('equipmentReuse','전투 간 장비 재사용')}
                    <label>공동 조합 평가 예산<input aria-label="공동 조합 평가 예산" type="number" min={1} max={4096} value={settings.maxAssignments ?? 4096}
                        onChange={e=>setSettings({...settings,maxAssignments:Number(e.target.value)})}/></label>
                    <Button type="button" size="compact" disabled={battles.length<2} onClick={()=>void work(submit)}>공동 배정 실행</Button>
                    <Button type="button" size="compact" variant="outline" disabled={!battles.length}
                        onClick={()=>void work(async()=>{ const saved=await saveMultiPlan(settings,battles,session);
                            setMessage(props.save('battlelab-multi-party.json',saved)); })}>공동 배정 계획 저장</Button>
                    <label>공동 배정 계획 복원<input aria-label="공동 배정 계획 복원" type="file" accept=".json,application/json" onChange={event=>{
                        const file = event.target.files?.[0]; event.target.value='';
                        if (!file) return;
                        void work(async()=>{ if (file.size>20_000_000) throw new Error('공동 배정 계획은 20 MB까지 열 수 있습니다.');
                            const value=await openMultiPlan(await file.text(),session);
                            if (currentSession.current !== session) throw new Error('복원 중 인벤토리가 바뀌었습니다.');
                            setBattles(value.battles); setSettings(value.settings); setReport(undefined); });
                    }}/></label>
                    <p>저장에는 계정 원본 및 장비 인스턴스 ID가 없습니다. 같은 인벤토리를 불러온 뒤 계획을 복원하고 다시 실행하세요.</p>
                </fieldset>
            </>}
            {message && <p role="alert">{message}</p>}
        </section>
        {result && <section aria-label="공동 배정 결과">
            <p>{result.candidateAssignments}개 조합 · {result.visitedAssignments}개 평가 · {result.isProvenOptimal ? '이 후보 공간에서 최적 증명' : '최적성 미확정'}</p>
            {result.bestIndex === null && <p>채택할 수 있는 공동 배정이 확인되지 않았습니다.</p>}
            <label>확인할 배정<select aria-label="확인할 배정" value={picked ?? ''} onChange={event=>setPicked(Number(event.target.value))}>
                {picked === undefined && <option value="">선택 없음</option>}
                {result.independentBest && <option value={-1}>전투별 독립 최적 배정 · {statusLabels[result.independentBest.status]}</option>}
                {result.assignments.map(row=><option key={row.index} value={row.index}>{row.index===result.bestIndex?'최선 · ':''}배정 {row.index+1} · {statusLabels[row.status]}</option>)}
            </select></label>
            {choice && <><p>{statusLabels[choice.status]} · {choice.successfulBattles}/{battles.length} 전투 목표 충족
                {choice.score && ' · 종합 목적값 '+exact(choice.score)}{!choice.determinate && ' · 근거 미확정'}</p>
                {choice.status !== 'character_reuse' && choice.status !== 'equipment_reuse' ? null :
                    <p>{settings.characterReuse==='forbid' && conflicts?.characters.map(([id,rows])=><span key={id}>{ownedLabel(id)}: {rows.join(' / ')}. </span>)}
                        {settings.equipmentReuse==='forbid' && conflicts?.equipment.map(([id,rows])=><span key={id}>{itemLabel(id)}: {rows.join(' / ')}. </span>)}</p>}
                <ul>{choice.choices.map(item=>{
                    const battle = battles.find(row=>row.id===item.battleId);
                    const candidate = result.battles.find(row=>row.id===item.battleId)?.candidates.find(row=>row.index===item.candidateIndex);
                    if (!battle || !candidate) return null;
                    const evaluation = candidate.loadoutStatus ? candidate.result : null;
                    const evidence = evaluation?.evidence;
                    return <li key={item.battleId}>
                        <strong>{item.battleId}</strong> · 후보 {candidate.index+1} · {evaluation ? verdictLabels[evaluation.verdict] :
                            candidate.loadoutStatus==='rejected' ? '장착 불가' : '미탐색'}
                        {evaluation?.objective && ' · 목적값 '+exact(evaluation.objective)}
                        {evidence && evidence.kind !== 'error' && ' · 성공률 '+exact(evidence.successLowerBound)+'–'+exact(evidence.successUpperBound)}
                        <ul>{candidate.party.filter(row=>row.teamId===battle.request.party.teamId).map(row=><li key={row.actorId}>
                            {row.instanceId ? ownedLabel(row.instanceId) : row.definitionId}
                            {candidate.gear.filter(gear=>gear.actorId===row.actorId).map(gear=><span key={gear.slot}>
                                {' · '}{gear.slot}: {gear.itemId ? itemLabel(gear.itemId) : '비우기'}
                            </span>)}</li>)}</ul>
                        {candidate.loadoutStatus==='evaluatable' && candidate.result && <>
                            <Button size="compact" type="button" disabled={locked} onClick={()=>void work(()=>replay(battle,candidate.index,false))}>전투로 열기</Button>
                            {!!battle.draft.actions.length && <Button size="compact" type="button" variant="outline" disabled={locked}
                                onClick={()=>void work(()=>replay(battle,candidate.index,true))}>원래 편성과 기록 행동 비교</Button>}
                        </>}
                    </li>;
                })}</ul>
            </>}
            <p>배정 전후의 전투는 별도로 실행됩니다. 연속 웨이브 상태를 이어받거나 실제 계정에 장비를 변경하지 않습니다.</p>
        </section>}
    </details>;
}
