import { useState } from 'react';
import type { Catalog, Document } from '../contracts/protocol';
import { Button } from '../shared/ui';
import { actionOf, type Run } from '../simulator/compare';
import { summarizeContributions } from '../simulator/contributions';
import type { Comparison } from '../workspace/model';
import { generateScenario, type Draft, type Participant } from './draft';
import type { GoalRequest, GoalResult, GoalSheet } from './GoalAnalysis';

export type BattleCandidate = { name: string; actor: Participant; evidence: 'snapshot' | 'projection' | 'experiment' };
type Anchor = { lineup: Draft; content: Document[]; actor: BattleCandidate };
export type ComparisonBattle = { run?: Run; error?: string };
type Result = ComparisonBattle & { candidate: BattleCandidate; goal?: GoalResult };
const types = { snapshot: '계정 조립 기반', projection: '공개 표로 계산한 가상 성장', experiment: '가상 전투 설정' };
const sameSlot = (a: Participant, b: Participant) => a.id === b.id && a.definition === b.definition && a.team === b.team;
const sameContent = (a: Document[], b: Document[]) => a.length === b.length &&
    a.every((doc, i) => doc.file === b[i].file && doc.source === b[i].source);
const ratio = (value: { numerator: string; denominator: string }) =>
    value.denominator === '1' ? value.numerator : value.numerator + '/' + value.denominator;

