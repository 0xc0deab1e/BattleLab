# ADR-0009: 피해 공식과 Interceptor 처리 및 피해 회계 분리

## Status

Accepted — 구현됨 (공식 및 처리 우선순위 일부 Hypothesis)

## Decision Date

2026-12-01 (Interceptor 및 stat-damage-v1)

소급 기록일: 2026-12-02 (KST). 조사 기준: `66caf810641e89ccb78f621d21acfa5f9b9d2dc9`. 날짜는 별도 승인 기록이 없는 경우 최초 문서화 또는 구현 커밋 날짜이며 실제 합의 시점을 소급 확정하지 않는다.

## Context

요청 피해, 차단, 분담, 실드, HP 하한, 실제 HP 감소 및 오버킬은 서로 다른 수치다. 스탯 기반 피해와 고정·분담 피해의 계산 경로도 달라야 한다.

## Alternatives

기존 Damage/Strike 직접 연산에서 공통 DamageContext/Result 경로로 확장했다. 스탯 기반 공식과 Interceptor를 하나로 합치는 설계의 비교 기록은 없다. 분담 피해를 다시 스탯 공식과 치명타로 계산하지 않는 정책을 채택했다.

## Decision

DamageFormula.calculate는 유효 스탯·스킬 계수·치명 판정 등 입력으로 Rational을 계산하고 정수 요청량을 만든다. Damage.resolve는 요청을 변경/차단→분담→실드→HP 하한→결과 반영 순으로 처리한다. DamageBasis로 고정·공식·분담을 구분한다. 분담은 한 번만 파생하고 기본 비치명 정책을 적용한다. AttackHit와 DamageApplied, 실제 HpChanged를 구분하고 DamageId로 계산·난수·결과를 연결한다. 사망은 ADR-0005 경계에서 확정한다.

## Rationale

**명시:** 피해 회계 및 기존 고정 피해 경로의 보존, 공식과 방어 단계의 분리는 ARCHITECTURE와 DAMAGE_FORMULA에 기록됐다. 공식의 K=1000, 속성 배율, 절삭 및 하한 위치는 모델 가설이며 공식 자료로 전체 수식을 확정한 것은 아니다.

## Consequences

공식과 상태 방어 정책을 독립 변경할 수 있다. 원본/분담 결과를 별도 집계하고 실제 HP 감소를 피해량과 혼동하지 않는다. 실드 교체와 비치명 분담의 게임 관측은 추가 검증이 필요하다. 진단 기록은 전투 사건 구독과 분리된다.

## Evidence

- [74b2a5b — 피해 Interceptor](https://github.com/0xc0deab1e/BattleLab/commit/74b2a5b5a8b090f49da6161178d67c70d22d0e83); [f9e8913 — 실드·분담 상태 보존](https://github.com/0xc0deab1e/BattleLab/commit/f9e89133103fd5e6c0f79bd40b07d9ae0cc9892d); [edf2b1e — 스탯 기반 공식](https://github.com/0xc0deab1e/BattleLab/commit/edf2b1ef6cd1aff46f23248209f034d66de97dd3)
- [src/BattleLab.Engine/Damage.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/Damage.fs); [src/BattleLab.Engine/DamageFormula.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/DamageFormula.fs); [tests/BattleLab.Engine.Tests/DamageTests.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.Engine.Tests/DamageTests.fs); [tests/BattleLab.Engine.Tests/DamageFormulaTests.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.Engine.Tests/DamageFormulaTests.fs)
- [docs/game/DAMAGE_FORMULA.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/game/DAMAGE_FORMULA.md); [docs/game/GAME_RULES.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/game/GAME_RULES.md); [docs/PROPERTY_TESTING.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/PROPERTY_TESTING.md).

## Unresolved Questions

실제 방어 공식, 관통·속성·최종 피해 보정, 최소 피해·편차, 복수 분담 우선순위 및 Interceptor별 한도는 미확인/후속.
