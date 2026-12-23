import { useState } from 'react';
import { Button } from '../shared/ui';
import { maxDslDocuments, type Catalog, type Document, type LegalOpponentPolicy, type OpponentEvaluationRequest as Request, type OpponentEvaluationResult as Result, type OpponentWitness } from '../contracts/protocol';
import { mergeDocuments } from '../content-library/manifest';
import { generateFighter, modeDeclarations, type Draft, type Participant } from './draft';
import type { GearGoal } from './GoalAnalysis';
import { actionPolicy, integer, parseSeeds, probability } from './partyModel';

import { PublicOpponentSpec } from './PublicOpponentSpec';

type Priorities = NonNullable<Request['policies'][number]['actors']>;
type Choice = Priorities[number]['choices'][number];
type Hypothesis = { id: string; roster: Participant[]; catalog: Catalog; actors: Priorities; weight: string; context?: string; legalPolicy?: LegalOpponentPolicy };
type Policy = { id: string; actors: Priorities };
type Rational = Result['policies'][number]['results'][number]['observedMass'];
type Bounds = Result['policies'][number]['aggregate']['mean'];
const asNumber = (value: Rational) => Number(value.numerator) / Number(value.denominator);
const displayNumber = (value: Rational | null) => value === null ? '미확인' : asNumber(value).toLocaleString('ko-KR', { maximumFractionDigits: 4 });
const percent = (value: Rational) => (100 * asNumber(value)).toLocaleString('ko-KR', { maximumFractionDigits: 4 }) + '%';
const bounds = (value: Bounds | null) => value === null ? '가중치 없음' :
    value.lower.numerator === value.upper.numerator && value.lower.denominator === value.upper.denominator
        ? percent(value.lower) : percent(value.lower) + ' ~ ' + percent(value.upper);
const slots = (roster: Participant[]) => roster.map(p => [p.id, p.team]).sort(([a], [b]) => a.localeCompare(b));
const uniqueLabel = (prefix: string, rows: { id: string }[]) => {
    let index = 1;
    while (rows.some(row => row.id === prefix + index)) index++;
    return prefix + index;
};

function PriorityEditor({ actors, roster, choices, setChoices, catalog }: {
    actors: Participant[]; roster: Participant[]; choices: Priorities; setChoices: (value: Priorities) => void; catalog: Catalog;
}) {
    return <>{actors.map(actor => {
        const rows = choices.find(row => row.actorId === actor.id)?.choices ?? [];
        const skills = catalog.units.find(unit => unit.id === actor.definition)?.skills ?? [];
        const update = (updated: Choice[]) => setChoices([...choices.filter(row => row.actorId !== actor.id), { actorId: actor.id, choices: updated }]);
        const replace = (index: number, next: Partial<Choice>) => update(rows.map((row, i) => i === index ? { ...row, ...next } : row));
        return <fieldset key={actor.id}><legend>{actor.id} · {actor.definition}</legend>
            {rows.map((row, index) => <div className="builder-fields" key={index}>
                <label>우선 행동 {index + 1}<select value={row.skillId} onChange={e => replace(index, { skillId: e.target.value, burstLevel: 0 })}>
                    <option value="">선택</option>{skills.map(skill => <option key={skill.id}>{skill.id}</option>)}</select></label>
                <label>버스트<select value={row.burstLevel} onChange={e => replace(index, { burstLevel: +e.target.value })}>
                    {[0, 1, 2, 3].map(level => <option key={level}>{level}</option>)}</select></label>
                <label>대상 ID (순서대로)<input value={row.targets.join(' ')}
                    onChange={e => replace(index, { targets: e.target.value.split(/\s+/) })}/></label>
                <Button size="compact" type="button" disabled={index === 0} onClick={() => {
                    const changed = [...rows];
                    [changed[index - 1], changed[index]] = [changed[index], changed[index - 1]];
                    update(changed);
                }}>한 단계 위로</Button>
                <Button size="compact" type="button" onClick={() => update(rows.filter((_, i) => i !== index))}>행동 삭제</Button>
            </div>)}
            {!rows.length && <p className="muted">이 참가자의 우선 행동을 추가하세요.</p>}
            <Button type="button" size="compact" disabled={rows.length >= 16 || !skills.length}
                onClick={() => update([...rows, { skillId: skills[0].id, burstLevel: 0, targets: [] }])}>우선 행동 추가</Button>
            <small>대상: {roster.map(p => p.id).join(', ')}</small>
        </fieldset>;
    })}</>;
}

