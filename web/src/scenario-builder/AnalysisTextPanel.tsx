import { useId, useState } from 'react';
import type { Catalog } from '../contracts/protocol';
import { Button } from '../shared/ui';
import type { GoalActor } from './GoalAnalysis';
import { AnalysisTextError, formatAnalysisText, maxAnalysisText, parseAnalysisText, type AnalysisConditions } from './analysisText';

type Props = AnalysisConditions & {
    actors: GoalActor[];
    statuses: Catalog['statuses'];
    apply: (conditions: AnalysisConditions) => void;
};

export function AnalysisTextPanel({ goals, constraints, actors, statuses, apply }: Props) {
    const help = useId();
    const canonical = formatAnalysisText({ goals, constraints });
    const [draft, setDraft] = useState<{ base: string; value: string }>();
    const [feedback, setFeedback] = useState<{ error: boolean; message: string }>();
    const stale = draft !== undefined && draft.base !== canonical;
    function reset() {
        setDraft(undefined);
        setFeedback(undefined);
    }
    function importText() {
        if (!draft || stale) return;
        try {
            const parsed = parseAnalysisText(draft.value, { actors, statusIds: statuses.map(status => status.id) });
            apply(parsed);
            setDraft(undefined);
            setFeedback({ error: false, message: `목표 ${parsed.goals.length}개와 제약 ${parsed.constraints.length}개를 GUI에 반영했습니다.` });
        } catch (error) {
            if (!(error instanceof AnalysisTextError)) throw error;
            setFeedback({ error: true, message: `${error.line}행 ${error.column}열: ${error.message}` });
        }
    }
    return <details className="my-3">
        <summary>분석 조건 텍스트 (Analysis DSL)</summary>
        <p id={help} className="muted">현재 목표·제약을 제한 문법으로 표시합니다. 텍스트를 편집한 후 GUI에 적용하면 기존 목표와 제약을 함께 교체합니다.
            자유 문장은 지원하지 않습니다. 대문자 키워드와 큰따옴표로 둘러싼 ID를 사용하세요.</p>
        <label>분석 조건 텍스트
            <textarea className="min-h-32 w-full font-mono" rows={6} spellCheck={false} maxLength={maxAnalysisText}
                aria-label="분석 조건 텍스트" aria-describedby={help} aria-invalid={feedback?.error || undefined}
                value={draft?.value ?? canonical} onChange={event => {
                    event.stopPropagation();
                    setDraft({ base: draft?.base ?? canonical, value: event.target.value });
                    setFeedback(undefined);
                }}/>
        </label>
        <div className="flex flex-wrap gap-2">
            <Button type="button" size="compact" variant="outline" disabled={!draft || stale} onClick={importText}>텍스트를 GUI에 적용</Button>
            <Button type="button" size="compact" variant="ghost" disabled={!draft} onClick={reset}>현재 GUI 조건 다시 불러오기</Button>
        </div>
        {stale && <p role="alert">텍스트를 편집하는 동안 GUI 조건이 바뀌었습니다. 현재 GUI 조건을 다시 불러오기 전에 편집한 텍스트를 복사할 수 있습니다.</p>}
        {!stale && feedback && <p role={feedback.error ? 'alert' : 'status'}>{feedback.message}</p>}
        <details className="mt-2">
            <summary>문법 예시 및 참가자·스킬 ID</summary>
            <pre className="overflow-auto">{'GOAL "스킬 사용" AT FINAL: COUNT SKILL "참가자 ID" USING "스킬 ID" AS selected >= 2\n' +
                'REQUIRE "남은 AP" AFTER 1 OF SKILL "참가자 ID": AP "참가자 ID" >= 100'}</pre>
            <p className="muted">논리 그룹은 ALL OF (조건; 조건) / ANY OF (조건; 조건), 부정은 NOT (조건)입니다.
                생략한 스킬과 행동 종류는 각각 종류 무관입니다. 미관측 사건 처리 및 정산 범위는 기존 분석과 같습니다.</p>
            <ul>{actors.map(actor => <li key={actor.id}>{actor.name} · <code>{JSON.stringify(actor.id)}</code>{actor.skills.length > 0 &&
                <> · {actor.skills.map(skill => <code className="mr-2" key={skill.id}>{JSON.stringify(skill.id)}</code>)}</>}</li>)}</ul>
        </details>
    </details>;
}
