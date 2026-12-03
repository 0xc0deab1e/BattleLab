# 단계별 시뮬레이션

`Scenario.prepare`는 초기 상태와 규칙이 결속된 불변 실행 값을 생성한다. 첫 턴 전 입장 반응을 한 번 정산하고 `Simulation.InitialEvents`에 보존한다. `Scenario.advance`는 엔진에서 한 턴을 진행한다. 선택할 수 있는 행동이 있을 때 `InputRequired`의 결정으로 제어를 넘긴다. 실제 행동 불가 또는 가용 스킬이 없는 턴은 엔진이 소비하고 `TurnAdvanced`로 새 상태와 사건을 돌려준다. 자동 소비 턴을 한꺼번에 넘기려면 `Scenario.advanceUntilInput`을 사용한다. 입력 대기 또는 종료 결과와 함께 자동 소비 턴의 사건을 순서대로 반환한다.

```fsharp
open BattleLab.Content
open BattleLab.Engine

let chooseTwice scenario (first: ActionChoice) (second: ActionChoice) =
    match Scenario.prepare scenario with
    | Error message -> failwith message
    | Ok simulation ->
        match Scenario.advance simulation with
        | Ok(InputRequired decision) ->
            let options = decision.Options
            let left = Scenario.submit first decision
            let right = Scenario.submit second decision
            Some(options, left, right)
        | _ -> None
```

## 입장 효과와 행동 계약

`SkillOption`은 입력 대상을 확정하기 전의 스킬·버스트 선택지다. `NoInput`은 빈 입력만 허용하고, `SelectTargets`는 선언된 개수와 대상 후보를 검사한다. 기존 `Unrestricted`도 살아 있는 고유 대상 ID를 요구한다. `ActionChoice`는 스킬, 버스트 단계와 실제 선택한 대상 목록이다. 단계 0은 일반 실행이다. 상태에 따른 입력 대상 정책은 결정 생성 시 평가한다. 스킬 ID와 단계별로 캡처한 후보를 표시와 제출 검증에 함께 사용한다. 입력 대상과 효과가 실행될 때 고르는 대상은 별개다.

`Scenario.submit`과 원본 결정에 직접 사용하는 `Battle.resume`은 같은 검증 규칙을 적용한다. 존재하지 않는 스킬, 사용할 수 없는 스킬, 잘못된 대상에는 각각 `UnknownSkill`, `UnavailableSkill`, `InvalidActionTargets`를 반환한다. 가용하지 않은 버스트에는 `UnavailableBurst`를 반환한다. 입력을 검증한 뒤 AP를 한 번 차감한다. 입력·실행 오류 뒤에도 원래 결정에서 재시도할 수 있다. 버스트와 일반 스킬은 쿨타임을 공유한다. 저수준 엔진의 기존 완성 행동 목록은 정확한 목록 일치를 유지하며, 호출 시 검증 함수를 전달하던 `resumeWithTargets`는 제거했다.

예약 스킬은 단계 0의 현재 입력 계약을 사용한다. 소유자·수행자의 실행 자격을 확인한 후 수행자가 스킬을 보유하는지 검사한다. 미보유 스킬은 `ActionStarted`와 `SkillUsed` 이전에 오류를 반환한다. 독립 효과는 스킬 보유 검사의 대상에서 제외된다. 명시적인 대상 재선정은 기본적으로 기존 계약을 유지하며, 대상이 없거나 계약에 어긋나면 `ActionCancelled`로 처리한다. 대상을 입력하지 않는 스킬은 선택자 없이 예약한다. 특수 대상 계약 교체는 DSL에서 별도로 지정하며 중복·없는 대상 ID는 계속 검증한다. 쿨타임 검사 생략 및 예약 경계는 기존 자격 정책을 따른다.

`Simulation.State`와 결정의 `Action.State`, `Action.Turn`, `Action.Events`로 상태와 선택 직전 사건을 조회한다. 남은 쿨타임과 추가 턴은 기존 상태를 읽고, 유효 스탯은 `EffectiveStats.value`로 계산한다. 한 턴을 마치면 `TurnAdvanced`가 그 턴 전체의 사건을 반환하므로, 결정 직전 사건도 표시했다면 접두부를 중복 표시하지 않도록 한다. 결과와 설정을 포함한 실행 값은 프로세스 안에서 사용한다. DTO와 직렬화는 별도 경계다.

