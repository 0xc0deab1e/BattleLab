# ADR-0013: 행동 선택 계약과 단계별 시뮬레이션/분기

## Status

Accepted — 구현됨

## Decision Date

2026-12-02 (세 차례 개선: 선택 분리, 계약 결속, 후보 캡처)

소급 기록일: 2026-12-02 (KST). 조사 기준: `66caf810641e89ccb78f621d21acfa5f9b9d2dc9`. 날짜는 별도 승인 기록이 없는 경우 최초 문서화 또는 구현 커밋 날짜이며 실제 합의 시점을 소급 확정하지 않는다.

## Context

초기 Scenario.run은 act 계획을 Choices로 사용하여 계획 부재나 쿨타임 오류가 NoAvailableSkill로 턴을 소비하게 했다. 이후 resumeWithTargets는 제출자가 검증 함수를 제공하여 우회할 수 있었고 예약 미보유 스킬은 사후 검사했다.

## Alternatives

이전 act→Choices, 호출자 제공 validate, SkillUsed 사후 검사 방식은 후속 수정에서 교체됐다. 모든 대상 조합을 미리 열거하는 방식은 작업 요청에서 요구하지 않았다. 기존 저수준 완성 ActionChoice 목록 방식은 호환을 위해 유지한다.

## Decision

보유/가용 스킬, 입력 대상 계약과 완성된 ActionChoice를 구분한다. ActionContract를 결정을 생성할 때 결속한다. NoInput/SelectTargets/Unrestricted를 지원하고 결정에 캡처한 후보를 표시와 제출 검증에서 공유한다. 입력 대상 정책의 사전 결정 문맥을 재귀 검사하고 오류를 InputTargetEvaluationFailed로 반환한다. 미보유 예약 스킬은 정상 실행 사건 전에 거부하며 대상 계약 교체는 명시적이다. Scenario.prepare/advance/advanceUntilInput/submit과 SimulationStep을 공통 실행 경계로 사용한다. run은 이 경계 위의 명시적 act 정책이다.

## Rationale

**명시:** 작업 대화의 P1 리뷰와 후속 구현 요청은 전투 규칙과 선택 정책의 분리 및 검증 우회 제거를 요구했다. **구현:** 이전 API와 사후 검사 제거, 후보 확정, 오류 분리, 같은 결정의 반복 분기.

## Consequences

수동·일괄·미래 자동 전투가 같은 규칙을 사용한다. 입력 대기, 턴 진행, 종료, 한도 도달이 구분된다. 실패 시 원본 결정을 재사용 가능하다. 결정의 사건 접두부와 완료 턴 사건은 중복 표시하지 않는다. 함수가 들어 있는 실행 값은 그대로 직렬화할 수 없다.

## Evidence

- [9517a8f — 기존 act 기반 실행](https://github.com/0xc0deab1e/BattleLab/commit/9517a8f2258d4a187937e493ca8515560f720aae); [3aa475f — 행동 계획 분리](https://github.com/0xc0deab1e/BattleLab/commit/3aa475f3958ec438baf9b623abd9c055b7ac486b); [45ce64d — 검증 결속·단계 실행](https://github.com/0xc0deab1e/BattleLab/commit/45ce64d24c4259616a31c11bc5f54237c73f0020); [1729d77 — 후보 캡처와 평가 오류](https://github.com/0xc0deab1e/BattleLab/commit/1729d7731139aa75ffff0efc9623c1e91ebc0201)
- [src/BattleLab.Engine/Battle.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/Battle.fs); [src/BattleLab.Content/Content.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Content/Content.fs); [tests/BattleLab.Dsl.Tests/Tests.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.Dsl.Tests/Tests.fs); [tests/BattleLab.Engine.Tests/SkillInvocationTests.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.Engine.Tests/SkillInvocationTests.fs)
- [docs/SIMULATION_GUIDE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/SIMULATION_GUIDE.md); [docs/DSL_GUIDE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/DSL_GUIDE.md).

## Unresolved Questions

자동 전투 정책, 탐색에서의 대상 조합 생성, 장시간 실행 취소 및 상태 재개 포맷은 미구현. 제한 없는 입력 정책을 신규 콘텐츠에서 기본으로 유지할지는 검토 가능.
