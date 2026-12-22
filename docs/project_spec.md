# Outerplane Battle Lab 프로젝트 명세

문서 버전 **v0.3.1**. 이 번호는 프로젝트 명세의 개정 버전이며 애플리케이션 릴리스는 별도로 관리한다.

이 문서는 목표, 기능 범위, 채택한 결정과 미결정 사항의 기준이다. 설계 배치와 실행 흐름은 [아키텍처](ARCHITECTURE.md), 개발 후보와 실험은 [Roadmap](ROADMAP.md), 변경 작업의 적용 지침은 [AGENTS.md](../AGENTS.md)에 둔다.

## 현재 제공 범위

현재 구현의 세부 기능은 [시뮬레이션 및 분석](SIMULATION_GUIDE.md), [Runtime 계약](RUNTIME_PROTOCOL.md), [계정 Import](OUTERPLANE_IMPORT.md), [UI](UI_GUIDE.md)를 참조한다. HTTP Native REST 서버 및 로컬 SQLite 작업공간은 구현되어 있다. 별도 수집기·기기 간 중앙 영속 저장과 배포는 후속 범위다. 구현 지원 여부와 실제 게임에서 검증한 정확성은 구분한다.

## 목표와 초기 우선순위

Outerplane Battle Lab은 OUTERPLANE 데이터를 수집·해석하여 전투와 캐릭터·장비 구성을 분석한다. 실제 플레이에 활용할 도구 개발, 전투 규칙과 캐릭터 상호작용의 이해, 계산 엔진·함수형 프로그래밍·DSL·최적화·탐색의 기술적 탐구를 모두 프로젝트의 목적으로 삼는다. 프로젝트 이름은 현재 작업명이며 변경할 수 있다.

초기 실사용 목표는 캐릭터 속도와 초기 조건을 수동 입력하고 행동 순서·행동 게이지를 계산하여 간단한 결과와 이벤트 로그를 확인하는 기능이다. 게임에서 관측한 순서와 비교하고, 가정과 관측이 어긋난 조건을 기록한다. 실제 사용과 기술 실험에서 다음 요구를 찾고, 사용할 수 있는 작은 기능부터 제공한다.

