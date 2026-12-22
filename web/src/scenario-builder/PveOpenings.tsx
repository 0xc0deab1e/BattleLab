import { useState } from 'react';
import { resolveScenario, type LibraryUse } from '../content-library/library';
import { maxDslDocuments, type Document } from '../contracts/protocol';
import { Button } from '../shared/ui';
import type { GoalRequest, GoalResult } from './GoalAnalysis';
import { PveOwnedLineups } from './PveOwnedLineups';
import type { ComponentProps } from 'react';
import { pveOpenings } from './pveGoals';

export function PveOpenings({ busy, execute, openEditor, analyze, owned }: {
    busy: boolean;
    owned: Omit<ComponentProps<typeof PveOwnedLineups>, 'id' | 'depth' | 'busy' | 'openEditor' | 'onRunning'>;
    execute: (documents: Document[], op: 'batch', library: LibraryUse) => void;
    openEditor: (documents: Document[], library?: LibraryUse) => void;
    analyze: (request: GoalRequest) => Promise<GoalResult | undefined>;
}) {
    const [id, setId] = useState(pveOpenings[0].id);
    const [loading, setLoading] = useState(false);
    const [ownedRunning, setOwnedRunning] = useState(false);
    const [error, setError] = useState('');
    const [statistics, setStatistics] = useState<Extract<GoalResult['statistics'], { successPaths: number }>>();
    const selected = pveOpenings.find(item => item.id === id)!;
    const pending = busy || loading || ownedRunning;

    async function run(operation: 'batch' | 'editor' | 'goal') {
        setLoading(true);
        setStatistics(undefined);
        setError('');
        try {
            const { documents, library } = await resolveScenario('outerplane', selected.id);
            if (documents.length > maxDslDocuments) throw new Error('재현에 필요한 콘텐츠 문서 수가 한도를 초과합니다.');
            if (operation === 'batch') execute(documents, 'batch', library);
            else if (operation === 'editor') openEditor(documents, library);
            else {
                const result = await analyze({ op: 'analyze_conditions', mode: 'seed', documents,
                    horizon: { maxDepth: selected.depth }, goals: selected.goals });
                setStatistics(result && 'successPaths' in result.statistics ? result.statistics : undefined);
            }
        } catch (problem) { setError((problem as Error).message); }
        finally { setLoading(false); }
    }
    return <details className="panel">
        <summary>PvE 공개 모델 재현</summary>
        <div className="builder-body">
            <label>전투 모델<select aria-label="PvE 전투 모델" value={id} disabled={pending}
                onChange={event => { setId(event.target.value); setError(''); setStatistics(undefined); }}>
                {pveOpenings.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}
            </select></label>
            <p className="muted">공개 자료를 바탕으로 만든 오프닝입니다. 보스 피해·전체 웨이브·클리어·순위 점수는 예측하지 않습니다.</p>
            <div className="builder-tools">
                <Button size="compact" onClick={() => void run('batch')} disabled={pending}>오프닝 재현</Button>
                <Button size="compact" variant="outline" onClick={() => void run('goal')} disabled={pending}>목표 분석</Button>
                <Button size="compact" variant="outline" onClick={() => void run('editor')} disabled={pending}>DSL 편집기에서 열기</Button>
            </div>
            <p>Seed 12 · {selected.depth}행동 · {selected.goals.map(goal => goal.name).join(' + ')}</p>
            {statistics && <p role="status">목표 충족 {statistics.successPaths} · 실패 {statistics.failurePaths} · 미확정 {statistics.indeterminatePaths}</p>}
            {error && <p role="alert">{error}</p>}
            <PveOwnedLineups {...owned} id={selected.id} depth={selected.depth} busy={busy || loading} openEditor={openEditor} onRunning={setOwnedRunning}/>
        </div>
    </details>;
}
