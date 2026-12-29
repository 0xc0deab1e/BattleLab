import { useEffect, useRef, useState, type ChangeEvent, type FormEvent } from 'react';
import { analyzeConditionsSchema, type Document, type Request, type OpponentWitness } from '../contracts/protocol';
import { Button } from '../shared/ui';
import { LobbyResults } from '../scenario-builder/PvpLobbyAnalysis';
import { actualResult, emptyActual, matchConditions, actorLabel, observedSkill, outcomes, recordRuns, comparisonRecords, isPvpComparison, type LobbyRun, type PvpRecord, type PvpArchive } from '../scenario-builder/pvpRecord';
import type { Run } from '../simulator/compare';
import { comparableRun, exportEntry, imported, infoSchema, labels, maxBytes, safePayload, versionInfo,
    type Comparison, type Entry, type Payload } from './model';
import { localWorkspace, type StoredEntry, type WorkspaceRepository, type WorkspaceRow } from './repository';
import { serverWorkspace, WorkspaceServerError } from './serverRepository';
import { PvpArchiveReview } from './PvpArchiveReview';

const places = { local: '이 브라우저', server: '로컬 서버' } as const;
export type WorkspacePlace = keyof typeof places;
const sortRows = (rows: WorkspaceRow[]) => [...rows].sort((a,b) => b.updatedAt.localeCompare(a.updatedAt));
import './workspace.css';

type Active = Partial<Record<Payload['kind'], Payload>>;
type Props = {
    active: Active; documents: Document[]; busy: boolean;
    open: (value: Payload) => Promise<void>;
    compare: (value: Comparison) => void;
    replay: (value: Extract<Payload, { kind: 'batch' }>) => Promise<void>;
    captureBatchEntry: (value: Extract<Payload, { kind: 'batch' }>) => Promise<Payload>;
    analyze: (request: Extract<Request, { op: 'analyze_conditions' | 'inverse_search' | 'optimize_party' }>) => Promise<Payload | undefined>;
    pvpSave?: PvpArchive;
    evaluatePvp: (request: LobbyRun['input']) => Promise<LobbyRun['result']>;
    openPvpWitness:(witness:OpponentWitness)=>void;
    pvpConsent?: { allowed: boolean; change: (value: boolean) => void };
    repository?: WorkspaceRepository;
    place: WorkspacePlace;
    setPlace: (value: WorkspacePlace) => void;
};
const kindList = Object.entries(labels) as Array<[Payload['kind'], string]>;
const errorText = (error: unknown) => error instanceof Error ? error.message : '저장 공간이 부족하거나 브라우저 저장이 차단되었습니다.';
const now = () => new Date().toISOString();

function download(entry: Entry) {
    const url = URL.createObjectURL(new Blob([exportEntry(entry)], { type: 'application/json' }));
    const link = document.createElement('a');
    link.href = url; link.download = 'battlelab-workspace-' + entry.info.id + '.json'; link.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
}