export function OpponentAnalysis({ draft, catalog, documents, goal, busy, run, open, openWitness, versionOf }: {
    draft: Draft; catalog?: Catalog; documents?: Document[]; goal?: GearGoal; busy: boolean;
    run: (request: Request) => Promise<Result | undefined>;
    versionOf: (id: string) => string | undefined;
    open: (documents: Document[]) => void;
    openWitness: (witness: OpponentWitness) => void;
}) {
    const [side, setSide] = useState('');
    const [policies, setPolicies] = useState<Policy[]>([]);
    const [hypotheses, setHypotheses] = useState<Hypothesis[]>([]);
    const [weighted, setWeighted] = useState(false);
    const [mode, setMode] = useState<Extract<Request['mode'], 'seed' | 'exact'>>('exact');
    const [seeds, setSeeds] = useState('0');
    const [minimum, setMinimum] = useState('50');
    const [nodes, setNodes] = useState('1000');
    const [attempts, setAttempts] = useState('1000');
    const [splits, setSplits] = useState('64');
    const [answer, setAnswer] = useState<{ result: Result; input: Request; examples: Map<string, Document[]> }>();
    const [trace, setTrace] = useState<{ input: Request; policyId: string; hypothesisId: string;
        paths: { win: OpponentWitness | null; loss: OpponentWitness | null } }>();
    const [problem, setProblem] = useState('');
    const [running, setRunning] = useState(false);
    const team = side || draft.participants[0]?.team || '';
    const allies = draft.participants.filter(p => p.team === team);
    const opponents = draft.participants.filter(p => p.team !== team);
    const inherited = (roster: Participant[]) => {
        try {
            const rows = actionPolicy('priorities', { ...draft, actions: draft.actions.filter(a => roster.some(p => p.id === a.actor)) });
            return rows.kind === 'priorities' ? rows.actors : [];
        } catch { return []; }
    };
    const capturePolicy = () => {
        setAnswer(undefined);
        setPolicies(previous => [...previous, { id: uniqueLabel('정책 ', previous), actors: inherited(allies) }]);
    };
    const captureHypothesis = () => {
        if (!catalog) return;
        setAnswer(undefined);
        setHypotheses(previous => [...previous, { id: uniqueLabel('가설 ', previous), roster: structuredClone(opponents), catalog, actors: inherited(opponents), weight: '' }]);
    };
    async function evaluate() {
        if (busy || running || !catalog || !goal || !documents || !policies.length || !hypotheses.length) return;
        setProblem(''); setAnswer(undefined); setRunning(true);
        try {
            const validate = (rows: Priorities, roster: Participant[], context: Catalog) => roster.map(actor => {
                const choices = rows.find(row => row.actorId === actor.id)?.choices;
                if (!choices?.length || choices.some(choice => !context.units.find(unit => unit.id === actor.definition)?.skills.some(skill => skill.id === choice.skillId)))
                    throw new Error(actor.id + '의 우선 행동을 확인하세요.');
                return { actorId: actor.id, choices: choices.map(choice => ({ ...choice, targets: choice.targets.filter(Boolean) })) };
            });
            const worlds = hypotheses.map(row => {
                if (JSON.stringify(slots(row.roster)) !== JSON.stringify(slots(opponents)))
                    throw new Error(row.id + ': 상대 참가자 ID와 진영을 현재 편성과 맞춰 주세요.');
                return { id: row.id, ...(row.legalPolicy ? { legalPolicy: row.legalPolicy } : { actors: validate(row.actors, row.roster, row.catalog) }),
                    fighters: row.roster.map(p => ({ actorId: p.id, definitionId: p.definition, fighter: generateFighter(p, row.catalog, false, draft.mode) })),
                    ...(weighted ? { weight: integer(row.weight, 0, 1000000) } : {}) };
            });
            if (weighted && !worlds.some(row => (row.weight ?? 0) > 0)) throw new Error('가중치 합계는 0보다 커야 합니다.');
            const initial = documents.at(-1)!;
            const definitions = mergeDocuments(documents.slice(0, -1), hypotheses.flatMap(row => row.catalog.documents));
            if (definitions.length + 1 > maxDslDocuments || definitions.some(doc => doc.file === initial.file))
                throw new Error('가설 콘텐츠 문서 수 또는 시나리오 파일 이름을 확인하세요.');
            const base = { op: 'evaluate_opponents' as const, teamId: team, documents: [...definitions, initial], ...goal,
                policies: policies.map(row => ({ ...row, actors: validate(row.actors, allies, catalog) })),
                hypotheses: worlds, minSuccess: probability(minimum), evidenceDetail: 'summary' as const };
            const maxNodes = integer(nodes, 1, 5000);
            const input: Request = structuredClone(mode === 'seed' ? { ...base, mode, seeds: parseSeeds(seeds), budget: { maxNodes } }
                : { ...base, mode, budget: { maxNodes, maxAttempts: integer(attempts, 1, 5000), maxSplits: integer(splits, 0, 1000) } });
            const result = await run(input);
            if (!result) throw new Error('상대 가설 평가에 실패했습니다.');
            const examples = new Map<string, Document[]>(worlds.map(row => {
                const source = [`(scenario (seed ${draft.seed}) (max_turns ${draft.limit})`, ...modeDeclarations(draft, catalog),
                    ...allies.map(p => generateFighter(p, catalog, false, draft.mode)),
                    ...row.fighters.map(p => p.fighter), ')'].join('\n');
                return [row.id, [...definitions, { ...initial, source }]];
            }));
            setAnswer({ result, input, examples });
        } catch (error) { setProblem((error as Error).message); }
        finally { setRunning(false); }
    }
    async function findWitnesses(policyId: string, hypothesisId: string) {
        if (!answer || busy || running) return;
        const { input, result } = answer;
        setRunning(true); setTrace(undefined); setProblem('');
        try {
            const reply = await run({ ...input, witness: { policyId, hypothesisId } });
            if (reply?.engine !== result.engine) throw new Error('평가와 같은 엔진 버전에서 대표 경로를 찾으세요.');
            const column = reply.hypotheses.findIndex(row => row.id === hypothesisId);
            const paths = reply.policies.find(row => row.id === policyId)?.results[column]?.witnesses;
            if (!paths) throw new Error('대표 경로를 불러오지 못했습니다.');
            setTrace({ input, policyId, hypothesisId, paths });
        } catch (error) { setProblem((error as Error).message); }
        finally { setRunning(false); }
    }
    const selected = answer?.result;
    const resultAggregate = (aggregate: Result['policies'][number]['aggregate']) =>
        `평균 ${bounds(aggregate.mean)} · 최악 ${bounds(aggregate.worst)} · ${aggregate.weighted ? "가중 " + bounds(aggregate.weighted) : "가중치 없음"}`;
    return <details aria-label="복수 상대 가설 평가">
        <summary>복수 상대 가설 평가</summary>
        <p>상대의 비공개 정보를 추정하지 않습니다. 빌더에서 상대를 가상으로 조정한 뒤 현재 상대를 가설로 담으세요. 각 가설은 같은 상대 슬롯과 아군 편성을 사용합니다.</p>
        <fieldset disabled={busy || running || !catalog || !documents}>
        <label>평가할 아군 진영<select value={team} onChange={e => {
            setSide(e.target.value); setPolicies([]); setHypotheses([]); setAnswer(undefined);
        }}>{[...new Set(draft.participants.map(p => p.team))].map(id => <option key={id}>{id}</option>)}</select></label>
        <Button type="button" size="compact" disabled={!allies.length || policies.length === 8} onClick={capturePolicy}>아군 정책 추가</Button>
        <Button type="button" size="compact" disabled={!opponents.length || hypotheses.length === 12} onClick={captureHypothesis}>현재 상대를 가설에 담기</Button>
        {catalog && <PublicOpponentSpec opponents={opponents} catalog={catalog} room={12 - hypotheses.length} versionOf={versionOf}
            add={(actor, candidates) => {
                setAnswer(undefined);
                setHypotheses(previous => {
                    if (previous.length + candidates.length > 12) return previous;
                    const next = [...previous];
                    for (const candidate of candidates) {
                        const roster = opponents.map(row => row.id === actor.id ? candidate.actor : row);
                        next.push({ id: uniqueLabel('가설 ', next), roster: structuredClone(roster), catalog,
                            actors: inherited(roster), weight: '', context: candidate.name + ' · ' +
                            (candidate.type === 'assembled' ? '조립 프로필' : '가상 스탯') });
                    }
                    return next;
                });
            }}/>}
        <p className="muted">현재 행동 계획을 초기 우선순위로 가져옵니다. 실제 선택은 Runtime이 공개된 합법 행동에서 첫 일치 항목으로 결정합니다. 일치 항목이 없으면 정책 거부입니다.</p>
        {catalog && policies.map(row => <details key={row.id}><summary>{row.id} · {row.actors.flatMap(actor => actor.choices.map(choice => choice.skillId)).join(', ')}</summary>
            <PriorityEditor actors={allies} roster={draft.participants} choices={row.actors} catalog={catalog}
                setChoices={actors => { setAnswer(undefined); setPolicies(old => old.map(item => item.id === row.id ? { ...item, actors } : item)); }}/>
            <Button type="button" size="compact" onClick={() => { setAnswer(undefined); setPolicies(old => old.filter(item => item.id !== row.id)); }}>정책 삭제</Button>
        </details>)}
        <label><input type="checkbox" checked={weighted} onChange={e => { setWeighted(e.target.checked); setAnswer(undefined); }}/> 상대 가설에 명시적으로 가중치 부여</label>
        {catalog && hypotheses.map(row => <details key={row.id}><summary>{row.id} · {row.roster.map(p => p.definition).join(', ')}{row.context && ' · ' + row.context}</summary>
            {weighted && <label>상대 가설 가중치 (정수)<input value={row.weight} onChange={e => {
                const weight = e.target.value; setAnswer(undefined); setHypotheses(old => old.map(item => item.id === row.id ? { ...item, weight } : item));
            }}/></label>}
            <label>상대 행동 정책<select aria-label="상대 행동 정책" value={row.legalPolicy ? 'legal' : 'explicit'} onChange={e => {
                const legalPolicy = e.target.value === 'legal' ? {} : undefined;
                setAnswer(undefined);
                setHypotheses(old => old.map(item => item.id === row.id ? { ...item, legalPolicy } : item));
            }}><option value="explicit">명시 우선순위</option><option value="legal">기본 합법 행동</option></select></label>
            {row.legalPolicy && <LegalPolicyEditor value={row.legalPolicy} set={legalPolicy => {
                setAnswer(undefined);
                setHypotheses(old => old.map(item => item.id === row.id ? { ...item, legalPolicy } : item));
            }}/>}
            {!row.legalPolicy && <PriorityEditor actors={row.roster} roster={[...allies, ...row.roster]} choices={row.actors} catalog={row.catalog}
                setChoices={actors => { setAnswer(undefined); setHypotheses(old => old.map(item => item.id === row.id ? { ...item, actors } : item)); }}/>
            }
            <Button type="button" size="compact" onClick={() => { setAnswer(undefined); setHypotheses(old => old.filter(item => item.id !== row.id)); }}>가설 삭제</Button>
        </details>)}
        <label>가설 평가 방식<select value={mode} onChange={e => setMode(e.target.value as Extract<Request['mode'], 'seed' | 'exact'>)}>
            <option value="exact">정확 확률</option><option value="seed">Seed 표본</option></select></label>
        {mode === 'seed' && <label>가설 Seed 목록<input value={seeds} onChange={e => setSeeds(e.target.value)}/></label>}
        <label>가설 성공 기준 (%)<input value={minimum} onChange={e => setMinimum(e.target.value)}/></label>
        <details><summary>가설 탐색 한도</summary>
            <label>최대 노드<input value={nodes} onChange={e => setNodes(e.target.value)}/></label>
            {mode === 'exact' && <><label>최대 시도<input value={attempts} onChange={e => setAttempts(e.target.value)}/></label>
                <label>최대 확률 분기<input value={splits} onChange={e => setSplits(e.target.value)}/></label></>}
        </details>
        <Button type="button" size="compact" disabled={!goal || !policies.length || !hypotheses.length}
            onClick={() => void evaluate()}>{running ? '평가 중' : '상대 가설 평가 실행'}</Button>
        </fieldset>
        {problem && <p role="alert">{problem}</p>}
        {selected && <section aria-label="상대 가설 평가 결과" aria-live="polite">
            {selected.policies.map(policy => <section key={policy.id}>
                <h3>{policy.id} · 공개 행동만 사용</h3><p>{resultAggregate(policy.aggregate)}</p>
                <table className="run-compare-table"><thead><tr><th>가설</th><th>목표 성공</th><th>정산 피해</th><th>생존 인원</th><th>승률</th><th>관측 범위·근거</th></tr></thead>
                    <tbody>{policy.results.map((row, index) => <tr key={selected.hypotheses[index].id}><th>{selected.hypotheses[index].id}{selected.hypotheses[index].weight && " · 비중 " + percent(selected.hypotheses[index].weight!)}</th>
                        <td>{bounds(row.success)}</td><td>{displayNumber(row.expectedDamage)}</td><td>{displayNumber(row.expectedSurvivors)}</td>
                        <td>{row.victoryRate ? percent(row.victoryRate) : '미확인'}</td>
                        <td>{percent(row.observedMass)}{!row.evidence.complete && ' · 평가 미완료'}
                            <Button type="button" size="compact" disabled={busy || running}
                                onClick={() => void findWitnesses(policy.id, selected.hypotheses[index].id)}>대표 승패 기보 찾기</Button>
                            {trace && trace.input === answer?.input && trace.policyId === policy.id && trace.hypothesisId === selected.hypotheses[index].id &&
                                <div>{(['win', 'loss'] as const).map(kind => {
                                    const witness = trace.paths[kind];
                                    const name = kind === 'win' ? '승리' : '패배';
                                    return witness ? <Button key={kind} type="button" size="compact" disabled={busy || running}
                                        onClick={() => openWitness(witness)}>{name} 기보 열기</Button> : <p key={kind}>관측된 {name} 경로 없음</p>;
                                })}</div>}
                            <details><summary>상세 판정</summary><p>{row.verdict}</p>
                                {row.evidence.kind === 'exact' && <p>미탐색 {percent(row.evidence.unexplored)} · 미확정 {percent(row.evidence.indeterminate)} · 제약 제외 {percent(row.evidence.constraintExcluded)} · 정책 거부 {percent(row.evidence.policyRejected)} · 오류 {percent(row.evidence.error)}</p>}
                                {row.evidence.kind === 'seed_summary' && <p>미실행 {row.evidence.unrunSeedCount}개 · {row.evidence.groups.map(group => group.status + ' ' + group.count).join(' · ')}</p>}
                                {row.goalObservations.map(item => <p key={item.name}>{item.name}: {item.observed.join(', ') || '미확인'}</p>)}
                            </details></td></tr>)}</tbody></table>
            </section>)}
            <h3>완전 정보 기준선</h3>
            <p>제공한 정책 중에서 상대 가설을 미리 알고 고르는 경우의 범위입니다. 아래 정책 ID는 하한 기준 선택이며, 상한이 그 정책의 상한이라는 뜻은 아닙니다.</p>
            <p>{resultAggregate(selected.completeInformation.aggregate)}</p>
            <ul>{selected.completeInformation.results.map(row => <li key={row.hypothesisId}>{row.hypothesisId}: {bounds(row.success)} · 하한 선택 {row.policyId}</li>)}</ul>
            <p className="muted">대표 기보는 마지막 평가 입력에서 선택한 정책과 가설의 실제 관측 경로를 엽니다. 가설의 시작 상태는 아래에서 열 수 있습니다.</p>
            {selected.hypotheses.map(row => <Button key={row.id} size="compact" type="button" variant="outline"
                disabled={busy || running} onClick={() => { const docs = answer?.examples.get(row.id); if (docs) open(docs); }}>{row.id} 시작 상태 열기</Button>)}
        </section>}
    </details>;
}

