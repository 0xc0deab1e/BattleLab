# ADR-0008: 상태 정의와 인스턴스, Modifier 조건 캡처

## Status

Accepted — 구현됨 (감속 재부여 가설 포함)

## Decision Date

2026-12-01 (상태 및 조건 캡처 도입)

소급 기록일: 2026-12-02 (KST). 조사 기준: `66caf810641e89ccb78f621d21acfa5f9b9d2dc9`. 날짜는 별도 승인 기록이 없는 경우 최초 문서화 또는 구현 커밋 날짜이며 실제 합의 시점을 소급 확정하지 않는다.

## Context

상태별 중첩·지속시간·발동 이력과 유효 스탯이 독립적이어야 한다. 사용자 관측에서 아군 생존 중 부여한 감속이 마지막 아군 사망 뒤에도 유지되었고 혼자 남아 재부여하면 사라졌다.

## Alternatives

기존 Modifier 조건은 유효 스탯 조회 시 동적으로 평가했다. 상태 부여 시점에 조건을 저장하는 경로를 추가하되 Dynamic을 유지한다. 전체 유효 스탯을 고정하는 방식은 작업 요청에서 제외했다. 상태 계열 ID의 도입은 별도 교체·면역·해제 정책이 필요해 유보됐다.

## Decision

StatusPolicy/StatusDefinition과 StatusInstance를 분리한다. Replace/RefreshDuration/AddStacks/Independent, 시작·종료·사건·영속 수명, 차감 정책을 명시한다. 기본값과 상태 Modifier를 EffectiveStats에서 합성한다. OnApplication은 조건의 참 여부를 Modifier 인덱스 집합으로 인스턴스에 캡처한다. RefreshDuration+RecheckApplicationConditions만 재평가한다. ExtendDefinedStatus는 유한 상태의 잔여 턴만 늘리며 별도 사건을 발행한다. 상태 기반 Trigger의 이력은 인스턴스 ID와 연결한다.

## Rationale

**명시:** 사용자 관측 및 85b7780의 문서·테스트가 동적 조건과 부여 시점 조건의 차이를 기록한다. 유효 스탯 전체가 아니라 조건만 저장하여 다른 Modifier의 변경을 반영한다. 부활 후 동작은 가설이다.

## Consequences

정의의 Modifier 순서를 전투 중 변경하면 인덱스 의미가 깨질 수 있으므로 정의를 안정적으로 유지한다(추론). 현재 정의 ID가 중첩 그룹이기도 하여 다른 ID 변형이 공존한다. 개별 인스턴스 연장은 미지원. 기존 --status-demo는 동적 경로, --modifier-demo는 별도 캡처 경로다.

## Evidence

- [0bfaefd — 상태 및 유효 스탯](https://github.com/0xc0deab1e/BattleLab/commit/0bfaefd367d86ed0260cfadbc337ddcba5a0b469); [f9e8913 — 수명·인스턴스 조회](https://github.com/0xc0deab1e/BattleLab/commit/f9e89133103fd5e6c0f79bd40b07d9ae0cc9892d); [85b7780 — 조건 캡처/연장](https://github.com/0xc0deab1e/BattleLab/commit/85b7780e87b19944b941c08493385e1f68920d79); [3aa475f — 계열 ID 유보 문서화](https://github.com/0xc0deab1e/BattleLab/commit/3aa475f3958ec438baf9b623abd9c055b7ac486b)
- [src/BattleLab.Engine/BattleDomain.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/BattleDomain.fs); [src/BattleLab.Engine/Battle.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/Battle.fs); [tests/BattleLab.Engine.Tests/StatusTests.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.Engine.Tests/StatusTests.fs); [docs/DSL_GUIDE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/DSL_GUIDE.md)
- [docs/game/GAME_RULES.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/game/GAME_RULES.md)의 만다라 관측; [docs/ARCHITECTURE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/ARCHITECTURE.md).

## Unresolved Questions

상태 계열/정의/인스턴스 ID 분리와 강도별 교체 정책, 동일 계열 면역 및 해제, 실제 감속과 다른 속도 보정의 합산 방식, 부활 후 관측 확인. GAME_RULES의 앞부분 동적 감속 가설과 최신 관측은 동일 사실로 읽으면 안 된다.
