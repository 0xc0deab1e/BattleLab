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

### 선언적 사건 조건

[Analysis AST](../src/BattleLab.Content/AnalysisAst.fs)는 스킬 사용, 상태 적용·제거, 미산정 공격 접촉을 `EventPattern`으로 선택한다. 참가자·스킬·상태는 기존 모델의 ID로 지정한다. `SkillUsed`의 스킬 ID와 행동 종류에 `None`을 주면 해당 필드의 모든 값을 허용한다. `Some Selected`는 직접 선택으로 실제 스킬을 사용한 사건에 해당한다. 자동 사용도 종류 필터에 따라 셀 수 있으며, 턴 시작·행동 건너뜀·피해 정산은 스킬 사용 횟수에 포함되지 않는다.

`MetricExpr.Count`는 평가 지점까지의 `EvaluationContext.Events`에서 일치 사건을 하나씩 센다. `ThroughCheckpoint`는 현재 사건 접두부 전체를 사용하고, `BeforeFirst`는 첫 일치 경계 사건 직전까지만 사용한다. 경계 사건이 아직 없으면 현재 접두부 전체를 센다. 경계가 반드시 일어나야 한다면 `Occurs`를 함께 지정한다. 이미 진행한 결정에서 탐색을 재개하면 시작점 이후 관측한 사건만 사용한다. 호출자가 전달한 `PriorHistory`의 사건은 별도로 유지된다. 최초 기준과 횟수는 사건 목록의 순서를 따르므로 같은 전투 시각에도 순서가 정해진다.