export function LegalPolicyEditor({ value, set }: { value: LegalOpponentPolicy; set: (value: LegalOpponentPolicy) => void }) {
    return <>
        <p className="muted">합법 행동의 우선순위를 가정한 정책입니다. 승률은 선택한 가정에 따릅니다.</p>
        <label>스킬 우선순위<select aria-label="스킬 우선순위" value={(value.skillSlots ?? [3, 2, 1]).join('')} onChange={e =>
            set({ ...value, skillSlots: [...e.target.value].map(Number) })}>
            {['321', '312', '231', '213', '132', '123'].map(order =>
                <option key={order} value={order}>{[...order].map(slot => 'S' + slot).join(' → ')}</option>)}
        </select></label>
        <label>버스트<select aria-label="버스트" value={value.burst ?? 'never'} onChange={e => set({ ...value, burst: e.target.value as LegalOpponentPolicy['burst'] })}>
            <option value="never">사용 안 함</option><option value="highest_available">같은 스킬의 최고 합법 단계</option>
        </select></label>
        <label>대상 우선순위<select aria-label="대상 우선순위" value={value.targets ?? 'legal_order'} onChange={e => set({ ...value, targets: e.target.value as LegalOpponentPolicy['targets'] })}>
            <option value="legal_order">합법 행동 순서</option><option value="lowest_hp">현재 HP가 낮은 대상</option>
        </select></label>
    </>;
}
