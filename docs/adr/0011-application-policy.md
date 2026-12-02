# ADR-0011: 효과 적중·면역·제한 판정과 실제 적용 분리

## Status

Accepted — 구현됨 (확률·순서 Hypothesis)

## Decision Date

2026-12-01 (적용 판정 및 대상 범위 분리)

소급 기록일: 2026-12-02 (KST). 조사 기준: `66caf810641e89ccb78f621d21acfa5f9b9d2dc9`. 날짜는 별도 승인 기록이 없는 경우 최초 문서화 또는 구현 커밋 날짜이며 실제 합의 시점을 소급 확정하지 않는다.

## Context

상태 적용이나 게이지 감소 등의 실패 원인은 서로 다르고, 성공 판정이 실제 상태 변경을 보장하지는 않는다. 면역과 보스 제한도 구분해야 한다.

## Alternatives

직접 ApplyDefined 연산은 기존의 무조건 적용 경로로 유지한다. 조건·확률을 스킬마다 수동 조합하는 방식 대신 공통 Attempt를 도입했다. 실제 게임의 다른 검사 순서나 저항식 비교 실험은 미확인이다.

## Decision

ApplicationPolicy는 대상 생존·고유 제한·추가 조건→면역→기본 발동률→저항 판정 순을 정의한다. 면역 무시는 제한을 무시하지 않는다. ResistanceBonus=None은 저항 생략, Some 값은 해당 판정에만 보정한다. EffectResistance는 100/(100+max(0, RES−EFF)) 가설을 정확 유리수로 계산한다. Attempt는 하나의 대상에 바인딩하고 통과한 경우 후속 TargetEffect를 실행한다. 판정 Trace와 실제 상태 변화 사건을 구분한다.

## Rationale

**명시:** STATUS_APPLICATION의 보고 수치와 판정 순서, 일반 면역과 구체적 적용 제한 구분. 정확 수식 및 순서는 가설로 명시한다. **추론:** 공통 정책은 대상별 실패 원인·RNG 소비·실행 오류를 일관되게 기록할 수 있다.

## Consequences

실패 단계 뒤의 난수를 소비하지 않고 후속 직접 적용을 생략한다. PassedApplication을 실제 부여 성공으로 해석하면 안 된다. 효과 종류가 선언돼도 대응 Operation이 없는 강화 효과 강탈 등은 지원 완료가 아니다.

## Evidence

- [2b7477e — 효과 판정](https://github.com/0xc0deab1e/BattleLab/commit/2b7477eb2a7f8647edbfa2692da3eeac6ff34699); [d6c902f — Attempt 대상 바인딩](https://github.com/0xc0deab1e/BattleLab/commit/d6c902f7f2b853959e4b1646473c38b5a09f5598)
- [src/BattleLab.Engine/EffectResistance.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/EffectResistance.fs); [src/BattleLab.Engine/EffectAst.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/EffectAst.fs); [src/BattleLab.Engine/EffectEvaluator.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Engine/EffectEvaluator.fs); [tests/BattleLab.Engine.Tests/EffectApplicationTests.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.Engine.Tests/EffectApplicationTests.fs)
- [docs/game/STATUS_APPLICATION.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/game/STATUS_APPLICATION.md); [docs/DSL_GUIDE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/DSL_GUIDE.md).

## Unresolved Questions

저항 공식 및 실제 적용 순서·효과별 예외, 실패 반응 사건, 강탈·정책과 후속 연산 종류의 일치 검증은 후속.
