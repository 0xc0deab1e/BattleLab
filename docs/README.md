# BattleLab 문서 탐색

모든 작업에는 [AGENTS.md](../AGENTS.md)가 적용된다. 아래 표는 필요한 자료를 찾기 위한 선택적 인덱스이며 읽기 목록이나 검증 체크리스트가 아니다. 작업에 필요한 문서 절·소스·테스트만 조회한다. ADR은 설계 근거 확인이나 결정 변경 시 참고한다.

## 작업별 조회 경로

| 작업 | 관련 책임 문서 | 필요할 때 추가 조회 | 소스와 검증 경로 | 관련 ADR |
| --- | --- | --- | --- | --- |
| OUTERPLANE 데이터 가져오기·스탯 조립 | [Import 및 스탯 조립](OUTERPLANE_IMPORT.md) | [아키텍처](ARCHITECTURE.md)의 데이터 경계 | [Import 모듈](../src/BattleLab.Outerplane/), [합성·로컬 검증](../tests/BattleLab.Outerplane.Tests/) | |
| OUTERPLANE 유효 스펙 | [가상 후보의 검증 범위](OUTERPLANE_SPEC_SPACE.md) | [기계 판독 감사표](data/OUTERPLANE_SPEC_SPACE.json) | [조립·경계 테스트](../tests/BattleLab.Outerplane.Tests/) | |
| 캐릭터 추가·수정 | [캐릭터 등록 절차](CHARACTER_AUTHORING_GUIDE.md) | 새 표현은 [DSL 가이드](DSL_GUIDE.md), 신규 패키지나 참조 변경은 [Manifest 가이드](CONTENT_LIBRARY_GUIDE.md), 기존 캐릭터는 [관측 기록](../content/packs/outerplane/observations/) | [콘텐츠](../content/packs/), [DSL 테스트](../tests/BattleLab.Dsl.Tests/). 라이브러리 시나리오 및 해당 효과의 회귀 검증 | [0020](adr/0020-content-library-registration.md) |
| 콘텐츠 라이브러리 | [콘텐츠 라이브러리](CONTENT_LIBRARY_GUIDE.md) | 실행 출처나 저장 변경은 [빌더 가이드](SCENARIO_BUILDER_GUIDE.md) | [라이브러리](../web/src/content-library/) 및 [스테이징](../web/scripts/). `verify:library`, 로딩·선택 변경 시 `verify:ui` | [0020](adr/0020-content-library-registration.md) |
| DSL 문법·효과 확장 | [DSL 가이드](DSL_GUIDE.md) | 실행 범위나 평가 문제가 있으면 [엔진 가이드](ENGINE_GUIDE.md) 4절과 해당 게임 규칙 | [DSL](../src/BattleLab.Dsl/), [Content](../src/BattleLab.Content/), [DSL 테스트](../tests/BattleLab.Dsl.Tests/). 지원 문법, 입력 거부, 효과 실행 회귀 | [0006](adr/0006-effect-ast-and-scope.md), [0012](adr/0012-content-and-external-dsl.md) |
| 턴·행동·정산 | [게임 규칙의 전투 실행 절](game/GAME_RULES.md#전투-실행-가설) | 결정 제출·분기는 [단계별 실행](SIMULATION_GUIDE.md), 코드 위치는 [엔진 가이드](ENGINE_GUIDE.md) 1~4절 | [Engine](../src/BattleLab.Engine/), [엔진 테스트](../tests/BattleLab.Engine.Tests/)의 Battle·TurnSimulator·Trigger·SkillInvocation. 상태와 사건 순서를 비교 | [0004](adr/0004-exact-gauge-scheduling.md), [0005](adr/0005-battle-settlement-and-events.md), [0007](adr/0007-trigger-and-action-contracts.md) |
| 피해 공식 | [피해 공식](game/DAMAGE_FORMULA.md) | 분담·실드 등의 정산은 [피해 처리 가설](game/GAME_RULES.md#피해-처리-가설), 실측 계획은 [Roadmap](ROADMAP.md#피해량-보정-연구) | [Engine](../src/BattleLab.Engine/), [DamageFormulaTests](../tests/BattleLab.Engine.Tests/DamageFormulaTests.fs)와 [DamageTests](../tests/BattleLab.Engine.Tests/DamageTests.fs). 계산값·사건·실제 HP 감소 비교 | [0009](adr/0009-damage-pipeline.md) |
| 피해 데이터 변환 | [피해 데이터 변환](DAMAGE_DATA.md) | [피해 공식](game/DAMAGE_FORMULA.md) | [변환 도구와 합성 테스트](../tools/damage/). 원본 버전, 수동 보정, 클립 계수 및 커버리지 검증 | |
| 상태·면역·저항 | [상태 효과 가설](game/GAME_RULES.md#상태-효과-가설), [효과 적용 판정](game/STATUS_APPLICATION.md) | 선언이나 장착 상태가 바뀌면 [DSL 가이드](DSL_GUIDE.md)의 효과와 상태 절 | [Engine](../src/BattleLab.Engine/), [StatusTests](../tests/BattleLab.Engine.Tests/StatusTests.fs)와 [EffectApplicationTests](../tests/BattleLab.Engine.Tests/EffectApplicationTests.fs). 만료·중첩·판정 순서와 RNG 검증 | [0008](adr/0008-status-instance-and-modifiers.md), [0011](adr/0011-application-policy.md) |
| AP·버스트 | [입장과 행동 계약](SIMULATION_GUIDE.md#입장-효과와-행동-계약), [Runtime의 AP·버스트 계약](RUNTIME_PROTOCOL.md#입장-사건-ap와-버스트) | 문법은 [입장 효과와 버스트](DSL_GUIDE.md#입장-효과와-버스트), 설계 경계는 ADR-0021 | [Content](../src/BattleLab.Content/), [Engine](../src/BattleLab.Engine/), [LunaTests](../tests/BattleLab.Dsl.Tests/LunaTests.fs). 입장 1회, 비용·해금·대상, 분기와 이력 검증 | [0013](adr/0013-validated-stepped-simulation.md), [0021](adr/0021-entry-burst-and-unquantified-attacks.md) |
| 분석·탐색 | [시뮬레이션의 탐색·평가](SIMULATION_GUIDE.md#깊이-제한-탐색) | 상태·사건 의미 변경 시 [게임 규칙](game/GAME_RULES.md) 및 [엔진 가이드](ENGINE_GUIDE.md) | [Content](../src/BattleLab.Content/), [DSL 테스트](../tests/BattleLab.Dsl.Tests/), [분석 예제](../examples/analysis/) | |
| Runtime 변경 | [Runtime 계약](RUNTIME_PROTOCOL.md) | 내부 진행은 [단계별 실행](SIMULATION_GUIDE.md), 호스트가 바뀌면 [WASM 가이드](WASM_GUIDE.md) | [Runtime](../src/BattleLab.Runtime/), [응답 스키마](../web/src/contracts/protocol.ts), [호스트 비교](../web/scripts/verify.mjs). DTO·오류·핸들과 구버전 입력 검증 | [0015](adr/0015-runtime-protocol-and-handles.md) |
| 프론트엔드 변경 | [UI 가이드](UI_GUIDE.md) | 요청·응답이 바뀌면 [Runtime 계약](RUNTIME_PROTOCOL.md), 편성 변경은 빌더 행 | [웹 UI](../web/src/), [Chromium 검증](../web/scripts/verify-ui.mjs). `build`와 변경한 흐름의 `verify:ui` | [0018](adr/0018-ui-runtime-ownership.md) |
| 사용자 흐름·UI 개편 설계 | [D38 Dogfooding 기반 재설계](D38_DOGFOODING_UX_DESIGN.md) | [UI 가이드](UI_GUIDE.md) | 현행 관찰, 와이어프레임, 상태 소유권, 독립 PR 제안 | |
| 시나리오 빌더 | [시나리오 빌더](SCENARIO_BUILDER_GUIDE.md) | 생성 문법은 [DSL 가이드](DSL_GUIDE.md), 등록 정의 해석은 [콘텐츠 라이브러리](CONTENT_LIBRARY_GUIDE.md) | [빌더](../web/src/scenario-builder/), [행동 순서 분석](../web/src/turn-analysis/), [호스트 비교](../web/scripts/verify.mjs)와 [Chromium 검증](../web/scripts/verify-ui.mjs). 초안·생성 결과·저장 호환성 검증 | [0019](adr/0019-scenario-builder-input-and-provenance.md) |
| WASM·성능 | [WASM 가이드](WASM_GUIDE.md), [벤치마크](BENCHMARKS.md) | 핸들·전송은 [Runtime 계약](RUNTIME_PROTOCOL.md), 엔진 최적화는 [아키텍처의 검증 절](ARCHITECTURE.md#검증과-재현) | [WASM 호스트](../src/BattleLab.Wasm/), [Worker](../web/src/workers/), [벤치마크](../benchmarks/). 호스트 간 결과 비교, 성능 변경은 동일 조건 재측정 | [0014](adr/0014-testing-and-measured-optimization.md), [0016](adr/0016-wasm-worker-and-aot.md) |
| 테스트 | [속성 기반 테스트](PROPERTY_TESTING.md) | 대상 기능은 해당 행의 규칙·계약과 [실행 명령](../README.md) | [테스트 프로젝트](../tests/), [웹 검증](../web/scripts/), [콘텐츠 회귀 입력](../content/packs/). 변경을 관측하는 테스트와 필요한 회귀만 실행 | [0014](adr/0014-testing-and-measured-optimization.md) |
| 아키텍처 변경 | [아키텍처](ARCHITECTURE.md) | 변경하려는 경계의 계약과 [관련 결정](adr/README.md) | [프로젝트](../src/) 및 영향을 받는 [테스트](../tests/). 의존성 방향과 변경한 모듈 경계를 검증 | [ADR 인덱스](adr/README.md) |
| 데이터 모델링·저장·분석 연구 | [Roadmap의 데이터 연구](ROADMAP.md#데이터-모델링저장분석-연구) | [아키텍처](ARCHITECTURE.md#저장과-캐싱), [서버 저장](SERVER_STORAGE.md), [벤치마크](BENCHMARKS.md) | 기존 Runtime 결과와 연구별 재현 코드·원시 측정 결과. 제품 저장 계약과 별도 비교 | |
| 신규 기술 채택 | [프로젝트 명세](project_spec.md) | [Roadmap](ROADMAP.md)의 적용 조건, [관련 결정](adr/README.md) | [영향받는 프로젝트](../src/) 및 [해당 테스트](../tests/). 필요성과 대안을 기록하고 실험 시 기존 경로와 비교 | [0001](adr/0001-functional-engine.md), [0017](adr/0017-planned-application-stack.md) |

`npm` 스크립트는 `web`에서 실행한다. 명령과 준비 조건은 [루트 README](../README.md)와 [WASM 가이드](WASM_GUIDE.md)에 있다. 순수 문서 변경은 수정한 링크·경로와 근거를 확인한다. 코드나 실행 계약을 바꾸지 않았다면 별도 빌드·전투 테스트를 기본 요구로 두지 않는다.

## 어떤 문서를 갱신하는가

- 작업 정책은 [AGENTS](../AGENTS.md), 목표·범위·기술 방향과 근거 등급은 [프로젝트 명세](project_spec.md)에 둔다. 현재 모듈 경계는 [아키텍처](ARCHITECTURE.md), 미래 작업은 [Roadmap](ROADMAP.md)이 담당한다.
- 선언 문법과 의미는 [DSL 가이드](DSL_GUIDE.md), 코드 탐색과 학습 예제는 [엔진 가이드](ENGINE_GUIDE.md), 실행 요청·응답과 호환성은 [Runtime 계약](RUNTIME_PROTOCOL.md)이 담당한다.
- 공통 전투 관측과 모델 가설은 [게임 규칙](game/GAME_RULES.md) 및 피해·상태 문서에 기록한다. 캐릭터별 상세는 [콘텐츠 관측 기록](../content/packs/outerplane/observations/)을 갱신하고 새 사례는 [관측 템플릿](CONTENT_OBSERVATION_TEMPLATE.md)을 참고한다.
- 설계 선택의 배경과 당시 근거는 [ADR](adr/README.md)에 보존한다. 분석 및 탐색의 의미와 제약은 [시뮬레이션 가이드](SIMULATION_GUIDE.md)에 둔다.
- 코드·등록 정보·테스트가 직접 제공하는 목록과 수치는 원본을 참조한다. 날짜·커밋에 고정된 검수 및 측정 기록은 당시 사실로 보존한다. 계약과 구현이 다르면 근거를 확인하며, 문서를 코드에 맞추는 것만으로 결함을 해소했다고 간주하지 않는다.

현행 책임 문서와 과거 근거의 불일치 점검 결과는 [문서·등록 정보 최신성 점검](CURRENT_DOCUMENT_RECONCILIATION.md), 일반 무기·장신구는 [효과 계열 분류](OUTERPLANE_NORMAL_EQUIPMENT_EFFECTS.md)에서 확인한다. 두 감사 결과는 해당 기준 커밋의 근거이며 이후 병합 시 변경 영향 범위를 다시 확인한다.