Count와 Damage에서 `BeforeOrBattleEnd`와 `BetweenOrBattleEnd`는 지정 종료 사건 직전 또는 정상 전투 종료의 마지막 정산까지를 사용한다. 종료 사건을 관측하기 전에 한도에 도달하면 미확정이다. `BetweenOrBattleEnd`는 시작 사건을 관측해야 한다. [분석 Runtime 요청 예시](ANALYSIS_RUNTIME_AST.md#전투-종료-fallback)

예를 들어 `b`의 첫 직접 스킬 사용 전까지 `a`가 `mark`를 정확히 두 번 사용했는지 확인한다. `a`의 횟수에는 모델에 기록된 자동 스킬 사용도 포함한다.

```fsharp
let firstB = EventPattern.SkillUsed("b", None, Some ActionKind.Selected)
let mark = EventPattern.SkillUsed("a", Some "mark", None)
let marksBeforeB = MetricExpr.Count(mark, EventRange.BeforeFirst firstB)
let goal =
    ConditionExpr.And
        [ ConditionExpr.Occurs firstB
          ConditionExpr.Compare(marksBeforeB, CountComparison.Exactly 2) ]
    |> AnalysisAst.toConstraint EvaluationScope.Final (fun _ -> true)
let window =
    { ThroughTime = None; StopAt = [WindowBoundary.Event(AnalysisAst.matchesEvent firstB)] }
let report = Analysis.findWindow window true goal limits simulation
```

`Compare`는 `Exactly`, `AtLeast`, `AtMost`로 정수 횟수를 비교한다. `And`와 `Or`는 순서대로 평가하고 결과가 결정되면 멈춘다. 빈 `And`는 참, 빈 `Or`는 거짓이다. `Not`은 해당 평가 지점에서의 조건을 반전한다. `toConstraint`는 기존 `Final`·`Ever`·`Always`와 `InWindow`를 그대로 사용한다. `InWindow`는 평가 지점을 고르며 그 지점의 누적 이력은 그대로 평가한다. `toPredicate`, `toMetric`, `toObjective`로 기존 함수형 값과 조합할 수 있다. 같은 `Constraint`는 `Sweep`·`SeedAnalysis`·`ExactAnalysis`의 목표와 제약에 전달할 수 있다.

`EventOccurrence.Number`는 1부터 센다. `Precedes`는 두 사건이 접두부에 있고 첫 사건이 앞서는지 검사한다. `Before`, `After`, `Between`은 지정한 경계 사건을 제외하고 센다. 이 구간에서 경계가 아직 관측되지 않으면 지표를 산출할 수 없다. 탐색 종료 조건은 `SearchWindow`에서 정한다.

`MetricExpr.State`는 체크포인트의 HP·AP·CP·행동 게이지·쿨타임·상태 인스턴스 수 또는 유효 스탯을 읽는다. `CompareValues`는 정확 유리수로 비교하고 기존 최대화·최소화는 `toObjective`의 decimal 지표를 사용한다. `checkpointAfter`는 N번째 사건을 포함한 첫 체크포인트를 찾는다. 사건으로 중단한 접두부의 끝에는 마지막 정산 상태가 남으므로 그 지점의 상태 지표는 미확정이다. 미산정 접촉이 있는 접두부의 HP 지표도 미확정으로 처리한다. `UnquantifiedContact`는 접촉 기록을 세는 패턴이다.

`AnalysisAst.findUsing`과 `assessHistory`는 기존 탐색 경로에서 `Yes`, `No`, `Unknown`을 평가한다. AND에서는 확정 거짓, OR에서는 확정 참이 결론을 정할 수 있다. NOT은 미확정을 유지한다. `ConditionReport.Exists`에서 증인이 있으면 `Yes`이고, 증인이 없으면 미완료 탐색과 `IndeterminatePaths`를 확인한다. `assessHistory`를 Sweep·Seed·Exact의 `runAssessing`에 넘기면 미확정 경로의 수나 확률 질량을 조건 실패 집계와 구분한다. 부분 수치 지표는 `metricAvailable`을 Constraints에 추가한다.

`ConditionExpr.Victory`는 정산 시점에 지정 팀만 생존했는지 평가한다. 미산정 접촉의 대상은 생존이 불확실하다. 접촉이 없었던 상대가 여전히 살아 있고 이후 정산에 불확실성이 없다면 지정 팀의 승리는 실패다. 미산정 접촉 후 피격자가 스킬을 사용하거나 사망·부활이 정산된 경우, 기록된 전개가 달라질 수 있어 승리 판정은 미확정으로 남긴다. 이 판정은 피해량을 추정하지 않는다.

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

### 시간·소비 턴·이벤트 구간

`SearchWindow.ThroughTime`은 엔진이 계산한 다음 획득 시각에 적용하는 포함 상한이다. 그 시각을 넘는 턴은 획득·시작 효과를 실행하기 전에 중단한다. 같은 시각에 일어나는 추가 턴과 자동 발동은 포함하며, 그보다 먼저 다른 종료 조건을 충족하면 그 조건에서 멈춘다. 시간 경계에서 마지막 정산 상태를 반환하며 상한까지의 가상 게이지 상태를 생성하지 않는다.

`StopAt`에 전체·캐릭터·팀 소비 턴, 상태, 이벤트, 전투 종료를 하나 이상 지정하거나 시간 상한과 함께 사용할 수 있다. 여러 경계 중 먼저 충족된 경계가 구간을 닫는다. 소비 턴은 엔진 카운터를 그대로 사용하므로 행동 불능으로 소비한 턴과 추가 턴은 포함하고 자동 추가 공격은 별도로 세지 않는다. 상태 조건은 입장과 턴 정산마다 평가한다.

이벤트 경계는 일치 이벤트까지의 접두부를 반환한다. 고정 Seed 탐색과 정확 확률 탐색은 턴 진행 중 일치 이벤트에서 실행 구간을 중단한다. 선택 전 시작 효과에서 일치하면 해당 선택은 기록하지 않는다. 진행 중인 턴에서 잘렸다면 `State`는 직전 정산 상태이며, 평가 컨텍스트의 `Time`과 `TurnsConsumed`는 경계의 시각과 접두부의 소비 사건까지 반영한다. 잘린 턴의 스탯 변화를 평가할 때는 이벤트를 사용한다. 이미 준비된 Simulation의 입장 사건은 보존된 접두부에서 판정하며 입장 직전 상태를 기준으로 삼는다.

### 피해 모델의 적용 범위

`SearchPath.DamageCoverage`와 `EvaluationContext.DamageCoverage`는 탐색 시작 이후 집계 범위의 피해 정산 요청 수, 비정량 접촉 수와 모델에서 발생한 HP 손실을 제공한다. `TotalHpLost`는 비정량 접촉이 있으면 `None`이며, 정량 요청의 실제 HP 손실이 0이면 `Some 0L`이다. 목표가 피해 손실 전체를 요구하면 이 옵션을 확인하고, 독립적인 AP·행동 순서 지표는 기존처럼 사용한다. 현재 모델의 승패와 최적성은 해당 모델의 상태 전이에 대한 결과다.

`PathsWithUnquantifiedDamage`는 완료 경로 중 비정량 접촉이 관측된 경로 수다. 단일 정책의 Exact 요약과 최적화된 정책의 `UnquantifiedDamageMass`는 평가가 끝난 분기 중 접촉이 기록된 확률 질량이다. 경로 수나 확률 질량은 미산정 피해량의 추정치나 실제 전투의 결과 확률을 제공하지 않는다. 중단·제외 질량은 기존 분석 계약을 따른다.

`Analysis.findWindow`, `measureWindow`, `optimizeWindow`는 지정한 구간을 정상 완료한 경로를 평가한다. 구간 전에 선택 깊이·시나리오 턴 한도에 닿거나, 종료 조건에 전투 종료를 지정하지 않은 상태에서 전투가 끝난 경로는 `IncompletePaths`로 집계한다. 노드 제한은 `NodeLimitReached`로 별도 보고한다. 기존 깊이 기준 분석은 이전 완료 규칙을 사용한다.

### 초기 입력 탐색

`Sweep.run`은 `InputVariable`의 이산 후보 또는 포함 상한을 가진 양의 간격 범위에서 모든 후보 조합을 생성한다. 입력은 스탯, 최대·초기 HP, 초기 게이지·AP, 성장, 스킬 레벨, 장비 효과(0 또는 1)다. 비율형 스탯은 15%를 `0.15`처럼 전달한다. 최대 HP만 변경할 때 기존 입력이 풀 HP였다면 변경한 최대 HP로 시작한다. 초기 HP를 지정하면 그 값을 사용한다. 각 조합은 원본 유닛 정의와 변경한 설정에서 다시 구성하고 같은 Seed로 입장 효과부터 실행한다.

`Exists`는 관측한 증인이 있으면 참이다. `All`은 관측한 반례가 있으면 거짓이며, 평가 대상이 하나 이상이고 전체 경로를 완료해야 참이다. 불완전 탐색의 미확인 결과는 `Unknown`이다. 제약은 대상 경로를 걸러내고 목표는 해당 경로들의 참·거짓을 판정한다. 최적화는 제약을 통과한 경로에서 계산하므로, 목표 충족이 최적화의 전제라면 목표를 제약에도 지정한다. 빈 대상 집합은 두 판정 모두 거짓이다. 증인·반례 여부는 고정 Seed에서 탐색한 행동 공간에 한정되며 경로 비율은 확률을 뜻하지 않는다.

`InputsComplete`는 후보 조합을 모두 방문했는지 표시한다. `PathsComplete`는 방문한 조합의 경로 검증을 표시하며, 구성 오류는 조합별로 보존한다. 확정 최적값에는 두 종류의 완료가 필요하다. `Sweep.matching`으로 유효한 조합 관계를, `Sweep.extrema`로 관측 최솟값·최댓값을 확인한다. 단일 수치 범위는 `Sweep.intervals`로 인접한 검증 후보끼리 묶는다. 구간 사이와 샘플 간의 미탐색 입력은 판정을 보장하지 않는다.

### 목표에서 입력 스탯 역탐색

`InverseSearch.paths`, `seeds`, `exact`는 각각 Sweep, Seed Sweep, Exact Sweep의 후보 결과를 분류한다. `AnalysisAst.assessHistory`로 동일 목표를 연결한다. 경로 모드는 선택 범위에서 목표를 만족하는 경로의 존재 또는 모든 경로의 성공을 사용한다. Seed 모드는 요청한 Seed 집합의 성공 비율을 평가한다. 미실행, 오류 및 미확정 Seed는 하한에서 제외하고 상한에 포함한다. Exact는 단일 행동 정책의 성공 질량 상·하한을 같은 임계값과 비교한다.

`MinimumObserved`는 변수 선언 순서의 사전식 최솟값이다. 예를 들어 속도를 가장 먼저 선언하면 주어진 조합에서 속도가 우선이다. `IsProvenMinimumOnGrid`는 그 후보보다 작은 모든 조합의 실패가 확인됐을 때만 참이다. 이 증명은 선언된 격자와 선택한 경로·Seed 표본·정확 확률 모델에 한정한다. 결과는 확인한 후보, 미탐색 후보와 개수, 다른 변수를 고정했을 때 인접한 확정 성공·실패 쌍을 제공한다. 상태를 알 수 없는 후보를 뛰어넘어 경계를 연결하지 않는다.

- 노티아·아메 만다라는 노티아 초기 게이지를 변수로 두고 첫 적 선택 전 `swift-support` 횟수와 사건 순서를 평가한다. D16의 70/80 게이지 격자에서는 80이 최소 성공 후보다.
- 데미우르고스 루나 궁극기 재사용은 [D16 기보](OUTERPLANE_D16_LINEUP_ANALYSIS.md)의 두 번째 극야 궁극기를 목표로 두고 속도, 초기 AP, 초기 게이지를 변수로 사용할 수 있다. 같은 속도에서 AP·게이지에 따라 판정이 달라질 수 있으므로 후보별 결과와 축별 경계를 사용한다.
- 최소 성공률을 만족하는 속도는 속도를 첫 변수로 놓고 Seed의 지정 표본 성공 비율 또는 Exact의 성공 확률을 비교한다. 중간 후보를 생략하거나 연속 구간으로 보간하지 않는다.

```powershell
dotnet run --project $console -- --sweep order unlimited 3 unlimited examples/analysis/ame-order-sweep.battle @defs
dotnet run --project $console -- --sweep intervals unlimited 1 unlimited examples/analysis/disjoint-ap.battle
foreach ($window in 'time:0.75', 'turns:4', 'team:red:1') {
  foreach ($roster in 'solo', 'ame', 'delta', 'both') {
    dotnet run --project $console -- --analyze-window luna $window 11 10000 "examples/analysis/luna-window-$roster.battle" @defs
  }
}
```

콘솔 구간 인자는 쉼표로 조합할 수 있다. 예를 들어 `time:0.75,team:red:1,battle`은 세 기준 중 먼저 도달한 경계에서 멈춘다. 추가로 `unit:luna:2`는 루나의 소비 턴, `selected:foe`는 상대의 직접 스킬 사용 이벤트를 지정한다. 상태 및 임의 이벤트 조건은 F# 계약으로 지정한다. 각 결과는 초기 입력, Seed, 후보 집합, 계산량 한도 및 현재 전투 모델에 한정된다.

### 행동 선택 정책과 중간 상태에서 시작

브라우저 **전투 시뮬레이터 → 행동 추천**은 현재 진행 중인 결정에서만 사용할 수 있다. 전투를 준비한 뒤 **다음 단계**로 행동 선택이 나오면, 평가할 행동 수(2·4·8)와 **현재 행동 추천 계산**을 선택한다. 현 행동자의 팀이 지정 범위 안에 이기는 것을 목표로 하며, 상대와 기준 정책은 첫 합법 행동을 고른다. 이는 게임 AI나 화면의 기존 자동 선택 정책과 동일하다는 뜻이 아니다.

추천 첫 행동은 실제 선택을 바꾸거나 제출하지 않는다. 추천 정책의 독립 검증, 기준 정책 평가, 탐색 상·하한과 미탐색을 각각 표시한다. 최적성은 지정한 모델·상대·목표·행동 범위에 한정한다. 과거 기보 위치나 새 결정에는 이전 추천을 표시하지 않는다. 이미 선택한 실행 위치의 동일 세션을 사용한다. [Runtime 응답 의미](RUNTIME_PROTOCOL.md#행동-정책-탐색)


`SearchSettings.Policies`에는 전투 전체, 팀, 캐릭터의 정책을 등록한다. 적용 순서는 **전체 → 팀 → 캐릭터**이며, 같은 범위 안에서는 등록 순서를 따른다. 정책은 앞 단계가 남긴 후보를 계속 좁힌다. `Exhaustive`는 현재 후보를 모두 통과시키고, `Fixed`는 스킬·버스트·순서 있는 대상 목록이 정확히 일치하는 후보만 선택한다. `Filtered`는 필요한 필드만 검사할 수 있고, `Dynamic`은 현재 선택 컨텍스트를 보고 적용할 정책을 반환한다. 어떤 정책도 엔진이 제공한 후보를 추가하거나 이전 정책이 제거한 후보를 복구할 수 없다.

`PolicyContext.State`는 턴 획득·시작 효과가 실행된 현재 선택 상태다. `Turn.Source`로 일반 턴과 추가 턴을 구분한다. `LegalChoices`는 엔진의 전체 유효 후보이고 `Choices`는 앞 정책을 거친 후보다. `Options`에는 사용 가능 여부와 대상 후보가 포함된다. 시간과 소비 턴은 상태에서 읽으며, 직접 선택 이력과 자동 이벤트 이력은 `Prior` 및 `SinceStart`에서 각각 조회한다.

`ActionPolicy.sequence`는 지정 범위의 직접 선택만 세어 다음 항목을 결정한다. 다른 범위의 행동과 자동 발동은 그 시퀀스의 순번을 소비하지 않는다. 지정 행동이 현재 후보에서 없으면 `Reject`로 종료하거나 `Fallback` 정책을 적용한다. 대체 행동을 실제로 선택하면 해당 순번을 소비한다. 대체 정책도 앞 정책의 제한을 받는다. 시퀀스가 끝나면 지정한 이후 정책을 사용한다. 후보가 비면 `PolicyRejected`로 기록하며 전투 턴은 소비하지 않는다. 이 경로는 지표 평가에서 제외되며, 노드·깊이 한도에 걸린 경로와 별도로 집계된다. 정책 공간에 완료 경로가 없으면 후보나 확정 최적해가 없다.

`Search.runWith`와 `Search.visitWith`는 `SearchStart.Simulation` 또는 `SearchStart.Decision`을 받는다. 전투 준비나 이전 행동을 재실행하지 않는다. 이미 대기 중인 결정에서 시작하면 그 결정이 보유한 턴 획득·시작 사건을 이전 이력에 추가하고, 이후 사건에는 한 번 더 포함하지 않는다. 호출자가 지정한 `PriorHistory`에는 결정이 보유한 사건보다 앞선 이력을 넣는다. 준비된 첫 `Simulation`에서 시작할 때 입장 이벤트는 탐색 이력에 포함된다. 선택 깊이는 탐색 시작점부터 0으로 세며, 시간과 전체·캐릭터·팀 소비 턴 경계는 전투 시작부터 이어지는 기존 절대값을 사용한다. 목표·지표·최적화는 `Analysis.findUsing`, `measureUsing`, `optimizeUsing`, 입력 탐색은 `Sweep.runWith`로 같은 정책을 적용한다.

다음 비교에서 공통 목표는 아메가 S2 버스트 2를 사용한 뒤, 아메 외 첫 직접 행동자가 아군인 것이다. `combo`는 아메의 첫 두 직접 선택을 S3와 S2 버스트 2로, `s2-first`는 첫 직접 선택만 S2 버스트 2로 고정한다.

```powershell
foreach ($strategy in 'combo', 's2-first', 'exhaustive') {
  dotnet run --project $console -- --policy-sweep $strategy unlimited 3 unlimited examples/analysis/ame-order-sweep.battle @defs
}
```

### 다중 Seed와 전략 안정성

`SeedAnalysis.run`은 각 Seed로 시나리오를 새로 준비해 기존 탐색·조건·지표 계약을 실행한다. Seed 집합은 순서 있는 고유값 목록, 시작값과 개수, 또는 기준 Seed와 개수로 지정한다. 마지막 방식은 전투와 분리된 기존 난수 스트림에서 다음 값을 뽑는다. 결과에 해석된 전체 목록과 미실행 Seed를 보존하며, 전투 내부의 난수 소비는 바꾸지 않는다.

- `SeedMode.Paths`는 Seed마다 정책이 허용하는 행동 경로를 탐색한다. `Exists`는 조건을 만족한 대상 경로가 있었는지, `All`은 하나 이상의 대상 경로가 있고 모든 대상 경로가 만족했는지를 Seed당 한 번 평가한다. 조건의 제약을 통과한 경로가 평가 대상이다. 목표 달성, 미달성, 정책 거부 경로가 함께 관측되면 각 건수와 대표 재현 경로를 남긴다.
- `SeedMode.Single`은 정책 적용 후 남은 후보에서 선택 함수가 지정한 한 행동만 실행한다. 선택이 없거나 반환한 행동이 후보에 없으면 정책 불충족이다. 미완료와 입력·엔진 오류는 별도로 표시한다. 단일 실행의 제약 탈락은 실행됐으나 목표를 달성하지 못한 표본이며 지표 집계에서는 제외한다.
- 실행 가능 비율은 판정 가능한 Seed 중 하나 이상의 경로를 정상 완료한 비율이다. 조건부 성공은 실행 가능하고 목표 결과가 판정된 표본을 분모로 삼는다. 전체 성공은 실행 불가가 판정된 표본도 실패로 포함한다. 미판정·오류·미실행은 해당 비율 분모에서 제외하고 수를 보고한다. 불완전하게 탐색했더라도 실제 성공 경로 또는 반례가 있으면 해당 존재·전체 조건은 판정할 수 있다.
- 지표 집계는 경로 탐색을 완료하고 제약을 만족한 경로가 있는 Seed만 사용한다. 다중 경로는 Seed별 최솟값과 최댓값을 별도로 집계하며, 단일 실행은 두 값이 같다. 표본 분산은 `n−1` 분모를 쓰며 표본이 2개 미만인 경우 제공하지 않는다. 분위수는 정렬한 값의 0부터 시작하는 위치 `p × (n−1)`를 양옆 값 사이에서 선형 보간한다. 측정할 수 없는 Seed 수는 미실행·미완료·오류 및 제약을 만족한 경로 없음으로 구분한다.
- 단일 실행의 전체 성공 비율은 판정된 표본 수와 함께 Wilson 95% 구간을 제공한다. 구간의 모집단 해석은 Seed가 대표성 있는 독립 베르누이 표본이라는 가정을 필요로 한다. 수동·연속·결정론적 Seed 집합에서 구간은 참고 수치이며, 성공 경로가 존재하는 Seed의 비율은 특정 행동 전략의 성공 확률로 해석할 수 없다.

`SeedAnalysis.compare`는 같은 입력과 Seed 집합으로 평가한 두 결과를 Seed별로 짝지어 성공·실패·실행 불가·미판정을 분류한다. 평가가 완료된 양쪽의 지표 최솟값과 최댓값은 각각 왼쪽에서 오른쪽을 뺀 차이를 제공한다. 같은 Seed라도 행동이 다르면 난수 소비 순서와 적용 대상이 달라질 수 있다.

`SeedAnalysis.sweep`은 각 입력 조합에 같은 Seed 집합을 적용한다. 조합·Seed·경로 제한은 별도이며, 표본 기준 통과 판정은 해당 입력의 실험을 완료한 뒤 수행한다. 단일 범위의 유효 구간은 통과한 인접 후보만 묶는다. 집계 점수를 최대화하거나 최소화할 수 있으며, 완료된 후보 격자에서의 최선과 부분 실행의 관측 최선을 구분한다. 유한 후보와 Seed 표본에서의 순위를 전체 입력 또는 난수 공간의 최적해로 일반화할 수 없다.

```powershell
dotnet run --project $console -- --seed-study paths generated:42:16 unlimited 3 unlimited examples/analysis/ame-order-sweep.battle @defs
dotnet run --project $console -- --seed-study single generated:42:16 unlimited 3 unlimited examples/analysis/ame-order-sweep.battle @defs
dotnet run --project $console -- --seed-sweep generated:42:16 unlimited unlimited 1 3 unlimited examples/analysis/ame-order-sweep.battle @defs
dotnet run --project $console -- --seed-study coin generated:42:256 unlimited 1 unlimited examples/analysis/seed-coin.battle
```

콘솔 입력은 `list:0,2,5`, `consecutive:0:32`, `generated:42:32` 형식이다. `--seed-sweep`의 임계값 `1`은 판정 대상 표본의 100% 달성을 뜻한다. 단일 전략 예제는 지정된 아메 시퀀스 이후 남은 유효 후보 중 첫 번째 행동을 선택한다.

같은 구성의 Seed 배치는 정책 평가 전 불변 시나리오 조립 결과를 공유한다. 첫 입장이 난수를 소비하지 않은 경우 정산 상태와 입장 사건도 공유하고 각 Seed의 난수 상태부터 독립적으로 진행한다. 난수가 필요한 입장과 입장 오류는 Seed별로 실행한다. 스탯·장비·편성 후보마다 새 조립 범위를 사용한다. [제품 검증과 측정](PRODUCT_SEED_PREPARATION.md)

### 정확한 확률 결과 분기

`ExactAnalysis.run`은 Seed 표본 대신 모델의 확률 판정을 의미 있는 결과별로 전개한다. 발동·저항·치명타는 참과 거짓으로, 무작위 대상은 현재 후보 중 선택된 ID로 나눈다. 기존 무작위 복수 대상 정책의 순서와 비복원 추출을 유지한다. 전원을 선택해 기존 실행이 난수를 사용하지 않는 경우와 0%·100% 판정에는 분기가 없다. `ExactStep.Random`은 선택 결과와 조건부 확률을, 종료 경로는 그 확률을 모두 곱한 유리수 가중치를 기록한다.

입장·턴 진행·선택 행동 제출은 각자의 불변 시작점에서 실행된다. 아직 정하지 않은 판정에 도달하면 그 구간만 결과별로 재실행한다. 답안을 소비할 때 순서, 호출 위치, 확률 또는 순서 있는 대상 후보를 검증하며, 남은 답안이 있는 채 종료되면 오류 질량으로 기록한다. Seed 실행은 기존 `RandomDecision`을 기록한다. 정확 실행의 `ProbabilityDecision`에는 원시 난수와 소비 횟수가 없으며 최종 상태의 RNG는 소비되지 않는다.

`ExactMode.Single`은 기존 범위별 정책을 적용한 후보에서 하나를 선택한다. 선택 함수는 이미 정산된 결과와 현재 결정까지 발생한 사건을 읽을 수 있다. `ExactMode.AllChoices`는 전략 선택을 `ExactStep.Action`으로 별도 표시하며 확률 가중치를 배분하지 않는다. 이 경우 경로와 확률 결과를 반환하고 전체 성공 확률은 산출하지 않는다.

- 단일 정책의 성공·실패·제약 불충족·정책 불충족·미탐색·오류 질량은 합계가 1이다. 관측 성공 질량을 하한으로, 성공에 미탐색과 오류 질량을 더한 값을 상한으로 사용한다.
- 지표 분포의 각 값은 그 결과를 낸 경로의 전체 확률 질량을 합한 것이다. 전체 질량에서 지표가 정의된 경우에만 무조건부 기대값·분산을 반환한다. 제약이나 정책 때문에 일부 경로의 지표가 정의되지 않으면 평가된 질량의 조건부 평균·분산·성공률을 사용한다. 미탐색 또는 오류가 남은 경우 조건부 수치는 관측값으로만 표시한다.
- `ExactLimits`는 실행 작업 시도 수와 확률 분기 횟수를 각각 제한한다. 선택 깊이와 노드 제한은 별도로 적용된다. 명시 구간을 완료하기 전에 깊이·시나리오 턴 한도에 닿으면 미탐색 질량으로 남긴다. 시간 경계와 이벤트 경계는 기존 분석 규칙을 따르며, 이벤트가 기록되면 그 이벤트에서 구간을 닫는다.
- `ExactAnalysis.sweep`은 동일한 확률 요청을 각 초기 입력 조합에 적용한다. 결과는 지정한 입력·정책·분석 구간과 현재 모델에 한정된다.

```powershell
dotnet run --project src/BattleLab.Console -- --exact single a 1 unlimited unlimited examples/analysis/seed-coin.battle
dotnet run --project src/BattleLab.Console -- --exact single b 1 unlimited unlimited examples/analysis/exact-resistance.battle
dotnet run --project src/BattleLab.Console -- --exact single a 1 5 unlimited examples/analysis/seed-coin.battle
```

콘솔 예제의 지표는 지정 캐릭터의 최종 AP이고 성공 조건은 AP가 0보다 큰 것이다. 저항 예제에서 AP가 0이 되는 확률 3/5는 효과 적용에 해당하며, AP가 남는 확률 2/5에는 발동 실패와 저항이 포함된다. 마지막 명령은 제한으로 종료 코드 3을 반환하며, 성공 질량 1/2와 미탐색 질량 1/2를 보고한다.

### 실패 진단과 반례

`AnalysisDiagnostics`는 이름을 지정한 조건과 관련 사건 선택기를 기존 `SearchHistory`나 `ExactLeaf`에 연결한다. `search`는 원인별 첫 반례와 기존 탐색 통계를 반환한다. `fromExactLeaf`는 확률 질량과 실제 선택·난수 응답의 순서를 보존한다. Seed 반례의 `Input`에 출력된 `Actions`를 대입해 같은 Seed로 실행할 수 있다. Exact 반례는 같은 입력과 정책에서 `RetainLeaves`를 사용해 출력된 요청·응답을 가진 분기와 대조한다.

조건 실패, 정책 또는 유효 행동 부재, 탐색 중단, 비정량 피해를 구분한다. 반례 개수는 표본 성공률이나 실패 확률의 분모로 쓰지 않는다. 탐색 한도에서 도달하지 못한 분기는 경로가 없을 수 있다. Runtime에서도 입력 문서와 재현 정보를 조회할 수 있다. [Runtime 요청 계약](RUNTIME_PROTOCOL.md#시뮬레이션-실행-계약)

### 기보 행동 계획 분석

전투 시뮬레이터에서 **선택 경로 DSL**을 저장하면 콘텐츠와 `act` 선언이 들어 있는 분석 입력을 얻는다. 다음 예에서 `all`은 전체 행동자를, 숫자 접두부는 저장 경로 앞에서 고정할 행동 수를 지정한다. 행동자 ID를 지정하면 해당 캐릭터의 행동만 고정한다.

```powershell
dotnet run --project src/BattleLab.Console -- --record-plan paths all 2 4 battlelab-path.battle
dotnet run --project src/BattleLab.Console -- --record-plan paths fighter-1 all 4 battlelab-path.battle
dotnet run --project src/BattleLab.Console -- --record-plan decision all 2 2 battlelab-path.battle
dotnet run --project src/BattleLab.Console -- --record-plan seeds all all 4 battlelab-path.battle
dotnet run --project src/BattleLab.Console -- --record-plan exact all all 4 battlelab-path.battle
```

`decision`은 기록된 접두부를 Seed로 한 번 실행하고 실제 다음 결정에서 지정 깊이만큼 탐색한다. `paths`, `seeds`, `exact`는 기록을 기존 정책 제약으로 적용하며 깊이는 전투 시작부터 센다. 전체 행동자 및 전체 계획을 고정하면 정확 확률과 다중 Seed에서 각 결정의 기록 행동 한 개만 허용한다. 새로운 난수 분기나 Seed에서 기존 선택이 불가능하면 정책 불충족으로 기록한다. 깊이가 짧으면 접두부 이후를 탐색할 수 없으므로 비교할 행동 수에 맞춰 깊이를 지정한다.

### Expectiminimax 적대적 정책 탐색

`Expectiminimax.run`과 `Expectimax.run`은 같은 탐색기를 거친다. 기존 행동 제약을 적용한 뒤 실제 행동권을 얻은 캐릭터의 역할로 다음 행동을 결정한다. 역할 지정 우선순위는 캐릭터, 팀, 전체 전투 순이며 동일 범위에 역할을 중복 지정하면 오류를 반환한다. 역할이 지정되지 않은 캐릭터는 요청의 `Other` 선택 함수를 사용한다. MAX와 MIN은 하나의 점수를 각각 최대화·최소화한다. `Metric`의 `Objective.Direction`은 기존 Expectimax에서 최적화 방향을 지정하며, Expectiminimax에서는 각 행동 주체의 역할이 방향을 정한다.

Chance는 결과별 조건부 확률로 가중 합산하고, MAX와 MIN은 후보별 하한과 상한에 각각 최댓값과 최솟값을 적용한다. 미탐색 또는 오류 분기의 범위는 점수 범위가 주어진 경우에만 한정된다. `Selected.Expectation`은 현재 선택된 정책 쌍을 실행했을 때의 값이고, `Root.Bounds`는 양측 최적 대응을 고려한 값의 범위다. `OptimalValue`는 선택 정책의 최적성이 증명됐을 때 제공한다. 후보를 모두 방문했는지는 `ExplorationComplete`로 따로 확인한다.

보고서의 각 Decision에는 역할, 관측 이력, 후보별 값과 범위, 선택 행동, 확인된 동률 후보가 들어 있다. `Selected.Leaves`에는 선택된 정책의 성공·실패·정책 불충족 경로와 확률이 보존된다. `Expectiminimax.replay`는 보고서에 기록된 공동 정책을 `ExactAnalysis`에서 실행한다. `tryRoleSelector`는 지정한 편의 선택 함수를 추출하며, 탐색한 상대의 대안 행동에 대한 대응도 포함한다. 해당 함수는 기록된 관측에만 응답하므로 제한된 탐색이나 다른 입력에서 관측이 누락되면 정책 불충족이 발생할 수 있다. `evaluateFixed`로 서로 다른 상대 정책과 조합해 평가할 수 있다.

`sweep`은 입력 조합마다 양측을 재최적화하고, `sweepFixed`는 같은 선택 함수를 모든 입력에 적용한다. 목표 확률 분석의 `meetsGoalThreshold`는 게임 값의 하한이 기준 이상이면 충족, 상한이 기준 미만이면 미충족, 그 외에는 미판정으로 반환한다.

```powershell
dotnet run --project src/BattleLab.Console -- --expectiminimax a blue red 2 unlimited unlimited examples/analysis/expectiminimax-pvp.battle
```

[합성 PvP 사례](../examples/analysis/expectiminimax-pvp.battle)는 공격팀의 최종 AP를 평가하며 고정 정책에는 첫 유효 행동을 사용한다. 양측 고정과 공격팀만 최적화한 경우 `risky`의 기대 AP는 100이다. 방어팀만 최적화하면 방어팀의 버스트로 AP가 확률 3/4에서 25, 확률 1/4에서 0이 되어 기대 AP가 18.75로 떨어진다. 양측 최적화에서는 공격팀이 `safe`로 AP 60을 확보한다. 이 결과는 해당 전투 모델과 분석 구간에 적용된다.

위 Native 분석 사례의 `$defs`를 사용하면 아메와 데미우르고스 루나가 포함된 기존 시나리오도 실행할 수 있다. 선택 깊이 3에서 아메의 최종 AP는 네 역할 구성 모두 120이었다.

```powershell
dotnet run --project $console -- --expectiminimax ame blue red 3 unlimited unlimited examples/analysis/ame-order-sweep.battle @defs
```

### Expectimax 정책 탐색

`Expectimax.run`은 `ExactAnalysis`의 입장·턴 진행·행동 제출 실행 경계를 공유한다. 각 Decision에서 전투·팀·캐릭터 정책을 먼저 적용한다. 최적화 범위 안에서는 남은 행동의 기대값을 비교하고, 범위 밖에서는 지정한 단일 선택 함수만 사용한다. Chance는 조건부 확률로 후속 값을 가중 합산한다. Terminal은 분석 구간에 도달한 경로의 기존 조건·지표를 평가한다. Decision을 먼저 결정하는 구조이므로 그 행동이 일으킬 미래 판정에 따라 해당 행동을 바꿀 수 없다.

- `GoalProbability`는 목표 달성을 1, 미달성·정책 거부·제약 제외를 0으로 평가하며 최대화한다. `Metric`은 기존 `Objective`의 최대화·최소화 방향과 별도로 지정한 정책 거부·제약 제외 점수를 사용한다. 두 종류의 질량은 분포에 점수와 함께 남는다. 미탐색과 실행 오류에는 점수를 확정하지 않는다.
- 후보의 `Bounds`는 해당 하위 정책에서 가능한 최적 기대값의 하한·상한이다. 지표에 범위를 제공하면 미평가 질량에 그 범위를 곱해 전파하며, 제공하지 않으면 알 수 없는 경계를 비워 둔다. 최대화는 하한이 큰 후보, 최소화는 상한이 작은 후보를 우선 선택한다. 유효한 경계가 없는 후보끼리는 탐색 순서를 따른다. 선택된 행동의 보장값이 모든 경쟁 후보의 반대쪽 경계 이상 또는 이하이면 해당 선택을 증명할 수 있다. 모든 도달 가능한 후속 선택도 증명됐을 때 정책의 최적성을 확정한다.
- `ExplorationComplete`는 전체 트리가 평가됐는지, `IsProvenOptimal`은 선택된 정책의 최적성을 증명했는지 표시한다. 예를 들어 지표 상한이 100이고 점수 100인 확정 행동을 찾으면, 다른 행동이 미평가 상태여도 그 선택의 최적성을 증명할 수 있다. 이는 모든 후보를 평가했다는 뜻이 아니다.
- `FirstDecisions`와 `FirstOptimizedDecisions`는 최초 행동 또는 최초 최적화 행동의 후보별 값·경계와 동률 목록을 제공한다. 입장·턴 시작 판정이 먼저 분기하면 목록에 관측 결과별 결정이 들어간다. 전체 트리와 선택 정책의 확률 경로에서 후속 결정을 확인할 수 있다.
- `Expectimax.trySelector`는 선택 정책의 관측 상태·행동권·사건·행동 이력을 기존 `ExactMode.Single`에서 사용할 선택 함수로 만든다. `Expectimax.replay`는 같은 평가 계약으로 결과 분포를 다시 계산한다. 미완료 또는 오류가 있는 선택 정책은 재실행 계약을 반환하지 않는다. 다른 입력에서 기록에 없는 관측 상태는 정책 거부가 된다. `Expectimax.sweep`은 각 입력에서 새로 최적화한다.

```powershell
dotnet run --project $console -- --expectimax score a 1 unlimited unlimited examples/analysis/expectimax-payoff.battle
dotnet run --project $console -- --expectimax goal a 1 unlimited unlimited examples/analysis/expectimax-payoff.battle
dotnet run --project $console -- --expectimax ame ame 3 unlimited unlimited examples/analysis/ame-order-sweep.battle @defs
```

첫 두 명령은 최종 AP 기대값과 AP 100 이상 달성 확률을 각각 최대화한다. 아메 예제는 다른 유닛이 첫 유효 행동을 선택하는 조건에서 아메의 행동만 최적화하며, 동일 입력의 S3 → S2 버스트 2 고정과 S2 버스트 2 선사용을 비교한다.

### 로비 상대 예측 보관

**분석 → PvP 상대 목록 JSON · 승률 비교**에서 평가한 상대의 **작업공간에 보관**을 누른 뒤
저장 위치(이 브라우저 또는 로컬 서버)와 작업 이름을 선택합니다. 각 작업에는 해당 상대의
정책별 예측 결과, 실행 당시 편성의 DSL, 공개 상대 전투 필드와 가설, 정적 테이블, 버전 및
탐색 한도가 함께 남습니다. 상대는 로비의 자리 번호로 구분하며 원본 로비 JSON, 계정과
장착 인스턴스 식별자, 인증 정보는 보관하지 않습니다. 작업 설명·실제 결과 메모와 사용자
편집 DSL에도 개인정보를 입력하지 마세요.

이 작업은 다른 작업과 같이 내보내고 가져올 수 있습니다. 나중에 작업을 선택해 원래 예측
및 선택 기록(승리·패배·미실행·미확인)을 대조하고, 저장 입력으로 재실행할 수 있습니다.
재실행은 현재 편성과 저장 기록을 수정하지 않습니다. 다른 엔진 버전에서는 결과가 달라질
수 있습니다. 실제 결과와 비교 조건(동일/상이/미확인), 첫 선택 행동자와 스킬 슬롯은 수동 기록이며 승률 보정이나 자동 수집의 입력이 아닙니다. 직접 확인한 동일 조건만 완전한 Exact 결과와의 확정 모순 판정 대상이며, 첫 행동은 저장된 대표 기보와만 대조합니다.
