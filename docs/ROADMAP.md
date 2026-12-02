# Roadmap

이 문서는 실제 개발과 플레이 경험에 따라 바뀐다. 아래 작업은 조사 결과와 필요에 따라 순서를 바꾸거나 병행할 수 있다. 첫 실사용 기능을 일찍 확보하고, 그 기능으로 실제 게임을 관측한 뒤 다음 확장을 선택한다. 범위와 확정된 기술 결정은 [프로젝트 명세](project_spec.md), 모듈 경계는 [아키텍처](ARCHITECTURE.md)에 둔다.

## 가까운 시일 내 탐색할 문제

- 소수 캐릭터의 속도와 전투 시작 조건을 기록하고 실제 행동 순서를 관측한다. 속도 차이가 분명한 사례를 먼저 기록하고 동률·게이지 변경·추가 턴처럼 해석이 필요한 사례를 따로 모은다.
- F# Record, Discriminated Union 및 Pattern Matching으로 좁은 상태 전이를 실험한다. 관측 사례로 작은 기준 엔진의 입력과 결과를 정하고, 고정된 시나리오의 결과를 재현해 본다.
- Gear Solver를 설치·사용해 얻을 수 있는 데이터와 형식을 살펴보고 Outerpedia의 공통 데이터 구조와 재사용 조건을 조사한다. 수집 가능성, 데이터의 의미, 시뮬레이션 활용 가능성을 각각 확인한다. 계정 데이터와 전투 중 동적 데이터를 별도로 조사한다.

## 첫 번째 실사용 기능

[콘솔](../README.md)에서 캐릭터 속도와 초기 게이지를 입력하고 기본 행동 순서와 게이지 진행을 확인할 수 있다. 실제 게임의 행동 순서를 관측한 뒤 콘솔 결과와 비교하고, 확인된 사례를 회귀 Fixture로 활용한다.

사용자 정의 시나리오는 [외부 DSL](DSL_GUIDE.md)로 실행할 수 있다. 이후 실제 분석에 필요한 Engine AST 표현을 관측 사례에 맞춰 추가한다.

현재 외부 DSL은 수동 행동 계획과 분리 콘텐츠 문서를 지원한다. 다음 상태 모델 변경은 같은 계열의 정의가 충돌하는 관측과 호환 정책이 확보되면 검토한다. [DSL 가이드](DSL_GUIDE.md)

브라우저에서 [React 전투 시뮬레이터](UI_GUIDE.md)로 DSL 편집, 수동 실행과 분기 비교를 이용할 수 있다. [시나리오 빌더](SCENARIO_BUILDER_GUIDE.md)로 참가자와 초기 조건을 구성하고, 속도·게이지 구성을 별도로 비교할 수 있다. 자동 전투와 탐색을 추가할 때도 같은 선택지와 제출 검증을 연결할 수 있다.

## 기능 확장 방향

- **전투와 데이터** — 실제 계정의 읽기 전용 전체 스냅샷 및 수동 Import, 공통 게임 데이터 연동, 캐릭터·장비 스탯 구성, 작은 효과 AST와 Interpreter를 필요한 순서로 도입한다. 검증 가능한 캐릭터별 효과를 하나씩 추가하고 수동·자동 데이터 갱신을 검토한다.
- **시나리오 분석** — 행동 순서 시각화, 시나리오 간 속도·게이지 비교, 상태와 이벤트 로그 탐색, 가설별 결과 비교를 실제 플레이 질문에서 출발해 확장한다.
- **애플리케이션** — REST/OpenAPI 경계, SQLite 저장, EC2 운영, 기기 간 조회·실행을 실제 요구가 생기면 연결한다. [WASM 브라우저 실행](WASM_GUIDE.md)으로 공통 엔진의 호환성과 실행 비용을 확인한다.
- **장기 기능** — 목표 행동 순서를 위한 스탯, 장비·파티 조합, 행동·스킬 순서와 결과 탐색을 구체적인 시나리오가 확보되었을 때 검토한다.

## 필요가 생겼을 때 도입할 기능

기본 입력 검증은 첫 외부 데이터 수신 또는 Import 기능에 포함한다. 세부 책임은 [아키텍처](ARCHITECTURE.md)에 정의하고, 범용 검증 프레임워크와 계약 관리 시스템은 구체적인 필요가 생길 때 검토한다.

