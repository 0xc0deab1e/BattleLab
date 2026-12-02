# Outerplane Battle Lab

Outerplane Battle Lab은 OUTERPLANE(아우터플레인)의 데이터를 수집하고 해석하여 전투를 시뮬레이션하고, 캐릭터·장비 구성과 전투 전략을 비교하기 위한 프로젝트다. 프로젝트 이름은 개발 과정에서 바뀔 수 있다.

- 실제 게임 플레이에 활용할 수 있는 도구를 만든다.
- 전투 규칙과 캐릭터 간 상호작용을 관측하고 이해한다.
- 함수형 계산 엔진, Effect DSL, 최적화 및 탐색 알고리즘을 실험한다.

콘솔과 브라우저에서 DSL 전투를 실행하고 행동 순서, 전투 상태, 사건 이력과 분기를 비교할 수 있다. 계산에는 실제 게임에서 아직 검증되지 않은 [턴 진행 가설](docs/game/GAME_RULES.md)을 사용한다.

F#으로 계산 엔진을 구성하고 C# 및 ASP.NET Core를 서버 경계에, React 및 TypeScript를 웹 UI에 사용한다. 현재 실행 환경은 Native 콘솔과 .NET WebAssembly 브라우저 시뮬레이터다. 서버는 향후 [공통 실행 계약](docs/RUNTIME_PROTOCOL.md)을 연결할 수 있다.

## 실행

.NET 11 SDK가 필요하다. 저장소 루트에서 실행한다.

```powershell
dotnet build src/BattleLab.Engine/BattleLab.Engine.fsproj
dotnet run --project src/BattleLab.Console
dotnet run --project src/BattleLab.Console -- --turns 4 --actor "a:Alpha:200:0" --actor "b:Beta:150:80"
dotnet test tests/BattleLab.Engine.Tests/BattleLab.Engine.Tests.fsproj
```

기본 예제는 A·B·C의 행동 8회를 계산한다. `--actor ID:NAME:SPEED:GAUGE`를 반복하면 입력한 객체와 순서를 사용한다. 숫자에 소수점이 필요하면 점(`.`)을 사용한다. 숫자는 .NET `decimal`로 정확히 표현할 수 있어야 하며 필드 구분자는 콜론(`:`)이다. `--turns 0`은 유효한 입력을 검증하고 빈 행동 순서를 출력한다. `--help`로 인수를 확인할 수 있다.

## 외부 DSL 시나리오

```powershell
dotnet run --project src/BattleLab.Console -- --scenario examples/scenarios/basic-battle.battle
dotnet run --project src/BattleLab.Console -- --scenario examples/scenarios/guard.battle examples/content/guard.battle
dotnet test tests/BattleLab.Content.Tests/BattleLab.Content.Tests.fsproj
dotnet test tests/BattleLab.Dsl.Tests/BattleLab.Dsl.Tests.fsproj
```

시나리오 작성과 오류 메시지는 [DSL 가이드](docs/DSL_GUIDE.md)를 참고한다. 복합 4대4 예제는 `--scenario examples/scenarios/relay.battle examples/content/relay.battle`로 실행할 수 있다. 수동 선택과 분기는 [시뮬레이션 가이드](docs/SIMULATION_GUIDE.md)에 설명되어 있다.

## 브라우저 실행

[WASM 빌드](docs/WASM_GUIDE.md) 후 [전투 시뮬레이터 UI](docs/UI_GUIDE.md)에서 DSL과 실행 결과를 조회할 수 있다. [콘텐츠 라이브러리](docs/CONTENT_LIBRARY_GUIDE.md)에서 등록 정의를 선택하고 [시나리오 빌더](docs/SCENARIO_BUILDER_GUIDE.md)에서 참가자와 설정을 구성해 전투에 연결하거나, 속도와 초기 게이지만으로 두 구성을 비교할 수 있다.

## 검증과 성능 측정

```powershell
dotnet test tests/BattleLab.PropertyTests/BattleLab.PropertyTests.fsproj
dotnet run -c Release --project benchmarks/BattleLab.Benchmarks -- --list flat
```

[전체 테스트와 실패 재현](docs/PROPERTY_TESTING.md) · [벤치마크 명령과 초기 결과](docs/BENCHMARKS.md)

## 문서

| 문서 | 담당 내용 |
| --- | --- |
| [프로젝트 명세](docs/project_spec.md) | 목표, 기능 범위, 기술 결정, 참고 자료, 미결정 사항 |
| [아키텍처](docs/ARCHITECTURE.md) | 데이터 흐름, 계산 엔진, 실행 및 저장 경계 |
| [엔진 가이드](docs/ENGINE_GUIDE.md) | F# 코드 읽기, 전투 실행 추적과 수정 연습 |
| [턴 진행 가설](docs/game/GAME_RULES.md) | 현재 엔진의 계산 규칙과 확인이 필요한 사항 |
| [피해 공식](docs/game/DAMAGE_FORMULA.md) | 공식 공지와 엔진 가설, 스탯 기반 계산과 Trace |
| [효과 적중·저항·면역](docs/game/STATUS_APPLICATION.md) | 효과 적용 순서, 면역과 적용 제한, 저항 공식 가설 |
| [Roadmap](docs/ROADMAP.md) | 첫 실사용 기능, 기능 확장, 기술 실험 후보 |
| [AGENTS.md](AGENTS.md) | 저장소에서 AI가 변경을 수행하고 검증하는 방식 |

## 전투 실행 예제

```powershell
dotnet run --project src/BattleLab.Console -- --battle-demo
# 만다라 S1 호출, S2 갱신 및 지속시간 분기
dotnet run --project src/BattleLab.Console -- --status-demo
# 실드·불사와 광역 피해 분담 순서
dotnet run --project src/BattleLab.Console -- --damage-demo
# 같은 Seed 재현, 선택 분기 및 확률 반격
dotnet run --project src/BattleLab.Console -- --random-demo
# 스탯 기반 피해 공식과 중간 계산값
dotnet run --project src/BattleLab.Console -- --formula-demo
# 효과 저항, 면역과 무시 정책 비교
dotnet run --project src/BattleLab.Console -- --application-demo
# 부여 시점 Modifier와 재부여 비교
dotnet run --project src/BattleLab.Console -- --modifier-demo
```

내부 Effect DSL로 구성한 테스트용 광역 효과가 적 네 명에게 치명타를 적중시킨다. 선언적 Trigger로 정의한 드레이칸의 패시브는 자신의 턴당 한 번만 발동하며 게이지를 7% 올린다. 턴이 끝나면 아군 루나의 게이지는 100%, 적 루나는 114%가 된다. 다음 행동자는 적 루나이며 시뮬레이션 시각은 그대로다. 전투 실행 흐름과 가정은 [아키텍처](docs/ARCHITECTURE.md)와 [턴 진행 가설](docs/game/GAME_RULES.md)에 기록한다.
