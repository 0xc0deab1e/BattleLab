import { useEffect, useState } from 'react';
import { ZodError } from 'zod';
import { Button } from '../shared/ui';
import { download } from '../scenario-builder/Builder';
import { notifyFailure } from '../shared/FailureToasts';
import { children, compactRecord, kifuSchema, lineFrom, pathRecord, pathTo, planDocuments, root, type Kifu, type KifuNode, type RecordedAction } from './kifu';

type Props = {
    record: Kifu | null; selection: string; viewing?: string; busy: boolean; incompatibleStored: boolean;
    onView: (id: string, path?: string) => void; onLoad: (record: Kifu) => Promise<string | undefined>;
    onFullExport: (record: Kifu) => Promise<Kifu | undefined>;
    onRevise: (documents: Kifu['documents'], actions: RecordedAction[], source?: Kifu) => void;
    onName: (id: string, name?: string) => void; onDelete: (id: string) => void;
    onAnalyze: (documents: Kifu['documents'], prefix: number) => Promise<string | undefined>;
    actorName: (actor: string) => string;
};
const fileLimit = 64_000_000;

export function KifuPanel({ record, selection, viewing, busy, incompatibleStored, onView, onLoad, onFullExport, onRevise, onName, onDelete, onAnalyze, actorName }: Props) {
    const [collapsed, setCollapsed] = useState<Set<string>>(new Set());
    const [editing, setEditing] = useState<{ id: string; name: string }>();
    const [plan, setPlan] = useState<RecordedAction[]>();
    const [seed, setSeed] = useState('');
    const [documents, setDocuments] = useState<Kifu['documents']>([]);
    const [problem, setProblem] = useState('');
    const [analysis, setAnalysis] = useState('');
    const [exportNotice, setExportNotice] = useState('');
    const [incompatible, setIncompatible] = useState<{ record: Kifu; source: string }>();
    const previous = incompatible?.record ?? (incompatibleStored ? record : null);
    function report(message: string) {
        setProblem(message);
        notifyFailure(message);
    }
    const selected = record && (selection === root || record.nodes[selection]) ? selection : root;
    const path = record ? lineFrom(record, selected) : [];
    const activePath = new Set(path.map(node => node.id));
    async function saveFile(file: string, value: Kifu, compact = false) {
        setExportNotice('');
        setProblem('');
        try {
            const data = compact ? compactRecord(value) : await onFullExport(value);
            if (!data) {
                report('상세 관측을 모두 복원하지 못해 전체 파일을 만들지 않았습니다. 실행 오류를 확인하거나 경량 기보를 저장하세요.');
                return;
            }
            const blob = new Blob([JSON.stringify(data)], { type: 'application/json;charset=utf-8' });
            setProblem(download(file, blob));
            if (blob.size > fileLimit)
                setExportNotice('파일은 외부 분석용으로 저장되지만, 64 MB를 넘어 이 화면에서 다시 불러올 수 없습니다.');
        } catch (error) { report(String(error)); }
    }
    useEffect(() => {
        if (!record || !viewing || viewing === root) return;
        const ancestors = pathTo(record, viewing).map(node => node.id);
        setCollapsed(old => old.size && ancestors.some(id => old.has(id)) ? new Set([...old].filter(id => !ancestors.includes(id))) : old);
    }, [record, viewing]);

    function row(node: KifuNode, alternate: boolean, level: number, promoted: boolean) {
        const { action } = node;
        return <li key={node.id} className="kifu-row" data-node-id={node.id} style={{ marginInlineStart: Math.min(level, 15) * 16 }}
            data-alternate={alternate} data-highlight={viewing === node.id} data-selected={activePath.has(node.id)} data-main={promoted}>
            <button type="button" className="kifu-action" aria-current={viewing === node.id ? 'step' : undefined}
                onClick={() => onView(node.id)}>
                <code>{action.turn.padStart(2, '0')}</code> <strong>{actorName(action.actor)}</strong>
                <span>{action.slot ? `S${action.slot} · ` : ''}{action.displayName ?? action.skill}{action.burstLevel > 0 ? ` B${action.burstLevel}` : ''}</span>
                <small>{action.targets.map(actorName).join(', ')}{action.selectedBy === 'auto' ? ' · 자동' : ''}</small>
                {node.name && !alternate && <small>{node.name}</small>}
            </button>
            {alternate && <div className="kifu-branch-tools">{node.name && <span>{node.name}</span>}
                <Button size="compact" variant="ghost" aria-expanded={!collapsed.has(node.id)} onClick={() => {
                    setCollapsed(old => {
                        const copy = new Set(old);
                        if (copy.has(node.id)) copy.delete(node.id); else copy.add(node.id);
                        return copy;
                    });
                }}>{collapsed.has(node.id) ? '펼치기' : '접기'}</Button>
                <Button size="compact" variant="ghost" disabled={busy} onClick={() => setEditing({ id: node.id, name: node.name })}>이름 변경</Button>
                <Button size="compact" variant="ghost" disabled={busy} onClick={() => onName(node.id)}>메인라인 승격</Button>
                <Button size="compact" variant="ghost" disabled={busy} onClick={() => {
                    if (window.confirm('이 대안 행동과 하위 경로를 삭제하시겠습니까?')) onDelete(node.id);
                }}>분기 삭제</Button>
                {editing?.id === node.id && <form onSubmit={event => {
                    event.preventDefault(); onName(node.id, editing.name); setEditing(undefined);
                }}><input aria-label="분기 이름" value={editing.name} onChange={event => setEditing({ id: node.id, name: event.target.value })}/>
                    <Button size="compact" type="submit">저장</Button></form>}
            </div>}
        </li>;
    }
    function lines(parent: string, level: number, onMain: boolean): React.ReactNode[] {
        if (!record) return [];
        const defaults = record.main[parent];
        return children(record, parent).sort((a, b) => Number(b.id === defaults) - Number(a.id === defaults)).flatMap(node => {
            const alternate = node.id !== defaults;
            if (!alternate) {
                const alternatives = children(record, parent).filter(child => child.id !== defaults);
                return [row(node, false, level, onMain), ...alternatives.flatMap(child => [
                    row(child, true, level, false), ...(!collapsed.has(child.id) ? lines(child.id, level + 1, false) : [])
                ]), ...lines(node.id, level, onMain)];
            }
            return [];
        });
    }
    const updateAction = (index: number, patch: Partial<RecordedAction>) =>
        setPlan(old => old?.map((action, i) => i === index ? { ...action, ...patch } : action));
    return <section className="panel kifu-panel" aria-label="전투 기보">
        <div className="panel-head"><h2>전투 기보</h2>
            <label className="builder-file">기보 불러오기<input type="file" accept=".json" aria-label="기보 파일" disabled={busy}
                onChange={async event => {
                    const file = event.currentTarget.files?.[0]; event.currentTarget.value = '';
                    if (!file) return;
                    try {
                        if (file.size > fileLimit) throw new Error('기보 파일이 64 MB를 초과합니다.');
                        const source = await file.text();
                        const imported = kifuSchema.parse(JSON.parse(source));
                        const error = await onLoad(imported);
                        if (error === 'incompatible_engine') setIncompatible({ record: imported, source });
                        if (!error) { setIncompatible(undefined); setPlan(undefined); }
                        setProblem('');
                    } catch (error) { report(error instanceof ZodError ? '지원되는 기보 버전과 필수 기록을 확인하세요.' : String(error)); }
                }}/></label>
        </div>
        {previous && <div className="notice">
            <p>엔진 버전이 달라 이전 기보를 정확히 복원할 수 없습니다. 이전 기보를 저장할 수 있습니다. 재실행은 현재 엔진에서 새 결과를 생성하며, 행동이 일치하지 않으면 해당 위치에서 중단합니다.</p>
            <div className="kifu-controls">
                <Button size="compact" variant="outline" onClick={() => setProblem(download('battlelab-incompatible-kifu.json', incompatible?.source ?? JSON.stringify(previous)))}>이전 기보 저장</Button>
                <Button size="compact" variant="outline" disabled={busy} onClick={() => {
                    setIncompatible(old => old ?? { record: previous, source: JSON.stringify(previous) });
                    onRevise(previous.documents, [], previous);
                }}>초기 편성으로 새 전투</Button>
                <Button size="compact" variant="outline" disabled={busy} onClick={() =>
                    {
                        setIncompatible(old => old ?? { record: previous, source: JSON.stringify(previous) });
                        onRevise(previous.documents, pathTo(previous, previous.live.parent).map(node => node.action), previous);
                    }}>현재 엔진에서 기록 재실행</Button>
            </div>
        </div>}
        {record && <>
            <div className="kifu-controls">
                <Button size="compact" variant={viewing === root ? 'default' : 'outline'} aria-current={viewing === root ? 'step' : undefined}
                    onClick={() => onView(root)}>초기 상태</Button>
                <Button size="compact" variant="outline" onClick={() => onView(path.at(-1)?.id ?? root)}>경로 끝</Button>
                <Button size="compact" variant="outline" onClick={() => onView(lineFrom(record, root).at(-1)?.id ?? root, root)}>메인라인</Button>
            </div>
            <ol className="kifu-list">{lines(root, 0, true)}</ol>
            <div className="kifu-controls">
                <Button size="compact" variant="outline" disabled={busy} aria-label="전체 기보 저장" onClick={() => void saveFile('battlelab-kifu.json', record)}>전체 기보 저장 <small>· 관측 포함</small></Button>
                <Button size="compact" variant="outline" onClick={() => void saveFile('battlelab-light-kifu.json', record, true)}>경량 기보 저장</Button>
                <Button size="compact" variant="outline" disabled={busy} onClick={() => void saveFile('battlelab-path.json', pathRecord(record, selected))}>선택 경로 저장</Button>
                <Button size="compact" variant="outline" onClick={() => {
                    try { download('battlelab-path.battle', planDocuments(record.documents, path.map(node => node.action)).map(doc => doc.source).join('\n\n')); }
                    catch (error) { report(String(error)); }
                }}>선택 경로 DSL</Button>
                <Button size="compact" variant="outline" onClick={() => {
                    setPlan(path.map(node => node.action)); setSeed(record.seed); setDocuments(record.documents); setProblem('');
                }}>행동 계획 편집</Button>
                <Button size="compact" variant="outline" disabled={busy} onClick={async () => {
                    setAnalysis('');
                    try {
                        setAnalysis(await onAnalyze(planDocuments(record.documents, path.map(node => node.action)),
                            viewing && viewing !== root ? pathTo(record, viewing).length : 0) ?? '');
                    } catch (error) { report(String(error)); }
                }}>접두부 고정 탐색</Button>
            </div>
            {analysis && <p role="status" className="notice">{analysis}</p>}
        </>}
        {plan && <div className="builder-body">
            <label>Seed<input value={seed} onChange={event => setSeed(event.target.value)}/></label>
            <ol>{plan.map((action, index) => <li key={index} className="builder-tools">
                <input aria-label={`행동 ${index + 1} 주체`} value={action.actor} onChange={e => updateAction(index, { actor: e.target.value })}/>
                <input aria-label={`행동 ${index + 1} 스킬`} value={action.skill} onChange={e => updateAction(index, { skill: e.target.value })}/>
                <select aria-label={`행동 ${index + 1} 버스트`} value={action.burstLevel} onChange={e => updateAction(index, { burstLevel: Number(e.target.value) })}>
                    {[0, 1, 2, 3].map(level => <option key={level}>{level}</option>)}</select>
                <input aria-label={`행동 ${index + 1} 대상 순서`} value={action.targets.join(' ')} onChange={e => updateAction(index, { targets: e.target.value.split(' ') })}/>
                <Button size="compact" variant="ghost" onClick={() => setPlan(plan.filter((_, i) => i !== index))}>행동 삭제</Button>
                <Button size="compact" variant="ghost" disabled={index === 0} onClick={() => {
                    const ordered = [...plan];
                    [ordered[index - 1], ordered[index]] = [ordered[index], ordered[index - 1]];
                    setPlan(ordered);
                }}>위로</Button>
            </li>)}</ol>
            <Button size="compact" variant="outline" onClick={() => setPlan([...plan,
                { actor: '', skill: '', turn: String(plan.length + 1), burstLevel: 0, targets: [], selectedBy: 'manual' }])}>행동 추가</Button>
            <details><summary>초기 입력 문서</summary>{documents.map((doc, i) => <label key={doc.file}>{doc.file}
                <textarea value={doc.source} onChange={e => {
                    const source = e.target.value;
                    setDocuments(old => old.map((item, j) => i === j ? { ...item, source } : item));
                }}/></label>)}</details>
            <Button size="compact" disabled={busy} onClick={() => {
                try {
                    const actions = plan.map(action => ({ ...action, targets: action.targets.join(' ').trim().split(/\s+/).filter(Boolean) }));
                    onRevise(planDocuments(documents, [], seed), actions); setProblem('');
                }
                catch (error) { report(String(error)); }
            }}>행동 계획 재실행</Button>
        </div>}
        {exportNotice && <p role="status" className="notice">{exportNotice}</p>}
        {problem && <p role="alert" className="notice">{problem}</p>}
    </section>;
}
