# BattleLab 엔진 읽기와 수정하기

C#으로 전투 로직을 작성해 본 개발자를 위한 가이드다. [실행 명령](../README.md)을 따라 `--status-demo`와 `--damage-demo`를 먼저 실행한다. 이후 아래 흐름에서 실험할 지점을 고르고 해당 NUnit 테스트를 실행한다. 규칙의 관측 상태는 [게임 규칙](game/GAME_RULES.md), 모듈의 설계 방향은 [아키텍처](ARCHITECTURE.md)에 있다.

## 1. 소스와 컴파일 순서

| 순서 | 파일 | 읽을 지점 |
| --- | --- | --- |
| 1 | [Rational.fs](../src/BattleLab.Engine/Rational.fs) | 정규화된 분수와 정확한 비교. 게이지, 시간과 비율에 사용한다. |
| 2 | [DamageFormula.fs](../src/BattleLab.Engine/DamageFormula.fs) | 유효 스탯과 치명타 결과에서 정수 요청량을 계산하는 순수 함수. |
| 3 | [EffectResistance.fs](../src/BattleLab.Engine/EffectResistance.fs) | 효과 적중과 저항 스탯에서 저항 통과율을 구하는 순수 함수. |
| 4 | [BattleRandom.fs](../src/BattleLab.Engine/BattleRandom.fs) | SplitMix64의 순수 워드 생성, 편향 없는 범위 표본, 정확한 확률 판정. |
| 5 | [TurnSimulator.fs](../src/BattleLab.Engine/TurnSimulator.fs) | `GaugeSchedule.acquire`가 다음 행동자를 정한다. 기본 시뮬레이터와 전투 엔진이 공유한다. |
| 6 | [BattleDomain.fs](../src/BattleLab.Engine/BattleDomain.fs) | 전투 상태·사건·연산, 상태 정책, 피해 문맥, Interceptor 선언에 쓰는 Record와 DU. |
| 7 | [Damage.fs](../src/BattleLab.Engine/Damage.fs) | `resolve`가 원본 피해와 분담을 계산한다. `applyChanges`가 대상의 HP와 실드 필드만 변경한다. |
| 8 | [Battle.fs](../src/BattleLab.Engine/Battle.fs) | `prepareEntry`, `advanceWithContract`, `resume`이 콘텐츠 실행 경계를 진행한다. `drain`이 큐와 사망 정산을 담당한다. |
| 9 | [EffectAst.fs](../src/BattleLab.Engine/EffectAst.fs) | 전체 `Effect`와 단일 대상 `TargetEffect`, 대상·조건·Trigger의 선언 문법. |
| 10 | [EffectEvaluator.fs](../src/BattleLab.Engine/EffectEvaluator.fs) | `steps`가 AST를 엔진 콜백에 연결하고 `select`, `evaluate`, `operation`이 대상·값·연산을 계산한다. |
| 11 | [TriggerEvaluator.fs](../src/BattleLab.Engine/TriggerEvaluator.fs) | `compileWithStatuses`가 Trigger AST를 사건 관측·대상 결정·실행 함수가 포함된 계획으로 만든다. |

F#은 파일의 선언을 순서대로 확인한다. `Battle.fs`는 `BattleDomain.fs`와 `Damage.fs`를 참조할 수 있고 AST는 엔진 뒤에서 어댑터로 연결된다. 파일을 추가하면 디렉터리 이름과 별개로 [fsproj](../src/BattleLab.Engine/BattleLab.Engine.fsproj)의 `Compile` 위치를 정해야 한다. 파일 안의 상호 재귀는 `let rec … and …`로 같은 선언 그룹에 둔다.

## 2. 저장되는 전투 상태

| `BattleState` 필드 | 역할 |
| --- | --- |
| `Units` | ID별 `BattleUnit`. 팀·기본 스탯·HP·게이지·AP·생존·쿨타임·보유 상태·소비 턴을 담는다. |
| `TeamChainPoints`, `TeamChainPointLimits` | 팀별 양수 CP 잔액과 명시된 팀별 CP 상한. 잔액 키가 없으면 0이다. |
| `Order` | 입력 순서. 대상 탐색과 동률 처리에서 재현 가능한 순서를 제공한다. |
| `Time` | 현재 시뮬레이션 시각. 분수로 유지한다. |
| `TurnsConsumed` | 전투 전체의 소비 턴 수. 각 객체의 `TurnsConsumed`는 별도다. |
| `Activations` | 고유 패시브의 소유자·Trigger ID별 전투 누적 횟수 또는 이동 턴 이력. |
| `NextStatusId` | 독립 상태 인스턴스에 부여할 다음 ID. |
| `Random` | 다음 난수 워드를 계산할 스트림 상태와 원본 워드 소비 수. |
| `ExtraTurn` | 다음 행동권 후보가 될 추가 턴 슬롯. |

`BattleUnit.Statuses`에는 상태 정의 ID별 인스턴스 목록이 있다. `StatusInstance`는 정의, 부여자·보유자, 값, 중첩, 잔여 턴, 갱신 턴과 그 인스턴스의 `ActivationUsage` 맵을 보관한다. `ActivationUsage`는 전투당 횟수와 이동 턴 이력을 구분하는 DU다. 비공개 `TurnExecution`은 여기에 임시 사건 목록, 행동당 한도, 유보 게이지, 예약 행동, 사망 원인과 현재 턴 번호를 더한다. 턴 완료 결과에는 다음 턴에 필요한 `BattleState`가 남는다.

