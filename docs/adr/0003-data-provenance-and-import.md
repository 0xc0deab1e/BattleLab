# ADR-0003: 읽기 전용 수집·Import와 데이터 출처 경계

## Status

Accepted direction — 수집·저장 구현 전

## Decision Date

2026-11-27 (초기 명세)

소급 기록일: 2026-12-02 (KST). 조사 기준: `66caf810641e89ccb78f621d21acfa5f9b9d2dc9`. 날짜는 별도 승인 기록이 없는 경우 최초 문서화 또는 구현 커밋 날짜이며 실제 합의 시점을 소급 확정하지 않는다.

## Context

공통 게임 데이터, 계정별 스냅샷, 사용자 수동 정의, 전투 관측은 출처와 갱신 주기가 다르다. 게임 실행에 대한 개입 및 민감 정보 저장을 피해야 한다.

## Alternatives

초기 명세는 전체 스냅샷과 수동 Import를 초기 방향으로, 변경 저널/Fold 기반 증분 수집과 전체 Event Sourcing을 필요 시 검토할 후보로 구분한다. Outerpedia·Gear Solver의 코드와 데이터는 참고 대상으로 기록했으며 직접 재사용 여부는 라이선스·이용 조건 확인 전 미정이다.

## Decision

C#/BepInEx/Harmony의 Steam 읽기 전용 수집을 방향으로 채택하고 수집→해석·검증→정적/계정 데이터→시나리오 구성 경계를 유지한다. 수동 Import도 독립 입력으로 둔다. 원본·정제·수동 정의·관측을 분리하고 자동 갱신에서 수동 정의를 보호한다. 인증·세션 토큰·보안 데이터·불필요한 개인정보를 수집·보존하지 않고 실제 계정 자료는 Git에 넣지 않는다.

## Rationale

**명시:** 명세와 AGENTS의 데이터 정책 및 참고 프로젝트 조사. **추론:** 수집과 계산을 분리하면 재해석·오류 격리가 가능하다. 구체적인 수집 가능성이나 정책 적합성이 검증된 것은 아니다.

## Consequences

현재 DSL은 사용자가 입력한 정의와 시나리오를 실행하지만 자동 수집·외부 Import·DB 갱신은 구현되지 않았다. 이후 데이터 구조, 스키마 버전, 권한, 소유권, 오류 처리 정책이 필요하다.

## Evidence

- [217795f — 초기 수집 경계](https://github.com/0xc0deab1e/BattleLab/commit/217795fc907e24d15dd02f23ce4a07dbb5145478); [docs/project_spec.md](https://github.com/0xc0deab1e/BattleLab/blob/217795fc907e24d15dd02f23ce4a07dbb5145478/docs/project_spec.md) 및 참고 프로젝트 절
- [AGENTS.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/AGENTS.md); [docs/ARCHITECTURE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/ARCHITECTURE.md)의 데이터 흐름
- [docs/ROADMAP.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/ROADMAP.md)의 데이터 확장 및 증분 수집 후보.

## Unresolved Questions

실제 게임 데이터 이용 조건 및 외부 프로젝트 재사용 범위, 스냅샷 형식, Import 어댑터, 자동 갱신 승인과 충돌 정책, 수집 가능한 동적 이벤트 범위를 결정해야 한다.
