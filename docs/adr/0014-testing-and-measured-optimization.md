# ADR-0014: 회귀·속성·환경 간 동치 검증과 측정 우선 최적화

## Status

Accepted — 검증 및 측정 기반 구현됨

## Decision Date

2026-11-27 (검증 방향); 2026-12-02 (FsCheck·BenchmarkDotNet·브라우저 비교)

소급 기록일: 2026-12-02 (KST). 조사 기준: `66caf810641e89ccb78f621d21acfa5f9b9d2dc9`. 날짜는 별도 승인 기록이 없는 경우 최초 문서화 또는 구현 커밋 날짜이며 실제 합의 시점을 소급 확정하지 않는다.

## Context

전투 규칙의 조합은 예제 테스트만으로 모든 경우를 검증하기 어렵다. 미래 탐색에서 반복 실행과 메모리 할당이 중요하나 최적화는 의미를 바꾸면 안 된다.

## Alternatives

초기 NUnit 회귀를 유지하면서 FsCheck와 BenchmarkDotNet을 추가했다. 측정 전 Map·Rational·불변 상태를 전면 교체하거나 Trace를 제거하는 최적화는 작업 요청에서 유보했다. 정식 프로파일링, 다른 도구의 비교 선택 이유는 미확인이다.

## Decision

NUnit 회귀, FsCheck 유효/무효 생성기·축소·재생 Seed, BenchmarkDotNet Release 기반 측정을 별도 프로젝트로 유지한다. 실행 프로젝트에는 테스트/측정 라이브러리를 넣지 않는다. 기준/최적화 및 Native/WASM의 상태·사건·정확 수치·난수 동치를 검증한다. Native benchmark와 브라우저 end-to-end 계측은 범위가 다르므로 구별한다.

## Rationale

**명시:** 프로젝트 명세와 AGENTS의 기준 정확성·측정 우선·관측 결과 동치 원칙. 1729d77은 기본 100표본/확장 1000표본과 ShortRun/Dry 기준, 66caf810은 Playwright 기반 브라우저 비교와 분담 생성 범위 보완을 추가했다. 실제 실행 수치의 근거는 저장소 문서와 작업 보고이며 이 ADR 조사에서 재실행하지 않았다.

## Consequences

회귀 테스트와 생성 속성은 서로 보완한다. 측정값은 환경·빌드·표본·작업량과 함께 해석한다. Dry는 실행 경로 확인이지 성능 기준이 아니며 RyuJIT는 Native AOT가 아니다. WASM 브라우저 비교는 DTO 투영 범위이지 모든 내부 상태의 동치를 증명하지 않는다.

## Evidence

- [589cdd1 — NUnit 기본](https://github.com/0xc0deab1e/BattleLab/commit/589cdd1bc477812407cacbc1182f19045d782b64); [1729d77 — FsCheck/BenchmarkDotNet](https://github.com/0xc0deab1e/BattleLab/commit/1729d7731139aa75ffff0efc9623c1e91ebc0201); [66caf81 — 브라우저 검증·계측](https://github.com/0xc0deab1e/BattleLab/commit/66caf810641e89ccb78f621d21acfa5f9b9d2dc9)
- [tests/BattleLab.PropertyTests/Properties.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/tests/BattleLab.PropertyTests/Properties.fs); [benchmarks/BattleLab.Benchmarks/Program.fs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/benchmarks/BattleLab.Benchmarks/Program.fs); [web/scripts/verify.mjs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/web/scripts/verify.mjs)
- [docs/PROPERTY_TESTING.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/PROPERTY_TESTING.md); [docs/BENCHMARKS.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/BENCHMARKS.md); [AGENTS.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/AGENTS.md).

## Unresolved Questions

정식 반복 측정, 할당 프로파일링, 다양한 기기 및 브라우저, 내부 미투영 상태 비교, CI 자동화와 장기 성능 회귀 기준은 추가 검토.
