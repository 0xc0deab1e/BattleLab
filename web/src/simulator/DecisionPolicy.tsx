import { useState } from 'react';
import type { Decision, PolicySearchResult, Rational } from '../contracts/protocol';
import { Button } from '../shared/ui';
import { validChoice } from './kifu';
import { decimal, exact } from './model';

const depths = [2, 4, 8];

function percent(value: Rational) {
    const scaled = { numerator: (BigInt(value.numerator) * 100n).toString(), denominator: value.denominator };
    const rendered = decimal(scaled);
    if (rendered === '0' && BigInt(value.numerator) > 0n) return '0.01% 미만';
    return `${rendered}%`;
}

function interval(lower: Rational, upper: Rational) {
    if (BigInt(lower.numerator) * BigInt(upper.denominator) === BigInt(upper.numerator) * BigInt(lower.denominator)) {
        return BigInt(lower.numerator) * 10_000n % BigInt(lower.denominator) === 0n ? percent(lower)
            : percent(lower).endsWith('미만') ? percent(lower) : `약 ${percent(lower)}`;
    }
    // Round outward so the displayed interval never claims a tighter bound.
    function outward(value: Rational, roundUp: boolean) {
        const d = BigInt(value.denominator);
        const hundredths = (BigInt(value.numerator) * 10_000n + (roundUp ? d - 1n : 0n)) / d;
        return `${decimal({ numerator: hundredths.toString(), denominator: '100' })}%`;
    }
    return `${outward(lower, false)} ~ ${outward(upper, true)}`;
}

function Evaluation({ name, evaluation }: { name: string; evaluation: PolicySearchResult['verification'] }) {
    const buckets = [
        ['성공', evaluation.success], ['실패', evaluation.failure], ['미확정', evaluation.indeterminate],
        ['제약 제외', evaluation.constraintExcluded], ['정책 거절', evaluation.policyRejected],
        ['미탐색', evaluation.unexplored], ['오류', evaluation.error]
    ] as const;
    return <div aria-label={name}>
        <strong title={`${exact(evaluation.lower)} ~ ${exact(evaluation.upper)}`}>{name} · 모델 승리 {interval(evaluation.lower, evaluation.upper)}</strong>
        <div className="muted">
            {buckets.filter(([label, mass]) => label === '미탐색' || BigInt(mass.numerator) !== 0n)
                .map(([label, mass]) => <span key={label} title={exact(mass)} className="mr-2">{label} {percent(mass)}</span>)}
        </div>
    </div>;
}

export function DecisionPolicy({ decision, actorName, busy, recommend }: {
    decision: Decision; actorName: (id: string) => string | undefined; busy: boolean;
    recommend: (depth: number) => Promise<PolicySearchResult | undefined>;
}) {
    const [depth, setDepth] = useState(4);
    const [result, setResult] = useState<PolicySearchResult>();
    const [running, setRunning] = useState(false);
    const actions = result?.firstActions.filter(({ actorId, action }) => actorId === decision.actorId &&
        validChoice(decision, { ...action, burstLevel: action.burstLevel ?? 0 }));
    const search = result?.search.mode === 'exact' ? result.search : undefined;
    async function run() {
        if (busy || running) return;
        setResult(undefined);
        setRunning(true);
        try { setResult(await recommend(depth)); }
        finally { setRunning(false); }
    }
    return <details className="mt-2 border-t pt-2">
        <summary>행동 추천</summary>
        <section aria-label="현재 행동 추천" className="grid gap-2 py-2">
            <p className="muted">현재 행동부터 선택한 횟수 안에 이 팀의 승리를 탐색합니다.
                기준 정책과 상대 팀은 첫 합법 행동을 사용합니다. 추천을 봐도 행동은 제출되지 않습니다.</p>
            <div className="flex flex-wrap items-center gap-2">
                <label>평가할 행동 수 <select value={depth} disabled={running || busy} onChange={event => {
                    setDepth(Number(event.target.value)); setResult(undefined);
                }}>
                    {depths.map(value => <option key={value} value={value}>{value}</option>)}
                </select></label>
                <Button type="button" variant="outline" size="compact" disabled={running || busy}
                    onClick={() => void run()}>현재 행동 추천 계산</Button>
                {running && <span role="status">추천 계산 중…</span>}
            </div>
            {result && <div role="status" aria-label="행동 추천 결과" className="grid gap-2">
                <div><strong>추천 첫 행동</strong>
                    {actions?.length ? <ul className="list-disc pl-5">{actions.map(({ action }, index) => {
                        const skill = decision.presentation?.find(row => row.skillId === action.skillId && row.burstLevel === (action.burstLevel ?? 0));
                        return <li key={index}>{skill?.name || action.skillId}
                            {action.burstLevel ? ` · 버스트 ${action.burstLevel}` : ''}
                            {action.targets.length > 0 && ` → ${action.targets.map(id => actorName(id) ?? id).join(', ')}`}</li>;
                    })}</ul> : <p className="muted">독립 검증에서 현재 결정의 합법 행동을 확인하지 못했습니다.</p>}
                </div>
                <Evaluation name="추천 정책 독립 검증" evaluation={result.verification}/>
                <Evaluation name="기준 정책 평가" evaluation={result.baseline}/>
                {search && <p>탐색 범위 {interval(search.lower, search.upper)} · {search.explorationComplete ? '탐색 완료' : '미탐색 분기 있음'}
                    {search.omittedObservationRules > 0 && ` · 반환하지 못한 정책 규칙 ${search.omittedObservationRules}개`}</p>}
                <p className="muted">{result.optimalityProven ? '지정한 상대 정책·목표·행동 범위에서 최적성 증명됨' : '최적성 미증명'}
                    {' · 실게임 승률이 아닙니다.'}</p>
            </div>}
        </section>
    </details>;
}