`updateUnit`은 해당 ID의 단위 Record를 갱신한 뒤 새 `Map`과 새 상태를 만든다. `Damage.applyChanges`도 같은 방식으로 최신 단위를 받아 필요한 필드만 갱신한다. `ActionDecision`에서 S1을 선택한 결과를 얻은 뒤 같은 결정에서 S2를 선택하면 시작 상태를 공유하는 독립 분기가 된다. [불변 분기를 검증하는 피해 테스트](../tests/BattleLab.Engine.Tests/DamageTests.fs)

## 3. 한 턴 추적하기

1. 콘텐츠는 `Scenario.prepare`에서 입장을 처리한다. `Battle.advanceWithContract` 또는 저수준 `advance`와 `advanceWithTriggers`가 `advanceCore`로 들어간다. `acquire`는 추가 턴 슬롯과 유효 속도를 확인해 턴 주체를 고른다.
2. 획득 사건의 반응을 처리하고 시작 시 만료되는 상태를 정리한다. `TurnStarted`와 지속 피해를 처리한 뒤 행동 가능 여부와 스킬 쿨타임을 검사한다.
3. 선택이 필요하면 `AwaitAction decision`을 반환한다. `Battle.resume choice decision`이 유효한 선택을 받아 `runAction`을 실행한다. 행동 불가 턴은 선택 단계 없이 소비 정산으로 간다.
4. `runAction`은 `ActionStarted` 뒤 `SkillUsed` 또는 `EffectActivated`를 발행하고 효과 연산을 적용한다. `drain`은 협공을 처리하고 `settleDamage`에서 사망을 확정한 뒤 현재 경계의 반응과 호출 스킬을 처리한다.
5. `consumeTurn`은 정산 전 반응, 게이지 초기화와 유보값 반영, 소비 카운터 및 종료 만료, `TurnConsumed`, `TurnEnded`, 지연 반응을 차례로 처리한다. 종료 반응에서 생긴 게이지 변경을 마지막에 반영하고 `TurnCompleted`와 승패를 반환한다.

## 4. Effect, Trigger, 피해 경로

**Effect.** `Sequence [ ForTargets(Target.create Chosen, DealDamage(number 10)); ForTargets(Target.create Self, ChangeGauge(number 15)) ]`를 스킬 효과에 넣어 본다. `EffectEvaluator.steps`에서 `evaluateNext`가 첫 효과의 대상을 `select`로 고르고 `operation`이 피해 값을 평가해 `Strike`를 만든다. `Battle.runAction`의 `runOperations`가 `apply`와 `applyDamage`를 호출한다. `EffectBatch.Continue`가 직전 사건을 넘겨 다음 효과를 최신 상태에서 평가한다. `ModifyGauge`는 유보 변경을 기록하며 `flushGauge`에서 실제 게이지에 반영한다.

**Trigger.** `Trigger.create "on-hit" OnAttackHit effect`에 `Source = OtherAlly`와 `Limit = PerBattle 1`을 붙인다. `TriggerEvaluator.plan`이 이 데이터를 관측 함수로 만들고 `Battle.observeEvent`가 발동 자격·사건·조건을 검사한다. `tryReserve`가 한도를 검사하고 확률 판정에 성공하면 횟수를 소비해 후보를 등록한다. `preparePending`에서 현재 인스턴스, 생존·행동·쿨타임과 대상을 재검사한다. `runAction`은 `ActionPayload`를 읽어 `ExecuteEffect`에서 `EffectActivated`, `UseSkill`에서 `SkillUsed`를 발행한다. 스킬을 쓴 `Reaction`도 사건의 발생 원인은 `Reaction`이다. 예약한 후보가 취소돼도 그 예약은 소비된 이력에 남는다.

**피해.** 공격 피해 100 중 50%를 아군이 분담하고 원래 대상에 실드 30이 있다면, 먼저 50을 분담하고 원래 대상은 실드 30을 써서 HP 피해 20을 받는다. `DamageContext`가 가해자·대상·행동·요청·플래그를 넘긴다. `Damage.resolve`가 분담 부모를 추적하는 별도 결과를 반환한다. `applyDamage`는 원본 변경을 반영한 뒤 사건을 발행하고, 이어서 분담자의 최신 상태에 피해 변경분을 적용한다. `DamageConsequence`는 피해로 생긴 HP 변화·상태 제거·사망에 붙는 Trace다. 사망 대기열은 최초로 HP를 0으로 만든 피해를 보관한다. 분담 피해도 자신의 실드와 하한을 적용할 수 있다.

### 피해 정책의 실행 경계

선택 및 자동 호출은 같은 기존 스킬 실행 경로를 사용한다. 행동을 열 때 구성된 스킬과 공유 장비의 패치를 현재 상태로 평가해 첫 `ActionStarted`와 `SkillUsed` 전에 확정한다. 이 평가에서 난수를 사용하지 않는다. `ActionTrace.IsArea`와 `action_area`는 그때 읽은 범위를 제공한다. 상태가 달라져도 같은 행동의 추적 정보는 바뀌지 않는다.

