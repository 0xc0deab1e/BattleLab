# ADR-0007: Trigger의 예약·발동 한도와 행동 원인/실행 내용 분리

## Status

Accepted — 구현됨 (게임 발동 순서는 Hypothesis)

## Decision Date

2026-11-28 (Trigger); 2026-12-01 (자격·호출 정책 및 행동 원인 분리)

소급 기록일: 2026-12-02 (KST). 조사 기준: `66caf810641e89ccb78f621d21acfa5f9b9d2dc9`. 날짜는 별도 승인 기록이 없는 경우 최초 문서화 또는 구현 커밋 날짜이며 실제 합의 시점을 소급 확정하지 않는다.

## Context

패시브 발동이 실제 스킬 사용과 같지 않으며 효과 소유자, 실제 수행자, 턴 주체, 원인 사건 주체도 다를 수 있다. 광역 사건에서 발동 제한을 중복 점유하면 안 된다.

## Alternatives

초기 호출 구현은 ActionKind에 따라 SkillUsed와 EffectActivated를 분류했다. e5dcf37에서 발생 원인과 실행 내용을 분리했다. 발동 제한을 실행 시점에 소비하고 취소 시 복원하는 방식은 현재 정책과 다르나 정식 기각 근거는 미확인이다.

## Decision

Trigger는 원인 사건과 조건을 발행 시점에 평가하고 예약 성공 시 한도를 소비한다. 실행 직전에 소유자·상태 유지·실제 수행자의 생존/행동/쿨타임 및 대상 계약을 검사한다. ActionKind와 ActionPayload를 분리하고 UseSkill은 SkillUsed, ExecuteEffect는 EffectActivated를 발행한다. 재사용 스킬은 공통 Effects를 사용하며 CooldownPolicy를 분리한다. 전투·행동·소유자/아군/적군/전체 턴 한도를 지원한다.

## Rationale

**명시:** ARCHITECTURE 및 변경 커밋은 발동 한도의 원자적 예약과 실제 스킬 의미를 구분한다. **추론:** 원인 행동 ID를 공유하면 패시브와 실제 사용 스킬의 사건을 독립 구독할 수 있다.

## Consequences

반응·협공·호출은 별도 행동으로 실행하고 턴 소비와 구분한다. 실행 취소가 발동 횟수를 복원하지 않으며 이는 가설이다. 정확한 예약 대상 계약은 ADR-0013 참조. 진단 사건은 전투 Trigger의 입력으로 사용하지 않는다.

## Evidence

- [2bf6a3b — Trigger 및 한도](https://github.com/0xc0deab1e/BattleLab/commit/2bf6a3b1807b9e93c971fb77356bf80a1d14a725); [62e5b5e — 발동 자격 및 이동 구간](https://github.com/0xc0deab1e/BattleLab/commit/62e5b5e8ed4853e0e9af97751f786f1a060c76e0); [f9e8913 — InvokeSkill](https://github.com/0xc0deab1e/BattleLab/commit/f9e89133103fd5e6c0f79bd40b07d9ae0cc9892d); [e5dcf37 — ActionKind/Payload 분리](https://github.com/0xc0deab1e/BattleLab/commit/e5dcf377bd5c71b4f78bac75562a70af447e029c)
- [src/BattleLab.Engine/TriggerEvaluator.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/TriggerEvaluator.fs); [src/BattleLab.Engine/EffectAst.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/EffectAst.fs); [src/BattleLab.Engine/BattleDomain.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/BattleDomain.fs); [tests/BattleLab.Engine.Tests/TriggerTests.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.Engine.Tests/TriggerTests.fs); [tests/BattleLab.Engine.Tests/SkillInvocationTests.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.Engine.Tests/SkillInvocationTests.fs)
- [docs/game/GAME_RULES.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/game/GAME_RULES.md); [docs/ARCHITECTURE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/ARCHITECTURE.md).

## Unresolved Questions

실제 게임 발동 횟수 소비·취소·반격/복수/신속 억제 규칙, 버스트/체인 등 자원과 실제 스킬 사건 연결은 미확인/후속.