실사용의 장기 범위에는 상대 선택과 공격/리롤, PvE 콘텐츠별 공략, 계정 성장과 한정 자원 배분을 연결하는 [통합 의사결정 지원](ROADMAP.md#장기-목표-통합-의사결정-지원)이 포함된다. 이는 개별 장비·파티·스탯 후보 탐색을 현재 제공하는 것과 구분한다. 상대나 모드의 미확인 정보는 실제 획득한 사실이 아니라 가설·범위로 표시한다. 정책·편성·장비의 결합 방식 및 구체적인 알고리즘은 연구 후 결정한다.

데이터 모델링·저장·분석도 독립적인 기술 탐구 범위다. 기존 엔진으로 생성한 전투 데이터를 대상으로 질의 실행·물리적 저장·통계적 패턴·시간적 정합성·영속 결과 재사용·동시성 및 저장 기술을 비교한다. 연구용 데이터 처리와 제품 저장소의 채택은 별도 결정이며 실게임 관측이나 운영 부하가 연구 착수의 필수 조건은 아니다. 세부 후보는 [Roadmap](ROADMAP.md#데이터-모델링저장분석-연구)에 둔다.

## 기능적 범위

| 영역 | 장기 지원 범위 |
| --- | --- |
| 데이터 수집과 조회 | 공통 정적 데이터, 캐릭터와 스킬, 장비·옵션·세트·보석, 성장·초월·특수장비 효과, 계정별 보유·성장·장착 상태, 전투 관측과 전투 상태·이벤트. 수집 가능성, 구조의 의미, 활용 가능성을 각각 확인한다. |
| 전투 시뮬레이션 | 기본·최종 스탯, 행동 게이지·순서, 속도 변경, 스킬·대상 선택과 쿨타임, 추가 턴·추가 공격, 반격·협공, 버프·디버프·고유 상태, AP·CP, 버스트·체인 스킬, 피해·회복, 사망·부활, 확률 효과, 보스 및 모드별 규칙. |
| 시나리오 분석 | 캐릭터·장비 구성 입력, 행동 순서 시각화, 상태·이벤트 로그 조회, 시나리오 간 비교, 속도와 게이지 조정, 게임 규칙 가설 비교. |
| 최적화와 탐색 | 목표 행동 순서를 만족하는 스탯, 장비·파티 구성 최적화, 행동·스킬 순서 탐색, 결과·승리 가능성 분석, 게임 트리 전략 탐색. 구현과 후속 연구 범위는 [시뮬레이션 가이드](SIMULATION_GUIDE.md) 및 [Roadmap](ROADMAP.md)을 참조한다. |

## 확정된 기술과 설계 방향

| 영역 | 채택 내용 |
| --- | --- |
| .NET 런타임 | 프로젝트 구성 시작 시점의 최신 Stable .NET. 게임 프로세스 수집 플러그인은 게임 및 BepInEx 런타임 호환성을 우선한다. |
| Steam 데이터 수집 | C#, BepInEx, Harmony. 읽기 전용 수집을 지향하며 이용약관과 게임 정책을 확인한다. |
| 계산 엔진 | F#, Record, Discriminated Union, Immutable State와 Pure Function 우선, 명시적인 State Machine과 Event Queue. |
| 효과와 외부 문법 | 재귀적 AST 기반 Effect DSL, 외부 DSL Parser는 FParsec으로 구현. |
| 백엔드 및 API | C#, ASP.NET Core, REST 우선, OpenAPI. |
| 프론트엔드 | React, TypeScript, Vite, Tailwind CSS, shadcn/ui. |
| 테스트 | NUnit 단위 테스트, FsCheck 속성 기반 테스트. |
| 저장소 | SQLite로 시작. PostgreSQL 전환은 성장 이후의 기술 실험이다. |
| 운영과 소스 관리 | AWS EC2, GitHub, GitHub Actions. |

- 수집, 해석, 정의, 관측, 계산, 저장, 표현의 책임을 구분한다. 엔진은 UI, DB, HTTP, 파일 시스템에 직접 의존하지 않는다. 새 추상화는 구체적 변경 요구나 두 번째 구현을 검토할 때 도입한다.
- 기준 엔진의 정확성과 검증 가능성을 우선한다. 최적화는 병목을 측정한 뒤 적용하며 관측 가능한 동작의 동치성을 확인한다. 새 기술은 실제 기능 요구나 명시적인 실험 목적을 근거로 도입한다.
- 게임 동작과 시뮬레이터가 채택한 규칙을 구분한다. 처리할 수 없는 효과와 규칙은 드러내고, 부분 결과에서 적용 가정과 한계를 확인할 수 있게 한다.
- 게임 PC에서 데이터를 수집하고 EC2가 중앙 저장 및 기본 시뮬레이션을 맡는다. 다른 PC·태블릿·모바일에서 브라우저로 접근하며 중앙 저장소는 서비스가 운영한다. 같은 F# 소스로 Native .NET과 브라우저 .NET WebAssembly 실행을 지원하는 방향을 채택한다. 장기적으로 실행 위치를 사용자가 선택할 수 있게 하고, 가능하면 비교 실행을 제공한다.
- 원본은 재해석에 필요한 범위에서 보존한다. 인증 정보, 세션 토큰, 보안 관련 데이터와 불필요한 개인정보는 수집·보존 대상에서 제외하고 실제 계정 데이터는 Git에 넣지 않는다. 게임 데이터 갱신과 수동 정의 변경을 구분하고 자동·수동 갱신을 지원하는 방향을 채택한다.
- 문서는 구현과 관측에 맞춰 성장한다. 문서 분량을 기능적 진척도로 삼지 않으며, 현재 구현·채택 방향·실험·미결정을 각 책임 문서에 기록한다.

### 유력한 기술 제안

브라우저 작업 공간과 실행 흐름에는 Zustand, 지역 상태에는 React 기본 기능을 사용한다. BenchmarkDotNet과 ADR을 사용 중이다. 서버 상태·캐시에는 TanStack Query, 협업에는 GitHub Flow를 검토한다. 단일 EC2 운영에는 Nginx, Kestrel, systemd, EBS를 검토한다. 구체적인 라이브러리 버전은 프로젝트 구성 시 정한다.

## 게임 규칙의 근거와 검증

| 확인 상태 | 뜻 |
| --- | --- |
| `Confirmed` | 실제 게임에서 확인한 규칙 |
| `SourceDerived` | 공개 공식 명세, 게임 데이터 등 출처에서 도출한 규칙 |
| `Hypothesis` | 관측·자료에서 추론했거나 구현에 채택한 미검증 가정 |
| `Unknown` | 확인하지 못한 규칙 |
| `Contradicted` | 기존 해석과 충돌하는 관측이 발견된 규칙 |

출처, 게임 버전, 관측 조건, 알려진 제한을 필요한 범위에서 Markdown, 테스트 Fixture 또는 코드 주석에 기록한다. 관측 데이터는 회귀에 사용할 수 있게 보존한다. 외부 계산 도구와 일치한 결과는 별도 비교 근거로 기록하며 실제 게임과의 일치는 관측으로 판단한다. 검증 경계와 재현에 필요한 입력은 [아키텍처](ARCHITECTURE.md)에 정의한다.

## 유보 및 미결정

- **수집 조사** — 실제 수집 가능한 범위와 전투 중 동적 상태·이벤트에 접근할 수 있는지, 게임 데이터 이용 조건과 참고 프로젝트 데이터의 재사용 범위는 조사 대상이다.
- **게임 규칙** — 행동 게이지와 턴 진행, 시간·수치 표현과 정밀도·절삭, 동률, 이벤트 우선순위와 반응 순서, 사망·부활·소환물의 동작을 관측에 따라 결정한다.
- **엔진 및 계약** — RNG와 현재 DSL·Runtime DTO는 구현되어 있다. DSL과 DTO의 장기 호환 정책, 추가 브라우저 호환성과 배포 실행 방식은 후속 검토 대상이다. [실행 계약](RUNTIME_PROTOCOL.md) · [WASM 가이드](WASM_GUIDE.md)
- **데이터 및 운영** — Dapper, EF Core, 직접 SQL 등 DB 접근 방식, 자동 갱신 주기·승인·충돌 처리, EC2 사양·OS·배포 방식, 사용자 인증과 서비스 공개 범위는 미결정이다.
- **의도적 유보** — 증분 수집과 전체 Event Sourcing, 적극적인 Trimming, 자동 실행 위치 선택, GraphQL·CQRS, 독립 최적화 엔진, 분산 운영과 작업 큐는 실제 요구가 생길 때 범위를 판단한다. 최적화 적용 범위와 알고리즘도 측정 이후 결정한다.
- **장기 연구 후보** — DSL/IR 변환, 자료구조와 실행 성능, 반복 상태 생략, 게임 트리와 전략 탐색, Native·WASM 비교, PostgreSQL 전환을 검토한다. 구체적인 실험 후보는 [Roadmap](ROADMAP.md)에 둔다.

## 참고 프로젝트와 적용 범위

- Gear Solver는 OUTERPLANE의 계정·장비를 수집하고 스탯 계산 및 장비 조합 최적화를 제공한다. 구조, 데이터 해석과 Solver의 책임을 파악하는 데 참고했다. [README](https://github.com/Sevih/gear-solver/blob/main/README.md) · [Architecture](https://github.com/Sevih/gear-solver/blob/main/docs/architecture.md) · [Data Schema](https://github.com/Sevih/gear-solver/blob/main/docs/data-schema.md) · [Reference](https://github.com/Sevih/gear-solver/blob/main/docs/reference.md) · [Solver](https://github.com/Sevih/gear-solver/blob/main/docs/solver.md)
- Steam 수집 문서와 소스의 스냅샷·변경 저널, 정적 데이터의 스키마 검사·갱신, 게임 관측값을 고정하는 회귀 Fixture를 사례로 검토했다. [Steam 수집 문서](https://github.com/Sevih/gear-solver/blob/main/tools/capture-steam/README.md) · [Plugin.cs](https://github.com/Sevih/gear-solver/blob/main/tools/capture-steam/src/Plugin.cs) · [Data README](https://github.com/Sevih/gear-solver/blob/main/data/README.md) · [sync.mjs](https://github.com/Sevih/gear-solver/blob/main/data/sync.mjs) · [stat-locks.json](https://github.com/Sevih/gear-solver/blob/main/data/stat-locks.json) · [동기화 Workflow](https://github.com/Sevih/gear-solver/blob/main/.github/workflows/data-sync.yml)
- Outerpedia는 게임 테이블을 변환한 산출물을 저장소에 제공한다. README는 코드의 MIT 라이선스와 별개로 게임 데이터·이미지 재사용에 해당 라이선스가 적용되지 않는다고 밝힌다. 실제 코드나 데이터를 재사용하기 전에 적용 범위, 저작권 및 게임 데이터 이용 조건을 확인한다. [Outerpedia README](https://github.com/Sevih/outerpedia/blob/main/README.md) · [datagen](https://github.com/Sevih/outerpedia/tree/main/datagen)

| 적용 시점 | Battle Lab에서 취할 내용 |
| --- | --- |
| 초기 설계 | 수집과 계산의 분리, 데이터 출처 추적, 게임 관측과 계산 결과의 회귀 비교. |
| 방향만 채택 | 자동·수동 갱신과 수동 정의 보호, Native·WASM 공통 엔진, 동적 전투에서 재현 가능한 실행. |
| 문제가 확인된 이후 | 다중 스키마 버전 호환성 관리, 스냅샷과 Fold 기반 증분 이벤트, 검증된 데이터 자동화. 갱신 승인 방식은 운영 요구에 따라 결정한다. |
| Battle Lab의 고유 목적 | 행동 순서·상태 전이·효과 상호작용을 모델링하고 전투 전략을 탐색한다. |

### Gear Solver 개발 이력

제공된 조사 요약을 공개 커밋과 대조해 주요 변경을 정리했다. 6월 관측 차이 조사는 제공된 요약에서 06-21 이후로 기록되어 있으며 연결한 커밋은 6월 하순의 변경을 보여 준다. 개발자의 의사결정 동기는 확인 범위 밖이다. [Roadmap](https://github.com/Sevih/gear-solver/blob/main/docs/roadmap.md) · [STATUS](https://github.com/Sevih/gear-solver/blob/main/docs/STATUS.md) · [TODO](https://github.com/Sevih/gear-solver/blob/main/docs/todo.md) · [Changelog](https://github.com/Sevih/gear-solver/blob/main/docs/changelog.md)

- 2026-06-12 수집·코어·웹을 초기 구성했고, 6월 하순에 계산 결과와 게임 관측값 차이를 조사했다. [초기 구성](https://github.com/Sevih/gear-solver/commit/fd1c186be1204f80b464047a48c52d9f44559c02) · [관측 차이 조사](https://github.com/Sevih/gear-solver/commit/580e4e682712325e87d7f7fa84f720944363777f)
- 2026-08-12 Outerpedia 생성 데이터 소비 방식으로 전환했고, 09-05 Steam 수집을 도입했다. [생성 데이터 전환](https://github.com/Sevih/gear-solver/commit/52e84a2a269f0253c9bc3ae2caf348f6294d3a86) · [Steam 수집](https://github.com/Sevih/gear-solver/commit/6ac6c84d58aaa72ac45d7485394ca38c01d406b6)
- 2026-10-15 스키마 호환성 검사를 추가했고, 10-16 이전 에뮬레이터 기반 수집을 제거했다. [스키마 검사](https://github.com/Sevih/gear-solver/commit/ba7d2c0706fecff0444726b117fc78b007ebe57c) · [이전 수집 경로 제거](https://github.com/Sevih/gear-solver/commit/0ef65f5c3b88262ddbc14ed60507eba8ccdf3b31)
- 2026-10-20 데이터 자동 갱신을 PR 방식으로 도입했고, 10-22부터 증분 장비 이벤트를 지원했다. 11-07 테스트 후 `main`에 직접 반영하는 방식으로 바꿨다. [갱신 CI](https://github.com/Sevih/gear-solver/commit/5c0393d8b14328d1d4692ae2c95c6ffb318e205f) · [장비 변경 이벤트](https://github.com/Sevih/gear-solver/commit/6432455e71d1395383313045162fc0c02c3261b8) · [반영 정책 변경](https://github.com/Sevih/gear-solver/commit/1c2d102096bc091d5eb453b195b773c98a07c926)