정량 피해는 해당 행동의 정책으로 시작하고, 요청을 감싼 패치를 마지막에 적용한다. `DamageContext.Profile.Policy`의 범위를 피해 Interceptor와 피해 사건의 `event_area`가 읽는다. 관통력, 부활 및 반응 억제는 기존 피해 파이프라인에서 처리한다. 비정량 접촉은 활성 행동 패치 또는 요청 패치가 있을 때 접촉 정책의 범위와 대상 적의 반응 억제를 전달한다. 접촉에서는 HP 손실, 관통력, 부활 결과를 산정하지 않는다. 기존 정적 정책만 사용한 접촉은 행동 범위와 기존 접촉 보호 플래그를 사용한다. `prevents_enemy_responses`와 기존 `prevent_counter`·`prevent_responses` 접촉 보호는 별도로 적용된다. [피해 정책 패치](DSL_GUIDE.md#피해-정책-패치)

### 자원 정산 순서

1. `Scenario.build`는 참가자 AP와 팀 CP의 초기값 및 상한을 `BattleState`에 설치한다. 이 값으로 입장 효과를 실행한다. 초기값 자체는 자원 변경 사건을 발행하지 않는다.
2. `TurnAcquired`의 기본 `AfterAction` 반응을 선택지를 만들기 전에 처리한다. 여기서 지급한 자원을 해당 결정의 비용 검사에 사용할 수 있다. 지연 반응은 선언한 정산 경계를 따른다.
3. 유효한 직접 선택을 제출하면 버스트 AP를 `ActionStarted` 전에 소비한다. `SkillUsed`를 관측한 뒤 선택한 스킬 몸체의 첫 효과로 체인 CP를 소비한다. 선택 계약은 두 비용을 앞서 검사하므로, 스킬 사용·타격으로 예약된 수급이 해당 선택의 비용을 소급해 충당할 수 없다.
4. 스킬의 명시적 효과를 순서대로 적용한다. `SkillUsed`와 타격에 예약된 Trigger는 기존 행동 완료·후속 행동·피해 정산 순서에 따라 실행한다. Trigger 조건은 사건 시점에 검사하고, 본문의 자원 값 식은 실행 시점 상태를 읽는다.

AP와 CP는 같은 범위 제한 규칙을 각자의 저장 위치에 적용한다. `ModifyActionPoints`와 `ModifyChainPoints`는 잔액이 변할 때만 `ActionPointsChanged`와 `ChainPointsChanged`를 발행한다. Search, Sweep, SeedAnalysis, ExactAnalysis와 Native/WASM이 같은 전이와 사건을 사용한다. 사건 경계 분석은 비용·지급 사건을 기존 로그 순서대로 포함한다. [DSL 예제](DSL_GUIDE.md#apcp-자원-규칙)

장착 및 강화 자격은 `Content.configure`가 평가한다. 조건을 충족한 패시브는 기존 소유자·Trigger ID별 한도를 사용한다. 스킬 실행에 전달된 WG 보정식은 해당 스킬의 양수 `wg_damage`에 합산한 뒤 기존 `ReduceWeaknessGauge`를 한 번 호출한다. 따라서 원인 행동·대상별 WG 차감 한도와 브레이크 전이는 기존 정산 경계를 따른다. [장비 효과 DSL](DSL_GUIDE.md#장비-성급강화와-전투-효과)

### 공통 규칙 구성

시나리오가 활성화한 규칙은 준비 시 기존 캐릭터·장비 Trigger 뒤에 활성화 선언 순서로 결합한다. 규칙 ID는 Trigger ID와 별도의 이름 범위를 가지며, 참가자 규칙은 기존 소유자별 한도를 재사용한다. 팀 규칙은 편성 순서에서 일치하는 첫 참가자를 대표 소유자로 정해 팀마다 한 번 등록한다. 팀 대표의 사망이나 행동 불능은 규칙 자체를 비활성화하지 않는다. 대상 선택은 각 효과의 생존 필터를 따른다. Import로 조립한 참가자도 같은 규칙으로 구성하며 Sweep에서 스탯·장비를 다시 구성해도 시나리오의 활성화 목록을 사용한다. [공통 규칙 문법](DSL_GUIDE.md#팩-공통-자원-규칙)

### 자동 행동과 WG 정산

후속 행동 큐는 원래의 `ParentAction` 식별자와 함께 직접 예약한 행동의 Trace를 내부에서 보존한다. 행동 취소 시 예약 보정이 폐기된다. 새 행동을 만드는 후속 호출은 자기 부모와 보정을 새로 받는다. 일반·자동 행동이 같은 스킬 ID를 써도 각각 실제 행동 종류와 자신의 스킬 강화 단계로 효과를 해석한다.

양수 WG가 0에 닿을 때 `WeaknessGaugeChanged`를 즉시 발행하고 현재 턴 실행 상태에 Break 진입과 원인 행동을 예약한다. `TurnEnded` 및 예약된 턴 정산 반응 이후 생존 대상의 활성 상태를 갱신하고 `BreakEntered`를 발행한다. 그 뒤 다음 일반·추가 턴을 획득한다. 명시적 WG 회복은 예약과 활성 상태를 해제한다. 저수준 상태의 WG 0만으로는 Break를 활성화하지 않는다. 턴이 없는 입장 처리에서 생긴 진입은 즉시 정산한다. 분노는 별도 상태 선언으로 표현한다.

양수 `wg_damage`의 평가값을 기본량으로 삼는다. 자체·다른 아군의 보정은 해당 WG 효과를 평가할 때 제공자의 상태와 실제 실행자·피격 대상을 읽는다. 요청에 붙인 보정의 수치와 정수화 방식은 요청할 때 확정한다. 각 비율 기여분은 기본량에 비율을 곱해 선언된 `floor` 또는 `ceil`로 정수화한다. 기본량, 기존 `wg_bonus`, 가산 보정 및 각 정수화된 비율 기여분을 합산한다. 비율은 가산값이나 다른 비율 보정에 다시 적용하지 않는다. 일반기에 한해 수신자 보정은 공급 보정 합계에 적용한다. 버스트·협공·체인 개시·체인 멤버에는 수신자 일반기 보정을 적용하지 않는다. 최종 차감량은 0 이상의 지원 정수 범위여야 한다. 기본량이 0이면 보정을 평가·적용하지 않는다. 실제 실행자의 행동 ID와 대상에 기존 행동·대상별 첫 양수 차감 및 브레이크 정산을 그대로 적용한다. 이 합성 및 정수화 방식은 콘텐츠가 선택하는 엔진 계약이며, 실제 게임의 합성 순서는 별도로 확인한다. [WG 보정 문법](DSL_GUIDE.md#자동-행동의-부모-문맥과-wg-보정)

### 공통 장비 효과 구성

`Content.configureWithEquipment`는 기존 캐릭터 구성에 장비 정의 목록을 공급한다. 참가자의 장착 ID 집합을 순회하며 장비별 활성 효과를 구성한 뒤, 캐릭터 패시브와 스킬 Trigger 뒤에 장비 ID 순으로 붙인다. 장비 내부에서는 활성화된 첫 선언의 순서를 유지하면서 마지막으로 일치하는 내용으로 교체한다. 장비 Trigger ID는 `equipment/<인코딩된 장비 ID>/<로컬 Trigger ID>`로 구성한다. 서로 다른 장비와 캐릭터의 동명 효과는 독립적이며, 이미 범위가 붙은 ID를 캐릭터가 직접 선언해 충돌하면 구성 오류를 반환한다. 발동 기록은 기존 참가자 ID·Trigger ID 키로 관리한다. 실제 반응 실행 순서는 기존 속도와 큐 경계를 따른다.

`Content.configure`는 캐릭터 정의를 단독 구성하는 기존 진입점이다. 이미 구성한 참가자의 입력을 바꿀 때 `Content.reconfigure`를 사용하면 같은 장비 정의 목록으로 재구성할 수 있다. Sweep과 그 위에 있는 Seed·Exact 입력 탐색이 이 경로를 사용한다. 조립 입력에는 공통 장비의 전투 효과만 결합한다. [공통 장비 문법](DSL_GUIDE.md#공통-장비-정의)

#동적 쿨타임 참조는 대상의 현재 `UltimateSkill` 또는 구성된 번호 슬롯을 실제 소유 스킬 ID로 해석한 뒤 기존 ID 연산으로 실행한다. 준비된 스킬 감소는 0에 머물고 증가는 최대 정수에서 포화한다. 번호 슬롯 미지정은 기본기 선택의 폴백과 독립적으로 처리된다.

## 체인 공격 실행 경계

기준 `043b8b5`에서 체인 개시는 `ActionChoice`를 사용하는 `Selected` 스킬이었다. `chain_cost`는 선택지 생성에서 검사하고 `SkillUsed` 뒤 첫 효과로 소비했다. `chain_member`는 원래 선택 대상과 개시 행동 ID를 보존해 기존 후속 행동 큐에 등록했다. 참가 스킬은 자동 행동의 생존·행동 제한·쿨타임 검사 및 `KeepCooldown`을 사용했다. 준비 단계에서는 참가자가 없거나 대상 계약이 맞지 않으면 취소했고, 참가자의 스킬이 없으면 `UnknownSkill`을 반환했다. 사망 확정은 후속 행동 큐를 모두 비운 뒤 수행했으며 참가 스킬의 `NoInput` 계약에도 원래 대상 목록을 넘겼다.

1. 선택 가능한 개시 스킬의 `ActionStarted`와 `SkillUsed`에는 `Selected`가 기록된다. CP는 기존 위치에서 한 번 차감한다. 개시 효과가 만든 `ChainMember`는 선언과 기존 대상 열거 순서대로 예약한다. 같은 개시 행동에서 참가자 ID가 겹치면 첫 번째 예약을 사용한다.
2. 각 참가 행동 직전에 기존 피해 사망 정산을 실행한다. 이어서 해당 참가자의 생존, 행동 불가, 자동 스킬 봉인, 현재 쿨타임, 스킬 보유 및 대상 계약을 검사한다. 실행할 수 없는 참가자는 `ActionCancelled`를 남기고 다음 참가자로 넘어간다. 개시 비용은 이미 지불한 비용이다.
3. 참가 스킬은 해당 참가자의 구성과 현재 상태를 사용한다. 참가자마다 고유 `ActionTrace.Id`와 개시 행동을 가리키는 `ParentAction`이 있다. `ChainMember`는 직접 선택·추가 턴·협공·반격·추가타와 별개다. 자동 AP·CP 차감, 소비 턴 증가, 일반 턴의 게이지 정산, 자체 쿨타임 설정은 발생하지 않는다. 명시적인 AP·CP·게이지·쿨타임 변경과 `wg_damage`는 기존 효과대로 처리한다.
4. 개시 스킬과 참가자의 공격 접촉, 타격, 피해, 상태 적용·제거, 행동 종료는 일반 사건 파이프라인으로 기록한다. 이미 대기 중인 후속 행동은 먼저 예약한 순서로 실행하며, 참가자가 새로 예약한 추가타와 협공은 대기 중인 참가자 뒤에 실행한다. `Died`는 다음 참가 전에도 발행할 수 있다. 반격·복수·신속 대응·부활을 포함한 Trigger 반응은 후속 행동 큐를 비운 뒤 기존 우선순위와 자격으로 실행한다. `after_turn_settlement`는 기존 턴 정산 경계를 사용한다. 참가 경계를 위한 별도의 브레이크 정산은 없다.

공통 개시 정의는 시나리오에서 활성화하며, 지정한 개시자와 참가 후보, 필요한 인원, 생존·행동 조건 및 스킬 보유를 선택지 구성에 반영한다. 수동 정의의 `select_when`도 기존 선택 계약을 사용한다. 개시자가 행동권을 소비하며 참가 명단의 어느 위치에도 예약될 수 있다. 개시 효과의 예약이 끝나면 참가 순번·인원·인접 참가 ID를 고정한다. 참가 실행 여부가 달라져도 계획은 다시 계산하지 않는다. 참가자의 `ActionTrace.Chain`은 참가 스킬과 원인 사건을 읽는 Trigger에 전달되며 Runtime에서 `chainParticipation`으로 표시된다. 역할별 발동 조건은 콘텐츠가 결정한다. 새 일반 행동 선택은 참가와 반응이 끝난 뒤 다음 턴에서 이루어진다.

마지막으로 예약한 참가 행동의 종료 또는 취소와 피해 사망 정산 뒤, 남은 체인 지속 상태를 제거하고 `ChainFinished`를 개시 행동당 한 번 발행한다. 체인 ID는 개시 행동 ID다. 정상 완료에는 실행된 참가자만 있으며 부분 취소에는 실행과 취소가 섞인다. 전원 취소에도 모든 예약 결과와 완료 사건을 남긴다. 수동 개시기가 조건에 따라 예약을 하나도 만들지 않으면 빈 결과로 완료한다. 실행 자체가 엔진 오류로 중단된 경로는 완료되지 않는다. 취소된 참가자도 예약 결과에 고유 행동 ID를 가지며, 해당 ID로 스킬 사용이나 피해 사건을 발행하지 않는다.

기존에 예약된 후속 행동의 상대 순서는 유지한다. 전체 완료는 마지막 참가 예약 처리 직후이므로 그 뒤에 남은 후속 행동보다 먼저 발행한다. 완료 Trigger가 예약하는 반응도 기존 큐에서 처리되며, 다른 반응과 기존 속도·등록 순서·정산 경계를 따른다. 만다라 추가타는 사용자 관측과 D2 회귀 시나리오에서 모두 전체 체인 뒤에 실행된다. 개별 자동 반응의 세부 순서와 PvP 허용 여부는 실게임 검증이 필요하다.

계승 대상은 다음 참가자가 실행되는 시점의 생존과 입력 계약을 만족해야 한다. 원래 대상 중 하나가 사망하면 계승하는 목록 전체가 취소되며, 앞선 참가자의 새로운 대상은 다음 참가자에게 전달되지 않는다. 입력이 0개인 참가 스킬은 직접 선택 대상을 받지 않으므로 자체 광역 효과를 실행할 수 있다. 명시한 대상 선택자는 참가자의 관점에서 그 시점의 상태를 읽고 참가 스킬의 기존 입력 계약을 통과해야 한다. [체인 선언 문법](DSL_GUIDE.md#체인-공격)

Search·Sweep·SeedAnalysis·ExactAnalysis는 개시만 선택 깊이에 포함하고 참가를 같은 경로의 사건과 상태에 포함한다. 참가 스킬의 확률 판정은 기존 난수 분기로 이어진다. Runtime의 `cpCost`, `available`, 실행 사건의 `actionKind`, `actionId`, `parentAction`이 Native와 WASM에서 같은 계약을 표현한다. 전용 체인 UI는 후속 범위다. [Runtime 계약](RUNTIME_PROTOCOL.md) · [UI 가이드](UI_GUIDE.md)

## 5. 상태 효과를 직접 선언하기

아래 예제는 `open BattleLab.Engine`과 `open BattleLab.Engine.EffectAst`를 사용한다. 예제의 `definition`은 정책과 Trigger를 묶는 지역 함수다.

```fsharp
let definition (policy: StatusPolicy) triggers : StatusDefinition =
    { Policy = policy; Triggers = triggers }

let attackRate = { Stat = AttackStat; Amount = Rate(Rational.ofDecimal 0.2m); Condition = Always }
let boost = definition { StatusPolicy.create "boost" with Modifiers = [ attackRate ] } []
let stun =
    definition { StatusPolicy.create "stun" with BlocksAction = true; Duration = OwnerTurnEnd 2 } []
let stacking =
    definition { StatusPolicy.create "stack" with StackPolicy = AddStacks 5; Modifiers = [ attackRate ] } []

let onHit =
    { Trigger.create "ally-hit" OnAttackHit
        (ForTargets(Target.create Self, ChangeGauge(number 5))) with
        Source = OtherAlly
        Eligibility = { Life = LivingOnly; RequiresAction = false; RequiresCooldown = false } }

let shield =
    definition
        { StatusPolicy.create "shield" with
            Interceptors = [ DamageInterceptor.incoming AbsorbWithStatusValue ] } []

let highest = { Target.create Enemies with RankBy = Some(Attack, Highest); Limit = Some 1 }
let invoke =
    { Trigger.useSkill "call-s1" OnTurnEnded "s1" KeepCooldown with
        Source = OtherAlly
        Targets = Some highest
        Eligibility = onHit.Eligibility }

let invocationStatus = definition (StatusPolicy.create "call") [ invoke ]
```

정의들은 `TriggerEvaluator.compileWithStatuses`의 첫 번째 인수로 넘긴다. 고유 패시브로 붙일 때는 두 번째 인수에 `"owner", onHit`를 넣고, 상태에 종속시키려면 해당 상태의 `Triggers`에 둔다. `ApplyDefined("shield", number 300)`를 `ForTargets` 안에서 사용하면 초기 실드 값 300을 전달한다. 반응으로 직접 사용하는 S1 효과는 선택한 S1과 같은 `BattleRules.Effects`에서 제공한다. 스킬의 대상 재정의를 생략하면 `BattleRules.ResolveTargets`가 실행 시 선택한다. 패시브에서 게이지 변경 등을 실행하고 추가로 스킬을 쓰려면 독립 AST 안에 `InvokeSkill`을 넣는다. 사망 후 스킬을 직접 쓰게 하려면 `Kind = DeathReaction`과 함께 수행자의 `Eligibility.Life = DeadOnly`를 지정한다. 쿨타임 검사를 생략하면서 실행 후 새 타이머를 설정하는 조합도 가능하다.

## 6. C# 경험을 실제 코드에 연결하기

| F# 관용구 | 읽는 방법 |
| --- | --- |
| Record와 Record update | `{ unit with Hp = nextHp }`는 기존 필드를 복사하고 지정 필드가 다른 값을 만든다. C# record의 `with`를 떠올리되 이 엔진의 필드는 기본 불변이다. |
| Discriminated Union과 패턴 매칭 | `BattleProgress`처럼 케이스마다 서로 다른 데이터를 담는다. `match`는 값을 분해하면서 누락된 케이스를 컴파일러가 검토할 수 있게 한다. |
| `Option`과 `Result` | `Map.tryFind`는 `Some` 또는 `None`을 반환한다. `Battle.resume`의 `Error`는 별도의 실패 값을 전달한다. 예외와 nullable 참조의 역할 일부를 명시적인 타입으로 표현한다. |
| `List`와 `Map` | `events :: history`는 앞에 추가한 새 리스트다. `Map.add`는 기존 맵을 바꾸지 않는다. 사건 기록은 마지막에 `List.rev`로 정상 순서가 된다. |
| `List.fold` | `Damage.applyChanges`는 흡수분 하나마다 이전 단위를 다음 단위로 바꾼다. C#의 `Aggregate`와 함께 떠올리면 누산 인수를 찾기 쉽다. |
| 파이프와 함수 합성 | `state |> update`는 결과를 다음 함수에 넘기고 `findStatus state >> Option.isSome`은 나중에 호출할 함수를 만든다. |
| 부분 적용 | `Battle.advanceWithTriggers rules triggers`는 상태 인수만 남은 함수다. `emit rules origin`도 같은 방식으로 사건과 실행 상태를 나중에 받는다. |
| 상호 재귀와 클로저 | `runOperations`와 `runProgram`은 기본 연산과 DSL 실행을 서로 이어 준다. `EffectBatch.Continue`나 호출 대상 재정의는 결정에 필요한 문맥을 캡처한다. `drain`은 후보 처리 이후 단일 꼬리 재귀로 실행 상태를 넘긴다. |

## 7. 확률 분기와 Trace 읽기

```fsharp
let poke = Execute(DealDamage(number 3))
let chancePerEnemy =
    ForEachTarget(Target.create Enemies, TargetChance(percent 30m, poke, TargetSequence []))
let chanceForAll = Chance(percent 30m, ForEachTarget(Target.create Enemies, poke), Sequence [])
let randomEnemies = { Target.create Enemies with RandomOrder = true; Limit = Some 2 }
let chooseTwo = ForTargets(randomEnemies, DealDamage(number 1))
```

`percent 30m`은 입력용 백분율이고 평가 결과는 `3/10`이다. `chanceForAll`은 실행 여부를 한 번 정하고 `chancePerEnemy`는 대상마다 실행 여부를 정한다. `ForEachTarget`은 먼저 목록을 정하고 각 대상의 효과를 순서대로 최신 상태에서 평가한다. `CurrentTarget`은 식에서 해당 대상을 읽는 데 쓴다. `Trigger.Probability = Some(percent 30m)`은 조건과 발동 한도 검사 이후 후보별로 판정한다. 확률 협공은 성공한 Trigger의 독립 효과에서 `FollowUpSkill`을 예약하는 방식으로 구성할 수 있다.

`--random-demo`에서 `DrawsBefore`와 `DrawsAfter`를 비교한다. 후보 3개를 뽑는 첫 판정에서 Seed 0은 범위 밖 표본을 거부해 워드를 두 개 소비한다. 같은 `ActionDecision`을 공격 또는 대기로 재개하면 각 분기가 다른 소비 수를 갖고, 원본 결정의 난수 상태는 그대로 유지된다. [난수 테스트](../tests/BattleLab.Engine.Tests/BattleRandomTests.fs)

## 8. 스탯 기반 피해 실행하기

`Battle.initializeWithDamageStats`에 기존 공격력·방어력과 별도로 단위 ID별 `DamageStats`를 넘길 수 있다. 기존 초기화 함수에서는 치명 확률과 피해 증감 0, 치명 피해 150%, 중립 속성을 기본값으로 사용한다. 장비 등의 조립 결과는 기본 스탯으로 전달하고 전투 중 수치 변화는 상태 Modifier 또는 속성 재정의로 표현할 수 있다.

```fsharp
open BattleLab.Engine
open BattleLab.Engine.EffectAst

let scaledAttack =
    ForTargets(
        Target.create Chosen,
        DealScaledDamage
            { Scaling = StatOf(ActionActor, Defense)
              Multiplier = percent 150m
              BaseBonus = Some(Multiply(StatOf(ActionActor, MaxHp), percent 5m))
              Critical = RollCritical })
```

예제는 기본 피해로 시전자의 방어력 150%와 최대 체력 5%의 합을 사용한다. `Scaling`으로 공격력, 최대 체력 또는 복합 식을 직접 선택할 수 있다. `BaseBonus`는 계수를 곱한 뒤 기본 피해에 따로 더하는 수치다. 예제 계수는 테스트 입력이다.

`RollCritical`은 시전자의 유효 치명 확률을 대상별로 판정한다. `NeverCritical`과 `AlwaysCritical`은 난수 없이 결과를 지정한다. `--formula-demo`에서 같은 피해 ID로 치명타 정책 결과, 수식 중간값과 최종 HP를 확인할 수 있다. 제시된 입력의 정수화 전 피해량은 5937.5이고 요청량은 5937이다. [피해 공식의 근거와 가설](game/DAMAGE_FORMULA.md)

## 9. 상태 부여와 저항 판정 선언하기

`Battle.initializeWithApplicationStats`로 대상별 `ApplicationProfile`을 지정한다. 적용할 정책과 효과를 `Attempt`로 묶고 `ForEachTarget`에서 판정 대상을 지정한다. 아래에서 `poison`은 `Category = Debuff`로 등록한 상태다.

```fsharp
open BattleLab.Engine
open BattleLab.Engine.EffectAst

let poisonAttempt =
    let policy =
        { ApplicationPolicy.create (StatusEffect "poison") with
            Activation = Some (percent 75m)
            ResistanceBonus = Some (number 20) }
    ForEachTarget(
        Target.create Enemies,
        Attempt(policy, Execute(ApplyDefined("poison", number 0))))
```

`ResistanceBonus = Some(number 0)`은 보정 없이 저항을 판정한다. 저항을 건너뛰려면 `None`을 사용한다. `IgnoreImmunity = true`는 면역만 건너뛰며, 대상 제한은 그대로 검사한다. 바깥의 `Chance`가 기본 발동률을 이미 판정했다면 내부 정책의 `Activation`을 비워 둔다. 대상별 판정 안에 `TargetSequence`를 두면 판정을 한 번 공유하고, 효과마다 `Attempt`를 두면 각자 판정한다. `PassedApplication`은 사전 판정을 통과했다는 진단 기록이다. 상태 부여의 실제 결과는 상태 사건에서 읽는다.

기존 `Attempt(policy, ForTargets(Target.create (RoleTarget CurrentTarget), ApplyDefined("poison", number 0)))`는 위의 `Attempt(policy, Execute(...))`로 바꾼다. 기존의 단일 연산 광역 공격은 `ForTargets(target, operation)`을 그대로 사용한다. `ForTargets`가 대상별 수치를 한 스냅샷에서 읽는 동안 `ForEachTarget`은 대상별로 적용을 마치고 다음 대상의 수치를 읽는다. 복합 시퀀스, 조건, 확률과 적용 판정은 `ForEachTarget`에서 쓴다.

다음 두 예제는 F# 컴파일러가 거부한다. `Attempt`의 본문과 `TargetSequence`의 각 항목은 모두 `TargetEffect`여야 한다.

```fsharp
let wrongAttempt =
    let policy = ApplicationPolicy.create (StatusEffect "poison")
    Attempt(policy, ForTargets(Target.create Enemies, ApplyDefined("poison", number 0)))
```

```fsharp
let wrongSequence =
    TargetSequence [ ForEachTarget(Target.create Enemies, Execute(DealDamage(number 1))) ]
```

전체 `When`을 통과한 광역 회복은 시전자가 먼저 회복되어도 남은 대상까지 진행한다. 각 대상에서 현재 상태를 다시 확인하려면 `TargetWhen`을 사용한다. 단일 대상의 `Value`와 `Condition`은 `StatOf(CurrentTarget, Hp)`, `StatOf(ActionActor, Attack)`, `TargetCount(Target.create Enemies)`처럼 대상 외의 정보도 읽을 수 있다. `Execute`의 직접 변경은 현재 대상에 적용된다. `InvokeSkill`과 `FollowUpSkill`은 새 행동을 예약하고, 그 행동의 효과와 적용 판정은 자신의 대상에서 실행된다.

고정값과 비율 보정은 `EffectivenessStat` 및 `ResilienceStat` Modifier에 선언한다. `StatOf(ActionActor, Effectiveness)`를 `DealScaledDamage`의 `Scaling`에 사용할 수 있다. 피해에만 적용할 관통·치명·피해 증가는 `DealScaledDamageWith(scaledSkill, [ BonusPenetration(percent 30m) ])`처럼 식으로 넘긴다. 같은 스탯의 보정을 더한 뒤 관통과 치명 확률을 각각 0~100%로 제한한다.

`--application-demo`에서 다섯 정책을 같은 Seed로 비교한다. `EffectApplicationChecked`의 `Id`와 `RandomDecision`의 판정 종류에 있는 ID를 대조해 어떤 단계에서 워드를 소비했는지 확인할 수 있다. [상태 적용 가설](game/STATUS_APPLICATION.md)

## 10. 상태 부여 시점의 조건을 보존하기

아래 합성 상태는 생존 아군이 있었는지 부여할 때 확인한다. 아군이 이후 사망하거나 부활해도 해당 인스턴스의 결과를 유지한다.

```fsharp
open BattleLab.Engine
open BattleLab.Engine.EffectAst

let snapshotField =
    { StatusPolicy.create "snapshot-field" with
        Duration = OwnerTurnEnd 2
        StackPolicy = RefreshDuration
        ModifierRefresh = RecheckApplicationConditions
        Modifiers =
            [ { Stat = SpeedStat
                Amount = Rate(Rational.ofDecimal -0.9m)
                Condition = OnApplication HasLivingOtherAlly } ] }

let extendField = ForTargets(Target.create Self, ExtendDefinedStatus("snapshot-field", number 1))
```

조건 래퍼 없이 `HasLivingOtherAlly`를 쓰면 매번 최신 전투 상태를 읽는다. 예제의 상태를 다시 부여하면 라이브 조건을 다시 확인한다. `extendField`는 남은 턴만 늘려 기존 결과와 발동 이력을 유지한다. `--modifier-demo`에서 부여, 아군 사망, 재부여에 따른 속도 변화를 확인할 수 있다.

문자열에서 기존 AST를 생성하는 예제와 `modifier_refresh`, `extend_status`의 사용법은 [DSL 가이드](DSL_GUIDE.md)에 있다.

`Scenario.prepare`는 규칙과 초기 상태가 결속된 실행 값을 만든다. `Scenario.advance`가 반환하는 결정에 `Scenario.submit`으로 행동을 제출한다. 원본 `ActionDecision`에 `Battle.resume`을 사용해도 동일한 규칙이 적용된다. [단계별 실행 가이드](SIMULATION_GUIDE.md)

입력 대상 후보는 `ActionDecision.TargetCandidates`로 읽을 수 있다. 후보가 부족하면 스킬을 제외하고, 조건 계산이 실패하면 `InputTargetEvaluationFailed`로 보고한다. 결정에서 후보를 다시 계산하지 않으므로 표시와 제출이 같은 기준을 쓴다. [속성 기반 테스트](PROPERTY_TESTING.md)

## 11. 수정 연습

| 난이도와 할 일 | 확인할 파일과 함수 | 기대하는 테스트 결과 | 단계별 힌트 |
| --- | --- | --- | --- |
| 1. 공격력 버프 비율을 20%에서 25%로 바꾸는 별도 테스트 | [StatusTests.fs](../tests/BattleLab.Engine.Tests/StatusTests.fs), `EffectiveStats.value` | 기본 공격력 100이 유지되고 유효 공격력은 125 | 단일 상태 정의부터 만든다. 같은 단위의 기본값과 유효값을 각각 단언한다. |
| 2. 실드 80이 피해 30을 받은 뒤 제거 조건을 확인 | [DamageTests.fs](../tests/BattleLab.Engine.Tests/DamageTests.fs), `Damage.applyChanges` | 첫 피해 뒤 실드 50, 후속 50 피해에서 `Depleted` 1회 | 첫 결과의 상태를 다음 턴에 넘긴다. HP, 잔량, 제거 사건을 따로 본다. |
| 3. 같은 발동 범위의 아군 적중 두 번에서 한 번만 패시브 예약 | [TriggerTests.fs](../tests/BattleLab.Engine.Tests/TriggerTests.fs), `observeEvent`와 `reserve` | 두 `AttackHit`와 하나의 패시브 실행 | Trigger에 행동당 한도를 준다. 원인 행동 ID를 확인한 뒤 다음 행동에서 다시 발동하는지 본다. |
| 4. 호출 스킬의 기본 대상과 대체 대상을 비교 | [SkillInvocationTests.fs](../tests/BattleLab.Engine.Tests/SkillInvocationTests.fs), `preparePending` | 기본 대상과 대체 대상이 다르고 호출자의 소비 턴 수는 그대로 | `ResolveTargets`의 기본값을 고정한다. 두 호출의 `SkillUsed`에서 대상과 `Kind`를 비교한다. |
| 5. 종료 만료 상태의 갱신과 추가 턴을 한 테스트로 연결 | [SkillInvocationTests.fs](../tests/BattleLab.Engine.Tests/SkillInvocationTests.fs), `applyStatus`와 `tickDuration` | 갱신 턴에는 보존되고 다음 추가 턴 정산에는 만료 | 같은 `ActionDecision`을 두 번 재개한다. 먼저 갱신된 인스턴스 ID와 턴 표지를 확인하고 이후 `Expired` 순서를 검사한다. |
| 6. 분담자가 실드를 소진하는 순간과 그 직전의 발동 이력을 비교 | [DamageTests.fs](../tests/BattleLab.Engine.Tests/DamageTests.fs), `applyDamage` | 원본 `AttackHit`으로 한 번 예약되고 소진 사건에도 그 이력이 보존된다 | 상태 하나에 분담과 흡수를 함께 붙인다. 마지막 공격의 제거 사건을 읽고 초기 상태로 다시 실행해 결과를 비교한다. |

## 전투 입장, AP 및 피해 미산정 접촉

`Battle.prepareEntry`에서 초기 사건과 상태를, `Battle.resume`에서 버스트 검증과 AP 차감을 추적한다. 피해 미산정 접촉은 `EffectEvaluator.operation`의 `MarkUnquantifiedHit`에서 `Battle.apply`와 `TriggerEvaluator`로 이어진다. 실행 순서와 입력은 [단계별 실행](SIMULATION_GUIDE.md#입장-효과와-행동-계약), 문법은 [DSL 가이드](DSL_GUIDE.md#입장-효과와-버스트)에 둔다.

## 합성 만다라 데모

기존 `--status-demo`의 합성 상태는 `OwnerTurnEnd 1`, `SkipHolderGrantTurn`, `RefreshDuration`으로 표현한다. 만다라 Trigger는 대상을 지정하고 공통 S1을 `Reaction`으로 직접 사용한다. 이 스킬 사용은 턴을 소비하지 않는다. 콘솔에서는 행동·쿨타임 검사를 생략하고 기존 타이머를 유지하는 정책과 테스트 피해·게이지 수치를 사용한다. 순위는 엔진의 유효 공격력 기준이고 감속은 아군 생존 조건을 동적으로 평가하는 경로를 사용한다. 부여 시점에 조건을 저장하는 범용 경로는 `--modifier-demo`에서 별도의 합성 상태로 검증한다.

## 상태 기반 버스트 비용과 콘텐츠별 스탯

콘텐츠 DSL의 `battle_type` 및 기본 피해·효과 적용 프로필은 `Content.configure`에서 전투 참가자와 스탯 입력으로 변환된다. 버스트 비용은 `ActionContract.BurstCost`가 현재 상태를 읽어 계산하므로 비용 감면 상태는 행동 선택지 표시와 실제 제출 검증에 함께 적용된다. 효과 저항 실패 이벤트는 `EffectResisted`에서 발생하고 `OnEffectResisted` Trigger로 연결된다. 델타 등록은 이 경계의 사용 사례이며 자세한 가설은 [관측 기록](../content/packs/outerplane/observations/demiurge-delta.md)을 참고한다.