function ActualMatchFields({actual,change,disabled}:{actual:NonNullable<PvpRecord['actual']>;change:(value:NonNullable<PvpRecord['actual']>)=>void;disabled:boolean}){
    const actors=(['ally','opponent'] as const).flatMap(side=>[1,2,3,4].map(position=>({side,position})));
    return <>
        <label>실제 경기 비교 조건<select aria-label="실제 경기 비교 조건" value={actual.matchCondition} disabled={disabled}
            onChange={e=>change({...actual,matchCondition:e.target.value as typeof actual.matchCondition})}>
            {Object.entries(matchConditions).map(([key,label])=><option key={key} value={key}>{label}</option>)}
        </select></label>
        <p>평가 당시의 상대와 아군 출전 멤버·자리·장비·성장 조건을 직접 확인한 경우만 동일로 기록하세요. 확인할 수 없는 경우 미확인으로 남깁니다.</p>
        <label>실제 첫 행동자<select aria-label="실제 첫 행동자" disabled={disabled}
            value={actual.firstActor?actual.firstActor.side+':'+actual.firstActor.position:''}
            onChange={e=>change({...actual,firstActor:actors.find(actor=>actor.side+':'+actor.position===e.target.value)})}>
            <option value="">미확인</option>
            {actors.map(actor=><option key={actor.side+':'+actor.position} value={actor.side+':'+actor.position}>{actorLabel(actor)}</option>)}
        </select></label>
        <label>실제 첫 선택 스킬<select aria-label="실제 첫 선택 스킬" disabled={disabled} value={actual.firstSkill??''}
            onChange={e=>change({...actual,firstSkill:e.target.value?observedSkill.parse(Number(e.target.value)):undefined})}>
            <option value="">미확인</option><option value="1">S1</option><option value="2">S2</option><option value="3">S3</option>
        </select></label>
        <p>첫 자동 효과·반응이 아닌 첫 선택 행동의 자리와 스킬 슬롯을 관측한 경우만 입력하세요.</p>
    </>;
}
function describe(value: Payload) {
    if (value.kind === 'pvp') {
        return isPvpComparison(value.record)
            ? value.record.lineups.length+'개 편성 × '+value.record.slots.length+'개 상대 · 실제 결과 '+outcomes[value.record.actual?.outcome??'unknown']
            : '상대 ' + value.record.slot + ' · ' + value.record.units.join(' / ') + ' · 실제 결과 ' + outcomes[value.record.actual?.outcome ?? 'unknown'];
    }
    if (value.kind === 'lineup') return '참가자 ' + (value.draft?.participants.length ?? 0) + '명 · 문서 ' + value.documents.length + '개';
    if (value.kind === 'goal') return value.request.goals.map(x => x.name).join(', ');
    if (value.kind === 'inverse') return '후보 ' + value.result.candidates.length + '개 · 격자 내 최소 증명 ' +
        (value.result.isProvenMinimumOnGrid ? '됨' : '안 됨');
    if (value.kind === 'party') return '평가 ' + value.result.evaluatedCount + '개 · 미탐색 ' + value.result.untestedCount +
        '개 · 최적성 ' + (value.result.isProvenOptimal ? '증명됨' : '미증명');
    if (value.kind === 'gear') return '평가 ' + value.result.candidates.length + '개 · 합법 배정 ' + value.result.legalAssignments +
        '개 · 최적성 ' + (value.result.isProvenOptimal ? '증명됨' : '미증명') + ' · 계정/장비 인스턴스 ID는 별칭';
    if (value.kind === 'kifu') return 'Seed ' + value.record.seed + ' · 기록 행동 ' + Object.keys(value.record.nodes).length + '개';
    if (value.kind === 'batch') return 'Seed ' + value.run.seed + ' · 사건 ' + value.run.events.length + '개';
    if (value.kind === 'comparison') return value.runs.map(v => 'Seed ' + v.seed + ' (' + v.events.length + '개 사건)').join(' / ');
    if (value.kind === 'observation') return '관측 행동 ' + value.observation.rows.length + '건 · 이 브라우저 전용';
    return value.result.input.goals.map(x => x.name).join(', ') + ' · ' + (value.result.statistics.complete ? '탐색 완료' : '탐색 불완전');
}

