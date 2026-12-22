# Outerplane Battle Lab

Outerplane Battle Lab은 OUTERPLANE(아우터플레인)의 데이터를 수집하고 해석하여 전투를 시뮬레이션하고, 캐릭터·장비 구성과 전투 전략을 비교하기 위한 프로젝트다. 프로젝트 이름은 개발 과정에서 바뀔 수 있다.

- 실제 게임 플레이에 활용할 수 있는 도구를 만든다.
- 전투 규칙과 캐릭터 간 상호작용을 관측하고 이해한다.
- 함수형 계산 엔진, Effect DSL, 최적화 및 탐색 알고리즘, [데이터 모델링·저장·분석](docs/ROADMAP.md#데이터-모델링저장분석-연구)을 실험한다.

콘솔과 브라우저에서 DSL 전투를 실행하고 행동 순서, 전투 상태, 사건 이력과 분기를 비교할 수 있다. 계산에는 실제 게임에서 아직 검증되지 않은 [턴 진행 가설](docs/game/GAME_RULES.md)을 사용한다.

F# 엔진은 Native 콘솔과 .NET WebAssembly에서 실행된다. React·TypeScript 웹 UI는 Worker를 통해 같은 Runtime을 호출한다. ASP.NET Core HTTP Native 서버에서도 같은 [공통 실행 계약](docs/RUNTIME_PROTOCOL.md)을 사용할 수 있으며 로컬 SQLite 작업공간을 지원한다. 원격 운영·중앙 배포는 별도 범위다.

장기적으로는 계정과 게임 상황을 바탕으로 [PvP 상대·전술, PvE 공략, 계정 성장의 대안을 비교](docs/ROADMAP.md#장기-목표-통합-의사결정-지원)할 수 있는 도구를 지향한다. 현재 제공하는 분석과 향후 연구는 구분한다.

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

작업별 자료와 소스·테스트는 [문서 탐색 인덱스](docs/README.md)에서 찾는다. 저장소 작업 정책은 [AGENTS.md](AGENTS.md)에 있다.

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
