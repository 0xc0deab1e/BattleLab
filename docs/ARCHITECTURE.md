# 아키텍처

F# 전투 엔진을 Native 콘솔, React 기반 브라우저 시뮬레이터와 루프백 ASP.NET Core에서 실행할 수 있다. 서버는 단일 사용자용 SQLite 저장 공간을 제공한다. 채택한 기술과 미결정 사항은 [프로젝트 명세](project_spec.md), 적용 시점은 [Roadmap](ROADMAP.md)을 따른다.

## 현재 코드와 의존성

`BattleLab.Engine.Tests`는 F# 엔진을 직접 참조한다. `BattleLab.Console`과 `BattleLab.Wasm`은 DSL을 불러오고 시뮬레이션을 실행하는 `BattleLab.Runtime`을 공유한다. 콘솔은 CLI 입력을 읽고 결과를 표시한다. 속도 계산기는 `TurnSimulator.initialize`로 불변 상태를 만들고 `step`으로 전이한다. `simulate`는 전이를 반복하고 행동 이력을 반환한다. 전투 엔진은 별도의 `Battle` 경계에서 실행한다.

두 엔진은 최소 준비 시점까지 한 번에 진행하는 `GaugeSchedule`을 공유한다. 기존 `SimulationState`는 속도 기반 시뮬레이션의 시각, 게이지, 처리 횟수를 보관한다. 전투 실행 API인 `Battle`은 `BattleState`에 HP, 팀, 상태, 쿨타임, 게이지, AP, 시각과 턴 소비 횟수를 보관한다. 엔진은 턴 단위 실행 문맥에 유보 게이지, 사건 이력, 후속 행동과 반응 큐를 유지한다. 적용 규칙은 [턴 진행 가설](game/GAME_RULES.md)에 기록한다.

`Battle.advance`는 턴을 시작한 뒤 `AwaitAction`, `TurnCompleted` 또는 `BattleEnded`를 반환한다. `Battle.resume`은 선택이 목록에 있는지 검사하고, 선택한 스킬의 순서 있는 효과, 후속 행동과 반응, 턴 종료를 실행한다. 같은 `ActionDecision`을 여러 번 재개해 분기할 수 있다. `BattleRules`는 선택지, 스킬 효과 단계, 사건에 따른 반응 후보와 예약 행동의 대상 결정을 순수 함수로 공급한다. 연쇄가 턴당 처리 한도를 넘으면 전이가 오류로 종료된다.

`DamageResult`는 최초 요청, HP 적용 시도량, 실제 HP 감소량과 오버킬을 구분한다. HP 변경은 즉시 보이지만 사망 확정과 `Died` 발행은 피해 정산 경계에, 유보 게이지의 반영은 턴 정산과 최종 정산에 속한다. 예약된 행동자의 자격과 스킬별 대상 유효성은 별개로 평가한다. 피해 정산은 반응과 후속 행동에 따라 한 턴 안에서도 반복될 수 있다.

분석과 탐색은 [BattleLab.Content](../src/BattleLab.Content/)에서 동일한 전투 전이와 선택 계약을 재사용한다. 분석 조건·목적함수, 입력 탐색, 난수 분기 및 정책 선택은 엔진 상태와 사건을 관측하며 별도의 전투 규칙을 만들지 않는다. 선택 가능 정보, 종료 경계, 불완전한 결과 및 최적성의 계약은 [시뮬레이션 가이드](SIMULATION_GUIDE.md)를 따른다.