| 실제 필요 | 검토 대상 |
| --- | --- |
| 스냅샷 사이에 계정 상태를 갱신해야 함 | 변경 저널과 Fold, 누락·중복 처리, 전체 스냅샷 재동기화 |
| 여러 스키마 버전을 동시에 운영하거나 반복 갱신이 필요해짐 | 다중 버전 지원, 자동 마이그레이션, 하위 호환성 계약, Expand and Contract, 자동 갱신과 충돌·승인 처리, 복잡한 데이터 버전 관리 |
| 캐릭터·장비·스킬·효과의 읽기 관계가 복잡해짐 | 조회 영역의 GraphQL 및 필요한 범위의 계약 정리 |
| 브라우저 실행이 실제로 필요해짐 | 로컬 실행 선택, 비교 실행, 측정 후 자동 실행 위치 결정 검토 |
| 큰 결과나 반복 실행으로 저장·계산 비용이 커짐 | IndexedDB, 결과 캐시, 네트워크·직렬화 비용 측정 |
| 장시간 분석과 동시 작업이 생김 | 진행 상태·취소, 작업 큐, 필요한 경우 서비스 분리·Redis·S3 |
| WASM 다운로드 용량이 사용성을 제한함 | 적극적인 Trimming 및 배포 시 압축 효과 측정 |

[속성 기반 테스트](PROPERTY_TESTING.md)와 [Native 측정 기준](BENCHMARKS.md)을 구축했다. 다음 성능 작업에서는 정식 반복 측정과 할당 프로파일로 비용을 분리하고, WASM의 초기 비교 및 계측은 [벤치마크](BENCHMARKS.md)에 기록한다.

## 기술 실험 및 장기 연구 후보

아래 주제는 독립적으로 선택할 수 있다. 실험에서는 관측 또는 검증 사례를 정하고 기준 구현과 결과를 비교한다.

| 주제 | 실험 후보 |
| --- | --- |
| 함수형 모델링 | Discriminated Union, Pattern Matching, Recursion·Tail Recursion, Fold, Function Composition, Computation Expression, Immutable State와 Mutable State 비교 |
| DSL과 의미론 | External DSL, Internal DSL, Parser Combinator, AST·Interpreter, 의미 검증, IR 도입과 AST·IR Transformation |
| 명령 수준 최적화 | Instruction Fusion, Constant Folding, Partial Evaluation, Dead Operation Elimination. 동치성 기준은 [아키텍처](ARCHITECTURE.md)의 검증 원칙을 따른다. |
| 자료구조와 실행 | Array·Record·Struct, Bitmask, List·Deque·Ring Buffer, 가변·불변 상태, 병렬 처리 및 SIMD |
| 반복 실행 최적화 | Cycle Detection, 반복 콤보 감지, Fast-forward, Memoization 및 State Hashing. 이후 계산에 영향을 주는 전체 상태와 종료 조건을 포함할 수 있는지 평가한다. |
| 게임 트리와 탐색 | DFS·BFS, Branch and Bound, Minimax, Alpha-Beta Pruning, Expectimax, Monte Carlo Tree Search, Beam Search, Transposition Table, Evaluation Function. 행동 주체, 확률과 목표에 맞춰 전제가 성립하는 알고리즘을 선택한다. |
| 검증과 성능 | Property-based Testing, Differential Testing, 관측 기반 Regression Fixture, BenchmarkDotNet, 브라우저 성능 측정, Native .NET·WASM 비교, WASM Interpreter·AOT 비교 |
| 애플리케이션과 인프라 | SQLite에서 PostgreSQL로 전환, Native·WASM 공통 실행 계약, 자동·수동 데이터 갱신, 클라이언트 캐싱, 네트워크·직렬화 비용 최적화 |

## 결정 시점과 문서 확장

큐 자료구조와 RNG는 실제 이벤트·재현 요구가 드러날 때, DSL 문법과 표현 형식은 표현할 효과가 늘어날 때 결정한다. DTO와 DB 접근 방식은 호출자와 조회 패턴을 확인하고, EC2 사양·운영체제·인증 및 공개 범위는 배포와 데이터 취급 요구를 바탕으로 결정한다. 전체 미결정 목록은 [프로젝트 명세](project_spec.md)에서 관리한다.

첫 수집 실험 이후 실제 수집 방법과 구조를 별도 문서로 관리할 수 있다. 게임 규칙·엔진·DSL·API·운영·테스트 문서는 정보량과 유지 책임이 늘어날 때 분리한다. 최적화와 벤치마크 문서는 구현 및 측정 결과를 확보한 뒤, ADR과 상태·변경 기록은 독립적으로 관리할 필요가 생겼을 때 추가한다.

콘텐츠 라이브러리에 합성 정의와 검증 시나리오를 등록했다. 다음 캐릭터 정의는 제공된 명세에 맞춰 [캐릭터 등록 절차](CHARACTER_AUTHORING_GUIDE.md)로 추가할 수 있다.
