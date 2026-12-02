# ADR-0006: Effect AST/Interpreter와 전체·대상별 실행 범위

## Status

Accepted — 구현됨

## Decision Date

2026-11-28 (내부 DSL); 2026-12-01 (범위 분리)

소급 기록일: 2026-12-02 (KST). 조사 기준: `66caf810641e89ccb78f621d21acfa5f9b9d2dc9`. 날짜는 별도 승인 기록이 없는 경우 최초 문서화 또는 구현 커밋 날짜이며 실제 합의 시점을 소급 확정하지 않는다.

## Context

캐릭터별 절차 코드를 엔진에 추가하면 효과 조합과 관측 가능한 순서의 검증이 어렵다. 광역 전체 확률 판정과 대상별 저항 판정은 구분되어야 한다.

## Alternatives

초기 내부 DSL은 기본 효과별 동일 스냅샷을 중심으로 구성했다. 이후 대상별 실행과 Attempt가 도입되었고 전체 Effect와 TargetEffect를 분리했다. 별도 IR과 명령 최적화는 ROADMAP의 연구 후보이며 현재 채택하지 않았다. 외부 문법은 ADR-0012 참조.

## Decision

재귀적 Target/Value/Condition/Effect AST와 Interpreter를 사용한다. Effect는 Sequence/When/Chance/대상 선택을 구성한다. ForTargets는 단일 Operation의 모든 대상 값을 공통 스냅샷에서 평가하고 순서대로 적용한다. ForEachTarget은 대상을 한 번 정한 뒤 TargetEffect의 조건·확률·Attempt·직접 연산을 최신 상태로 대상별 실행한다. TargetEffect는 직접 대상 집합을 재선택할 수 없다. 예약 스킬은 독립 문맥을 갖는다. 두 방식 모두 기존 행동/사망 정산 경계를 유지한다.

## Rationale

**명시:** 12월 1일 범위 분리 커밋의 ARCHITECTURE 변경은 대상 바인딩 및 스냅샷/순차 평가 차이를 정의한다. **추론:** 타입 구분은 면역을 검사한 대상과 직접 적용 대상이 다른 오류를 줄인다. 다른 AST 설계의 정량 비교는 미확인이다.

## Consequences

DSL 파서와 실행기가 동일 의미를 유지해야 한다. 전체 조건/확률과 대상별 조건/확률의 호출 횟수 및 RNG 소비가 달라질 수 있다. 기존 PreviousTargets/PreviousEffect/CurrentAction 참조 의미도 보존한다.

## Evidence

- [d2b21a7 — 내부 AST](https://github.com/0xc0deab1e/BattleLab/commit/d2b21a7cf336addbdbe9bcb05b5be529a31497d2); [2b7477e — 대상별 적용 판정](https://github.com/0xc0deab1e/BattleLab/commit/2b7477eb2a7f8647edbfa2692da3eeac6ff34699); [d6c902f — 전체·대상 범위 분리](https://github.com/0xc0deab1e/BattleLab/commit/d6c902f7f2b853959e4b1646473c38b5a09f5598)
- [src/BattleLab.Engine/EffectAst.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/EffectAst.fs); [src/BattleLab.Engine/EffectEvaluator.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/EffectEvaluator.fs); [tests/BattleLab.Engine.Tests/EffectDslTests.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.Engine.Tests/EffectDslTests.fs); [tests/BattleLab.Engine.Tests/EffectApplicationTests.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.Engine.Tests/EffectApplicationTests.fs)
- [docs/ARCHITECTURE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/ARCHITECTURE.md); [docs/ENGINE_GUIDE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/ENGINE_GUIDE.md); [docs/DSL_GUIDE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/DSL_GUIDE.md).

## Unresolved Questions

별도 IR 필요성, AST 최적화의 동치 기준, 적용 판정 종류와 후속 Operation의 대응 검증은 추가 요구에 따라 검토.