export function GrowthBattle({ actor, draft, catalog, reserved, busy, sheet, simulate, analyze, open, projected, owned, versionCompatible, useCandidate,
    actorName, skillName, contentReady }: {
    actor: Participant; draft: Draft; catalog?: Catalog; reserved: string[]; busy: boolean; sheet: GoalSheet;
    simulate: (docs: Document[]) => Promise<ComparisonBattle>;
    useCandidate: (lineup: Draft) => void;
    analyze: (request: GoalRequest) => Promise<GoalResult | undefined>;
    open: (value: Comparison) => void;
    projected?: BattleCandidate; owned?: Participant; versionCompatible: boolean;
    actorName: (row: Participant) => string; skillName: (actor: string, skill: string) => string; contentReady: boolean;
}) {
    const [anchor, setAnchor] = useState<Anchor>();
    const [candidates, setCandidates] = useState<BattleCandidate[]>([]);
    const [results, setResults] = useState<Result[]>();
    const [goalInput, setGoalInput] = useState<GoalRequest>();
    const [running, setRunning] = useState(false);
    const [failure, setFailure] = useState('');
    const [evaluate, setEvaluate] = useState(false);
    const [name, setName] = useState('');
    const validAnchor = Boolean(anchor && catalog && sameSlot(anchor.actor.actor, actor) &&
        sameContent(anchor.content, catalog.documents) && versionCompatible);
    const evidence = (value: Participant): BattleCandidate['evidence'] => value === owned ? 'snapshot' : 'experiment';
    function capture() {
        if (!catalog || !contentReady || !versionCompatible) return;
        setFailure(''); setResults(undefined); setCandidates([]);
        setAnchor({ content: catalog.documents, lineup: draft, actor: { name: '기준', actor, evidence: evidence(actor) } });
    }
    function add(candidate?: BattleCandidate) {
        if (!validAnchor || candidates.length >= 6) return;
        const next = candidate ?? { name: name.trim() || '대안 ' + (candidates.length + 1), actor, evidence: evidence(actor) };
        if (!sameSlot(actor, next.actor)) return;
        setCandidates(rows => [...rows, next]); setName(''); setResults(undefined);
    }
    function withCandidate(candidate: BattleCandidate) {
        if (!anchor) return;
        return { ...anchor.lineup, participants: anchor.lineup.participants.map(row =>
            sameSlot(row, anchor.actor.actor) ? candidate.actor : row) };
    }
    async function run() {
        if (!anchor || !catalog || !validAnchor || !contentReady || !candidates.length || busy || running) return;
        setRunning(true); setFailure(''); setResults(undefined); setGoalInput(undefined);
        try {
            const entries = [anchor.actor, ...candidates].map(candidate => {
                const scenario = generateScenario(withCandidate(candidate)!, catalog, reserved);
                return { candidate, documents: [...anchor.content, scenario] };
            });
            const conditions: GoalRequest | undefined = evaluate && sheet.goals.length ? {
                op: 'analyze_conditions', mode: 'exact', conditionResult: 'goal_only', documents: entries[0].documents,
                goals: sheet.goals, constraints: sheet.constraints, horizon: { maxDepth: Number(anchor.lineup.limit) },
                budget: { maxNodes: 1200, maxAttempts: 1000, maxSplits: 64 }
            } : undefined;
            const evaluated: Result[] = [];
            for (const row of entries) {
                const battle = await simulate(row.documents);
                const goal = conditions && await analyze({ ...conditions, documents: row.documents });
                evaluated.push({ candidate: row.candidate, ...battle, goal });
            }
            setGoalInput(conditions); setResults(evaluated);
        } catch (error) { setFailure((error as Error).message); }
        finally { setRunning(false); }
    }
    const first = results?.[0];
    return <details aria-label="성장 전투 비교">
        <summary>성장·장비의 전투 결과 비교</summary>
        <p>현재 편성을 기준으로 고정한 뒤, 같은 참가자의 성장·장비를 바꿔 대안으로 담으세요. 상대·행동 계획·Seed는 기준을 유지합니다.</p>
        <Button type="button" size="compact" disabled={busy || running || !contentReady || !versionCompatible}
            onClick={capture}>현재 편성을 기준으로 고정</Button>
        {anchor && <p>{actorName(anchor.actor.actor)} · Seed {anchor.lineup.seed} · {anchor.lineup.limit}턴 · 행동 {anchor.lineup.actions.length}개
            {!validAnchor && ' · 캐릭터 또는 콘텐츠가 달라졌습니다. 기준을 다시 고정하세요.'}</p>}
        {validAnchor && <fieldset disabled={busy || running || !contentReady}>
            <label>대안 이름<input maxLength={60} value={name} onChange={event => setName(event.target.value)}/></label>
            <Button type="button" size="compact" disabled={candidates.length >= 6}
                onClick={() => add()}>현재 캐릭터를 대안에 담기</Button>
            {projected && <Button type="button" size="compact" disabled={candidates.length >= 6}
                onClick={() => add(projected)}>{projected.name} 대안에 담기</Button>}
            {!!candidates.length && <ul>{candidates.map((candidate, i) => <li key={i}>{candidate.name} · {types[candidate.evidence]}{' '}
                <Button type="button" size="compact" variant="ghost" aria-label={candidate.name + ' 삭제'} onClick={() => {
                    setCandidates(rows => rows.filter((_, index) => index !== i)); setResults(undefined);
                }}>삭제</Button></li>)}</ul>}
            {!anchor?.lineup.actions.length && <p className="muted">직접 행동이 필요한 전투라면 행동 계획을 작성한 뒤 기준을 고정하세요.</p>}
            <label><input type="checkbox" checked={evaluate} disabled={!sheet.goals.length}
                onChange={event => setEvaluate(event.target.checked)}/> 저장된 분석 목표도 정확 평가</label>
            <Button type="button" size="compact" disabled={!candidates.length} onClick={() => void run()}>같은 조건으로 전투 비교</Button>
        </fieldset>}
        {failure && <p role="alert">{failure}</p>}
        {results && <section aria-label="성장 전투 비교 결과" aria-live="polite">
            <table className="run-compare-table"><thead><tr><th>구성</th><th>첫 행동 / 본인 스킬</th><th>가한 HP 피해</th><th>최종 HP / 결과</th>
                {goalInput && <th>목표 성공 확률 범위</th>}<th>상세</th></tr></thead><tbody>
                {results.map(({ candidate, run: battle, error, goal }, i) => {
                    const actions = battle?.events.filter(event => event.kind === 'action_started').flatMap(event => actionOf(event) ?? []);
                    const own = actions?.filter(action => action.actor === candidate.actor.id);
                    const firstAction = actions?.[0];
                    const damage = battle && summarizeContributions(battle.events);
                    const final = battle?.checkpoints.at(-1)?.state.units.find(row => row.id === candidate.actor.id);
                    const stats = goal?.statistics;
                    return <tr key={i}><th>{candidate.name} · {types[candidate.evidence]}</th>
                        <td>{firstAction ? skillName(firstAction.actor, firstAction.skill) : '—'} / {own?.length ?? '—'}
                            {!!own?.length && <details><summary>스킬 순서</summary><ol>{own.map((action, j) =>
                                <li key={j}>{skillName(action.actor, action.skill)}{action.burstLevel > 0 && ' · 버스트 ' + action.burstLevel}</li>)}</ol></details>}</td>
                        <td>{damage ? (damage.totals.dealt[candidate.actor.id] ?? 0).toLocaleString() : '—'}
                            {damage && (damage.unknown.dealt[candidate.actor.id] || damage.unmappedDamage) ? ' + 미확인' : ''}</td>
                        <td>{final ? final.hp + '/' + final.maxHp : '—'} / {battle?.outcome?.kind === 'victory' ?
                            battle.outcome.team + ' 승리' : battle?.outcome?.kind === 'ongoing' ? '턴 한도' : battle ? '무승부' : '실행 실패'}</td>
                        {goalInput && <td>{stats && 'successLowerBound' in stats ?
                            ratio(stats.successLowerBound) + ' ~ ' + ratio(stats.successUpperBound) : '미확인'}</td>}
                        <td>{error && <details><summary>실패 원인</summary>{error}</details>}{i > 0 && first?.run && battle && <Button type="button" size="compact" onClick={() =>
                            open({ kind: 'comparison', runs: [first.run!, battle], goal: goalInput, verdicts: goalInput ? [first.goal, goal] : undefined })}>
                            기준과 A/B 비교</Button>}
                            {contentReady && validAnchor && <Button type="button" size="compact" variant="outline" disabled={busy || running} onClick={() => {
                                const lineup = withCandidate(candidate);
                                if (lineup) useCandidate(lineup);
                            }}>이 구성으로 분석</Button>}</td></tr>;
                })}
            </tbody></table>
            <p className="muted">일괄 실행은 기록된 행동을 따릅니다. 대안에서 행동 순서·버스트 조건이 어긋나면 계획을 자동 수정하지 않습니다. 정확 목표 평가는 기록 이후 첫 유효 행동 정책의 확률 범위입니다.</p>
        </section>}
    </details>;
}
