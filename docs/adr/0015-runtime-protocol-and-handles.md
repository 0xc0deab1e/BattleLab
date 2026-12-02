# ADR-0015: 호스트 독립 Runtime, 정확 DTO 및 실행 핸들

## Status

Accepted — 구현됨

## Decision Date

2026-12-02 (공통 Runtime 및 브라우저 호스트 도입)

소급 기록일: 2026-12-02 (KST). 조사 기준: `66caf810641e89ccb78f621d21acfa5f9b9d2dc9`. 날짜는 별도 승인 기록이 없는 경우 최초 문서화 또는 구현 커밋 날짜이며 실제 합의 시점을 소급 확정하지 않는다.

## Context

Simulation과 ActionDecision에는 함수/클로저와 실행 문맥이 포함된다. 브라우저에서 직접 상태를 조립하면 규칙 우회나 수치 정밀도 손실이 발생할 수 있다.

## Alternatives

내부 F# 실행 값의 직접 JSON 직렬화와 효과별 JS Interop 왕복은 당시 작업 요청에서 제외했다. Native Console과 브라우저 각각에 독립 DTO 구현을 두는 대신 Runtime 공유를 채택했다. 별도 HTTP 서버 및 영속 세션은 미구현이다. JSON 대비 다른 wire format 비교는 없다.

## Decision

BattleLab.Runtime의 RuntimeSession/Projection이 공통 JSON v1 계약을 관리한다. Console JSONL 및 C# WASM JSExport가 같은 Handle을 사용한다. validate/batch/prepare/advance/submit/inspect/release를 제공한다. 정확 Rational은 정규화 분자·분모 문자열, 큰 Seed/카운터/ID는 10진 문자열로 투영한다. 프로세스 내부 불변 실행 값을 epoch 기반 핸들로 보관하며 원본 결정은 반복 제출 가능하다. 명시적 해제 및 세션별 상한을 둔다. 오류에는 코드·메시지·가능한 위치를 반환한다.

## Rationale

**명시:** RUNTIME_PROTOCOL과 ARCHITECTURE, 작업 요청은 동일 호스트 독립 경계와 정확 수치, 일괄/결정 단위 통신을 요구한다. **구현:** RuntimeSession의 한도(256 핸들, 32 문서, 합산 DSL 25만 문자, 중첩 128, 32 유닛, 250턴, JSON 200만 문자) 및 Projection/verify. 이러한 값의 정량적 선정 근거는 확인되지 않는다.

## Consequences

같은 요청으로 Native/WASM 비교 및 미래 API 연결이 가능하다. 핸들은 프로세스/Worker 재시작 뒤 무효이며 영속화할 수 없다. 내부 RNG 전체 상태, 큐 및 Trigger 카운터 등 일부는 투영하지 않는다. 선택 전 사건과 완료 사건의 중복 합성에 주의한다. DTO 생성/직렬화 비용은 별도 병목 후보이다.

## Evidence

- [66caf81 — 공통 Runtime](https://github.com/0xc0deab1e/BattleLab/commit/66caf810641e89ccb78f621d21acfa5f9b9d2dc9); [src/BattleLab.Runtime/Runtime.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Runtime/Runtime.fs); [src/BattleLab.Runtime/Projection.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Runtime/Projection.fs)
- [src/BattleLab.Console/Program.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Console/Program.fs); [web/src/contracts/protocol.ts](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/web/src/contracts/protocol.ts); [web/scripts/verify.mjs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/web/scripts/verify.mjs)
- [docs/RUNTIME_PROTOCOL.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/RUNTIME_PROTOCOL.md); [docs/ARCHITECTURE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/ARCHITECTURE.md).

## Unresolved Questions

프로토콜 진화·오류 타입 일관성·서버 세션 소유권/동시성, 핸들 상한 정책, 상세 Trace 선택적 반환과 영속화 포맷은 미정.