[Analysis AST](SIMULATION_GUIDE.md#선언적-사건-조건)는 Content의 사건 조건과 횟수 지표를 데이터로 표현한다. 이를 기존 `Predicate`·`Metric`·`Constraint`·`Objective`로 변환해 깊이·구간 탐색, 입력 탐색, Seed 표본 및 정확 확률 분석에서 같은 평가 계약을 사용한다.

## 계획된 수집 데이터 흐름

실행 입력은 수동 시나리오와 콘텐츠 정의에서 구성한다. [OUTERPLANE Import 모듈](OUTERPLANE_IMPORT.md)은 호출자가 주입한 정적 테이블과 계정 JSON을 정규화하고, 브라우저 편성에 사용할 스탯과 진단을 제공한다. 아래는 수집과 저장을 연결할 때의 데이터 경계다.

```text
게임 PC → Steam 수집기 → 로컬 스냅샷 ─┐
수동 Import ────────────────────────┼─→ 해석·검증 → 계정 데이터 ──┐
공통 게임 테이블·Outerpedia ─────────────→ 변환·검증 → 정적 데이터 ──┤
수동 효과·규칙 및 실험용 Override ─────────────────────────────────┤
브라우저에서 입력한 시나리오 ──────────────────────────────────────┤
                                                         실행 입력 구성
                                                                 ↓
                                                   Native 또는 WASM의 F# 엔진
                                                                 ↓
                                                         결과 · 이벤트 로그

실제 게임 관측 → 근거 및 회귀 Fixture → 기준 엔진 결과와 비교
```

- `Raw`는 수집 원본, `Normalized`는 구조와 단위를 해석한 데이터, `Generated`는 자동 변환·생성 산출물, `Curated`는 사람이 검토·정리한 데이터다. `Definition`은 실행할 효과·규칙, `Override`는 명시적 수동 보정·실험 입력, `Observation`은 실제 게임 관측이다. 필요한 구분을 유지하며 디렉터리나 파이프라인 분리는 실제 필요를 따른다.
- 정적 정의는 계정 내 보유·성장·장착 상태와 별개로 관리한다. 실행 입력을 구성할 때 정적 정의를 계정 상태 또는 수동 시나리오와 결합한다. 수동 효과 정의에서 의미가 확인된 게임 데이터 수치를 참조할 수 있다. 수치의 의미나 발동 조건이 바뀌면 수동 검토하고, 자동 갱신은 수동 정의를 보존한다.
- 수집기와 수동 Import는 가능한 한 같은 해석·검증 경로를 사용한다. 초기 수집은 수동 설치, 로그 확인, 로컬 JSON 전체 스냅샷을 우선한다. 수집이 실패해도 게임 실행에 영향을 최소화하고 게임 콜백의 장시간 처리나 직접 원격 업로드는 피한다. 수집 범위와 개인정보 취급은 [프로젝트 명세](project_spec.md)를 따른다.
- 증분 수집이 필요해지면 스냅샷에 변경 이벤트를 Fold하여 적용할 수 있다. 처리 순서, 중복 적용, 누락, 전체 스냅샷 재동기화, 업로드 실패와 재시도, 원본과 적용 결과의 구분을 함께 검토한다.
- 외부 데이터를 처음 수신하거나 Import할 때 형식과 필수 필드·값을 해당 경계에서 검사한다. 지원하지 않는 형식이나 유효하지 않은 데이터는 반영 전에 거부하고 명시적인 오류를 반환한다. 갱신 실패 시 기존 정상 데이터를 보존한다. 검증은 해당 기능에 필요한 범위에서 구현한다.
- 초기에는 출처, 게임 버전, 수집 시각과 필요한 식별 정보부터 기록한다. 필요에 따라 Game Resource Version, Capture Schema Version, Capture Plugin Version, Game Data Version, Definition Version, DSL Version, Engine Version, Snapshot ID를 사용한다. 자동 갱신을 구현할 때 내용 기반 Hash 및 캐시 무효화를 검토한다.
- WASM 호스트와 서버 API는 I/O 경계에서 공통 Runtime을 호출한다. 파일·HTTP·DB 접근과 직렬화는 경계에서 처리하고, 엔진에는 필요한 데이터와 실행 조건을 전달한다. 저장 조회는 실행 단위에서 처리한다.

## 계산 엔진의 논리적 모델

아래 표는 초기 설계의 책임 구분이다. 실제 타입은 `BattleState`, 비공개 `TurnExecution`, `BattleRules` 및 `ActionContract`에 나뉜다. [엔진 가이드](ENGINE_GUIDE.md)

| 논리 구성 | 책임 |
| --- | --- |
| `BattleState` | 캐릭터, HP, 게이지, 전투 자원, 버프, 쿨타임 등 전투 상태 |
| `ExecutionState` | 턴 시작, 스킬 실행, 반응 처리, 턴 종료 등 실행 단계와 문맥 |
| `EventQueue` | 예정 이벤트와 처리 순서, 삽입·취소·유효성 변경 |
| `RuleSet` | 실행에서 선택한 게임 규칙과 가정 |
| `RandomState` | 난수 생성 상태 |
| `SimulationContext` | 정적 정의, 실행 설정과 적용할 `RuleSet`을 제공하는 문맥 |

개념상 `EngineState`는 `BattleState`, `ExecutionState`, `EventQueue`, `RandomState`를 묶는 실행 중 상태다. `SimulationContext`와 현재 상태를 사용해 큐의 이벤트를 처리하고 다음 상태와 후속 이벤트를 산출한다. 허용할 상태 전이를 명시하고, 실행 단계 오류·처리 불가 이벤트의 오류 또는 제한을 결과에서 확인할 수 있게 한다. 예약 이벤트의 취소와 대상 상태 변화에 따른 유효성도 처리한다.

```fsharp
val step : SimulationContext -> EngineState -> Result<EngineState, SimulationError>
```

위 시그니처는 책임 관계를 보이는 개념 예시다. 기본 전투 규모는 최대 8개 전투 객체를 고려한다. 현재 엔진은 사망한 객체를 `IsDead`로 표시해 유지하며 Rational 시각과 준비 시점으로 게이지를 계산한다. 실제 게임의 우선순위·정밀도와 소환물 동작은 관측 대상이다.

기준 구현은 F# 불변 자료구조와 순수 함수를 우선한다. 가변 배열, Struct, Bitmask 등은 병목을 확인한 뒤 비교하며 별도 최적화 구현이 필요해지면 동치성을 평가할 수 있도록 기준 구현을 보존한다.

## 사용자 정의 콘텐츠

Console과 WASM Host에서 공통 `Runtime → DSL → Content → Engine`을 호출한다. DSL은 FParsec 구문 분석과 의미 검증을 거쳐 전투 정의, 참가자 구성 및 실행 AST를 만든다. Content는 스킬별 강화·성장·장비 변경을 참가자별로 적용하고, 공유 상태 정의는 시나리오 전체에서 같은 ID와 Modifier 순서를 유지한다. 콘텐츠는 `Scenario.prepare`에서 입장을 처리하고 `Battle.advanceWithContract`와 `Battle.resume`으로 진행한다. [입장과 행동 계약](SIMULATION_GUIDE.md#입장-효과와-행동-계약) [DSL 가이드](DSL_GUIDE.md)

장착 ID·성급·강화값은 시나리오 입력이다. Content가 자격을 판정해 활성 Trigger, 스킬 변경, WG 보정식을 구성한다. 엔진은 기존 사건과 효과 평가 경로에서 실행하며 원본 장비 ID 매핑과 스탯 조립은 Import 경계에서 처리한다. [장착 효과와 강화 입력](OUTERPLANE_IMPORT.md#장착-효과와-강화-입력)

`EquipmentDefinition`은 장비 식별·표시 정보와 `EffectContribution`을 보유한다. `EffectContribution`은 조건이 붙은 기존 Trigger와 ID가 있는 WG 보정식의 순서 있는 목록이다. Content가 장착 여부를 확인한 뒤 조건 평가와 동일 ID 교체를 적용하고, 결과를 `ConfiguredUnit`에 결합한다. 향후 팩 공통 규칙도 활성화 조건과 효과 목록을 분리해 이 구성 단계를 재사용할 수 있다. [효과 구성 순서](ENGINE_GUIDE.md#공통-장비-효과-구성)

콘텐츠 규칙이 가능한 스킬을 제공하면 엔진이 생존·행동 불가·쿨타임을 검사한다. `act`는 그 결과로 생긴 결정에만 사용한다. 콘텐츠의 입력 대상 규칙은 효과 내부 선택자와 별도로 선언한다. 외부 문서는 호출자가 전달한 이름과 원문으로 결합하며, DSL 라이브러리에는 파일 읽기 정책이 없다. 상태 정의의 동일성과 계열 모델 검토는 [DSL 가이드](DSL_GUIDE.md#상태-정의와-동일성)를 참고한다.

콘텐츠 전투의 `ActionContract`는 턴 실행과 `ActionDecision`에 저장된다. 엔진은 수동 입력을 스킬 보유·가용성·대상 계약 순으로 검사한다. 예약 행동은 별도의 실행 자격을 적용한 뒤 스킬 존재를 확인하고, 대상 선정 결과를 기존 계약 또는 명시적으로 교체된 계약으로 검증한다. [단계별 실행 가이드](SIMULATION_GUIDE.md)

## Effect DSL

`EffectAst.Effect`는 전체 실행 범위다. `Sequence`, `When`, `Chance`와 대상 선택을 합성한다. `TargetEffect`는 확정된 한 대상에 바인딩된다. `Execute`, `TargetSequence`, `TargetWhen`, `TargetChance`, `Attempt`를 조합하며 직접 적용 대상을 바꾸는 케이스가 없다. `Value`와 `Condition`은 다른 단위의 스탯과 상태, 사건, 대상 집합을 읽을 수 있다. 외부 DSL 파서의 범위 및 유효성 계약은 [DSL 가이드](DSL_GUIDE.md)를 따른다.

`ForTargets`는 단일 `Operation`만 받는다. 먼저 대상을 고르고, 같은 상태 스냅샷에서 모든 대상의 연산을 평가한 뒤 선택 순서대로 적용한다. 대상 선택 난수는 연산 적용 전에 기록하고, 피해 연산의 치명타 등은 기존대로 적용 순서에 따라 판정한다. 이 배치는 복합 `TargetEffect`를 받지 않으므로 순차 판정이나 상태 변경의 중간 가시성을 따로 정의할 필요가 없다.

`ForEachTarget`은 대상 목록을 한 번 정하고 하나의 `TargetEffect`를 각 대상에 재사용한다. 한 대상의 조건·확률·적용 판정과 후속 연산을 선언 순서대로 끝낸 뒤 다음 대상으로 넘어간다. 각 단계는 앞 단계의 전투 상태를 읽고, 난수는 실행 순서로 소비한다. `When`과 `Chance`가 대상 반복을 감싸면 해당 조건·확률은 한 번만 평가한다. `TargetWhen`과 `TargetChance`는 그 시점의 대상과 상태로 평가한다. 피해 정산과 반응 처리는 두 경로 모두 기존 행동 경계를 따른다.

`Target.create`는 기본 생존 정책을 AST에 `LivingOnly`로 기록한다. 생존은 `IsDead` 기준이다. 팀별 대상 집합은 입력 순서를 사용하고, 선택 및 타격에서 가져온 대상은 최초 등장 순서와 고유 ID를 유지한다. 순위 동률은 집합의 기존 순서로 결정한다. 빈 집합에 대한 효과는 값을 평가하지 않고 연산을 생략한다. 단일 객체를 요구한 식에는 정확히 한 대상이 필요하다. `EffectEvaluator.resolveTargets`는 예약 행동의 대상 유효성 검사에도 쓸 수 있으며, 빈 집합을 취소로 처리할지는 `BattleRules.ResolveTargets`가 결정한다. 기본 공격력 입력이 필요한 시나리오는 `Battle.initializeWithAttack`을 사용한다.

`PreviousTargets`와 `PreviousEffect`는 직전 `ForTargets` 배치 또는 단일 `Execute`가 남긴 대상과 사건을 가리킨다. 빈 대상에 실행한 기본 효과는 빈 결과를 남기고, 조건이 거짓이라 생략한 효과는 이전 결과를 유지한다. `CurrentAction`은 현재 행동에 이미 적용된 효과들의 사건을 참조한다. 예약 행동은 자기 실행 문맥으로 시작한다. 타격 횟수, 고유 피격 대상 수, 전체 피해량과 HP 감소량은 개별 식으로 읽는다.

```fsharp
open BattleLab.Engine.EffectAst

let lunarDemo =
    Sequence
        [ ForTargets(Target.create Enemies, DealDamage(number 1))
          ForTargets(Target.create Self,
              ChangeGauge(Multiply(DistinctHitCount PreviousEffect, number 25))) ]
```

계산은 Rational을 사용한다. HP와 피해량, 쿨타임과 상태 지속시간 값은 엔진 연산을 만들 때 0 방향으로 절삭한다. 음수, 범위를 벗어난 정수, 0으로 나누기와 단일 대상 참조 오류는 `EffectFailed`를 반환한다. 부활 HP와 상태 지속시간은 절삭 후 1 이상이어야 한다. 게이지는 절삭 없이 턴 종료 시 반영한다.

### Trigger와 발동 제한

`TriggerEvaluator.compile`은 소유자별 AST 정의를 `Battle.advanceWithTriggers`에 연결한다. 사건을 발행할 때 먼저 소유자의 `OwnerLife` 자격을 검사하고, 통과하면 사건의 종류, 주체·대상의 팀 관계와 조건을 평가해 예약한다. 등록한 후보는 원인 사건을 보존한다. 실행 직전에는 소유자의 생존 자격과 별도로 `ReactionEligibility`에 따른 행동자의 자격 및 최신 대상을 확인한다. `Targets`를 지정한 정의에서 빈 집합이 나오면 취소한다. 기존 `Battle.advance`와 `BattleRules.OnEvent`도 사용할 수 있다. 기존 `Hit`은 Legacy 콜백에 원본 피해 요청을 전달한다. 정량 적중 Trigger와 기존 적중 집계는 `AttackHit`을 사용한다. 피해 미산정 접촉을 포함하는 경로는 [DSL 가이드](DSL_GUIDE.md#입장-효과와-버스트)를 참고한다.

`Self`와 팀 기반 대상은 `EffectOwner` 기준이다. `Actor`는 `ActionActor`의 기존 이름이다. `TurnActor`, `EventSource`, `EventTarget`, `CurrentTarget`은 각각 턴 주체, 원인 사건 주체와 대상, 현재 평가 대상이다. `Performer`는 발동 시점에 행동자를 결정하며 기본값은 소유자다. `FollowUpSkill`의 대상은 부모 효과가 지정한다. `FollowUpUsingSkill`은 협공자의 스킬과 실행 시점 상태를 사용하도록 대상 선택을 `BattleRules.ResolveTargets`에 맡긴다. 협공 스킬의 실제 실행은 협공자 기준의 새 문맥을 사용한다.

`BattleState`는 소유자와 Trigger ID별로 전투 누적 횟수 또는 턴별 예약 이력을 불변 상태로 보관한다. 행동 한도는 같은 키에 원인 행동 ID를 더해 턴 실행 문맥에 보관하며, 대상별 한도는 사건 대상 ID도 포함한다. 성공한 예약이 즉시 한도를 소비한다. 턴 소모와 게이지 재반영, 반응 순서 정책은 [턴 진행 가설](game/GAME_RULES.md)에 기록한다.

시나리오의 공통 규칙은 Content에서 `EffectContribution`의 장비 Trigger와 같은 ID 부여 및 목록 구성 함수를 사용한다. 참가자 또는 팀별로 기존 Trigger 계획에 결합한다. 자동 스킬 예약은 부모 Trace와 요청 전용 WG 수치를 보존하며, 효과 평가기가 실제 실행 중 제공자별 보정과 계산한 값을 기존 WG 연산으로 전달한다. [공통 규칙과 WG 정산](ENGINE_GUIDE.md#공통-규칙-구성)

### 스킬 호출과 사건

행동의 발생 원인은 `ActionKind`에, 실행 내용은 `ActionPayload`에 기록한다. `Trigger.create`는 독립 AST를 실행하고 `Trigger.useSkill`은 `Reaction`, `Counter` 또는 `DeathReaction`을 유지하며 스킬을 직접 실행한다. `InvokeSkill`은 독립 효과의 일부로 스킬을 호출할 때 사용하며 `Invoked` 후보를 큐에 추가한다. 선택·직접 실행·호출은 같은 `BattleRules.Effects`를 사용할 수 있다. Trigger의 대상 재정의는 발동 문맥에서 최신 상태를 읽으며, 재정의를 생략한 스킬은 `BattleRules.ResolveTargets`에서 기본 대상을 정한다. 스킬 효과 안의 `Self`는 실제 수행자를 가리킨다.

`ReactionEligibility`의 생존 필터, 행동 제한 검사와 스킬 쿨타임 검사는 실행 전에 평가한다. 스킬의 `CooldownPolicy`는 기존 효과가 설정하도록 두는 `FromSkillEffect`, 자체 설정을 건너뛰는 `KeepCooldown`, 효과 완료 후 값을 설정하는 `SetCooldownOnUse`다. 마지막 두 정책은 같은 수행자·스킬에 대한 효과의 `SetCooldown`을 건너뛴다. 다른 스킬에 대한 설정과 독립적인 쿨타임 감소·초기화 연산은 그대로 실행한다. 턴 소비는 `consumeTurn` 경계에서 이루어지며 예약 행동은 기존 우선순위, 한도와 취소 정책을 공유한다.

`ActionStarted`, `ActionFinished` 및 `ActionCancelled`는 공통 실행 경계다. `UseSkill`은 `SkillUsed`, `ExecuteEffect`는 `EffectActivated`를 발행한다. `SkillIs`와 `EventSkillIs`도 스킬 실행 내용에서 ID를 확인하며, `EventActionKindIs`는 발생 원인을 검사한다.

체인 개시는 `Selected`, 각 참가 행동은 개시 행동을 부모로 가지는 `ChainMember`다. `QueueChainMember`는 기존 후속 행동 큐를 사용한다. 참가 직전 피해 사망 정산과 실행 자격 검사를 거치며, 명시적 대상 선택에도 기존 `InputTargets` 계약을 적용한다. 피해·상태·난수·Trigger와 후속 반응은 공통 실행 경로에서 처리한다. [체인 공격 실행 경계](ENGINE_GUIDE.md#체인-공격-실행-경계)

개시 스킬의 선택 제약과 참가 효과가 개시 자격과 실행 순서를 결정한다. 후속 행동을 실행하기 직전에 참가 예약의 순번과 이웃을 확정하고 `ActionTrace`와 효과 문맥으로 전달한다. 실제 실행 결과는 예약 결과와 함께 `ChainFinished`에 남는다. 체인 ID의 범위는 개시 행동부터 마지막 예약 처리 및 사망 정산까지다. 이 경계에서 체인 수명 상태를 정리한 뒤 완료를 발행한다. 공통 개시 정의는 Content가 시나리오에서 선택 가능한 행동으로 조립하며, Engine은 같은 CP·참가 큐·Trigger 실행 계약을 사용한다. 역할별 발동은 스킬 효과 조건으로 표현한다.

### 상태 효과와 유효 스탯

`EffectAst.StatusDefinition`은 분류, 행동 제한, 만료, 중첩, 해제, Modifier를 정의하는 `StatusPolicy`와 Trigger AST를 묶는다. `TriggerEvaluator.compileWithStatuses`는 정의별 Trigger를 한 번 컴파일한다. `StatusInstance`는 정의 정책을 참조하고 인스턴스 ID, 부여자, 보유자, 잔여 턴, 중첩, 값 및 발동 이력을 갖는다. 사건마다 현재 부여된 인스턴스의 계획을 연결하고, 개별 소유자의 생존 조건은 Trigger 자격에서 검사한다.

`EffectiveStats.value`는 활성 Modifier로 공격력·방어력·속도와 치명 확률·치명 피해·관통력·피해 증감 스탯을 계산한다. 상태가 속성을 덮어쓸 때는 가장 최근에 생성된 활성 인스턴스의 `ElementOverride`를 사용한다. `StatOf`와 대상 순위, 행동권 획득 및 반응 우선순위가 같은 계산을 사용한다. `BaseStatOf`는 기본 스탯을 읽고 HP와 게이지는 전투 상태에서 읽는다. Modifier 조건은 생존 아군 같은 상태 사실을 읽는 타입으로 제한한다. 다른 유효 스탯에 의존하는 Modifier를 표현할 수 없어 순환을 방지한다.

Modifier 조건은 기본적으로 유효 스탯을 읽을 때 평가한다. `OnApplication`으로 감싼 조건은 부여 시점에 평가하고, 참인 Modifier의 위치를 `StatusInstance.ActiveApplicationModifiers`에 보관한다. 각 인스턴스는 자기 보유자의 조건 결과를 가지며, 전투를 분기해도 결과를 공유 변경하지 않는다. 유효 스탯은 계속 계산하므로 다른 Modifier를 얻거나 잃으면 즉시 반영된다.

`RefreshDuration`의 기본 정책은 저장된 조건 결과를 유지한다. `ModifierRefresh = RecheckApplicationConditions`를 지정한 상태는 재부여 시 조건을 다시 평가하며 기존 인스턴스 ID, 값, 부여자와 발동 이력을 보존한다. `AddStacks`는 기존 조건을 보존한다. `ExtendDefinedStatus`는 유한 턴 상태의 남은 턴만 늘리고 `StatusDurationExtended`를 발행한다.

상태 기반 턴·전투 한도는 인스턴스에 보관한다. `DurationTick`을 `SkipHolderGrantTurn`으로 설정하면 부여·갱신 시 보관한 보유자 턴 번호를 `tickDuration`에서 검사한다. 행동당 한도는 기존 실행 문맥의 키에 인스턴스 ID를 추가한다. 예약 후보는 인스턴스의 사건 스냅샷을 보존한다. `RequiresStatus`가 참이면 실행 직전에 같은 인스턴스가 유지되어야 하며 교체는 새 인스턴스로 취급한다. `StatusValue`와 `StatusStacks`는 같은 인스턴스 ID에서 최신 값을 읽고, 실행 중 제거됐다면 그 행동의 제거 사건을 참조한다. 상태 유지가 필요 없는 후보의 인스턴스가 실행 전에 사라졌다면 등록 스냅샷을 사용한다. `StatusValueAtEvent`, `StatusStacksAtEvent`, `StatusSource`로 등록 시 정보를 읽을 수 있다.

### 효과 적용 판정

`BattleUnit.Application`은 효과 적중·저항의 기본 스탯과 고유 면역, 적용 제한을 보관한다. 수치는 기존 `EffectiveStats`를 통해 상태 Modifier와 합성한다. 일시적 면역은 대상이 현재 보유한 상태의 `StatusPolicy.Immunities`에서 읽는다.

`Attempt`는 `TargetEffect`에만 있어 확정된 대상에서 적용 판정을 실행한다. 통과 시 연결된 `TargetEffect`도 같은 대상에 바인딩된다. `EffectEvaluator`는 `ApplicationPolicy`를 해석하고 `EffectResistance.passRate`에 판정에 사용할 두 스탯을 넘긴다. `EffectBatch`는 새 난수 상태와 진단 기록을 전달하고, 판정을 통과한 경우에만 후속 효과를 예약한다. `EffectApplicationChecked`와 해당 `RandomDecision`은 같은 `ApplicationId`를 공유하며 전투 구독 경로를 거치지 않는다. 실제 상태 변화는 기존 상태 사건으로 발행된다. [판정 순서와 근거](game/STATUS_APPLICATION.md)

`ExtraTurn`의 수혜자와 후속 스킬의 수행자는 현재 대상이다. `FollowUpSkill`과 `InvokeSkill`의 대상 지정은 별도 예약 행동의 입력이다. 협공 후보는 기존대로 예약 시 고르고, 호출 스킬의 대상 재정의는 기존 실행 자격 검사 뒤 평가한다. 예약 행동은 독립적인 효과 실행 문맥에서 시작해 자기 정의에 있는 판정을 수행한다.

### 피해 요청과 Interceptor

`BattleDomain.fs`는 공통 타입, `DamageContext`, `DamageResult` 및 상태 정책의 `DamageInterceptor`를 정의한다. 피해 문맥은 피해 ID, 원인 행동과 스킬, 가해자·대상, 최초·처리량, 피해 종류, 적중·치명타·치명 가능 플래그, 분담 부모를 갖는다. `Damage.fs`의 `Damage.resolve`가 상태 스냅샷과 요청을 받아 HP·실드 변경과 결과를 계산한다. `Battle.applyDamage`는 원래 대상의 결과와 사건을 먼저 반영하고, 이어 분담자의 최신 단위에 HP와 실드 변경만 적용한다. 실드 갱신은 인스턴스 ID로 찾아 발동 이력을 보존한다. 피해에서 파생된 사건은 `TriggerEvent.Damage`로 가해자를 전달하며, 공개 이력에서는 `DamageConsequence`가 HP 변화·제거·사망의 문맥을 연결한다. 사망은 최초 치명 피해를 보관한 뒤 기존 정산 경계에서 확정한다.

Interceptor는 현재 상태 인스턴스에 선언한다. 범위와 조건으로 후보를 고르고 연산 종류가 처리 단계를 정한다. 방어 단계와 이벤트 정책은 [피해 처리 가설](game/GAME_RULES.md)에 기록한다. 현재 Interceptor 자체에는 별도 발동 한도가 없으며, 사건에 반응하는 Trigger는 기존 `ActivationLimit`을 사용한다.

스탯 기반 공격인 `DealScaledDamage`는 대상 선택 뒤 DSL의 `Value`와 공격자·대상의 유효 스탯을 평가한다. 한 기본 효과에서는 같은 상태 스냅샷에서 계수를 읽고, 적용 시점에 대상 순서대로 치명타를 판정한다. 다음 기본 효과는 갱신된 전투 상태를 읽는다. `DamageFormula.calculate`는 판정 결과와 수치만 받아 순수 계산을 수행하고 `Rational`을 정수 요청량으로 절삭한다. 피해 공식과 최종 피해 계층은 DSL 및 Interceptor와 독립적으로 수정할 수 있다. `DealScaledDamageWith`의 보정은 계산 입력과 치명 확률에만 합산하며 단위 스탯과 상태를 변경하지 않는다. [피해 공식과 근거](game/DAMAGE_FORMULA.md)

정수 요청량과 치명타 플래그는 기존 `DamageContext`를 통해 피해 증감 Interceptor, 차단·분담, 실드, HP 하한과 사망 정산으로 전달된다. 분담은 이미 계산한 금액을 이전한다. 동일 효과를 기본 수치와 Interceptor에 표현해야 할 경우 `DamageBasisIs FixedAmount`로 기존 확정 피해 경로에서만 Interceptor를 적용할 수 있다. `ClipEvadeChance`·`ClipCriticalChance`, `DamageCalculated`, `DamageResolved`는 피해 ID와 대상으로 연결된다. 난수 표본과 클립 공식 상세는 진단 기록이며 Trigger에 전달되지 않는다.

개인 AP와 팀 CP의 초기화·상한은 Content의 시나리오 입력을 통해 엔진 상태에 전달한다. 자원 획득과 차감은 기존 Trigger와 효과 연산을 사용한다. Trigger는 `ActionTrace`로 원인 행동을 구분하고 턴 출처와 필요시 클립의 적중 집계를 읽을 수 있다. 콘텐츠가 발동 조건과 수치를 공급하고, 엔진이 비용과 잔액을 일관되게 정산한다. [자원 정산 순서](ENGINE_GUIDE.md#자원-정산-순서)

행동 정책의 구성은 Content의 스킬 단계와 `EffectContribution`을 재사용한다. 실행 시 스킬 메타데이터가 조건부 `DamagePolicyPatch`를 순서대로 접어 `ActionTrace`에 확정하고, 효과 해석기가 그 정책 위에 개별 요청 패치를 적용한다. 피해 파이프라인은 기존 `DamageProfile`을 받고 비정량 접촉은 요청 정책을 별도로 전달한다. 일반 실행과 탐색·시드·정확 분석이 동일한 행동 경계를 사용한다. [실행 경계](ENGINE_GUIDE.md#피해-정책의-실행-경계)

## 애플리케이션과 실행 경계

- **서버 실행** — ASP.NET Core의 작업별 REST/OpenAPI 경계는 Native F# Runtime에 같은 요청을 전달한다. 계산, 상태를 유지하는 실행 세션, 저장 리소스에 각각 경로가 있다. 로컬 브라우저와 서버의 실행 결과 비교와 사설 EC2 준비 절차는 [실행 클라이언트](EXECUTION_CLIENTS.md)에 둔다.
- **브라우저 실행** — C# WASM Host의 JSExport가 F# Runtime을 호출한다. 브라우저의 단일 Web Worker가 최초 요청에만 Interpreter 런타임을 가져와 UI 스레드 밖에서 계산한다. 빌드와 비교 검증은 [WASM 가이드](WASM_GUIDE.md)를 따른다.
- **Interop** — F# Runtime → DSL → Content → Engine 방향으로 의존한다. Native Console과 C# WASM Host는 Runtime의 JSON DTO와 불변 실행 값 저장소를 공유하며 세션마다 별도 인스턴스를 둔다. 호출은 일괄 실행이나 행동 결정 단위로 전달한다. [Runtime 계약](RUNTIME_PROTOCOL.md)
- **실행 제한** — 현재 턴 한도와 턴당 예약 행동 처리 한도를 사용한다. 시간·이벤트·탐색량·메모리와 동시 작업 한도, 진행 상태와 취소는 장시간 작업을 제공할 때 검토한다.
- **프론트엔드 상태** — React와 shadcn/ui 기반 컴포넌트가 화면을 구성한다. Zustand는 DSL 편집과 실행 스냅샷, 진행 상태와 분기를 관리한다. React와 독립적인 TypeScript Client가 Zod로 Runtime 응답을 검증한다. 핸들 소유권과 세션 복원 범위는 [ADR-0018](adr/0018-ui-runtime-ownership.md)에 기록한다.

## 저장과 캐싱

실행 위치와 보존 위치는 독립적이다. 브라우저의 현재 결과와 탐색 중간 상태는 각 호스트 메모리에 두고, 명시적으로 저장한 리소스와 실행 결과는 [SQLite 저장 공간](SERVER_STORAGE.md)으로 보존할 수 있다. 기기 간 공개 서비스의 운영에는 인증과 사용자별 접근 경계가 필요하다.

결정적인 실행 결과는 필요에 따라 입력, 게임 데이터, 효과 정의·규칙, 엔진 버전과 실행 설정을 포함하는 키로 캐시한다. 벤치마크의 실제 재실행에서는 결과 캐시를 우회한다.

연구용 데이터 생성·저장·분석은 기존 Runtime의 입력·결과 및 검증 계약을 이용하는 외부 소비자로 다룬다. 연구용 스키마와 DBMS 비교는 제품 작업공간 저장 계약이나 엔진의 I/O 독립성을 변경하지 않는다. 재현에 필요한 정의·엔진·입력·정책·Seed·종료/예산 및 관측 범위를 보존하고, 사건 순서·정확 확률·미산정 값을 손실하는 분석 투영은 원본 실행과 구분한다. [데이터 연구 후보](ROADMAP.md#데이터-모델링저장분석-연구)

## 결정론적 난수

`Battle.initializeWithSeed`와 `initializeWithStatsAndSeed`가 명시적인 64비트 Seed를 받는다. 기존 초기화 함수에는 고정 Seed 0을 사용한다. `BattleState.Random`은 SplitMix64의 64비트 스트림과 소비한 원본 워드 수를 불변 값으로 보관한다. SplitMix64는 상태 하나를 복사해 분기할 수 있고 알고리즘을 고정 벡터로 검증할 수 있다. 덧셈과 곱셈은 `BigInteger`에서 수행한 뒤 하위 64비트만 취해 2⁶⁴ 모듈러 연산을 명시한다. 순수 정수 경로를 사용해 부동소수점 반올림과 런타임 난수 구현의 차이를 피한다.

`BattleRandom.roll`은 정확한 `Rational`의 분모 d에 대해 `[0, d)`의 균등 정수를 뽑고 분자보다 작은지 비교한다. `nextBelow`는 범위의 비트 길이만큼 워드를 읽고 범위 밖 표본을 거부한다. 64비트를 넘는 분모도 처리한다. 확률 0과 1은 표본 없이 결과를 반환한다. Trace의 소비 전·후 카운터에는 거부된 워드도 포함된다.

`EffectBatch`는 연산·후속 평가와 함께 다음 난수 상태와 Trace를 전달한다. `runProgram`이 그 상태를 반영하고 연산을 적용한 뒤 최신 상태로 후속 AST를 평가한다. `Chance`는 전체 분기를 한 번 선택하고, `ForEachTarget` 내의 `TargetChance`는 대상별로 분기를 선택한다. `RandomOrder`는 기존 필터·순위로 정렬한 후보에서 제한 수만큼 중복 없이 뽑는다. 전체 집합이 확정되면 기존 순서를 유지한다. 순수 조건·값·`resolveTargets`에서 무작위 대상을 사용하면 명시적 오류를 반환한다. Trigger와 `InvokeSkill`의 대상 재정의는 실행 자격을 확인한 뒤 추출한다.

Trigger의 `Probability`는 발동 자격과 조건을 확인하고 남은 한도가 있을 때 평가한다. 성공한 후보만 예약과 발동 횟수를 소비하며 실행 시 확률을 다시 판정하지 않는다. `RandomDecision`은 원인 행동·Trigger와 상태 인스턴스, 주체·대상, 확률/표본 또는 추출 인덱스와 소비 범위를 전투 이력에 기록한다. `Battle.useRandom`에서 이력에 직접 추가해 일반 사건 구독과 `OnEvent` 호출 경로를 거치지 않는다.

## 검증과 재현

선택지 캡처·검증과 오류는 [행동 계약](SIMULATION_GUIDE.md#입장-효과와-행동-계약)과 [Runtime 계약](RUNTIME_PROTOCOL.md)에 둔다.

FsCheck와 BenchmarkDotNet은 각각 검증·측정 프로젝트에만 둔다. [속성 기반 테스트](PROPERTY_TESTING.md) · [엔진 벤치마크](BENCHMARKS.md)

동일한 시나리오와 실행 조건에서 결과를 재현할 수 있도록 이벤트 순서, 수치 연산·절삭, 난수 Seed와 상태, 게임 데이터·규칙·효과 정의·엔진 버전, 실행 제한 및 종료 조건을 고려한다. 결과 또는 검증 기록에서 적용 규칙과 가정, 지원하지 않는 효과, 중단 및 부분 결과의 이유를 확인할 수 있게 한다.

| 비교 | 기준 |
| --- | --- |
| 실제 게임과 기준 엔진 | 동일한 관측 조건에서 확인 가능한 행동 순서·수치·이벤트를 비교한다. 관측과 가정의 차이는 회귀 Fixture와 규칙 근거에 남긴다. |
| 기준 엔진과 최적화 구현 | 동일한 입력·난수·실행 제한에서 최적화가 보존해야 할 전투 상태와 이벤트의 동치성을 확인한다. |
| Native .NET과 WASM | 동일한 규칙·데이터·엔진 버전과 시나리오에서 결과 동치성을 확인한다. 성능은 실행 환경별로 측정한다. |

향후 최적화 연구에서는 최종 전투 상태, 게임 의미론상 관측 가능한 상태 변화와 이벤트, 엔진 내부 명령 Trace와 디버깅 로그를 각각 구분한다. 예를 들어 `ModifyGauge (Self, 10)`과 `ModifyGauge (Self, 20)`의 연속 실행을 `ModifyGauge (Self, 30)`으로 합치면 최종 게이지가 같아도 중간 상태, 제한·절삭 적용 결과, 후속 효과, 이벤트 횟수·순서, 난수 소비가 달라질 수 있다. 최적화마다 게임 의미론을 보존하는 데 필요한 상태와 이벤트, 허용할 내부 Trace와 로그 차이를 정의한 뒤 동치성을 검증한다.

시나리오 빌더는 콘텐츠 조회 결과를 바탕으로 순서가 있는 참가자 초안을 편집한다. 생성한 시나리오 DSL과 콘텐츠 문서는 기존 Runtime 실행에 전달한다. 단순 행동 순서 분석은 TurnSimulator를 호출하는 별도 요청이다. 웹의 다른 편집기에서 원문을 바꿔도 이미 실행한 결과는 자체 문서와 제출 이력을 유지한다. [빌더와 출처 ADR](adr/0019-scenario-builder-input-and-provenance.md)

콘텐츠 라이브러리의 Manifest는 등록 메타데이터와 의존성에 사용한다. 정적 인덱스의 버전·해시가 가리키는 선택 정의를 불러와 사용자 문서와 함께 기존 DSL 컴파일러로 검증한다. 패키지 정보와 구현 범위는 실제 실행 문서와 함께 결과 출처에 둔다. [콘텐츠 등록 ADR](adr/0020-content-library-registration.md)

### 콘텐츠 기반 행동 비용과 전투 분류

콘텐츠 정의는 `BattleType`과 기본 효과 적용·피해 스탯을 공급하고, 시나리오 초기화는 이를 참가자 상태로 옮긴다. `BurstCost` 계약은 선택 시점의 `BattleState`를 입력받아 활성 상태 효과의 비용 조정을 평가한다. 따라서 비용 효과는 캐릭터 ID별 예외 없이 재사용되며, 해금 검사는 기존 콘텐츠 스킬 정의에 남는다. 델타의 Ether Boost 및 `effect_resisted` 예제와 불확실성은 [캐릭터 관측 기록](../content/packs/outerplane/observations/demiurge-delta.md)에 있다.
