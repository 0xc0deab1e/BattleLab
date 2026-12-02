# ADR-0005: 전투 상태 전이, 사건 경계와 지연 정산

## Status

Accepted — 구현됨 (정산 순서 일부 Hypothesis)

## Decision Date

2026-11-28 (Battle 실행·사망 정산 도입); 2026-12-01까지 확장

소급 기록일: 2026-12-02 (KST). 조사 기준: `66caf810641e89ccb78f621d21acfa5f9b9d2dc9`. 날짜는 별도 승인 기록이 없는 경우 최초 문서화 또는 구현 커밋 날짜이며 실제 합의 시점을 소급 확정하지 않는다.

## Context

턴을 소비하는 행동과 추가 공격·협공·반응·사망은 동일한 시점에 처리되지 않는다. 오버킬과 사망 반응, 부활까지 반영해야 최종 결과를 올바르게 결정할 수 있다.

## Alternatives

초기 Battle 구현은 HP 0으로 사망을 표현했다. 후속 커밋은 HP 변경과 확정 사망을 분리했다. 이벤트 하나마다 사망 처리 또는 턴 단위 일괄 정산 등 다른 후보를 체계적으로 비교한 기록은 없다.

## Decision

BattleState와 별도 턴 실행 문맥에 유보 게이지, 사건 이력, 후속·반응 큐를 둔다. HP 변경은 즉시 관측하되 스킬과 협공을 정산한 뒤 사망을 확정한다. 확정 대상 전체를 처리한 뒤 최초 치명 피해 순서로 Died를 발행한다. 후속 행동 우선, 반응 속도 및 등록 순서, TurnEnding/만료/TurnConsumed/TurnEnded/AfterTurnSettlement 경계를 사용한다. 턴 정산에서 행동자 게이지를 초기화한 뒤 유보 변경을 반영하고 마지막 반응 이후 다시 반영한다. 승패는 최종 정산 이후 판단한다. 연쇄 예약에는 턴당 1024개 실행 한도가 있다.

## Rationale

**명시:** 11월 28일 사용자 관측의 오버킬·사망 정산과 문서의 실행 가설. **추론:** 단계별 가시성과 순서를 분리하면 부활·후속 효과의 원인 추적이 가능하다. 게임의 협공/반격/정산 정확한 순서가 확인됐다는 뜻은 아니다.

## Consequences

동일 턴 내부에도 여러 정산 경계가 존재한다. HP=0과 IsDead를 항상 동치로 취급하면 안 된다. 사건 순서와 관측 가능한 중간 상태가 API·최적화의 계약이다. 전체 Event Sourcing은 채택하지 않았다.

## Evidence

- [0a5ab49 — 턴 실행](https://github.com/0xc0deab1e/BattleLab/commit/0a5ab499de40d3759360c6f4bc9076e8c69e917f); [5ff0ad8 — 사망 확정 지연](https://github.com/0xc0deab1e/BattleLab/commit/5ff0ad8f7278167f87ca7b0427d2c44a62dfc260); [2bf6a3b — 반응 및 게이지 경계](https://github.com/0xc0deab1e/BattleLab/commit/2bf6a3b1807b9e93c971fb77356bf80a1d14a725); [0bfaefd — 상태 만료 경계](https://github.com/0xc0deab1e/BattleLab/commit/0bfaefd367d86ed0260cfadbc337ddcba5a0b469)
- [src/BattleLab.Engine/Battle.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/Battle.fs); [src/BattleLab.Engine/BattleDomain.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/BattleDomain.fs); [tests/BattleLab.Engine.Tests/BattleTests.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.Engine.Tests/BattleTests.fs); [tests/BattleLab.Engine.Tests/TriggerTests.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.Engine.Tests/TriggerTests.fs)
- [docs/game/GAME_RULES.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/game/GAME_RULES.md); [docs/ARCHITECTURE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/ARCHITECTURE.md).

## Unresolved Questions

실제 반격·협공 우선순위, 부활과 HP 0 일반 회복, 보스 및 소환물, WG·AP·CP 연결 경계는 미확인 또는 미구현이다.
