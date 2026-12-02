# ADR-0002: 게임 관측과 구현 가설의 분리

## Status

Accepted — 문서·검증 정책 적용 중

## Decision Date

2026-11-27 (초기 명세)

소급 기록일: 2026-12-02 (KST). 조사 기준: `66caf810641e89ccb78f621d21acfa5f9b9d2dc9`. 날짜는 별도 승인 기록이 없는 경우 최초 문서화 또는 구현 커밋 날짜이며 실제 합의 시점을 소급 확정하지 않는다.

## Context

게임의 실제 규칙과 시뮬레이터의 모델은 동일하다고 전제할 수 없다. 자료 출처와 관측 조건, 버전이 다른 사례를 구분해야 한다.

## Alternatives

관측이 없을 때 구현을 전부 유보하는 방식은 채택되지 않았다: AGENTS는 가설을 명시하면 구현·검증 가능하다고 규정한다. 외부 도구 결과만으로 게임 동작을 확정하는 방식은 명세가 실제 관측과 분리한다. 다른 근거 관리 체계의 검토 이력은 미확인이다.

## Decision

규칙을 Confirmed, SourceDerived, Hypothesis, Unknown, Contradicted로 구분한다. 관측과 가설, 원본과 변환 결과를 기록하고 처리할 수 없는 효과를 명시한다. 테스트 통과는 구현 모델의 검증이지 게임 일치의 증거가 아니다. 원본·최적화·Native/WASM 비교에서는 전투 의미론의 상태·이벤트와 내부 진단 Trace를 구분한다.

## Rationale

**명시:** 초기 명세와 AGENTS는 검증 가능한 기준 엔진을 우선한다. 실제 자료를 얻으면 기존 가설과 비교한다. **구현:** 게임 규칙, 피해 공식, 적용 판정 문서가 가설·출처·미확인 항목을 별도로 관리한다.

## Consequences

관측 부족 상태에서도 개발을 진행할 수 있지만 게임 정확도에 관한 과대 해석을 피해야 한다. 변경 시 기준 Fixture와 출처를 유지해야 한다. 문서에 남은 옛 가설이 최신 관측과 다른 경우 수정 근거를 별도로 남긴다.

## Evidence

- [217795f — 검증 정책](https://github.com/0xc0deab1e/BattleLab/commit/217795fc907e24d15dd02f23ce4a07dbb5145478); [docs/project_spec.md](https://github.com/0xc0deab1e/BattleLab/blob/217795fc907e24d15dd02f23ce4a07dbb5145478/docs/project_spec.md); [AGENTS.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/AGENTS.md)
- [docs/game/GAME_RULES.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/game/GAME_RULES.md); [docs/game/DAMAGE_FORMULA.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/game/DAMAGE_FORMULA.md); [docs/game/STATUS_APPLICATION.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/game/STATUS_APPLICATION.md)
- [docs/ARCHITECTURE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/ARCHITECTURE.md)의 검증과 재현 절.

## Unresolved Questions

실제 게임 버전별 관측 Fixture, 확인 등급의 승격 기준, 가설 변경의 버전 관리가 더 필요하다. 이 조사에서는 게임 공식 출처의 원문을 재검증하지 않았다. GAME_RULES의 동적 만다라 감속 설명은 이후 부여 시점 관측과 함께 남아 있으므로 ADR-0008 참조.
