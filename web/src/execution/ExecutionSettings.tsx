import { useId } from 'react';
import { Button } from '../shared/ui';
import type { ExecutionTiming } from './client';
import { executionNames } from './session';
import type { makeStore } from '../simulator/store';
import './execution-settings.css';

const fields = [
    ['roundTripMs', '전체 왕복'], ['runtimeMs', 'Runtime 실행'], ['encodeMs', '요청 인코딩'],
    ['headersMs', '응답 헤더까지'], ['bodyMs', '본문 읽기'], ['decodeMs', '응답 해석·검증'],
    ['httpRuntimeMs', '서버 Runtime 호출'], ['httpAppMs', '서버 앱'], ['interopMs', 'Worker interop'],
    ['workerInitMs', 'Worker 초기화']
] as const satisfies readonly (readonly [keyof ExecutionTiming, string])[];

function Timings({ timing }: { timing: ExecutionTiming }) {
    return <dl className="execution-timing">{fields.flatMap(([key, label]) =>
        timing[key] === undefined ? [] : [<div key={key}><dt>{label}</dt><dd>{timing[key].toFixed(2)} ms</dd></div>])}</dl>;
}

export function ExecutionSettings({ store, state }: {
    store: ReturnType<typeof makeStore>; state: ReturnType<ReturnType<typeof makeStore>['getState']>;
}) {
    const id = useId();
    const busy = state.pending !== null;
    const comparison = state.comparison;
    return <section className="panel execution-settings" aria-label="실행 위치 설정">
        <div className="execution-choice">
            <label htmlFor={id}>실행 위치</label>
            <select id={id} value={state.location} disabled={busy} onChange={event =>
                store.selectLocation(event.target.value === 'server' ? 'server' : 'wasm')}>
                <option value="wasm">{executionNames.wasm}</option>
                <option value="server">{executionNames.server}</option>
            </select>
            <span className="muted">작업공간의 저장 위치와 독립적입니다.</span>
        </div>
        {state.location === 'server' && <div className="execution-transfer">
            <p>서버 Native는 같은 주소의 BattleLab 서버에서 문서와 분석 입력을 처리합니다. 원격 공개 서버가 아닌 로컬 연결용입니다.</p>
            <label><input type="checkbox" checked={state.allowAccountTransfer} disabled={busy}
                onChange={event => store.setAccountTransfer(event.target.checked)}/>
                계정 원본 및 인벤토리를 실행 서버로 보내기 허용</label>
            <p className="muted">OUTERPLANE 계정 가져오기와 장비 배정에만 적용합니다. 저장에 동의하는 것은 아니며 실행 위치를 바꾸거나 새로고침하면 해제됩니다.</p>
        </div>}
        {state.closeWarning && <p role="status">{state.closeWarning}</p>}
        <details>
            <summary><strong>실행 정보 및 두 위치 비교</strong></summary>
            <p className="muted">요청 중에는 위치를 바꿀 수 없습니다. 실패하더라도 다른 위치에서 자동 실행하지 않습니다.</p>
            {state.metrics
                ? <div data-testid="execution-metrics">
                    <p>마지막 응답: <code>{state.metrics.operation}</code> · 엔진: <code>{state.metrics.engine ?? '제공되지 않음'}</code></p>
                    <Timings timing={state.metrics.timing}/>
                </div>
                : <p className="muted">선택한 위치에서 실행하면 엔진과 시간을 표시합니다.</p>}
            <p className="muted">아래 버튼은 현재 DSL 편집 문서를 두 위치 모두에 보냅니다. 계정 가져오기·인벤토리·단계 실행 핸들은 비교에 넣지 않습니다.</p>
            <div className="execution-choice">
                <Button size="compact" variant="outline" disabled={busy} onClick={() => void store.compareHosts('validate')}>두 위치에서 검증 비교</Button>
                <Button size="compact" variant="outline" disabled={busy} onClick={() => void store.compareHosts('batch')}>두 위치에서 일괄 실행 비교</Button>
            </div>
            {comparison && <div data-testid="execution-comparison" aria-live="polite">
                <p><strong>{comparison.equal === null ? '동치 확인 불가' : comparison.equal ? 'Runtime 응답 일치' : 'Runtime 응답 불일치'}</strong>
                    {' · '}{comparison.operation === 'batch' ? '일괄 실행' : '검증'}</p>
                <div className="execution-outcomes">{comparison.outcomes.map(outcome => <section key={outcome.location}>
                    <h3>{executionNames[outcome.location]} · {outcome.ok ? '성공' : '실패'}</h3>
                    <p>엔진: <code>{outcome.engine ?? '제공되지 않음'}</code></p>
                    {outcome.detail && <p>{outcome.detail}</p>}
                    {outcome.timing && <Timings timing={outcome.timing}/>}
                </section>)}</div>
            </div>}
            <p className="muted">왕복 시간에는 전달·대기·해석이 포함됩니다. 왕복 시간 차이는 순수 엔진 성능 차이가 아닙니다.</p>
        </details>
    </section>;
}
