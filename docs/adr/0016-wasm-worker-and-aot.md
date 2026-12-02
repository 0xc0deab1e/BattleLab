# ADR-0016: 공통 .NET WASM 엔진, 지연 로딩 Worker 및 Interpreter 기본값

## Status

Accepted — 브라우저 데모 구현; AOT+Trimming은 실험

## Decision Date

2026-11-27 (Native/WASM 공통 엔진 방향); 2026-12-02 (브라우저 구현·비교)

소급 기록일: 2026-12-02 (KST). 조사 기준: `66caf810641e89ccb78f621d21acfa5f9b9d2dc9`. 날짜는 별도 승인 기록이 없는 경우 최초 문서화 또는 구현 커밋 날짜이며 실제 합의 시점을 소급 확정하지 않는다.

## Context

사용자는 다른 장치에서 웹으로 분석하고 실행 위치를 선택할 수 있는 방향을 원했다. 브라우저 연산은 UI 스레드를 차단하지 않아야 하며 런타임 초기 비용도 고려해야 한다.

## Alternatives

초기 명세는 EC2 Native 기본 실행과 브라우저 선택 실행을 함께 계획했다. 작업 요청은 Fable/TypeScript 재작성 대신 기존 F# 어셈블리를 .NET WASM으로 재사용하도록 했다. Interpreter와 AOT+Trimming 모두 실제 비교 문서가 있으나 AOT 단독과 Trimming 단독 효과는 분리 측정하지 않았다. AOT를 영구 기각한 기록은 없다.

## Decision

C# Browser WASM Host의 JSExport→F# Runtime→Dsl→Content→Engine을 사용한다. Vite 모듈 Web Worker에서 최초 요청 시 dotnet.js를 로드하며 초기화 Promise를 공유한다. requestId로 응답을 연결하고 종료 시 대기 요청과 핸들을 무효화한다. 현재 기본 csproj는 RunAOTCompilation=false, PublishTrimmed=false. AOT+Trimming은 별도 게시/검증 경로로 둔다.

## Rationale

**명시:** 초기 명세의 공통 F# 엔진 방향 및 12월 2일 작업 요청의 지연 로딩·UI 스레드 분리·일괄 Interop. **구현/보고:** BENCHMARKS에는 Interpreter 반복 일괄 177.0ms와 AOT+Trimming 34.7ms 중앙값, Brotli 파일 합계 10.21MB와 4.72MB, 게시 89.6s와 284.7s가 기록됐다. 양쪽 일곱 예제·분기 검증 통과, AOT에서 F#/FParsec 링커 경고. 기본 Interpreter 유지 사실은 확인되나 특정 trade-off가 최종 결정의 단독 근거인지는 미확인이다.

## Consequences

공통 엔진과 오류/DTO를 재사용한다. Worker 종료는 강제 취소이자 실행 값 폐기다. 정적 서버의 WASM MIME·압축·캐시 정책이 필요하다. 현재 브라우저 데모이지 전체 React UI/서버 실행 선택/자동 배포 구현은 아니다.

## Evidence

- [217795f — Native/WASM 방향](https://github.com/0xc0deab1e/BattleLab/commit/217795fc907e24d15dd02f23ce4a07dbb5145478); [66caf81 — 실제 WASM Host 및 Worker](https://github.com/0xc0deab1e/BattleLab/commit/66caf810641e89ccb78f621d21acfa5f9b9d2dc9)
- [src/BattleLab.Wasm/BattleLab.Wasm.csproj](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Wasm/BattleLab.Wasm.csproj); [src/BattleLab.Wasm/Program.cs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/src/BattleLab.Wasm/Program.cs); [web/src/workers/engine.worker.ts](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/web/src/workers/engine.worker.ts); [web/src/wasm/client.ts](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/web/src/wasm/client.ts); [web/scripts/verify.mjs](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/web/scripts/verify.mjs)
- [docs/WASM_GUIDE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/WASM_GUIDE.md); [docs/BENCHMARKS.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/BENCHMARKS.md)의 브라우저 측정; [docs/project_spec.md](https://github.com/0xc0deab1e/BattleLab/blob/217795fc907e24d15dd02f23ce4a07dbb5145478/docs/project_spec.md).

## Unresolved Questions

실제 배포의 기본 Interpreter/AOT 선택, 링커 경고 해결, 네트워크·모바일 실측, 협력적 취소 및 Worker Pool, 서버 실행 전환 정책은 미정.
