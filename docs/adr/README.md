# Architecture Decision Records (ADR)

2026-12-02 KST 소급 작성. 조사 기준 `main`의 [66caf81](https://github.com/0xc0deab1e/BattleLab/commit/66caf810641e89ccb78f621d21acfa5f9b9d2dc9) (2026-12-02 14:10 KST). 기존 코드·테스트·문서는 변경하지 않는다.

## 기록 방법

- Accepted는 프로젝트에서 채택한 설계를 의미한다. 구현 여부를 별도로 표시한다. 게임 규칙의 Confirmed/Hypothesis와 혼동하지 않는다.
- 날짜는 별도 승인 발언이 확인된 경우와 최초 문서/구현 시점을 구분한다. 근거가 없으면 실제 합의 날짜 및 기각 이유를 확정하지 않는다.
- **명시**는 문서/작업 요청/사용자 합의, **구현**은 코드 및 diff/테스트에서 확인, **추론**은 구조로부터 도출한 결과, **미확인**은 자료가 부족한 항목이다. 각 ADR의 Alternatives에 기록된 후보가 모두 실제 비교·기각된 것은 아니다.
- 이 문서는 소급 기록이지 신규 기술 채택 승인이나 게임 정확도 인증이 아니다. 설계가 변경되면 새 ADR에서 기존 ADR을 Superseded로 연결한다. 기존 책임 문서와 충돌하는 내용은 근거를 확인하여 별도 수정한다.

## 인덱스

| ADR | 결정 | 상태 | 최초 근거 시점 |
| --- | --- | --- | --- |
| [ADR-0001](0001-functional-engine.md) | F# 기반 I/O 독립 계산 엔진 | Accepted — 구현됨 | 2026-11-27 (초기 명세 및 사용자 설계 합의, 같은 날 기본 엔진 구현) |
| [ADR-0002](0002-evidence-and-model-hypotheses.md) | 게임 관측과 구현 가설의 분리 | Accepted — 문서·검증 정책 적용 중 | 2026-11-27 (초기 명세) |
| [ADR-0003](0003-data-provenance-and-import.md) | 읽기 전용 수집·Import와 데이터 출처 경계 | Accepted direction — 수집·저장 구현 전 | 2026-11-27 (초기 명세) |
| [ADR-0004](0004-exact-gauge-scheduling.md) | 정확한 Rational과 최소 준비 시점 스케줄링 | Accepted — 구현됨 (게임 규칙은 Hypothesis) | 2026-11-27 (기본 구현); 2026-11-28 이후 동률·정산 규칙 개정 |
| [ADR-0005](0005-battle-settlement-and-events.md) | 전투 상태 전이, 사건 경계와 지연 정산 | Accepted — 구현됨 (정산 순서 일부 Hypothesis) | 2026-11-28 (Battle 실행·사망 정산 도입); 2026-12-01까지 확장 |
| [ADR-0006](0006-effect-ast-and-scope.md) | Effect AST/Interpreter와 전체·대상별 실행 범위 | Accepted — 구현됨 | 2026-11-28 (내부 DSL); 2026-12-01 (범위 분리) |
| [ADR-0007](0007-trigger-and-action-contracts.md) | Trigger의 예약·발동 한도와 행동 원인/실행 내용 분리 | Accepted — 구현됨 (게임 발동 순서는 Hypothesis) | 2026-11-28 (Trigger); 2026-12-01 (자격·호출 정책 및 행동 원인 분리) |
| [ADR-0008](0008-status-instance-and-modifiers.md) | 상태 정의와 인스턴스, Modifier 조건 캡처 | Accepted — 구현됨 (감속 재부여 가설 포함) | 2026-12-01 (상태 및 조건 캡처 도입) |
| [ADR-0009](0009-damage-pipeline.md) | 피해 공식과 Interceptor 처리 및 피해 회계 분리 | Accepted — 구현됨 (공식 및 처리 우선순위 일부 Hypothesis) | 2026-12-01 (Interceptor 및 stat-damage-v1) |
| [ADR-0010](0010-deterministic-randomness.md) | Seed 기반 불변 RNG 및 진단 Trace | Accepted — 구현됨 | 2026-12-01 (RNG 도입) |
| [ADR-0011](0011-application-policy.md) | 효과 적중·면역·제한 판정과 실제 적용 분리 | Accepted — 구현됨 (확률·순서 Hypothesis) | 2026-12-01 (적용 판정 및 대상 범위 분리) |
| [ADR-0012](0012-content-and-external-dsl.md) | 콘텐츠 구성과 FParsec 외부 DSL의 분리 | Accepted — 구현됨 | 2026-11-27 (FParsec 방향 채택); 2026-12-01 (외부 DSL); 2026-12-02 (다중 문서 및 검증 확대) |
| [ADR-0013](0013-validated-stepped-simulation.md) | 행동 선택 계약과 단계별 시뮬레이션/분기 | Accepted — 구현됨 | 2026-12-02 (세 차례 개선: 선택 분리, 계약 결속, 후보 캡처) |
| [ADR-0014](0014-testing-and-measured-optimization.md) | 회귀·속성·환경 간 동치 검증과 측정 우선 최적화 | Accepted — 검증 및 측정 기반 구현됨 | 2026-11-27 (검증 방향); 2026-12-02 (FsCheck·BenchmarkDotNet·브라우저 비교) |
| [ADR-0015](0015-runtime-protocol-and-handles.md) | 호스트 독립 Runtime, 정확 DTO 및 실행 핸들 | Accepted — 구현됨 | 2026-12-02 (공통 Runtime 및 브라우저 호스트 도입) |
| [ADR-0016](0016-wasm-worker-and-aot.md) | 공통 .NET WASM 엔진, 지연 로딩 Worker 및 Interpreter 기본값 | Accepted — 브라우저 데모 구현; AOT+Trimming은 실험 | 2026-11-27 (Native/WASM 공통 엔진 방향); 2026-12-02 (브라우저 구현·비교) |
| [ADR-0017](0017-planned-application-stack.md) | 계획된 서버·웹 UI·저장·운영 기술 방향 | Accepted direction — 일부 프론트엔드 기반만 구현, 서버·DB·배포 미구현 | 2026-11-27 (초기 사용자 합의와 명세) |
| [ADR-0018](0018-ui-runtime-ownership.md) | UI 작업 공간, 실행 핸들 및 표시 데이터의 소유권 | Accepted — 구현됨 | 2026-12-02 (React UI v1) |
| [ADR-0019](0019-scenario-builder-input-and-provenance.md) | 빌더 초안, DSL 실행 경계와 결과 출처 | Accepted — 구현됨 | 2026-12-02 (시나리오 빌더 및 분석 v1) |
| [ADR-0020](0020-content-library-registration.md) | 콘텐츠 등록, 의존성, 배포와 구현·검증 상태 | Accepted — 구현됨 | 2026-12-02 (콘텐츠 라이브러리 v1) |
| [ADR-0021](0021-entry-burst-and-unquantified-attacks.md) | 입장 효과, 버스트 선택, 피해 미산정 공격 | Accepted — 구현됨 | 2026-12-03 |

## 조사 범위 및 제한

- 기준 커밋 전체 파일 트리에서 기존 ADR이 발견되지 않았다. `main`의 접근 가능한 커밋 22개(2026-11-27~12-02)의 메타데이터, 주요 변경 diff, 현재 소스와 관련 테스트를 대조했다. 초기 명세 스냅샷도 읽었다. Issue 및 PR의 전체 상태 조회 결과는 빈 목록이었다. 다른 브랜치의 미병합 변경이나 로컬 작업은 조사 범위 밖이다.
- 자료: [프로젝트 명세](../project_spec.md), [아키텍처](../ARCHITECTURE.md), [Roadmap](../ROADMAP.md), [AGENTS](../../AGENTS.md), [DSL 가이드](../DSL_GUIDE.md), [게임 규칙](../game/GAME_RULES.md), [시뮬레이션 가이드](../SIMULATION_GUIDE.md), [Runtime 계약](../RUNTIME_PROTOCOL.md), [WASM 가이드](../WASM_GUIDE.md), [속성 검증](../PROPERTY_TESTING.md), [벤치마크](../BENCHMARKS.md). 각 ADR에는 기준 커밋으로 고정한 소스 링크와 최초/변경 커밋 링크를 포함한다.
- 이전 작업 대화에서 확인 가능한 구현 요청·사용자 합의·완료 보고를 보조 근거로 사용했다. 초기 대화는 검색된 요약에 근거하며 원문 전체 및 외부 게임 공식 자료를 이번 작업에서 독립 검증하지 않았다. 테스트와 벤치마크를 다시 실행한 것이 아니다.
- 초기 명세의 미결정 표 일부(예: RNG, DSL, DTO, WASM)는 이후 코드에서 구현되었다. README/project_spec의 기본 턴 시뮬레이터 설명은 현재 범위를 모두 반영하지 않는다. GAME_RULES의 동적 만다라 감속 가설과 최신 부여 시점 관측은 구분해 읽는다. 기존 문서는 이번 변경 범위에서 수정하지 않는다.

## 확인이 필요한 사항

| 질문 | 관련 ADR | 현재 기록 |
| --- | --- | --- |
| F# 및 주요 초기 스택의 언어·DB·UI 후보별 채택/기각 근거가 따로 있었는가? | 0001, 0017 | 채택 방향만 명시; 비교 실험·기각 이유 미확인 |
| 괄호 문법 선택 이유, 향후 DSL/프로토콜 버전 호환 정책은? | 0012, 0015 | 문법·계약 구현 확인; 정식 비교 및 호환 정책 미확인 |
| 실제 게임 관측의 버전·재현 조건과 가설 승격 기준은? | 0002, 0004–0011 | 현재 문서 가설과 사용자 관측만 기록; 외부 원문/실측 재검증 안 함 |
| 상태 계열 ID, 강도별 교체와 면역/해제 범위는? | 0008, 0012 | 의도적 유보 |
| 배포 기본 Interpreter 또는 AOT+Trimming 및 허용 링커 경고는? | 0016 | 기본 Interpreter, 별도 AOT 실험; 최종 배포 정책 미확정 |
| 실제 수집·외부 데이터 라이선스와 공개/인증/저장 범위는? | 0003, 0017 | 계획 및 제한만 확정 |
| GitHub Flow, CI 및 사용자 승인·배포 정책을 언제 확정할 것인가? | 0017 | GitHub Flow는 후보; AGENTS의 코드 커밋/Push 규칙과 구분 |

## 커밋 흐름

- [`217795f`](https://github.com/0xc0deab1e/BattleLab/commit/217795fc907e24d15dd02f23ce4a07dbb5145478)
- [`589cdd1`](https://github.com/0xc0deab1e/BattleLab/commit/589cdd1bc477812407cacbc1182f19045d782b64)
- [`0a5ab49`](https://github.com/0xc0deab1e/BattleLab/commit/0a5ab499de40d3759360c6f4bc9076e8c69e917f)
- [`5ff0ad8`](https://github.com/0xc0deab1e/BattleLab/commit/5ff0ad8f7278167f87ca7b0427d2c44a62dfc260)
- [`de300f3`](https://github.com/0xc0deab1e/BattleLab/commit/de300f31d6d8dee8110790327b7d85e094502ff9)
- [`d2b21a7`](https://github.com/0xc0deab1e/BattleLab/commit/d2b21a7cf336addbdbe9bcb05b5be529a31497d2)
- [`2bf6a3b`](https://github.com/0xc0deab1e/BattleLab/commit/2bf6a3b1807b9e93c971fb77356bf80a1d14a725)
- [`62e5b5e`](https://github.com/0xc0deab1e/BattleLab/commit/62e5b5e8ed4853e0e9af97751f786f1a060c76e0)
- [`0bfaefd`](https://github.com/0xc0deab1e/BattleLab/commit/0bfaefd367d86ed0260cfadbc337ddcba5a0b469)
- [`74b2a5b`](https://github.com/0xc0deab1e/BattleLab/commit/74b2a5b5a8b090f49da6161178d67c70d22d0e83)
- [`f9e8913`](https://github.com/0xc0deab1e/BattleLab/commit/f9e89133103fd5e6c0f79bd40b07d9ae0cc9892d)
- [`e5dcf37`](https://github.com/0xc0deab1e/BattleLab/commit/e5dcf377bd5c71b4f78bac75562a70af447e029c)
- [`56b5b5e`](https://github.com/0xc0deab1e/BattleLab/commit/56b5b5ed8cabccdcfbbdeddd9c148e1dd9ce2433)
- [`edf2b1e`](https://github.com/0xc0deab1e/BattleLab/commit/edf2b1ef6cd1aff46f23248209f034d66de97dd3)
- [`2b7477e`](https://github.com/0xc0deab1e/BattleLab/commit/2b7477eb2a7f8647edbfa2692da3eeac6ff34699)
- [`d6c902f`](https://github.com/0xc0deab1e/BattleLab/commit/d6c902f7f2b853959e4b1646473c38b5a09f5598)
- [`85b7780`](https://github.com/0xc0deab1e/BattleLab/commit/85b7780e87b19944b941c08493385e1f68920d79)
- [`9517a8f`](https://github.com/0xc0deab1e/BattleLab/commit/9517a8f2258d4a187937e493ca8515560f720aae)
- [`3aa475f`](https://github.com/0xc0deab1e/BattleLab/commit/3aa475f3958ec438baf9b623abd9c055b7ac486b)
- [`45ce64d`](https://github.com/0xc0deab1e/BattleLab/commit/45ce64d24c4259616a31c11bc5f54237c73f0020)
- [`1729d77`](https://github.com/0xc0deab1e/BattleLab/commit/1729d7731139aa75ffff0efc9623c1e91ebc0201)
- [`66caf81`](https://github.com/0xc0deab1e/BattleLab/commit/66caf810641e89ccb78f621d21acfa5f9b9d2dc9)