export function WorkspacePanel({ active, documents, busy, open, compare, analyze, replay, captureBatchEntry, pvpSave, evaluatePvp, openPvpWitness, pvpConsent, repository: local = localWorkspace, place, setPlace }: Props) {
    const repository = place === 'local' ? local : serverWorkspace;
    const other = place === 'local' ? 'server' : 'local';
    const [rows, setRows] = useState<WorkspaceRow[]>([]);
    const [opened, setOpened] = useState<StoredEntry>();
    const [conflict, setConflict] = useState(false);
    const [listing, setListing] = useState(true);
    const [refresh, setRefresh] = useState(0);
    const [source, setSource] = useState<Payload['kind']>(pvpSave ? 'pvp' : 'lineup');
    const [name, setName] = useState('');
    const [description, setDescription] = useState('');
    const [edited, setEdited] = useState({ name: '', description: '' });
    const [search, setSearch] = useState('');
    const [filter, setFilter] = useState<WorkspaceRow['kind'] | ''>('');
    const [pair, setPair] = useState<[string, string]>(['', '']);
    const [notice, setNotice] = useState('');
    const [problem, setProblem] = useState('');
    const [pending, setPending] = useState(false);
    const inFlight = useRef(false);
    const [rerun, setRerun] = useState<Payload>();
    const [actual, setActual] = useState<NonNullable<PvpRecord['actual']>>(emptyActual());
    const [pvpRerun, setPvpRerun] = useState<LobbyRun[]>();
    const [comparisonRerun,setComparisonRerun]=useState<{lineupIndex:number;slot:number;runs:LobbyRun[];error?:string}[]>();
    const [actualCell,setActualCell]=useState('');
    const [goalText, setGoalText] = useState<string>();
    useEffect(() => {
        let cancelled = false;
        void repository.list().then(value => { if (!cancelled) setRows(value); })
            .catch(error => { if (!cancelled) setProblem(errorText(error)); })
            .finally(() => { if (!cancelled) setListing(false); });
        return () => { cancelled = true; };
    }, [repository, refresh]);
    const locked = busy || pending || listing;
    const visible = rows.filter(row => (!filter || row.kind === filter)
        && (row.name + ' ' + row.description).toLocaleLowerCase().includes(search.trim().toLocaleLowerCase()));
    const runs = rows.filter(row => row.kind === 'batch' || row.kind === 'kifu');

    async function operation(work: () => Promise<void>) {
        if (busy || listing || inFlight.current) return;
        inFlight.current = true; setPending(true); setProblem(''); setNotice('');
        try { await work(); }
        catch (error) {
            if (error instanceof WorkspaceServerError && error.status === 412) setConflict(true);
            setProblem(errorText(error));
        }
        finally { inFlight.current = false; setPending(false); }
    }
    function show(value: StoredEntry) {
        setOpened(value); setEdited({ name: value.info.name, description: value.info.description }); setRerun(undefined); setGoalText(undefined);
        setActual(value.payload.kind === 'pvp' && value.payload.record.actual ? value.payload.record.actual : emptyActual());
        const saved=value.payload.kind==='pvp'?value.payload.record:undefined;
        setActualCell(saved&&isPvpComparison(saved)&&saved.actual?saved.actual.lineupIndex+':'+saved.actual.slot:'');
        setPvpRerun(undefined);setComparisonRerun(undefined);
        setConflict(false);
    }
    function selectPlace(value: WorkspacePlace) {
        if (value === place || pending || inFlight.current) return;
        setPlace(value); setRows([]); setOpened(undefined); setPair(['', '']); setConflict(false); setFilter('');
        setNotice(''); setProblem(''); setListing(true);
    }
    function addRow({ info }: StoredEntry) {
        const row: WorkspaceRow = place === 'server' && (info.kind === 'gear' || info.kind === 'party' || info.kind === 'comparison' || info.kind === 'pvp')
            ? { ...info, kind: 'archive' } : info;
        setRows(previous => sortRows([...previous.filter(item => item.id !== info.id), row]));
    }
    async function create(payload: Payload, title: string, details = '', destination = place) {
        const value = safePayload(payload);
        if (value.kind === 'observation' && destination !== 'local')
            throw new Error('수동 관측은 이 브라우저의 작업공간에만 저장할 수 있습니다.');
        const info = infoSchema.parse({ id: crypto.randomUUID(), name: title.trim() || labels[value.kind],
            description: details, kind: value.kind, updatedAt: now(), versions: versionInfo(value) });
        const item = await (destination === 'local' ? local : serverWorkspace).write({ info, payload: value });
        if (destination === place) { addRow(item); show(item); }
        setNotice(places[destination] + '에 ' + (destination === place ? '저장' : '복사') + '했습니다.');
    }
    function saveMetadata(current: StoredEntry, retry: boolean) {
        return operation(async () => {
            const latest = retry ? await repository.read(current.info.id) : current;
            const info = infoSchema.parse({ ...latest.info, ...edited, updatedAt: now() });
            const result = await repository.edit(latest, info);
            addRow(result); show(result); setNotice('이름과 설명을 저장했습니다.');
        });
    }
    function remove(current: StoredEntry) {
        if (!window.confirm(places[place] + '에서만 “' + current.info.name + '” 작업을 삭제할까요?')) return;
        return operation(async () => {
            await repository.remove(current);
            setRows(previous => previous.filter(item => item.id !== current.info.id));
            setPair(previous => previous.map(id => id === current.info.id ? '' : id) as [string, string]);
            setOpened(undefined); setConflict(false); setNotice('선택한 저장 위치의 작업을 삭제했습니다.');
        });
    }
    async function save(event: FormEvent) {
        event.preventDefault();
        const current = active[source];
        if (current) await operation(async () => {
            await create(current.kind === 'batch' ? await captureBatchEntry(current) : current, name, description);
            setName(''); setDescription('');
        });
    }
    async function readFile(event: ChangeEvent<HTMLInputElement>) {
        const file = event.target.files?.[0]; event.target.value = '';
        if (!file) return;
        await operation(async () => {
            if (file.size > maxBytes) throw new Error('작업 JSON은 한 파일당 최대 20 MB입니다.');
            const value = imported(JSON.parse(await file.text()), documents);
            await create(value.payload, value.name ?? file.name.slice(0, 95), value.description);
        });
    }
    function openSaved(item: Entry) {
        return operation(async () => {
            await open(item.payload);
        });
    }
    function runSaved(item: Entry) {
        return operation(async () => {
            const value = item.payload;
            if (value.kind === 'goal' || value.kind === 'analysis' || value.kind === 'inverse' || value.kind === 'party') {
                const result = await analyze(value.kind === 'goal' ? value.request : value.result.input);
                if (!result) throw new Error('저장된 입력을 실행할 수 없습니다. Runtime 오류를 확인하세요.');
                setRerun(result); setNotice('저장된 원본 문서와 분석 조건으로 실행했습니다. 기존 결과는 변경하지 않았습니다.');
            } else if (value.kind === 'pvp') {
                if (pvpConsent && !pvpConsent.allowed) return;
                async function replayRuns(record:PvpRecord){
                    const results: LobbyRun[] = [];
                    for (const run of recordRuns(record)) {
                        try {
                            const result = await evaluatePvp(run.input);
                            results.push({ ...run, result, error: result ? undefined : '평가를 완료하지 못했습니다.' });
                        } catch {
                            results.push({ ...run, result: undefined, error: '평가를 완료하지 못했습니다.' });
                        }
                    }
                    return results;
                }
                if(isPvpComparison(value.record)){
                    const result=[];
                    for(const cell of comparisonRecords(value.record)){
                        result.push({lineupIndex:cell.lineupIndex,slot:cell.slot,runs:cell.record?await replayRuns(cell.record):[],
                            error:cell.record?cell.error:'재실행할 입력 없음 · '+cell.error});
                    }
                    setComparisonRerun(result);
                }else setPvpRerun(await replayRuns(value.record)); setNotice('저장된 입력으로 재실행했습니다. 저장한 예측과 실제 결과는 바꾸지 않았습니다.');
            } else if (value.kind === 'batch') await replay(value);
        });
    }
    async function compareSaved() {
        await operation(async () => {
            const values = await Promise.all(pair.map(id => repository.read(id)));
            const left = comparableRun(values[0].payload), right = comparableRun(values[1].payload);
            if (!left || !right) throw new Error('전체 관측이 없는 기보입니다. 상세 기보에서 경로를 복원하고 다시 저장하세요.');
            compare({ kind: 'comparison', runs: [left, right] });
        });
    }

    return <section className="panel workspace-shelf" aria-label="저장 작업공간">
        <h2>저장 작업공간</h2>
        <p>선택한 위치에만 저장합니다. 다른 위치로는 새 작업으로 복사되며 자동 동기화하지 않습니다.
            편성과 실행에는 스탯·선택한 장비 정보가 남지만 계정 원본과 전체 인벤토리는 저장 대상이 아닙니다.</p>
        <div className="builder-fields">
            <label>저장 위치<select aria-label="저장 위치" value={place} disabled={busy || pending}
                onChange={event => selectPlace(event.target.value as WorkspacePlace)}>
                {Object.entries(places).map(([id, label]) => <option key={id} value={id}>{label}</option>)}
            </select></label>
            <Button variant="outline" size="compact" disabled={locked} onClick={() => {
                setProblem(''); setListing(true); setRefresh(value => value + 1);
            }}>목록 새로고침</Button>
        </div>
        {place === 'server' && <p>별도로 설정한 이 컴퓨터의 SQLite 서버를 사용합니다. 로그인이나 원격 접근을 제공하지 않습니다.
            서버를 공유하면 같은 로컬 환경에서 작업을 볼 수 있습니다. 계정 원본·전체 인벤토리·인증 정보는 저장하지 마세요.
            문서와 설명에는 개인 정보를 넣지 마세요.</p>}
        {listing && <p role="status">저장 목록을 불러오는 중입니다.</p>}
        <form className="builder-fields" onSubmit={event => void save(event)}>
            <label>저장할 자료<select disabled={locked} aria-label="저장할 자료" value={source} onChange={event => setSource(event.target.value as Payload['kind'])}>
                {kindList.map(([id, label]) => <option key={id} value={id} disabled={!active[id]}>{label}{!active[id] ? ' (현재 없음)' : ''}</option>)}
            </select></label>
            <label>새 작업 이름<input disabled={locked} aria-label="새 작업 이름" value={name} maxLength={100} onChange={event => setName(event.target.value)}/></label>
            <label>새 작업 설명<input disabled={locked} aria-label="새 작업 설명" value={description} maxLength={1000} onChange={event => setDescription(event.target.value)}/></label>
            <Button size="compact" type="submit" disabled={locked || !active[source]}>현재 작업 저장</Button>
            <label>작업 JSON 가져오기<input aria-label="작업 JSON 가져오기" type="file" accept=".json,application/json"
                disabled={locked} onChange={event => void readFile(event)}/></label>
        </form>
        {notice && <p role="status">{notice}</p>}
        {problem && <p role="alert">{problem}</p>}
        <div className="builder-fields">
            <label>저장 작업 검색<input aria-label="저장 작업 검색" value={search} onChange={event => setSearch(event.target.value)}/></label>
            <label>자료 분류<select aria-label="자료 분류" value={filter}
                onChange={event => setFilter(event.target.value as WorkspaceRow['kind'] | '')}>
                <option value="">모든 종류</option>{kindList.filter(([id]) => place === 'local' || !['gear','party','comparison','observation','pvp'].includes(id)).map(([id, label]) => <option key={id} value={id}>{label}</option>)}
                {place === 'server' && <option value="archive">저장 자료 (장비 요약·실행 비교·PvP 예측)</option>}
            </select></label>
        </div>
        <ul aria-label="저장 작업 목록">
            {visible.map(info => <li key={info.id}>
                <Button variant="outline" size="compact" disabled={locked} onClick={() => void operation(async () => show(await repository.read(info.id)))}>
                    {info.name}
                </Button>{' '}{(info.kind === 'archive' ? '저장 자료' : labels[info.kind])} · {places[place]} · <time dateTime={info.updatedAt}>{new Date(info.updatedAt).toLocaleString('ko-KR')}</time>
                {info.description && <p>{info.description}</p>}
            </li>)}
        </ul>
        {!listing && !problem && !visible.length && <p>조건에 맞는 저장 작업이 없습니다.</p>}
        <PvpArchiveReview key={place} rows={visible} repository={repository} locked={locked} operation={operation}
            openRecord={id=>void operation(async()=>show(await repository.read(id)))}/>
        {opened && <section aria-label="선택한 저장 작업">
            <h3>{opened.info.name}</h3>
            <p>{describe(opened.payload)}</p>
            <p>{places[place]} · 수정 <time dateTime={opened.info.updatedAt}>{new Date(opened.info.updatedAt).toLocaleString('ko-KR')}</time></p>
            <details><summary>재현에 필요한 버전</summary>
                <p>{opened.revision ? '서버 버전 ' + opened.revision.slice(1,-1) + ' · ' : ''}작업 형식 v{opened.info.versions.workspace}
                    {' · Runtime 계약 v' + opened.info.versions.protocol + ' · 데이터 ' + (opened.info.versions.content ?? '미기록')}</p>
                <p className="break-all">엔진 <code>{opened.info.versions.engine ?? '미기록'}</code></p>
            </details>
            <div className="builder-fields">
                <label>저장 이름<input disabled={locked} aria-label="저장 이름" value={edited.name} maxLength={100} onChange={e => setEdited({ ...edited, name: e.target.value })}/></label>
                <label>저장 설명<input disabled={locked} aria-label="저장 설명" value={edited.description} maxLength={1000} onChange={e => setEdited({ ...edited, description: e.target.value })}/></label>
                <Button variant="outline" size="compact" disabled={locked || conflict || !edited.name.trim()}
                    onClick={() => void saveMetadata(opened, false)}>이름·설명 저장</Button>
                <Button variant="outline" size="compact" disabled={locked || conflict} onClick={() => void remove(opened)}>삭제</Button>
                <Button variant="outline" size="compact" disabled={locked || opened.payload.kind === 'observation'} onClick={() => void operation(() =>
                    create(opened.payload, opened.info.name, opened.info.description, other))}>{places[other]}에 복사</Button>
                <Button variant="outline" size="compact" disabled={locked} onClick={() => void operation(() =>
                    create(opened.payload, (opened.info.name + ' 복제').slice(0, 100), opened.info.description))}>복제</Button>
                <Button variant="outline" size="compact" disabled={locked} onClick={() => void operation(async () => download(opened))}>작업 JSON 내보내기</Button>
                {opened.payload.kind !== 'pvp' && opened.payload.kind !== 'gear' && opened.payload.kind !== 'party' && <Button variant="outline" size="compact" disabled={locked}
                    onClick={() => void openSaved(opened)}>원본 작업 열기</Button>}
                {['goal','analysis','inverse','party','batch'].includes(opened.payload.kind)
                    && <Button size="compact" disabled={locked} onClick={() => void runSaved(opened)}>저장 입력으로 재실행</Button>}
            </div>
            {opened.payload.kind === 'pvp' && !isPvpComparison(opened.payload.record) && <section aria-label="저장한 PvP 평가">
                <p>예측 시점 {new Date(opened.payload.record.capturedAt).toLocaleString('ko-KR')} · 로비 상대 {opened.payload.record.slot}번</p>
                <p>저장 당시 편성·가설에 대한 모델 예측입니다. 실제 결과는 직접 기록하며 예측에는 반영하지 않습니다.</p>
                <details><summary>저장한 편성·정책·가설 입력</summary>
                    <pre>{opened.payload.record.documents.at(-1)?.source}</pre>
                    <pre>{JSON.stringify(opened.payload.record.runs.map(({ policy, input }) => ({ policy, ...input })), null, 2)}</pre>
                </details>
                <LobbyResults runs={recordRuns(opened.payload.record)} allyCoverage={opened.payload.record.allyCoverage} witness={{disabled:locked,open:openPvpWitness}} />
                <div className="builder-fields">
                    <label>실제 경기 결과<select aria-label="실제 경기 결과" disabled={locked || conflict} value={actual.outcome}
                        onChange={e => setActual({ ...actual, outcome: e.target.value as typeof actual.outcome })}>
                        {Object.entries(outcomes).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
                    </select></label>
                    <ActualMatchFields actual={actual} change={setActual} disabled={locked||conflict}/>
                    <label>실제 결과 메모<textarea aria-label="실제 결과 메모" disabled={locked || conflict} maxLength={500}
                        value={actual.note} onChange={e => setActual({ ...actual, note: e.target.value })} /></label>
                    <Button size="compact" disabled={locked || conflict} onClick={() => void operation(async () => {
                        if (opened.payload.kind !== 'pvp' || isPvpComparison(opened.payload.record)) return;
                        const payload: Payload = { kind: 'pvp', record: { ...opened.payload.record, actual: actualResult.parse(actual) } };
                        const saved = await repository.edit(opened, { ...opened.info, updatedAt: now() }, payload);
                        addRow(saved); show(saved); setNotice('실제 결과를 저장했습니다.');
                    })}>실제 결과 저장</Button>
                </div>
                {pvpConsent && <label><input type="checkbox" checked={pvpConsent.allowed} disabled={locked}
                    onChange={e => pvpConsent.change(e.target.checked)} />정제된 PvP 입력을 실행 서버로 보내기 허용</label>}
                <Button size="compact" disabled={locked || pvpConsent?.allowed === false}
                    onClick={() => void runSaved(opened)}>저장 입력으로 재실행</Button>
                {pvpRerun && <section aria-label="PvP 재실행 결과">
                    <h4>재실행 결과</h4><p>아군 모델 근거는 저장 당시 자료이며, 상대 모델 근거는 이번 실행 결과입니다.</p>
                    {pvpRerun.find(run => run.result?.evaluation)?.result?.evaluation?.engine !== opened.info.versions.engine &&
                        <p>저장할 때와 다른 엔진 버전이거나 현재 엔진 버전을 확인하지 못했습니다.</p>}
                    <LobbyResults runs={pvpRerun} allyCoverage={opened.payload.record.allyCoverage} witness={{disabled:locked,open:openPvpWitness}} />
                </section>}
            </section>}
            {opened.payload.kind==='pvp'&&isPvpComparison(opened.payload.record)&&(()=>{
                const record=opened.payload.record;
                const cells=comparisonRecords(record);
                return <section aria-label="저장한 PvP 비교">
                    <p>예측 시점 {new Date(record.capturedAt).toLocaleString('ko-KR')} · {record.lineups.length}개 편성 × {record.slots.length}개 상대</p>
                    <p>저장 당시 편성·가설과 조건부 승률입니다. 실제 출전 결과는 선택한 한 조합에만 기록합니다.</p>
                    {cells.map(cell=><section key={cell.lineupIndex+':'+cell.slot} aria-label={record.lineups[cell.lineupIndex]+' 상대 '+cell.slot}>
                        <h4>{record.lineups[cell.lineupIndex]} · 상대 {cell.slot}</h4>
                        <p>실제 결과 {record.actual?.lineupIndex===cell.lineupIndex&&record.actual.slot===cell.slot?outcomes[record.actual.outcome]:'미확인'}</p>
                        {cell.error&&<p>조립 불가 · {cell.error}</p>}
                        {cell.record&&<>
                            <details><summary>저장한 편성·정책·가설 입력</summary>
                                <pre>{cell.record.documents.at(-1)?.source}</pre>
                                <pre>{JSON.stringify(cell.record.runs.map(({policy,input})=>({policy,...input})),null,2)}</pre>
                            </details>
                            <LobbyResults runs={recordRuns(cell.record)} allyCoverage={cell.record.allyCoverage} witness={{disabled:locked,open:openPvpWitness}}/>
                        </>}
                    </section>)}
                    <div className="builder-fields">
                        <label>실제 경기 조합<select aria-label="실제 경기 조합" value={actualCell} disabled={locked||conflict} onChange={e=>{
                            setActualCell(e.target.value);setActual(emptyActual());
                        }}><option value="">선택</option>{cells.map(c=><option key={c.lineupIndex+':'+c.slot} value={c.lineupIndex+':'+c.slot}>
                            {record.lineups[c.lineupIndex]} · 상대 {c.slot}</option>)}</select></label>
                        <label>실제 경기 결과<select aria-label="실제 경기 결과" value={actual.outcome} disabled={locked||conflict||!actualCell}
                            onChange={e=>setActual({...actual,outcome:e.target.value as typeof actual.outcome})}>
                            {Object.entries(outcomes).map(([key,label])=><option key={key} value={key}>{label}</option>)}
                        </select></label>
                        <ActualMatchFields actual={actual} change={setActual} disabled={locked||conflict||!actualCell}/>
                        <label>실제 결과 메모<textarea aria-label="실제 결과 메모" value={actual.note} maxLength={500} disabled={locked||conflict||!actualCell}
                            onChange={e=>setActual({...actual,note:e.target.value})}/></label>
                        <Button size="compact" disabled={locked||conflict||!actualCell} onClick={()=>void operation(async()=>{
                            const [lineupIndex,slot]=actualCell.split(':').map(Number);
                            if(!cells.some(c=>c.lineupIndex===lineupIndex&&c.slot===slot))throw new Error('실제 경기 조합을 선택하세요.');
                            const payload:Payload={kind:'pvp',record:{...record,actual:{...actualResult.parse(actual),lineupIndex,slot}}};
                            const saved=await repository.edit(opened,{...opened.info,updatedAt:now()},payload);
                            addRow(saved);show(saved);setNotice('실제 결과를 저장했습니다.');
                        })}>실제 결과 저장</Button>
                    </div>
                    {pvpConsent&&<label><input type="checkbox" checked={pvpConsent.allowed} disabled={locked}
                        onChange={e=>pvpConsent.change(e.target.checked)}/>정제된 PvP 입력을 실행 서버로 보내기 허용</label>}
                    <Button size="compact" disabled={locked||pvpConsent?.allowed===false} onClick={()=>void runSaved(opened)}>저장 입력으로 재실행</Button>
                    {comparisonRerun&&<section aria-label="PvP 비교 재실행 결과">
                        <h4>재실행 결과</h4><p>아군 모델 근거는 저장 당시 자료이며, 상대 모델 근거는 이번 실행 결과입니다.</p>
                        {comparisonRerun.map(cell=>{
                            const original=cells.find(c=>c.lineupIndex===cell.lineupIndex&&c.slot===cell.slot);
                            const changed=cell.runs.some((run,i)=>run.result?.evaluation?.engine!==original?.record?.runs[i]?.result?.evaluation?.engine);
                            return <section key={cell.lineupIndex+':'+cell.slot} aria-label={record.lineups[cell.lineupIndex]+' 상대 '+cell.slot}>
                                <h5>{record.lineups[cell.lineupIndex]} · 상대 {cell.slot}</h5>
                                {changed&&<p>저장할 때와 다른 엔진 버전이거나 현재 엔진 버전을 확인하지 못했습니다.</p>}
                                {cell.error&&<p>{cell.error}</p>}
                                <LobbyResults runs={cell.runs} allyCoverage={original?.record?.allyCoverage} witness={{disabled:locked,open:openPvpWitness}}/>
                            </section>;
                        })}
                    </section>}
                </section>;
            })()}
            {conflict && <div className="builder-fields" aria-label="서버 저장 충돌 해결">
                <p>편집한 이름과 설명은 아직 저장되지 않았습니다. 최신본을 열면 이 편집은 사라집니다.</p>
                <Button variant="outline" size="compact" disabled={locked} onClick={() => void operation(async () => {
                    const latest = await repository.read(opened.info.id); addRow(latest); show(latest);
                })}>서버 최신본 열기</Button>
                <Button variant="outline" size="compact" disabled={locked || !edited.name.trim()} onClick={() => void operation(() =>
                    create(opened.payload, (edited.name.trim().slice(0, 94) + ' 복제'), edited.description))}>내 편집을 별도 복제로 저장</Button>
                <Button variant="outline" size="compact" disabled={locked || !edited.name.trim()} onClick={() => {
                    if (window.confirm('서버 최신 내용은 그대로 두고, 이름과 설명에만 내 편집을 적용할까요?'))
                        void saveMetadata(opened, true);
                }}>최신본에 이름·설명 다시 저장</Button>
            </div>}
            {opened.payload.kind === 'gear' && <p>장비 배정은 요약만 복구합니다. 재탐색하려면 계정 파일을 다시 선택하고 후보를 새로 지정하세요.</p>}
            {(opened.payload.kind === 'goal' || opened.payload.kind === 'analysis') && <details>
                <summary>목표·제약을 편집한 파생 작업 만들기</summary>
                <p>기존 Runtime 분석 AST를 그대로 편집합니다. 원본 문서와 기존 결과는 변경하지 않습니다.</p>
                <label>목표·제약 JSON<textarea disabled={locked} aria-label="목표·제약 JSON" rows={10}
                    value={goalText ?? JSON.stringify((({ goals, constraints, mode, horizon, budget }) =>
                        ({ goals, constraints, mode, horizon, budget }))(opened.payload.kind === 'goal'
                            ? opened.payload.request : opened.payload.result.input), null, 2)}
                    onChange={event => setGoalText(event.target.value)}/></label>
                <Button size="compact" disabled={locked || !goalText} onClick={() => void operation(async () => {
                    const value = opened.payload;
                    if (value.kind !== 'goal' && value.kind !== 'analysis') return;
                    const base = value.kind === 'goal' ? value.request : value.result.input;
                    const edit = JSON.parse(goalText!);
                    const request = analyzeConditionsSchema.parse({ ...base, ...edit, op: 'analyze_conditions', documents: base.documents });
                    await create({ kind: 'goal', request }, (opened.info.name + ' 목표 변형').slice(0, 100), opened.info.description);
                })}>편집한 목표를 별도 저장</Button>
            </details>}
            {rerun && <p aria-label="재실행 결과">{describe(rerun)}</p>}
            {['goal', 'analysis', 'inverse','gear','party'].includes(opened.payload.kind) && <details>
                <summary>저장 분석 입력·결과</summary><pre>{JSON.stringify(opened.payload, null, 2)}</pre>
            </details>}
        </section>}
        {!!runs.length && <div className="builder-fields">
            {([0, 1] as const).map((i) => <label key={i}>저장 실행 {i === 0 ? 'A' : 'B'}
                <select aria-label={'저장 실행 ' + (i === 0 ? 'A' : 'B')} value={pair[i]} onChange={event =>
                    setPair(i === 0 ? [event.target.value, pair[1]] : [pair[0], event.target.value])}>
                    <option value="">선택</option>{runs.map(row => <option key={row.id} value={row.id}>{row.name}</option>)}</select>
            </label>)}
            <Button size="compact" disabled={locked || !pair[0] || !pair[1]} onClick={() => void compareSaved()}>저장된 두 실행 비교</Button>
        </div>}
    </section>;
}
