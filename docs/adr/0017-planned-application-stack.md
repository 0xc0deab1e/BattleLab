# ADR-0017: 계획된 서버·웹 UI·저장·운영 기술 방향

## Status

Accepted direction — 일부 프론트엔드 기반만 구현, 서버·DB·배포 미구현

## Decision Date

2026-11-27 (초기 사용자 합의와 명세)

소급 기록일: 2026-12-02 (KST). 조사 기준: `66caf810641e89ccb78f621d21acfa5f9b9d2dc9`. 날짜는 별도 승인 기록이 없는 경우 최초 문서화 또는 구현 커밋 날짜이며 실제 합의 시점을 소급 확정하지 않는다.

## Context

수집 PC 외 다른 기기에서도 접근하고 중앙 저장·분석을 제공하려는 장기 목표가 있다. 기존 계산 엔진을 서버와 브라우저에서 공유해야 한다.

## Alternatives

REST 우선, GraphQL은 복잡한 조회 요구가 생기면 검토. SQLite로 시작하고 PostgreSQL 전환은 성장 후 실험. CQRS/분산 운영/작업 큐/Redis/S3는 필요 기반 유보. TanStack Query, Zustand, Nginx/Kestrel/systemd/EBS는 유력 후보이지 도입 확정 또는 구현 완료로 기록하지 않는다. GitHub Flow는 초기 협업 후보이며 직접 main 커밋 이력이 확인된다. Dapper/EF Core/직접 SQL의 선택은 미정이다.

## Decision

C# ASP.NET Core REST/OpenAPI, React/TypeScript/Vite/Tailwind/shadcn/ui, SQLite, AWS EC2, GitHub/GitHub Actions를 초기 기술 방향으로 채택했다. EC2 중앙 저장 및 Native 실행을 장기 방향으로 두되 공통 Runtime 경계를 재사용한다. 상태 소유권을 구분하고 단기 요약 캐시는 sessionStorage, 큰 데이터는 필요 시 IndexedDB를 고려한다. 현재 소스는 Vite/TS 테스트 페이지와 Worker/Runtime까지 구현되어 있으며 React·API·DB·EC2 및 CI 워크플로는 기준 트리에 없다.

## Rationale

**명시:** 11월 27일 사용자 합의 및 초기 project_spec의 채택/유보 표. **추론:** 단일 EC2·SQLite로 시작하면 운영 복잡성을 제한할 수 있지만 비용·동시성 비교 실험이 선택 이유로 기록된 것은 아니다.

## Consequences

계획과 구현을 구별해 후속 개발 시 필요한 기능에 맞춰 단계적으로 추가한다. 데이터 저장 위치와 실행 위치는 독립적이며 향후 서버 경계·인증·권한·공개 범위를 결정해야 한다.

## Evidence

- [217795f — 초기 기술 명세](https://github.com/0xc0deab1e/BattleLab/commit/217795fc907e24d15dd02f23ce4a07dbb5145478); [docs/project_spec.md](https://github.com/0xc0deab1e/BattleLab/blob/217795fc907e24d15dd02f23ce4a07dbb5145478/docs/project_spec.md); [docs/ROADMAP.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/ROADMAP.md); [docs/ARCHITECTURE.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/ARCHITECTURE.md)
- [de300f3 — 코드 변경 후 커밋/Push 지침](https://github.com/0xc0deab1e/BattleLab/commit/de300f31d6d8dee8110790327b7d85e094502ff9); [AGENTS.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/AGENTS.md)
- [66caf81 — Vite/TS 및 공유 Runtime 기반](https://github.com/0xc0deab1e/BattleLab/commit/66caf810641e89ccb78f621d21acfa5f9b9d2dc9); [web/package.json](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/web/package.json); [docs/RUNTIME_PROTOCOL.md](https://github.com/0xc0deab1e/BattleLab/blob/66caf810641e89ccb78f621d21acfa5f9b9d2dc9/docs/RUNTIME_PROTOCOL.md)
- 2026-11-27 14:49 KST 이전 대화의 사용자 합의 요약: REST 우선, GraphQL 추후, SQLite 시작/PostgreSQL 검토, GitHub/Actions, 실행 위치 선택 검토.

## Unresolved Questions

API와 UI의 첫 실제 범위, DB 접근 방식, 저장 포맷·마이그레이션, EC2 구성·OS·보안·인증·공개 범위, CI/PR 정책, 후보 프론트엔드 라이브러리의 확정 여부.
