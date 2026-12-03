# Architecture Decision Records (ADR)

결정 주제와 키워드로 관련 ADR을 찾는다. 현재 동작은 [담당 문서](../README.md)에서 확인한다. 최초 근거 날짜, 조사 범위, 커밋 목록은 [ADR 소급 조사 기록](HISTORY.md)에 있다.

## 기록 방법

- Accepted는 프로젝트에서 채택한 설계를 의미한다. 구현 여부를 별도로 표시한다. 게임 규칙의 Confirmed/Hypothesis와 혼동하지 않는다.
- 날짜는 별도 승인 발언이 확인된 경우와 최초 문서/구현 시점을 구분한다. 근거가 없으면 실제 합의 날짜 및 기각 이유를 확정하지 않는다.
- **명시**는 문서/작업 요청/사용자 합의, **구현**은 코드 및 diff/테스트에서 확인, **추론**은 구조로부터 도출한 결과, **미확인**은 자료가 부족한 항목이다. 각 ADR의 Alternatives에 기록된 후보가 모두 실제 비교·기각된 것은 아니다.
- 설계를 대체하면 새 ADR과 이전 ADR에 대체 관계를 기록한다. 관련 결정을 확장하는 경우에는 참조로 연결한다. 현재 동작과 관측 상태는 책임 문서를 갱신한다.

## 인덱스

대체 열의 양식은 `대체한 ADR → 대체된 ADR`이다. 빈 표시는 기존 기록에서 명시적 대체 관계가 확인되지 않은 경우다. 예를 들어 ADR-0021은 ADR-0013의 행동 계약과 ADR-0015의 요청·응답 계약을 확장한다.

| ADR | 결정 | 영역 | 상태 | 키워드 | 대체 관계 |
| --- | --- | --- | --- | --- | --- |
| [ADR-0001](0001-functional-engine.md) | F# 기반 I/O 독립 계산 엔진 | Engine | Accepted — 구현됨 | F#, 순수 함수, I/O | — |
| [ADR-0002](0002-evidence-and-model-hypotheses.md) | 게임 관측과 구현 가설의 분리 | 근거 | Accepted — 문서·검증 정책 적용 중 | 관측, 가설, 판정 등급 | — |
| [ADR-0003](0003-data-provenance-and-import.md) | 읽기 전용 수집·Import와 데이터 출처 경계 | 데이터 | Accepted direction — 수집·저장 구현 전 | Import, 스냅샷, 출처 | — |
| [ADR-0004](0004-exact-gauge-scheduling.md) | 정확한 Rational과 최소 준비 시점 스케줄링 | Engine | Accepted — 구현됨 (게임 규칙은 Hypothesis) | Rational, AG, 동률 | — |
| [ADR-0005](0005-battle-settlement-and-events.md) | 전투 상태 전이, 사건 경계와 지연 정산 | Engine | Accepted — 구현됨 (정산 순서 일부 Hypothesis) | 턴 소비, 사망, 지연 정산 | — |
| [ADR-0006](0006-effect-ast-and-scope.md) | Effect AST/Interpreter와 전체·대상별 실행 범위 | Engine·DSL | Accepted — 구현됨 | AST, 대상 범위, Interpreter | — |
| [ADR-0007](0007-trigger-and-action-contracts.md) | Trigger의 예약·발동 한도와 행동 원인/실행 내용 분리 | Engine | Accepted — 구현됨 (게임 발동 순서는 Hypothesis) | Trigger, 반응, 이동 구간 | — |
| [ADR-0008](0008-status-instance-and-modifiers.md) | 상태 정의와 인스턴스, Modifier 조건 캡처 | Engine | Accepted — 구현됨 (감속 재부여 가설 포함) | 상태 인스턴스, Modifier, 지속 | — |
| [ADR-0009](0009-damage-pipeline.md) | 피해 공식과 Interceptor 처리 및 피해 회계 분리 | Engine | Accepted — 구현됨 (공식 및 처리 우선순위 일부 Hypothesis) | DamageResult, 실드, 분담 | — |
| [ADR-0010](0010-deterministic-randomness.md) | Seed 기반 불변 RNG 및 진단 Trace | Engine | Accepted — 구현됨 | SplitMix64, Seed, Trace | — |
| [ADR-0011](0011-application-policy.md) | 효과 적중·면역·제한 판정과 실제 적용 분리 | Engine | Accepted — 구현됨 (확률·순서 Hypothesis) | 내성, 면역, 사전 판정 | — |
| [ADR-0012](0012-content-and-external-dsl.md) | 콘텐츠 구성과 FParsec 외부 DSL의 분리 | DSL·Content | Accepted — 구현됨 | FParsec, 의미 검증, 구성 | — |
| [ADR-0013](0013-validated-stepped-simulation.md) | 행동 선택 계약과 단계별 시뮬레이션/분기 | Engine·Content | Accepted — 구현됨 | ActionContract, 선택지, 분기 | — |
| [ADR-0014](0014-testing-and-measured-optimization.md) | 회귀·속성·환경 간 동치 검증과 측정 우선 최적화 | 검증·성능 | Accepted — 검증 및 측정 기반 구현됨 | FsCheck, 벤치마크, 동치 | — |
| [ADR-0015](0015-runtime-protocol-and-handles.md) | 호스트 독립 Runtime, 정확 DTO 및 실행 핸들 | Runtime | Accepted — 구현됨 | DTO, JSONL, 핸들 | — |
| [ADR-0016](0016-wasm-worker-and-aot.md) | 공통 .NET WASM 엔진, 지연 로딩 Worker 및 Interpreter 기본값 | WASM | Accepted — 브라우저 데모 구현; AOT+Trimming은 실험 | Worker, 지연 로딩, AOT | — |
| [ADR-0017](0017-planned-application-stack.md) | 계획된 서버·웹 UI·저장·운영 기술 방향 | 아키텍처 | Accepted direction — 일부 프론트엔드 기반만 구현, 서버·DB·배포 미구현 | REST, DB, 배포, 웹 | — |
| [ADR-0018](0018-ui-runtime-ownership.md) | UI 작업 공간, 실행 핸들 및 표시 데이터의 소유권 | UI | Accepted — 구현됨 | Zustand, 핸들 소유권, 저장 | — |
| [ADR-0019](0019-scenario-builder-input-and-provenance.md) | 빌더 초안, DSL 실행 경계와 결과 출처 | UI·빌더 | Accepted — 구현됨 | 초안, DSL 생성, 출처 | — |
| [ADR-0020](0020-content-library-registration.md) | 콘텐츠 등록, 의존성, 배포와 구현·검증 상태 | 콘텐츠 | Accepted — 구현됨 | Manifest, 버전, 의존성 | — |
| [ADR-0021](0021-entry-burst-and-unquantified-attacks.md) | 입장 효과, 버스트 선택, 피해 미산정 공격 | Engine·Runtime | Accepted — 구현됨 | AP, 버스트, 입장, 공격 접촉 | — |