`SimulationEnded`와 `TurnLimitReached`는 서로 다른 종료 결과다. 승패가 확정된 턴이 한도와 겹치면 승패를 우선한다. `Scenario.run`은 같은 인터페이스 위에서 `act` 계획을 소비하고 입장 사건과 턴별 사건을 합친다. 계획 누락·수행자 불일치·남은 계획은 일괄 실행의 입력 오류로 보고한다.

```powershell
dotnet run --project src/BattleLab.Console -- --scenario examples/scenarios/relay.battle examples/content/relay.battle
```

4대4 예제의 세 번째 행동은 `c reset` 또는 `c hold`로 분기할 수 있다. `reset`은 블리츠 재사용 대기시간을 초기화하고 속도 상태를 재부여한 뒤 연장한다. `hold`는 블리츠의 잔여 한 턴을 보존한다. 공통으로 진행한 기본 계획에서는 피해 분담·실드·HP 하한이 적용되고, `d`가 사망한 뒤 HP 30으로 부활한다. [외부 DSL](DSL_GUIDE.md)

## 브라우저와 Native 콘솔에서 실행

[Runtime 실행 계약](RUNTIME_PROTOCOL.md)의 `advance`는 `Scenario.advanceUntilInput`을 사용한다. `events`에는 자동으로 지나간 턴을, `decisionEvents`에는 현재 선택 직전의 사건을 담는다. `submit`의 완료 턴은 선택 직전 사건을 포함한다. 하나의 이벤트 이력을 만들 때 `decisionEvents`는 미리보기로만 보여주고 완료 턴이 오면 그 이력으로 교체한다.

브라우저에서는 같은 결정 ID로 다시 제출해 독립 분기를 만든다. Relay 예제의 `reset`과 `hold` 실행 및 핸들 수명은 [전투 시뮬레이터 UI](UI_GUIDE.md)를 참고한다.

## 깊이 제한 탐색

`Battle.enumerateChoices`는 행동 결정에 저장된 스킬·버스트·대상 계약을 지연 열거한다. 대상의 입력 순서가 효과 적용과 난수 소비 순서에 영향을 줄 수 있으므로, 대상 집합이 같아도 입력 순서가 다르면 별도 행동이다. `Unrestricted`는 빈 입력을 포함해 살아 있는 고유 대상 ID의 모든 순서 있는 목록을 열거한다. 자동으로 고르는 대상은 입력 행동에 추가하지 않는다.

`Search.run { MaxDepth = depth; MaxNodes = Some cap } simulation`은 `Scenario.prepare`로 준비한 실행 값에서 시작한다. `MaxNodes = None`이면 방문 노드 수 제한 없이 깊이와 전투 종료 조건까지 탐색한다. 각 분기는 같은 불변 결정에서 `Scenario.submit`으로 실행하며, 고정 Seed에서 실제로 발생한 효과만 따라간다. 추가 턴의 선택은 깊이 1을 소비하고, 자동 행동과 행동 불가로 건너뛴 턴은 깊이를 소비하지 않는다. 시나리오의 `act` 계획은 탐색을 제한하지 않는다.

각 종료 경로는 입력 순서, 최종 `BattleState`, 소비한 선택 수, 종료 사유를 보존한다. 깊이에 도달한 경로의 상태는 마지막 선택의 정산 직후다. 깊이 0은 입장 정산 상태다. 이미 확정된 전투 결과와 시나리오 턴 한도를 깊이 한도보다 먼저 보고한다. 선택 사이에 자동으로 소비된 턴은 시나리오 턴 한도에 반영된다.

방문 노드는 초기 상태와 실행한 선택의 결과를 각각 하나씩 센다. 노드 한도에 도달해 더 방문할 경로가 있으면 `NodeLimitReached`가 참이고, 이미 종료된 경로만 반환한다. 콘솔은 이 경우 종료 코드 3을 반환한다. 탐색 시간에는 `Search.run` 내부의 경로 생성과 결과 수집이 포함된다. 파일 읽기, 입장 준비 및 출력 시간은 제외된다.

