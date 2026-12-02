# ADR-0004: 정확한 Rational과 최소 준비 시점 스케줄링

## Status

Accepted — 구현됨 (게임 규칙은 Hypothesis)

## Decision Date

2026-11-27 (기본 구현); 2026-11-28 이후 동률·정산 규칙 개정

소급 기록일: 2026-12-02 (KST). 조사 기준: `66caf810641e89ccb78f621d21acfa5f9b9d2dc9`. 날짜는 별도 승인 기록이 없는 경우 최초 문서화 또는 구현 커밋 날짜이며 실제 합의 시점을 소급 확정하지 않는다.

## Context

속도 차이와 동시에 100에 도달하는 상황에서 근사 계산은 행동 순서를 바꿀 수 있다. 기본 모델과 전투 엔진이 동일한 스케줄러를 사용해야 한다.

## Alternatives

GAME_RULES에 decimal의 순환소수 반올림, float의 이진 근사, 정수 Tick 모델의 미검증 여부가 명시된다. 초기 동률 정책은 입력 순서였고 이후 속도 우선이 추가되었다. 실제 게임의 시간 단위/동률 처리에 대한 결론은 없다.

## Decision

십진 입력을 BigInteger 기약분수 Rational로 계산한다. 일반 턴은 max(0,(100−Gauge)/Speed)의 최소 간격만큼 생존 객체의 게이지를 한 번에 충전한다. 준비 후보는 게이지, 속도, 입력 순서로 결정한다. 행동으로 시간은 경과하지 않으며 초과 게이지를 허용한다. 추가 턴은 충전 없이 우선 획득한다. HP/피해 등의 정수 경계와 콘솔 표시 반올림을 정확 계산과 구분한다.

## Rationale

**명시:** GAME_RULES는 1/7 동시 준비 예시와 근사 수치의 한계를 설명한다. **구현:** TurnSimulator와 Battle의 GaugeSchedule 공유 및 Rational 연산. 동률과 추가 턴 세부 규칙은 게임 가설이다.

## Consequences

정확 비교와 런타임 간 재현성을 얻는 대신 BigInteger 연산 및 정규화 비용이 발생한다. 엔진의 입력·실행 한도와 실제 게임의 제약은 별개다. UI에 근삿값을 표시해도 계산에는 다시 넣지 않는다.

## Evidence

- [589cdd1 — Rational·기본 모델](https://github.com/0xc0deab1e/BattleLab/commit/589cdd1bc477812407cacbc1182f19045d782b64); [docs/game/GAME_RULES.md](https://github.com/0xc0deab1e/BattleLab/blob/589cdd1bc477812407cacbc1182f19045d782b64/docs/game/GAME_RULES.md)
- [0a5ab49 — 전투 스케줄러 공유](https://github.com/0xc0deab1e/BattleLab/commit/0a5ab499de40d3759360c6f4bc9076e8c69e917f); [2bf6a3b — 동률 및 정산 개정](https://github.com/0xc0deab1e/BattleLab/commit/2bf6a3b1807b9e93c971fb77356bf80a1d14a725)
- [src/BattleLab.Engine/Rational.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/Rational.fs); [src/BattleLab.Engine/TurnSimulator.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/TurnSimulator.fs); [src/BattleLab.Engine/Battle.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/Battle.fs); [tests/BattleLab.Engine.Tests/TurnSimulatorTests.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.Engine.Tests/TurnSimulatorTests.fs)
- [docs/game/GAME_RULES.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/game/GAME_RULES.md); [docs/PROPERTY_TESTING.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/PROPERTY_TESTING.md).

## Unresolved Questions

실제 게이지 Tick·동률·초과분·초기 게이지 분포는 미확인이다. 보스 특수 행동권, 추가 턴 중복 슬롯 정책, 정확 수치 비용의 최적화는 별도 검토.
