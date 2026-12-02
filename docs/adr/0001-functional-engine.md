# ADR-0001: F# 기반 I/O 독립 계산 엔진

## Status

Accepted — 구현됨

## Decision Date

2026-11-27 (초기 명세 및 사용자 설계 합의, 같은 날 기본 엔진 구현)

소급 기록일: 2026-12-02 (KST). 조사 기준: `66caf810641e89ccb78f621d21acfa5f9b9d2dc9`. 날짜는 별도 승인 기록이 없는 경우 최초 문서화 또는 구현 커밋 날짜이며 실제 합의 시점을 소급 확정하지 않는다.

## Context

프로젝트는 실제 전투 분석과 함수형 프로그래밍·DSL·탐색의 기술 실험을 함께 목표로 한다. 초기에는 속도와 게이지 계산부터 시작하며 UI·수집·저장·실행 위치와 계산을 분리할 필요가 있었다.

## Alternatives

초기 대화에서 C#, Rust, TypeScript를 엔진 언어의 비교 후보로 제안한 기록은 확인된다. 각 후보의 프로토타입, 성능 비교 또는 공식 기각 이유는 확인되지 않는다. 가변 상태와 별도 최적화 엔진은 장기 연구 후보로 남았다.

## Decision

F#의 Record, DU, 패턴 매칭, 불변 상태와 순수 함수 우선 모델을 채택한다. 명시적 상태 전이와 이벤트 실행 문맥을 사용한다. Engine은 UI·HTTP·DB·파일 시스템에 직접 의존하지 않는다. 초기 명세는 구성 시점 최신 Stable .NET을 기준으로 했고 현재 프로젝트는 net11.0을 사용한다. C# 호스트와 F# 계산의 경계를 유지한다.

## Rationale

**명시:** 초기 명세와 11월 27일 사용자 합의는 F#, 불변/순수 함수, 명시적인 상태 머신·Effect AST를 채택한다. 기술 탐구와 검증 가능성을 목표로 한다. **추론:** DU는 표현 가능한 상태/연산을 제한하고 불변 값은 분기 비교에 유리하다. 특정 언어의 우월성이나 성능 우위가 실험으로 입증된 것은 아니다.

## Consequences

상태와 규칙이 외부 실행 환경에 독립적이며 동일 결정에서 재개할 수 있다. 상태 사본·Map·정확 연산의 할당 비용은 측정해야 한다. 런타임·콘텐츠·DSL 프로젝트의 의존성은 Engine 방향으로만 유지한다.

## Evidence

- [217795f — 초기 명세](https://github.com/0xc0deab1e/BattleLab/commit/217795fc907e24d15dd02f23ce4a07dbb5145478); [docs/project_spec.md](https://github.com/0xc0deab1e/BattleLab/blob/217795fc907e24d15dd02f23ce4a07dbb5145478/docs/project_spec.md); [AGENTS.md](https://github.com/0xc0deab1e/BattleLab/blob/217795fc907e24d15dd02f23ce4a07dbb5145478/AGENTS.md)
- [589cdd1 — 기본 턴 시뮬레이터](https://github.com/0xc0deab1e/BattleLab/commit/589cdd1bc477812407cacbc1182f19045d782b64); [src/BattleLab.Engine/BattleLab.Engine.fsproj](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/BattleLab.Engine.fsproj); [src/BattleLab.Engine/TurnSimulator.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/TurnSimulator.fs)
- [0a5ab49 — 전투 상태 실행](https://github.com/0xc0deab1e/BattleLab/commit/0a5ab499de40d3759360c6f4bc9076e8c69e917f); [src/BattleLab.Engine/Battle.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/Battle.fs); [tests/BattleLab.Engine.Tests/BattleTests.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.Engine.Tests/BattleTests.fs)
- [docs/ARCHITECTURE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/ARCHITECTURE.md); 이전 대화 2026-11-27 14:07 및 14:49 KST의 사용자 채택 기록 (대화 검색 요약, 저장소에 원문 없음).

## Unresolved Questions

최적화 시 불변/가변 구현의 비교 범위와 엔진 공개 API 안정성 기준은 미정이다. 언어 후보별 구체적 기각 근거는 확인되지 않는다.
