# ADR-0010: Seed 기반 불변 RNG 및 진단 Trace

## Status

Accepted — 구현됨

## Decision Date

2026-12-01 (RNG 도입)

소급 기록일: 2026-12-02 (KST). 조사 기준: `66caf810641e89ccb78f621d21acfa5f9b9d2dc9`. 날짜는 별도 승인 기록이 없는 경우 최초 문서화 또는 구현 커밋 날짜이며 실제 합의 시점을 소급 확정하지 않는다.

## Context

확률 분기, 저항, 치명타, 무작위 대상 선택이 동일 Seed와 입력에서 재현되어야 하며 한 결정의 분기가 서로 영향을 주면 안 된다. Native와 WASM에서도 같은 결과를 비교해야 한다.

## Alternatives

초기 명세는 RNG 알고리즘을 미결정으로 남겼다. 런타임 내장 난수와 부동소수점 확률 비교 대신 명시적인 정수 연산 경로를 구현했다. 다른 PRNG별 실험·기각 근거는 확인되지 않는다.

## Decision

BattleState.Random에 SplitMix64 스트림 및 원본 워드 소비 횟수를 불변 값으로 저장한다. 명시적인 uint64 Seed, 기존 초기화 기본 Seed 0. BigInteger 연산과 하위 64비트로 모듈러 연산을 명시한다. Rational 확률은 분모 범위 균등 정수의 거부 표본 추출로 평가한다. 0/1은 난수를 소비하지 않는다. 무작위 대상은 필요한 경우 중복 없이 선택한다. RandomDecision은 행동·Trigger·판정 ID와 소비 범위를 기록하되 Trigger로 재발행하지 않는다.

## Rationale

**명시:** ARCHITECTURE의 결정론적 난수 절은 상태 복사, 고정 벡터 검증, 런타임 차이 및 반올림 회피를 채택 이유로 설명한다. **구현:** RNG 회귀 및 FsCheck 재현 테스트.

## Consequences

재실행과 분기 비교가 가능하고 확률 판정 순서도 관측 가능한 계약이 된다. RNG 소비 순서를 바꾸는 최적화는 동치 검증이 필요하다. 암호학적 난수나 실제 게임 RNG 재현을 주장하지 않는다.

## Evidence

- [56b5b5e — 결정론적 RNG](https://github.com/0xc0deab1e/BattleLab/commit/56b5b5ed8cabccdcfbbdeddd9c148e1dd9ce2433); [src/BattleLab.Engine/BattleRandom.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/BattleRandom.fs); [tests/BattleLab.Engine.Tests/BattleRandomTests.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.Engine.Tests/BattleRandomTests.fs)
- [docs/ARCHITECTURE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/ARCHITECTURE.md); [1729d77 — 속성 검증](https://github.com/0xc0deab1e/BattleLab/commit/1729d7731139aa75ffff0efc9623c1e91ebc0201); [tests/BattleLab.PropertyTests/Properties.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.PropertyTests/Properties.fs).

## Unresolved Questions

게임 RNG 알고리즘, 숨은 확률 및 소비 순서, 향후 Seed/알고리즘 버전 호환성은 미정.