```powershell
dotnet run --project src/BattleLab.Console -- --search 2 100 examples/scenarios/basic-battle.battle
```

두 번째 인자에 `unlimited`를 지정할 수도 있다. 고정 대상 수가 커지거나 `Unrestricted`를 사용하면 순서 있는 대상 목록이 빠르게 늘어난다.

## 경로 평가

`Predicate`와 `Metric`은 `EvaluationContext`에서 조건과 수치를 계산하는 함수다. `Objective`는 지표와 최대화·최소화 방향을 결합한다. `Constraint`는 평가 구간(`InWindow`), 범위(`Scope`), 조건(`Predicate`)을 지정한다. 조건 함수는 `Predicate.both`, `Predicate.either`, `Predicate.negate`로 조합한다. 제약 목록은 모두 충족해야 한다.

- `Final`은 구간에 속하는 최종 정산만 평가한다. `Ever`는 구간에서 처음 충족한 정산을 반환한다. `Always`는 구간 전체에서 참일 때 마지막 정산을 반환한다. 구간이 비어 있으면 조건은 충족되지 않는다.
- 정산 지점은 입장 완료, 직접 선택 정산 및 자동으로 소비한 턴의 정산이다. 이벤트는 시간순 누적이며 직접 선택 이력은 별도다. 일시적인 상태 변화는 이벤트로 확인한다. 종료 사유는 경로의 마지막 정산에서 조회할 수 있다.
- `Analysis.find`는 DFS에서 먼저 발견한 종료 경로와 최초 충족 깊이가 가장 작은 경로를 별도로 반환한다. 반환된 `At.Actions`와 `At.State`는 충족 시점까지의 행동과 상태다. 같은 깊이와 같은 지표값은 먼저 방문한 경로를 대표로 유지한다.
- `Analysis.measure`는 경로별 값 및 최솟값·최댓값을, `Analysis.optimize`는 제약을 통과한 단일 지표의 관측 최선값을 반환한다. 경로별 목록을 생략해 집계만 남길 수 있다. `Search.visitHistories`로 종료 경로를 순차 평가하며 기존 `Search.run`의 전체 경로 반환도 사용할 수 있다.
- 분석은 완료된 경로를 대상으로 한다. 노드 제한에 걸리면 아직 종료되지 않은 경로의 접두부는 집계에 포함하지 않는다. 이때 관측 후보와 확정 최적해를 구분하며, 일치 경로 0개는 미발견을 뜻한다. 결과는 준비된 초기 전투, 고정 Seed, 모델과 입력 한도에 한정된다. 보고 시간에는 평가 함수 실행이 포함된다.

### Native 분석 사례

```powershell
$pack = 'content/packs/outerplane'
$defs = @(Get-ChildItem "$pack/statuses/*.battle" | ForEach-Object FullName) +
  @(Get-ChildItem "$pack/units/*.battle" | ForEach-Object FullName) +
  @('content/packs/synthetic/units/reserve.battle')
$console = 'src/BattleLab.Console'
dotnet run --project $console -- --analyze gimmick ame 3 unlimited "$pack/scenarios/vlada-delta-ame-luna.battle" @defs
foreach ($roster in 'solo', 'ame', 'delta', 'both') {
  dotnet run --project $console -- --analyze synergy luna 4 unlimited "examples/analysis/luna-$roster.battle" @defs
}
dotnet run --project $console -- --analyze potential blue 3 unlimited "$pack/scenarios/vlada-delta-ame-luna.battle" @defs
```

`gimmick`은 표적의 첫 직접 스킬 사용 전 불사 해제와 이후 적의 공격 접촉을 시간순으로 검사한다. `synergy`는 루나의 공격·S3·버스트 사용을 집계하며, 예제 네 개는 루나와 상대의 초기 입력을 유지하고 지원 구성만 바꾼다. `potential`은 상대 팀 첫 직접 스킬 사용 전 지정 팀의 공격 수를 최대화한다. 두 공격 지표는 정량·비정량 공격 접촉을 행동 ID로 중복 제거하므로 광역 공격 한 번은 1로 센다. 자동 공격도 포함하며 광역 피격 대상 수나 공격에 수반되는 별도 고정 피해는 공격 횟수에 더하지 않는다.
