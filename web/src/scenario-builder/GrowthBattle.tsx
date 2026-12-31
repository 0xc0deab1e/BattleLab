import { useState } from 'react';
import type { Catalog, Document } from '../contracts/protocol';
import { Button } from '../shared/ui';
import { actionOf, type Run } from '../simulator/compare';
import { summarizeContributions } from '../simulator/contributions';
import type { Comparison } from '../workspace/model';
import { generateScenario, type Draft, type Participant } from './draft';
import type { GoalRequest, GoalResult, GoalSheet } from './GoalAnalysis';
import { remainingCost, combinedInvestmentCost, specialInvestmentLabel, type SkillCostTier, type SkillInvestment, type SpecialInvestment } from './growthCost';
import { growthTableSource, useGrowthTable } from './useGrowthTable';
import { originalSkillLevels, patchSkillLevels } from './training';
import { captureComparisonCoverage, type ComparisonSideCoverage } from './pvpCoverage';
import { ComparisonModelCoverage } from './ModelCoveragePanel';

export type BattleCandidate = { name: string; actor: Participant;
    evidence: 'snapshot' | 'projection' | 'experiment'; actions?: Draft['actions']; skillInvestment?: SkillInvestment[]; projectionBase?: Participant; specialInvestments?: SpecialInvestment[]; unpricedSpecial?: boolean };
type Anchor = { lineup: Draft; content: Document[]; actor: BattleCandidate };
export type ComparisonBattle = { run?: Run; error?: string };
type Result = ComparisonBattle & { candidate: BattleCandidate; goal?: GoalResult; coverage: ComparisonSideCoverage };
const types = { snapshot: '계정 조립 기반', projection: '공개 표로 계산한 가상 성장', experiment: '가상 전투 설정' };
const sameSlot = (a: Participant, b: Participant) => a.id === b.id && a.team === b.team;
// New registered definitions may extend the catalog, but nothing in the captured
// baseline may change. Run both sides with the same candidate-aware catalog.
const containsContent = (baseline: Document[], current: Document[]) =>
    baseline.every(doc => current.some(row => row.file === doc.file && row.source === doc.source));

const sameActions = (left: Draft['actions'], right: Draft['actions']) =>
    left.length === right.length && left.every((row, i) => {
        const other = right[i];
        return row.actor === other.actor && row.skill === other.skill &&
            row.targets === other.targets && row.burst === other.burst;
    });

function replacementPlan(base: Draft['actions'], edited: Draft['actions'], id: string) {
    if (base.length !== edited.length || base.some((row, i) => row.actor !== edited[i].actor ||
        (row.actor !== id && (row.skill !== edited[i].skill || row.targets !== edited[i].targets || row.burst !== edited[i].burst))))
        throw new Error('교체할 참가자의 스킬·버스트·대상만 편집하세요. 행동 수와 다른 참가자의 계획은 기준과 같아야 합니다.');
    return edited;
}
const ratio = (value: { numerator: string; denominator: string }) =>
    value.denominator === '1' ? value.numerator : value.numerator + '/' + value.denominator;

