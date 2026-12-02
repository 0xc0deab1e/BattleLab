# ADR-0012: 콘텐츠 구성과 FParsec 외부 DSL의 분리

## Status

Accepted — 구현됨

## Decision Date

2026-11-27 (FParsec 방향 채택); 2026-12-01 (외부 DSL); 2026-12-02 (다중 문서 및 검증 확대)

소급 기록일: 2026-12-02 (KST). 조사 기준: `66caf810641e89ccb78f621d21acfa5f9b9d2dc9`. 날짜는 별도 승인 기록이 없는 경우 최초 문서화 또는 구현 커밋 날짜이며 실제 합의 시점을 소급 확정하지 않는다.

## Context

초기에는 내부 F# AST로 검증했으나 반복 분석에는 사용자 입력 콘텐츠와 시나리오가 필요하다. 강화·성장·장비 조건이 다른 동일 객체 정의를 독립 구성해야 한다.

## Alternatives

초기 개발 순서는 내부 AST→F# 콘텐츠→외부 문법이었다. 12월 1일 작업 대화에서 특정 캐릭터 구현을 진행하지 못했다는 Codex 보고 뒤 범용 콘텐츠와 외부 DSL을 우선하도록 사용자 동의를 받았다. 보고된 제한의 내부 정책이나 법적 판단은 확인되지 않았다. 괄호 기반 문법과 JSON·중괄호 문법의 비교 결과는 없다. FParsec은 초기 명세에서 채택 방향이었다.

## Decision

Engine←Content←Dsl 의존성으로 분리한다. UnitDefinition과 UnitConfig/ConfiguredUnit을 구분하고 레벨 누적 변경 후 성장·장비 조건을 선언 순서대로 적용한다. ID 기반 효과/Trigger 추가·교체·제거 및 입력 대상 정책 변경을 전투 시작 전 완료한다. FParsec으로 위치가 있는 Atom/Form을 파싱한 뒤 참조·범위·단위 검증 및 AST 변환을 수행한다. S-expression 문법, 정확한 Rational, 다중 문서 loadMany를 사용한다. 파일 읽기는 호스트 책임이며 미지원 폼은 오류다.

## Rationale

**명시:** 사용자와의 12월 1일 작업 요청은 범용 사용자 정의 시나리오 입력을 우선하도록 변경했다. 명세는 엔진과 외부 문법 분리, FParsec 도입을 채택한다. **추론:** 단순 폼 파서는 표현력 확장을 의미 검증 단계에서 수행하기 쉽다. 문법을 선택한 별도 비교 실험은 확인되지 않았다.

## Consequences

콘텐츠는 입력 자료가 되고 엔진은 특정 캐릭터 ID에 의존하지 않는다. 기존 F# AST와 직접 비교하는 테스트가 가능하다. 수치가 다른 상태 정의는 별도 ID로 표현해야 하며 계열 동일성 문제(ADR-0008)는 남는다. 일부 기능은 여전히 DSL에서 표현할 수 없다.

## Evidence

- [217795f — FParsec 방향](https://github.com/0xc0deab1e/BattleLab/commit/217795fc907e24d15dd02f23ce4a07dbb5145478); [9517a8f — 콘텐츠 및 외부 DSL](https://github.com/0xc0deab1e/BattleLab/commit/9517a8f2258d4a187937e493ca8515560f720aae); [3aa475f — 문서 결합 및 문법 확장](https://github.com/0xc0deab1e/BattleLab/commit/3aa475f3958ec438baf9b623abd9c055b7ac486b); [45ce64d — 입력 대상 강화](https://github.com/0xc0deab1e/BattleLab/commit/45ce64d24c4259616a31c11bc5f54237c73f0020)
- [src/BattleLab.Content/Content.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Content/Content.fs); [src/BattleLab.Dsl/Syntax.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Dsl/Syntax.fs); [src/BattleLab.Dsl/Dsl.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Dsl/Dsl.fs)
- [tests/BattleLab.Content.Tests/Tests.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.Content.Tests/Tests.fs); [tests/BattleLab.Dsl.Tests/Tests.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.Dsl.Tests/Tests.fs); [docs/DSL_GUIDE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/DSL_GUIDE.md)
- 현재 작업 대화의 12월 1일 범용 콘텐츠/외부 DSL 요청 및 결과 보고 (원문은 저장소에 없음).

## Unresolved Questions

문법 버전 관리, 참조 네임스페이스, 외부 데이터 Import와 상태 계열 정책, 실제 콘텐츠 작성 범위·라이선스는 추가 결정 필요.