export function GrowthBattle({ actor, draft, catalog, reserved, busy, sheet, simulate, analyze, open, projected, owned, versionCompatible, useCandidate,
    actorName, skillName, contentReady, draftReady, replacements, prepareReplacement, knownRoster, restore }: {
    actor: Participant; draft: Draft; catalog?: Catalog; reserved: string[]; busy: boolean; sheet: GoalSheet;
    simulate: (docs: Document[]) => Promise<ComparisonBattle>;
    useCandidate: (lineup: Draft) => void;
    analyze: (request: GoalRequest) => Promise<GoalResult | undefined>;
    open: (value: Comparison) => void;
    projected?: BattleCandidate; owned?: Participant; versionCompatible: boolean;
    actorName: (row: Participant) => string; skillName: (actor: string, skill: string) => string; contentReady: boolean;
    draftReady: boolean; replacements: {id: string; name: string}[];
    prepareReplacement: (definition: string) => Promise<void>; knownRoster?: ReadonlySet<string>;
    restore: (lineup: Draft) => void;
}) {
    const [anchor, setAnchor] = useState<Anchor>();
    const [candidates, setCandidates] = useState<BattleCandidate[]>([]);
    const [results, setResults] = useState<Result[]>();
    const [goalInput, setGoalInput] = useState<GoalRequest>();
    const [running, setRunning] = useState(false);
    const [failure, setFailure] = useState('');
    const [evaluate, setEvaluate] = useState(false);
    const [name, setName] = useState('');
    const [replacement, setReplacement] = useState('');
    const [useEditedPlan, setUseEditedPlan] = useState(false);
    const [skillTargets, setSkillTargets] = useState<Record<string,string>>({});
    const [skillTier, setSkillTier] = useState<SkillCostTier | ''>('');
    const [tableVersion, setTableVersion] = useState('');
    const [holdings, setHoldings] = useState<Record<string,string>>({});
    const { table, fileName, error: tableError, readGrowthTable } = useGrowthTable();
    const validAnchor = Boolean(anchor && catalog && sameSlot(anchor.actor.actor, actor) &&
        containsContent(anchor.content, catalog.documents) && versionCompatible);
    const evidence = (value: Participant): BattleCandidate['evidence'] => value === owned ? 'snapshot' : 'experiment';
    const baseActor = anchor?.actor.actor;
    const skillOptions = catalog?.units.find(unit => unit.id === baseActor?.definition)?.skills.filter(skill => skill.maxLevel > 1) ?? [];
    const startLevel = (id: string) => baseActor?.levels[id] ? Number(baseActor.levels[id])
        : baseActor?.imported ? undefined : 1;
    const changes = skillOptions.flatMap(({ id }) => {
        const displayed = startLevel(id), to = Number(skillTargets[id] || 0);
        // A scenario override is not an observed starting skill level for the account.
        const from = baseActor?.imported && originalSkillLevels(baseActor)[id] !== baseActor.levels[id] ? undefined : displayed;
        return to > (displayed ?? 1) ? [{ id, from, to }] : [];
    });
    const projectionMismatch = (candidate: BattleCandidate) =>
        !!candidate.projectionBase && candidate.projectionBase !== baseActor;
    const investmentBasis = (candidate: BattleCandidate) => candidate.specialInvestments
        ? [candidate.skillInvestment && '스킬 강화', ...candidate.specialInvestments.map(item =>
            specialInvestmentLabel[item.kind] + ' 강화 +' + item.from + ' → +' + item.to)].filter(Boolean).join(' + ') + ' · 동일 장착품 재조립'
        : candidate.unpricedSpecial ? '별도 성장 실험 · 특수장비 비용 미산정'
        : !candidate.skillInvestment ? undefined
        : candidate.projectionBase ? '스킬 성장 재조립 · 정적 스탯 포함'
        : candidate.actor.imported ? '스킬만 실험 변경 · 조립 스탯 고정'
        : '스킬만 변경 · 편성 스탯 고정';
    function capture() {
        if (!catalog || !contentReady || !versionCompatible) return;
        setFailure(''); setResults(undefined); setCandidates([]); setUseEditedPlan(false); setSkillTargets({});
        if (baseActor && baseActor.definition !== actor.definition) setSkillTier('');
        setAnchor({ content: catalog.documents, lineup: structuredClone(draft), actor: { name: '기준', actor, evidence: evidence(actor) } });
    }
    function add(candidate?: BattleCandidate) {
        if (!anchor || !catalog || !validAnchor || candidates.length >= 6) return;
        const next = candidate ?? { name: name.trim() || '대안 ' + (candidates.length + 1), actor, evidence: evidence(actor) };
        if (!sameSlot(actor, next.actor) || projectionMismatch(next)) return;
        try {
            let actions: Draft['actions'] | undefined;
            if (next.actor.definition !== anchor.actor.actor.definition) {
                actions = replacementPlan(anchor.lineup.actions, draft.actions, actor.id);
            } else if (!next.skillInvestment && !next.specialInvestments && useEditedPlan && !sameActions(anchor.lineup.actions, draft.actions)) {
                if (!draft.actions.length) throw new Error('대안의 일괄 실행용 행동 계획을 작성하세요.');
                actions = draft.actions;
            }
            // Subsequent editor changes must not modify a captured candidate.
            actions = actions?.map(row => ({ ...row }));
            const candidate = structuredClone({ ...next, actions });
            generateScenario(withCandidate(candidate)!, catalog, reserved);
            setCandidates(rows => [...rows, candidate]); setName(''); setFailure(''); setResults(undefined);
        } catch (error) { setFailure((error as Error).message); }
    }
    function addSkillInvestment() {
        if (!baseActor || !changes.length) return;
        const levels = { ...baseActor.levels };
        for (const { id, to } of changes) levels[id] = String(to);
        add({
            name: name.trim() || changes.map(({ id, to }) => skillName(baseActor.id, id) + ' Lv ' + to).join(' + '),
            actor: { ...baseActor, ...patchSkillLevels(baseActor, levels) },
            evidence: 'experiment',
            skillInvestment: changes,
        });
        setSkillTargets({});
    }
    function withCandidate(candidate: BattleCandidate) {
        if (!anchor) return;
        return { ...anchor.lineup, libraryRoots: draft.libraryRoots, actions: candidate.actions ?? anchor.lineup.actions,
            participants: anchor.lineup.participants.map(row =>
            sameSlot(row, anchor.actor.actor) ? candidate.actor : row) };
    }
    async function run() {
        if (!anchor || !catalog || !validAnchor || !draftReady || !candidates.length || busy || running) return;
        setRunning(true); setFailure(''); setResults(undefined); setGoalInput(undefined);
        try {
            const entries = [anchor.actor, ...candidates].map(candidate => {
                const evaluatedDraft = withCandidate(candidate)!;
                const scenario = generateScenario(evaluatedDraft, catalog, reserved);
                return { candidate, documents: [...catalog.documents, scenario],
                    coverage: captureComparisonCoverage(evaluatedDraft.participants, candidate.actor.team, false, evaluatedDraft.mode) };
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
                evaluated.push({ candidate: row.candidate, ...battle, goal, coverage: row.coverage });
            }
            setGoalInput(conditions); setResults(evaluated);
        } catch (error) { setFailure((error as Error).message); }
        finally { setRunning(false); }
    }
    const first = results?.[0];
    const hasSkillCandidates = candidates.some(row => row.skillInvestment);
    const hasSpecialCandidates = candidates.some(row => row.specialInvestments);
    const tableForCosts = tableVersion.trim() ? table : undefined;
    const costRows = results?.map(({candidate}) => (candidate.skillInvestment || candidate.specialInvestments)
        ? combinedInvestmentCost(tableForCosts, skillTier, candidate.skillInvestment ?? [], candidate.specialInvestments ?? [])
        : undefined);
    const hasCostRows = costRows?.some(Boolean);
    const costInputName = hasSpecialCandidates ? '성장 투자 비용 입력' : '스킬 투자 비용 입력';
    const costFileName = hasSpecialCandidates ? '성장 비용 표 JSON' : '스킬 성장 표 JSON';
    const costMaterials = new Map(costRows?.flatMap(row =>
        row ? row.known.map(item => [item.id, item.name] as const) : []));
    const damageFor = (damage: ReturnType<typeof summarizeContributions> | undefined, id: string) =>
        damage && !damage.unknown.dealt[id] && !damage.unmappedDamage ? damage.totals.dealt[id] ?? 0 : undefined;
    const baseDamage = first?.run && damageFor(summarizeContributions(first.run.events), first.candidate.actor.id);
    const hasAlternativePlan = (candidate: BattleCandidate) =>
        candidate.actor.definition === anchor?.actor.actor.definition && candidate.actions !== undefined;
    return <details aria-label="성장 전투 비교">
        <summary>성장·장비의 전투 결과 비교</summary>
        <p>현재 편성을 고정한 뒤 성장·장비를 바꾸거나 같은 자리에 다른 캐릭터를 넣어 대안으로 담으세요. 상대와 Seed는 고정됩니다.</p>
        <Button type="button" size="compact" disabled={busy || running || !contentReady || !versionCompatible}
            onClick={capture}>현재 편성을 기준으로 고정</Button>
        {anchor && <p>{actorName(anchor.actor.actor)} · Seed {anchor.lineup.seed} · {anchor.lineup.limit}턴 · 행동 {anchor.lineup.actions.length}개
            {!validAnchor && ' · 캐릭터 또는 콘텐츠가 달라졌습니다. 기준을 다시 고정하세요.'}</p>}
        {validAnchor && <fieldset disabled={busy || running || !draftReady}>
            <Button type="button" size="compact" variant="outline" onClick={() => {
                const lineup = anchor && withCandidate(anchor.actor);
                if (lineup) { restore(lineup); setFailure(''); }
            }}>기준 편성 복원</Button>
            <label>가상 교체 캐릭터<select aria-label="가상 교체 캐릭터" value={replacement} onChange={event => setReplacement(event.target.value)}>
                <option value="">선택</option>
                {replacements.filter(row => row.id !== actor.definition).map(row => <option value={row.id} key={row.id}>
                    {row.name}{knownRoster && !knownRoster.has(row.id) ? ' · 계정 목록에 없음' : ''}
                </option>)}
            </select></label>
            <Button type="button" size="compact" disabled={!replacement || replacement === actor.definition}
                onClick={() => void prepareReplacement(replacement)}>가상 교체 설정</Button>
            {anchor?.actor.actor.definition !== actor.definition && <p className="muted">가상 교체는 계정 장비를 옮기지 않습니다.
                교체 자리의 스킬·버스트·대상만 현재 행동 계획에서 고친 뒤 대안에 담으세요.</p>}
            {anchor?.actor.actor.definition === actor.definition &&
                <label><input type="checkbox" checked={useEditedPlan} onChange={event => setUseEditedPlan(event.target.checked)}/>
                    현재 행동 계획을 대안에 사용</label>}
            {anchor?.actor.actor.definition === actor.definition && useEditedPlan &&
                <p className="muted">일괄 실행용 행동 계획을 직접 편집한 뒤 대안에 담으세요. 기준 계획은 바뀌지 않습니다.</p>}
            <label>대안 이름<input maxLength={60} value={name} onChange={event => setName(event.target.value)}/></label>
            <Button type="button" size="compact" disabled={candidates.length >= 6}
                onClick={() => add()}>현재 캐릭터를 대안에 담기</Button>
            {projected && <Button type="button" size="compact" disabled={candidates.length >= 6 || projectionMismatch(projected)}
                onClick={() => add(projected)}>{projected.name} 대안에 담기</Button>}
            {projected && projectionMismatch(projected) && <p className="muted">
                성장 재조립 후보는 조립에 사용한 편성을 기준으로 다시 고정해야 비용과 효과를 비교할 수 있습니다.
            </p>}
            {!!skillOptions.length && baseActor?.definition === actor.definition && <details aria-label="스킬 투자 대안">
                <summary>스킬 강화 투자 대안 만들기</summary>
                <p>기준의 편성·장비·행동을 그대로 사용하고 지정한 스킬 단계만 바꿉니다.
                    미기록 스킬은 기준 전투에서 기본 Lv 1이지만, 실제 투자 비용은 미확인으로 남습니다.</p>
                {baseActor.imported && <p className="notice">여기서 만든 후보는 조립 스탯을 고정합니다.
                    스킬에 따른 상시 스탯까지 반영하려면 유효 스펙 비교에서 스킬만 가상 강화하고 전투 비교로 보내세요.
                    계정 원본과 다른 가상 기준 단계의 비용은 미확인으로 표시합니다.</p>}
                <div className="builder-fields">{skillOptions.map(skill => {
                    const from = startLevel(skill.id);
                    return <label key={skill.id}>{skillName(baseActor.id, skill.id)} 투자 목표
                        <select aria-label={skillName(baseActor.id, skill.id) + ' 투자 목표'} value={skillTargets[skill.id] ?? ''} onChange={event =>
                            setSkillTargets({ ...skillTargets, [skill.id]: event.target.value })}>
                            <option value="">{from === undefined ? '유지 (미기록)' : '유지 (Lv ' + from + ')'}</option>
                            {Array.from({ length: skill.maxLevel }, (_, i) => i + 1).filter(level => level > (from ?? 1))
                                .map(level => <option key={level} value={level}>Lv {level}</option>)}
                        </select>
                    </label>;
                })}</div>
                <Button type="button" size="compact" disabled={!changes.length || candidates.length >= 6}
                    onClick={addSkillInvestment}>스킬 투자 대안 담기</Button>
            </details>}
            {!!candidates.length && <ul>{candidates.map((candidate, i) => <li key={i}>{candidate.name} · {actorName(candidate.actor)} · {types[candidate.evidence]}{hasAlternativePlan(candidate) && ' · 성장·장비 + 별도 행동 계획'}{investmentBasis(candidate) && ' · ' + investmentBasis(candidate)}{' '}
                <Button type="button" size="compact" variant="ghost" aria-label={candidate.name + ' 삭제'} onClick={() => {
                    setCandidates(rows => rows.filter((_, index) => index !== i)); setResults(undefined);
                }}>삭제</Button></li>)}</ul>}
            {!anchor?.lineup.actions.length && <p className="muted">직접 행동이 필요한 전투라면 행동 계획을 작성한 뒤 기준을 고정하세요.</p>}
            <label><input type="checkbox" checked={evaluate} disabled={!sheet.goals.length}
                onChange={event => setEvaluate(event.target.checked)}/> 저장된 분석 목표도 정확 평가</label>
            <Button type="button" size="compact" disabled={!candidates.length} onClick={() => void run()}>같은 조건으로 전투 비교</Button>
        </fieldset>}
        {failure && <p role="alert">{failure}</p>}
        {(hasSkillCandidates || hasSpecialCandidates) && <details open aria-label={costInputName}>
            <summary>{costInputName}</summary>
            <p><a href={growthTableSource} download>Outerpedia 기준 파일 (GV 1.11.802)</a>.
                적용 표와 비용 등급을 직접 확인하세요. 입력 파일과 보유량은 이 화면에서만 사용하고 전송·저장하지 않습니다.</p>
            <div className="builder-fields">
                <label>{costFileName}<input type="file" accept=".json,application/json" onChange={event => {
                    if (event.currentTarget.files?.[0]) {
                        setTableVersion(''); setHoldings({});
                        void readGrowthTable(event.currentTarget.files[0]);
                    }
                }}/></label>
                <label>확인한 성장 표 버전<input value={tableVersion} onChange={e => setTableVersion(e.target.value)} maxLength={80}
                    placeholder="예: GV 1.11.802" disabled={!table}/></label>
                {hasSkillCandidates && <label>스킬 비용 표 등급<select aria-label="스킬 비용 표 등급" value={skillTier} onChange={e => setSkillTier(e.target.value as SkillCostTier | '')}>
                    <option value="">미확인</option>{['1','2','3'].map(tier => <option key={tier}>{tier}</option>)}
                </select></label>}
                {[...costMaterials].map(([id, label]) => <label key={id}>{label} 보유량
                    <input type="number" min="0" step="1" value={holdings[id] ?? ''}
                        onChange={e => setHoldings({ ...holdings, [id]: e.target.value })}/>
                </label>)}
            </div>
            {fileName && <p>입력 파일: {fileName}</p>}
            {tableError && <p role="alert">{tableError}</p>}
        </details>}
        {results && <section aria-label="성장 전투 비교 결과" aria-live="polite">
            <table className="run-compare-table"><thead><tr><th>구성</th><th>첫 행동 / 본인 스킬</th><th>가한 HP 피해</th><th>최종 HP · AP / 결과</th><th>모델 적용 범위</th>
                {goalInput && <th>목표 성공 확률 범위</th>}{hasCostRows && <th>{hasSpecialCandidates ? '재료 · 골드 / 부족량' : '교본 · 골드 / 부족량'}</th>}<th>상세</th></tr></thead><tbody>
                {results.map(({ candidate, run: battle, error, goal, coverage }, i) => {
                    const actions = battle?.events.filter(event => event.kind === 'action_started').flatMap(event => actionOf(event) ?? []);
                    const own = actions?.filter(action => action.actor === candidate.actor.id);
                    const firstAction = actions?.[0];
                    const damage = battle && summarizeContributions(battle.events);
                    const final = battle?.checkpoints.at(-1)?.state.units.find(row => row.id === candidate.actor.id);
                    const stats = goal?.statistics;
                    const dealt = damageFor(damage, candidate.actor.id);
                    const delta = dealt !== undefined && baseDamage !== undefined ? dealt - baseDamage : undefined;
                    const costs = costRows?.[i];
                    return <tr key={i}><th>{candidate.name} · {actorName(candidate.actor)} · {types[candidate.evidence]}
                            {hasAlternativePlan(candidate) && ' · 성장·장비 + 별도 행동 계획'}{investmentBasis(candidate) && ' · ' + investmentBasis(candidate)}</th>
                        <td>{firstAction ? firstAction.actor + ' · ' + skillName(firstAction.actor, firstAction.skill) : '—'} / {own?.length ?? '—'}
                            {!!own?.length && <details><summary>스킬 순서</summary><ol>{own.map((action, j) =>
                                <li key={j}>{skillName(action.actor, action.skill)}{action.burstLevel > 0 && ' · 버스트 ' + action.burstLevel}</li>)}</ol>
                                {final && Object.entries(final.cooldowns).filter(([, turns]) => turns > 0).map(([skill, turns]) =>
                                    <p key={skill}>{skillName(candidate.actor.id, skill)} 남은 쿨타임 {turns}턴</p>)}
                            </details>}</td>
                        <td>{damage ? (damage.totals.dealt[candidate.actor.id] ?? 0).toLocaleString() : '—'}
                            {damage && (damage.unknown.dealt[candidate.actor.id] || damage.unmappedDamage) ? ' + 미확인' : ''}
                            {(candidate.skillInvestment || candidate.specialInvestments) && <small> (기준 대비 {delta === undefined ? '미확인' : (delta > 0 ? '+' : '') + delta.toLocaleString()})</small>}</td>
                        <td>{final ? final.hp + '/' + final.maxHp + ' · ' + final.actionPoints + ' AP' : '—'} / {battle?.outcome?.kind === 'victory' ?
                            battle.outcome.team + ' 승리' : battle?.outcome?.kind === 'ongoing' ? '분석 턴 한도' : battle?.outcome?.kind === 'stage_turn_limit_failed' ? '스테이지 실패 · 콘텐츠 제한 도달' : battle ? '무승부' : '실행 실패'}</td>
                        <td><ComparisonModelCoverage coverage={coverage}/></td>
                        {goalInput && <td>{stats && 'successLowerBound' in stats ?
                            ratio(stats.successLowerBound) + ' ~ ' + ratio(stats.successUpperBound) : '미확인'}</td>}
                        {hasCostRows && <td>{i === 0 ? '강화 없음 · 비용 0' : costs ? <>
                            <ul>{costs.known.map(({ id, name, count }) => {
                                const shortage = remainingCost(count, holdings[id] ?? '');
                                return <li key={id}>{name} {count.toLocaleString()} {costs.missing.length ? '확인된 소계' : '필요'} ·
                                    부족량 {shortage === undefined ? '미확인' : (costs.missing.length ? '최소 ' : '') + shortage.toLocaleString()}</li>;
                            })}</ul>
                            {!!costs.missing.length && <details><summary>전체 비용 미확인</summary><ul>
                                {costs.missing.map(reason => <li key={reason}>{reason}</li>)}
                            </ul></details>}
                        </> : (hasSpecialCandidates ? '비용 비교 대상 아님' : '스킬 투자 대안 아님')}</td>}
                        <td>{error && <details><summary>실패 원인</summary>{error}</details>}{i > 0 && first?.run && battle && <Button type="button" size="compact" onClick={() =>
                            open({ kind: 'comparison', runs: [first.run!, battle],
                                basis: hasAlternativePlan(candidate) ? 'growth_and_plan' : undefined,
                                goal: goalInput, verdicts: goalInput ? [first.goal, goal] : undefined, modelCoverage: [first.coverage, coverage] })}>
                            기준과 A/B 비교</Button>}
                            {draftReady && validAnchor && <Button type="button" size="compact" variant="outline" disabled={busy || running} onClick={() => {
                                const lineup = withCandidate(candidate);
                                if (lineup) useCandidate(lineup);
                            }}>이 구성으로 분석</Button>}</td></tr>;
                })}
            </tbody></table>
            <p className="muted">일괄 실행은 기본적으로 기준 행동을 따릅니다. 별도 행동 계획을 사용한 결과는 성장·장비와 행동 계획을 함께 바꾼 비교입니다. 행동 순서·버스트 조건이 어긋나면 자동 수정하지 않습니다. 정확 목표 평가는 기록 이후 첫 유효 행동 정책의 확률 범위입니다.</p>
        </section>}
    </details>;
}
