# BattleLab 외부 DSL

콘솔에서 사용자 정의 시나리오를 실행한다.

```powershell
dotnet run --project src/BattleLab.Console -- --scenario examples/scenarios/basic-battle.battle
```

문법은 괄호로 구분한 이름 있는 폼을 사용한다. 줄바꿈은 공백이며 세미콜론부터 줄 끝까지는 주석이다. FParsec은 각 폼과 원자의 파일 위치를 보존한다. 의미 검증은 중복 선언, 참조, 수치, 실행 범위를 확인한 뒤 전투 구성과 Engine AST를 만든다. 처음 발견한 오류를 파일명·행·열과 함께 보고한다. [FParsec 패키지](https://www.nuget.org/packages/FParsec/1.1.1)

## 전투 객체와 구성

`(combat_tags boss irregular)`는 전투 객체 정의에 필요한 분류를 지정한다. 둘은 함께 선언할 수 있고 기본값은 빈 집합이다. `(combat_tag target boss)`를 대상별 조건이나 필터에 사용한다. 직업과 속성은 각자의 정의를 따른다.
`glicys_underling`은 글리시스의 WG 회복 조건을 위한 하수인 분류다.

`scaled_damage`의 `(ignore_defense)`는 모든 피격자의 방어 계층을 배율 1로 정산한다. `(ignore_defense (highest enemies max_hp))`처럼 결정론적 선택자를 지정하면 피해 계산 직전의 공통 상태에서 선택된 첫 유닛에게만 적용한다. 동률은 기존 선택자 순서를 사용한다. 방어 무시 요청에서 비율 관통과 고정 관통은 방어 계층에 영향을 주지 않는다.

```text
(unit scout
  (stats (speed 100) (max_hp 100) (attack 20))
  (skill shot
    (cooldown 2)
    (effect hit (targets chosen (scaled_damage 1200 roll)))
    (level 2 (cooldown 1) (effect hit (targets chosen (damage 30)))))
  (unlock (equipment charm) shot (effect recovery (targets self (heal 5)))))
(unit dummy (skill wait))
(scenario (seed 42) (max_turns 1)
  (fighter blue-scout scout blue (gauge 100) (hp 70) (equipment charm) (levels (shot 2)))
  (fighter red-dummy dummy red (speed 95) (max_hp 120))
  (act blue-scout shot red-dummy))
```

`unit`은 공유 정의이고 `fighter`는 팀과 인스턴스 ID를 가진다. `stats`는 기본 속도, 최대 HP, 공격력과 방어력을 제공할 수 있다. 참가자 수치가 기본값보다 우선한다. 기본 속도와 최대 HP가 없으면 참가자에게 각각 명시한다. `hp` 기본값은 최대 HP이고, 초기 게이지는 0이다. `effectiveness`, `resilience`, `immunity`, `restriction`, `element`와 피해 관련 스탯도 참가자에 지정할 수 있다. 장비 조건은 입력된 장비 ID를 확인하며 최종 스탯 조립은 호출자가 담당한다.

스킬은 독립적으로 Lv.1에서 시작한다. `level` 블록은 2부터 연속이며 레벨 변경을 순서대로 적용한 다음 일치하는 `unlock (growth N)` 및 `unlock (equipment ID)`를 선언 순서대로 적용한다. `effect ID`는 같은 ID의 효과를 제자리에서 교체하거나 새 효과를 끝에 추가한다. `disable ID`로 효과를 제거하고 `cooldown N`으로 쿨타임을 바꾼다. Trigger도 같은 방식으로 추가·교체하거나 `disable_trigger ID`로 제거한다. 자기 스킬이 실행되지 않는 동안에도 구성에 포함된 Trigger는 전투 중 활성화된다. 다른 Modifier 구성이 필요하면 서로 다른 상태 ID를 선언해 각 효과가 그 ID를 참조하게 한다. 공유 상태 정의의 Modifier 순서는 선언 순서 그대로다.

`act ID SKILL [TARGET ...]`는 스케줄러 순서에 맞춘 명시적 스킬 선택이다. 대상을 지정하지 않은 스킬은 `self` 등 효과 내 선택자를 사용할 수 있다. 행동 가능한 객체의 계획이 비어 있으면 입력 필요 오류를, 다른 객체가 지정되면 순서 불일치 오류를 보고한다. 실제 행동 불가나 사용 가능한 스킬이 없는 턴만 엔진에서 건너뛴다. 턴 한도나 종료 시 소진되지 않은 행동이 있으면 실행 오류를 보고한다.

`(initial_gauge_random on)`은 설정된 각 초기 AG에 독립 균등 0~5%p를 한 번 더한다. `off`와 생략은 기존 초기 AG와 난수 소비를 유지한다. Seed와 Exact는 같은 1%p 간격 유한 격자에서 계산한다. 정산은 인스턴스 ID 순으로 입장 효과보다 앞서고, 이후 기존 AG 및 속도 규칙을 사용한다. 2023 도움말 인용과 2024 가이드의 범위가 다르므로 이 격자와 입장 순서는 개발 가정이다. [#597 합성 검산과 근거](https://github.com/0xc0deab1e/BattleLab/issues/597)

`(battle_mode pvp)`는 PvP 전투 문맥을 선언한다. `(battle_mode pve)`와 생략은 PvE로 해석한다. 모드 프리셋은 해당 모드를 선언하며, CP 상한과 AP 규칙은 독립적으로 설정한다. 이 문맥은 장비 후보나 상대 가설을 재조립할 때도 적용된다.

`(stage_turn_limit 3 settled_turns (defeat_enemies blue) synthetic-763)`은 합성 PvE 콘텐츠의 종료 규칙 예시다. 순서대로 양의 제한 턴 수, 카운트 단위, 판정 목표와 목표 진영, 근거 식별자를 선언한다. `settled_turns`는 양측이 소비한 턴을 후속 효과·사망까지 정산한 뒤 센다. 마지막 허용 턴의 정산에서 목표 진영이 승리하면 성공이다. 상대 승리나 무승부는 각각의 전투 결과를 유지한다. 정산 뒤 전투가 진행 중이면 콘텐츠 제한으로 격파 실패가 확정되며, 추가 승리·사망 사건은 발생하지 않는다. `max_turns`는 별도의 분석 안전 한도다.

## 효과와 상태

`(targets self (spend_hp VALUE))`는 행동자의 HP를 직접 지불하고 `hp_cost_paid`와 `hp_changed`를 남긴다. 성공 뒤 HP가 1 이상이어야 하며 지불할 수 없으면 행동 실행에 오류를 반환한다. 스킬 사용 가능 조건에는 `select_when`으로 필요한 HP를 지정할 수 있다. 이 비용에는 실드, 피해 감소, 피해 분담 및 공격 반응을 적용하지 않는다.

`(has_shield ROLE)`과 `(shield_remaining ROLE)`은 현재 남은 흡수 용량을 읽는다. `event_absorbed_damage`는 실드 흡수 사건의 개별 흡수량 또는 피해 결과의 총 흡수량이다. `event_hp_lost`는 정량 피해 사건의 HP 손실이다. `(event_attack_defeat)`는 공격 피해로 발생한 사망 이벤트를 식별한다. `total_damage`와 `total_hp_lost`는 지정된 범위의 정산량을 합산하며, 그 범위에 비정량 접촉이 하나라도 있으면 `UnquantifiedDamageInScope`로 종료한다. 방어에 의해 손실이 0으로 정산된 정량 요청은 0으로 집계한다.

`(raise_all_cooldowns configured TURNS)`는 쿨타임이 양수로 정의된 선택 가능 스킬을 늘린다. `active`는 그중 현재 쿨타임이 진행 중인 스킬에 한정한다. 기본기와 비선택 스킬은 제외한다. 예약은 기존 실행 시점 자격 검사를 따른다. `(each chosen (attempt cooldown_increase ...))` 안에서 사용하면 기존 활성화·저항·면역 정책을 대상당 한 번 적용한다.

- 효과 선택자 `(chosen_plus (highest enemies speed))`는 지정 목록을 앞에 두고 결정론적 내부 후보에서 지정 ID를 제외한 뒤 내부 개수 제한을 적용한다. 동률은 후보 순서이며 바깥 생존 필터를 다시 적용한다. 입력 정책에서는 사용할 수 없다.
- `(targets SELECTOR OP)`는 하나의 연산을 같은 스냅샷에서 평가한다. `(each SELECTOR EFFECT ...)`는 대상별로 순차 실행한다. 선택자는 `self`, `chosen`, `allies`, `other_allies`, `enemies`, `previous` 및 `(limit SOURCE N)`, `(highest SOURCE STAT)`, `(random SOURCE N)`이다.
- `(sequence EFFECT ...)`, `(when CONDITION EFFECT)`, `(chance RATE THEN ELSE)`를 전체와 단일 대상 범위에서 각각 사용할 수 있다. `each` 안의 새 `targets`나 `each`는 의미 오류다. `(attempt STATUS RATE normal|ignore check|ignore EFFECT)`는 단일 대상에만 사용한다. 기본 발동률을 이미 검사했다면 `RATE`에 `skip`을 쓴다.
- 연산은 `damage`, `scaled_damage FACTOR OUTCOME`, `heal`, `gauge`, `apply STATUS [VALUE]`, `remove STATUS`, `extend_status STATUS TURNS`, `extra_turn`, `invoke SKILL SELECTOR`를 지원한다. 호출과 협공은 현재 대상 객체를 수행자로 하는 별도 행동을 예약한다.
- 값은 십진수와 분수, 백분율, `(stat actor|owner|target STAT)`, 전위 산술 `(+ A B)` 등을 지원한다. `target`은 단일 대상 범위에서 읽는다. 조건은 수치 비교, `alive`, `has_status`, `event_status`, `and`, `or`, `not`이다. 확률과 비율에서 `30%`는 3/10이고, 게이지에서 `30%p`는 30이다. 십진 입력은 정밀도를 넘으면 거부한다.
- `(trigger ID EVENT SOURCE BATTLE_LIMIT EFFECT)`는 상태, 스킬 또는 `(passive TRIGGER)`에 등록한다. `turn_started`, `turn_ended`, `attack_hit`, `status_applied`, `status_duration_extended` 등 Engine 사건을 사용할 수 있다. 주체는 `owner`, `any`, `ally`, `other_ally`, `enemy`다. 상태 Trigger는 상태 인스턴스의 발동 이력과 현재 보유자 문맥을 사용한다.

```text
(status field
  (duration owner_turn_end 2)
  (stacking refresh_duration)
  (modifier_refresh recheck_application_conditions)
  (modifier speed rate -90% living_other_ally on_application)
  (modifier defense flat 5 always dynamic)
  (trigger elapsed status_duration_extended owner 1 (targets self (gauge 25%p))))
```

`duration`은 `owner_turn_start` 또는 `owner_turn_end`를 쓴다. 생략하면 영속 상태다. 그 밖에 `category`와 `dispellable`을 지정할 수 있다. `dynamic`은 기존 조건을 쓰고 `on_application`은 `OnApplication`으로 감싼다. `recheck_application_conditions`는 `refresh_duration`에서만 유효하다. 기본값 `keep_application_conditions`는 기존 결과를 유지한다. `add_stacks`는 결과를 유지하고 `replace`와 `independent`는 새 인스턴스에서 평가한다. `extend_status`는 동일 ID의 유한 지속시간 인스턴스 전체를 연장하는 `ExtendDefinedStatus`로 변환한다. `apply`는 상태의 재부여 정책을 사용한다. [엔진 가이드](ENGINE_GUIDE.md)

미지원 폼은 의미 오류다. 자원별 구문과 전투 경계는 아래의 개별 계약에 따른다. 더 많은 예제는 [시나리오 폴더](../examples/scenarios)에 있다.


## 행동 선택과 콘텐츠 결합

`(event_resolved_advantage)`는 현재 Trigger 사건에 연결된 피해 요청이 실제로 상성 우위 배율을 사용했으면 참이다. `attack_hit`에서 각 피해 대상의 계산값을 읽는다. 기본 상성과 강제 우위를 모두 반영하며, 광역은 대상별로 다를 수 있다. `skill_used`, 고정 피해, 비정량 접촉, DoT와 분담 피해에는 해당 상성 판정이 없다. 자동 행동의 피해는 그 행동의 실행자와 피해 대상에 귀속된다. `(element_advantage ACTOR TARGET)`은 평가 시점의 두 유닛을 읽는다.

`(skill_class attack)` 또는 `(skill_class non_attack)`을 스킬에 선언하면 `SkillUsed`와 해당 행동의 트리거에서 `(event_skill_class attack|non_attack)`으로 읽을 수 있다. 생략한 스킬은 미분류 상태다. `(event_area)`는 실제 선택된 스킬·버스트의 피해 정책이나 정량 피해 요청에 설정된 광역 여부를 읽는다. 대상 수와 피해량은 분류에 영향을 주지 않는다.

마법사의 부적(10209)은 선택한 광역 공격 종료 시 AP를 행동당 한 번 지급한다. GV 1.11.802의 6성 값은 +0에서 AP 30, +10에서 AP 39다. 광역 공격은 적이 하나 남았을 때도 해당한다. 원본의 전체 적 공격 조건에서 자동 S1·추가 스킬·반격·협공·체인의 자격은 확인되지 않아 해당 범위를 조립 경고에 남긴다. [GV802 패시브](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/multi-tier-passives.json) · [공개 장비 설명](https://outerpedia.com/equipment/mages-charm)

`(event_basic_skill)`은 사건의 원인 행동이 행동자의 기본 스킬을 실행했는지 읽는다. 전투 정의는 1번 슬롯의 선택 가능 스킬을 기본 스킬로 삼으며, 1번 슬롯이 없으면 첫 선택 가능 스킬을 사용한다. 별도 협공 스킬, 스킬을 실행하지 않는 효과, 원인 행동이 없는 사건에서는 거짓이다. 행동 종류와 버스트 단계는 각각 `event_action_kind`와 `event_burst_level`로 확인한다.

`(input_targets SELECTOR COUNT)`를 스킬에 선언하면 선택 대상의 개수와 유효 대상을 확인한다. 선택자는 결정 시점에 빈 사용자 입력으로 평가한다. 중첩 선택자·조건·값에서도 `chosen`, 이전 대상, 무작위 선택, 사건 및 상태 인스턴스 문맥에 의존하는 표현을 거부한다. 후보 자신의 스탯과 상태를 읽는 필터는 지원한다. 결과가 비어 있으면 정상적인 후보 부족이고, 동적 조건 평가 오류는 스킬과 수행자 ID를 가진 `InputTargetEvaluationFailed`로 보고한다. 대상이 필요 없는 스킬은 `(input_targets none)`을 사용한다. `(input_targets unrestricted)`와 생략은 기존 제한 없는 정책이다. 강화 및 `unlock`에서도 같은 폼으로 정책을 바꿀 수 있다. 생략 시 기존 파일을 위해 살아 있는 고유 ID를 입력으로 받는다. 대상 입력 계약과 효과의 `targets`·`each`는 별도로 사용한다. 쿨타임 때문에 선택지에 없는 스킬을 지정하면 스킬 오류를 반환한다.

`disable`과 `disable_trigger`는 적용되는 구성 단계에서 존재하는 ID를 요구한다. 교체는 기존 위치를 유지한다. 제거 후 같은 ID를 다시 추가하면 목록의 끝에 들어간다. 기본 효과·Trigger ID의 중복과 구성 완료 후 Trigger ID 충돌을 검사한다.

```powershell
dotnet run --project src/BattleLab.Console -- --scenario examples/scenarios/guard.battle examples/content/guard.battle
```

`Dsl.loadMany [(fileName, source); ...]`에 하나의 시나리오와 필요한 콘텐츠 문서를 전달한다. 모든 문서의 구문을 먼저 분석한 뒤 상태와 유닛 이름을 결합하고 참조를 해석한다. 의미 오류 위치는 그 구문을 작성한 문서에 속한다. 파일 읽기는 콘솔에서 처리한다.

## 확장 문법

| Engine 기능 | 범위와 DSL 표기 |
| --- | --- |
| 상태 수명·차감 | 지원. `(duration permanent)`, `(duration until holder_died)`, `source_died`, `holder_revived`, `(duration_tick skip_holder_grant_turn)` 또는 `tick_on_boundary`. |
| 은신 | `(stealthed true)` 상태의 생존 적에게 비은신 생존 아군이 있으면 attack 단일 입력과 자유 입력의 직접 후보에서 제외한다. 전체 공격 및 비공격은 유지한다. 자동 추가 대상, 고정 후 재선택, 명시적 복수 입력에 새 제한을 두지 않는다. 도발과 충돌하면 기존 후보 불일치 오류를 유지한다(실게임 미관측). |
| 상태 정책 | 지원. `(blocks_action true)`, `(turn_start_damage 8)`, `(element fire)`, `(immunity debuff STATUS gauge_reduction cooldown_increase buff_dispel)`. |
| 피해 Interceptor | 부분 지원. `(interceptor incoming 10 (shield))`, `(retain_hp 1)`, `(scale 50%)`, `(add -4)`, `(block)`, `(interceptor other_ally_incoming 10 (share 1/4))`, 수신 피해의 [턴 공유 예산](#수신-피해의-턴-공유-예산). 선택 조건은 `(critical true)`, `(attack_hit true)`, `(minimum 10)`, `(kind attack)`, `(basis fixed\|formula\|shared)`이며 모두 충족해야 한다. |
| 피해·부활 | 지원. `(additional_damage VALUE)`, `(profile_damage KIND HIT CRITICAL LETHAL VALUE)`, `(revive HP)`, `(scaled_damage FACTOR OUTCOME OPTIONS...)`. |
| 쿨타임 | 지원. `set_cooldown`, `raise_cooldown`, `lower_cooldown`은 스킬 ID와 턴 값을, `clear_cooldown`은 ID를 받는다. 선언 위치의 유닛 정의에서 스킬 ID를 검사한다. |
| 적용 판정 | 부분 지원. 상태 ID 또는 `(status ID)`, `gauge_reduction`, `cooldown_increase`, `buff_dispel`, `buff_steal`을 판정 종류로 사용한다. `(bonus VALUE)`로 저항 보정, 본문 앞에 `(life living\|dead\|any)`와 `(when CONDITION)`을 지정할 수 있다. 강탈은 명시 판정과 `steal_all_buffs` 등 별도 효과를 조합한다. |
| 예약 행동 | 부분 지원. `(invoke ID SELECTOR)`, `(follow_up ID SELECTOR)`, Trigger의 `(use_skill ID keep\|effect\|(set N))`. 호출된 행동은 자기 문맥에서 실행한다. 협공 예약은 결정적 선택자만 허용한다. 동적 수행자가 스킬을 보유하지 않으면 실행 전에 오류를 반환한다. 별도 대상을 고르는 호출도 기본 입력 계약을 적용한다. 특수 효과로 계약을 바꾸려면 `(invoke SKILL SELECTOR replace_contract)` 또는 Trigger의 `(targets SELECTOR) (target_contract replace)`를 명시한다. 대상 입력이 없는 스킬은 `(invoke SKILL)`로 호출할 수 있다. |
| Trigger | 지원. Engine 사건 이름을 snake_case로 쓴다. 한도는 기존 정수, `unlimited`, `(per_battle N)`, `(per_action N)`, `(per_action_target N)`, `(per_turns owner\|ally\|enemy\|all TURNS N)`이다. 효과 앞에 `target`, `targets`, `when`, `probability`, `owner_life`, `requires_status`, `eligibility LIFE ACTION COOLDOWN`, `kind reaction\|counter\|death_reaction`, `performer`, `boundary after_action\|after_turn_settlement`를 지정한다. |
| 값과 대상 | 부분 지원. `(life SELECTOR dead)`, `(where SELECTOR CONDITION)`, `(lowest SELECTOR STAT)`, `(role event_source)`, `(single SELECTOR)`, `(hits previous\|action)`, `target_count`, `base_stat`, `hp_ratio`, `hits`, `distinct_hits`, `total_damage`, `total_hp_lost`, `if`, 상태·사건 값과 `owner`, `event_source`, `event_target`, `status_source` 참조를 지원한다. 순수 계산에서는 무작위 선택을 거부한다. |

상태의 `(received_attack_multiplier PERMILLE)`은 해당 상태가 있는 피격자의 `scaled_damage`에 적용하는 별도 배율이다. 1000 이상을 받으며 적용 가능한 배율 중 가장 높은 값 하나를 합산 피해율 뒤에 곱한다. 기존 `(marked)`의 1150‰도 같은 선택에 참여한다. 고정 피해와 DoT에는 각자의 정산 경로를 사용한다.

게이지 산술에서 `(+ 10 30%p)`는 40이고 `(* 40%p 50%)`는 20이다. `30%`나 `(+ 10 30%)`는 게이지로 사용할 수 없다. 분수와 백분율을 정확한 Rational로 계산하며, 정적 산술에서 분모가 0이면 의미 오류를 반환한다. 상태에 의존하는 오류는 엔진 실행 오류를 보고한다.

속도 상태는 `(modifier speed lost_hp_base_speed_rate 500/1000 always dynamic)`로 현재 잃은 HP에 비례한 값을 기존 스탯 보정 뒤에 더할 수 있다. 수동 전투 입력에서는 초기 속도, 조립 입력에서는 유닛 정의의 기본 속도를 계수의 기준으로 사용한다. 조립 입력에서 기본값이 없으면 이 보정의 기여는 0이다. 유리수로 계산하고 이미 쌓인 게이지를 변경하지 않는다.

## 수신 피해의 턴 공유 예산

`turn_budget` Interceptor는 일반 턴 또는 추가 턴 전체에서 보유자의 수신 피해를 제한한다. 연계 행동의 깊이와 행위자가 달라도 같은 턴 정산에 속하면 같은 수신자 예산을 사용한다. 동일한 정책을 여러 상태가 부여해도 해당 수신자에게 예산을 한 번 적용한다. `TurnAcquired` 경계에서 턴별 사용량을 새로 계산한다.

`(interceptor incoming PRIORITY (request_cap AMOUNT) CONDITIONS...)`는 피해 공유 후 수신자에게 남은 요청을 실드 흡수와 턴 피해 예산 전에 제한한다. `(chain true|false)`는 원인 행동이 체인 개시 또는 체인 참가인지 읽고, `(has_action true|false)`는 원인 행동의 존재를 검사한다. 독립적인 상태 틱에는 원인 행동이 없다.

```lisp
(status shared-budget
  (interceptor incoming 0
    (turn_budget 45% hp_loss (cap attack additional shared) (consume attack additional shared))))
```

상한은 수신자의 최대 HP에 비율을 곱한 뒤 정수 아래로 버린 값이다. 분담 뒤 최종 수신자별로 계산한다. `hp_loss`는 실드 뒤 상한을 적용하고 실제 HP 손실만 차감한다. `hp_and_shield`는 실드 앞에서 상한을 적용하고 실제 실드 흡수 및 HP 손실을 차감한다. `cap`은 상한을 적용하는 피해 종류, `consume`은 예산을 차감하는 피해 종류로 두 목록을 독립 지정한다. `periodic`은 틱과 DSL의 DoT 폭발을 모두 포함한다. `consume`에만 추가하면 해당 피해는 통과하며 이후 타격의 잔여 예산을 줄인다. 막힌 양은 `DamageResolved.Blocked`에 포함된다. 0 피해여도 피해 정산 및 해당 공격의 접촉 사건을 기록한다.

`(attack_contact_charges true)` 상태는 `(apply STATUS COUNT)`의 양의 정수를 초기 스택 수로 저장한다. 적 스킬 한 행동의 직접 공격 접촉을 받을 때 행동 효과 정산 후 1회 소진한다. 0 피해 접촉도 포함하며 다단·추가 접촉은 같은 행동에서 한 번만 차감한다. `(modifier final_damage_reduction flat AMOUNT non_basic_skill dynamic)`은 기본기를 제외한 스킬 정량 피해의 수신자 최댓값 후보를 추가한다. `(stacking replace_per_source)`는 같은 상태의 동일 출처만 교체한다.

산타 걸프렌드 루나의 콘텐츠는 C18을 사용하며 DoT 틱과 상태이상 폭발(저주·중독·화상 등)은 `periodic`으로 분류되며 상한과 예산 차감에서 제외한다. 실드 제외의 `hp_loss`, 내림 및 실제 추가 턴 경계는 미확인이다. [산타 콘텐츠 관측](../content/packs/outerplane/observations/santa-sweetheart-luna.md) · [C18 합성 재현 입력](../examples/scenarios/shared-turn-budget.battle)

`(only_living_battle_type defender)` 수신 피해 조건은 피해 정산에 사용되는 상태에서 상태 보유자가 자기 진영의 유일한 생존 방어형인지 확인한다. 청운의 꿈 엠버는 이 조건과 산타의 예산 방식을 사용한다. 턴 공유와 조건 재평가 시점은 개발 모델이다. [엠버 콘텐츠 관측](../content/packs/outerplane/observations/summer-knights-dream-ember.md)

## 상태 정의와 동일성

### 공격 상성 우위

상태에 `(attack_element_advantage all)` 또는 `(attack_element_advantage light dark)`를 선언한다. `all`은 불·물·땅·빛·어둠을 대상으로 하고 속성이 없는 `neutral`에는 기본 상성을 적용한다. 목록 문법은 다섯 속성 중 하나 이상을 받는다. 여러 상태가 활성화되어 있으면 대상 목록의 합집합을 사용한다. 기본 우위와 강제 우위가 겹쳐도 기존 우위 배율은 한 번 적용한다.

공격을 실제 수행하는 유닛의 활성 상태와 각 대상의 현재 유효 속성으로 판정한다. 이 규칙은 `scaled_damage`와 `(element_advantage ATTACKER TARGET)`에서 같다. 속성 자체와 `element_is`는 기존 값을 사용한다. 일반 공격과 반격·협공·추가타에 같은 규칙을 적용하며 광역 공격은 대상마다 계산한다. 피해 리터럴, 고정 추가 피해, 지속 피해, 비정량 접촉은 기존 정산을 사용한다. 명중·치명·약화 적용 등 별도의 유리 상성 부수 효과는 관측 범위 밖이다.

상시 패시브는 해제 불가 영구 상태를 입장에서 부여한다. 성장 패시브는 해당 스킬의 `unlock`에 입장 트리거를 등록한다. 아래 두 트리거는 각각 상시 우위와 성장 5 이상 조건의 독립 예제다. 일시적 효과에는 원하는 `duration`과 부여 경계를 사용한다. 상태가 해제되거나 만료되면 다음 판정부터 남은 상태 또는 기본 상성을 사용한다.

```lisp
(status all-element-edge (dispellable false)
  (attack_element_advantage all))
(status light-dark-edge (dispellable false)
  (attack_element_advantage light dark))

;; 상시형 유닛 정의 내부
(passive (trigger grant-edge entered_battle owner 1
  (targets self (apply all-element-edge))))

;; 성장형 유닛 정의 내부. strike는 그 유닛의 기존 스킬 ID
(unlock (growth 5) strike (trigger growth-edge entered_battle owner 1
  (targets self (apply light-dark-edge))))
```

`(event_status_end expired|dispelled|forced|depleted|source_death|end_condition|inverted|detonated|transferred|replaced)`는 종료 이유를 판별한다. 교체는 `status_replaced` 트리거에서, 나머지는 `status_removed` 트리거에서 읽는다. `ended_status_value`, `ended_status_stacks`, `ended_status_turns`는 제거되거나 교체된 인스턴스의 스냅샷을 읽는다. 턴 수는 유한 상태에만 존재한다. 보유자 사망이나 부활 시 종료는 기존 `end_condition` 이유를 사용한다.

`(semantic_group GROUP)`은 상태의 의미군을 선언한다. `(has_status_group UNIT GROUP)`으로 조회하고, `(innate_immunity (group GROUP))` 또는 상태·참가자의 `(immunity (group GROUP))`으로 적용 면역을 선언한다. 의미군은 상태 ID, 강화/약화 범주 및 주기 피해의 family와 독립이다. 적용은 기존 `attempt` 경로의 저항·면역 설정을 따른다. 기존 `has_status` 및 `dot_count`는 각각 ID와 주기 피해 family를 읽는다.

`(lethal_recovery 30%)`는 피해로 HP가 0인 보유자를 사망 정산에서 최대 HP의 30%로 복귀시키는 상태 옵션이다. 비율은 0% 초과 100% 이하이며 내림 후 최소 1 HP를 적용한다. 복귀 시 가장 오래된 유효 인스턴스 하나를 `depleted`로 소비하며 `HpChanged`에 0에서 복귀 HP로의 변화를 기록한다. 확정 사망 횟수와 `death`·`revival` 트리거는 이 복귀로 발생하지 않는다. `block_revival` 피해에서는 상태를 소비하지 않고 사망을 확정한다. 직접 `(defeat CAUSE)`는 기존 확정 사망 경계를 따른다.

`(blocks_survival_effects true)`는 보유자가 HP 회복, 실드, 불사, 무적, 소생, 부활을 받지 못하도록 한다. 실드(`shield`), 불사(양수 `retain_hp`), 무적(`block`), 소생(`lethal_recovery`)을 제공하는 상태는 ID와 범주에 관계없이 적용·복제·이전 시 제한된다. 보유 중 이미 존재하는 해당 피해 개입과 소생도 효력을 내지 않는다. 제한된 보유자의 `shield_remaining`은 0이며 `has_shield`는 거짓이다. 효과 적용 시도에서는 면역 무시와 별도로 대상 제한을 판정한다. 부활 효과와 부활 허용을 요구하는 예약 행동은 기존 부활 시도 차단 사건을 사용한다. 일반 강화, AP·CP 회복 및 일회 형태 전환의 HP 복원은 각각의 정산을 따른다.

`(invert_buff BUFF DEBUFF [VALUE])`는 해제 가능한 가장 오래된 명시 ID의 Buff를 대응 Debuff로 바꾼다. 신규 Debuff의 부여자와 중첩은 일반 적용 정책을 따른다. 제거와 적용이 완료된 상태를 후속 반응이 읽으며 제거 이유는 `Inverted`다. 조건부 적용과 면역·저항이 필요하면 `(each chosen (attempt (status DEBUFF) ... (invert_buff BUFF DEBUFF)))`로 선언한다. 판정이 실패하면 원래 Buff가 유지된다. 적용할 반전 쌍은 DSL에서 지정한다.

`(extend_debuffs TURNS)`와 `(shorten_buffs TURNS)`는 각각 유한 약화 효과와 유한 강화 효과의 잔여 기간을 변경한다. 버프 잔여 기간이 0에 도달하면 만료로 기록한다. 유지되는 인스턴스는 기존 부여자, 수치, 스택과 종료 조건을 보존한다.

`(apply_for STATUS TURNS [VALUE])`는 유한 상태 정의를 적용하면서 초기 잔여 기간을 양수 턴 수로 지정한다. 갱신 또는 스택 증가에도 지정 기간을 사용한다. 기존 틱 경계와 적용 턴의 틱 정책은 정의를 따른다. 영구 또는 사건 종료형 상태에는 사용할 수 없다.

`(block_buffs new refresh stack extend)`는 보유자에게 차단할 강화 변경을 지정한다. 인수는 필요한 항목만 선택한다. [적용 정책](game/STATUS_APPLICATION.md#면역과-직접-적용)

`(periodic_damage FAMILY BOUNDARY BASIS FACTOR EVALUATION STACKING [LAYERS...])`는 상태 인스턴스의 지속 피해를 정의한다.

- `BOUNDARY`는 `owner_turn_start` 또는 `owner_turn_end`다. 시작 틱은 기존 시작 만료 처리 및 리터럴 피해 뒤에 실행한다. 종료 틱은 `turn_ending` 반응 이후, 종료 만료 전에 실행한다.
- `BASIS`는 `(fixed AMOUNT)`, `value`, `remaining_turns`, `source_attack`, `source_max_hp`, `holder_max_hp`다. `FACTOR`는 퍼밀이다. `once` 또는 `per_stack`으로 인스턴스 스택의 영향을 선택한다.
- `dynamic`은 틱 시점 스탯을 읽는다. `snapshot`은 새 인스턴스 부여 시점 스탯을 기록하며 같은 인스턴스 갱신으로 교체되지 않는다. 수치, 잔여 기간, 스택은 항상 틱 시점 인스턴스를 읽는다.
- `defense`, `pierce`, `reduction`은 옵션이다. 생략한 계층에는 0을 사용한다. 피해는 실제 부여자에게 귀속되며 공격 접촉을 발생시키지 않는다. 계열명은 명시적 분류이고 타이밍, 계산, 스냅샷 정책은 효과별로 선택한다. 게임의 DoT별 계수와 피해 상한 소비는 관측이 필요하다.
- `(explode_dot (status ID) MULTIPLIER keep|consume [SHORTEN])` 또는 `(explode_dot (family ID) MULTIPLIER keep|consume [SHORTEN])`은 선택된 인스턴스만 즉시 정산한다. `SHORTEN`으로 잔여 기간을 먼저 줄이며 0이면 만료한다. `MULTIPLIER`는 DoT 계산 결과에 적용하는 퍼밀 배율이다. `consume`이면 요청 후 인스턴스를 `Detonated`로 제거한다. 피해 차단과 소비는 별개다.
- 선택자에 `from ROLE`을 붙이면 해당 유닛이 부여한 인스턴스로 범위를 좁힌다. 예를 들어 `(explode_dot (family fire from actor) 1000 keep)`은 행동자가 부여한 화상 계열만 정산한다. `(dot_count ROLE FAMILY [SOURCE_ROLE])`은 현재 활성 인스턴스 수를 읽으며 내부 스택을 별도로 세지 않는다.
- `(interceptor incoming 0 (scale 150%) (dot_family fire) (source status_source))`는 그 Interceptor 상태의 부여자가 건 화상 계열의 틱과 폭발 피해를 피해 정산 단계에서 증폭한다. `source` 조건을 생략하면 모든 부여자에 적용한다. 개별 상태가 없는 단발성 `dot_damage`에는 지정된 계열이 없다. 갱신, 스냅샷, 틱과 폭발의 순서는 그대로 적용된다. 실제 게임의 증폭 수치와 누적 방식은 개별 관측이 필요하다.
- `(interceptor enemy_incoming 0 (scale 150%) (dot_family bleed) (source ally_of_holder))`는 보유자가 생존하는 동안 그 진영이 부여한 출혈 계열이 적에게 주는 피해를 증폭한다. `ally_of_holder`에는 보유자 자신이 포함된다.

`(steal_buff STATUS)`는 선택 대상의 해당 ID 중 가장 오래된 해제 가능 강화 인스턴스를 행동자에게 옮긴다. 양쪽이 살아 있고 행동자에게 동일 ID가 없으며 신규 강화가 허용되어야 한다. 이동 전후의 상태를 원자적으로 반영하며 부여자, 수치, 남은 기간, 스택, 인스턴스 ID와 발동 이력을 보존한다. 제거 이유는 `Transferred`이고 적용 시점 Modifier를 다시 평가하지 않는다. 기존 인스턴스와의 병합 정책은 게임 관측이 필요한 별도 동작이다.

`(steal_random_buffs COUNT)`는 해제 가능한 강화 ID 중 이미 소유한 ID를 제외하고 균등 비복원 추출한다. 동일 ID가 여러 개 있으면 가장 오래된 인스턴스가 대표한다. 예를 들어 `(targets chosen (steal_random_buffs 2))`는 최대 두 ID를 추첨하며 각 이전은 `steal_buff`와 같은 수명·스택·부여자 계약을 따른다. 강화 불가로 차단된 선택도 추첨 횟수에 포함하며 원본은 유지한다. 확률 분석에서는 각 유효 선택을 분기한다. 실제 게임의 ID별 가중치, 다중 인스턴스 가중치 및 차단 시 재추첨 여부는 관측이 필요하다.

`(targets chosen (steal_all_buffs))`는 실행 시점에 각 대상에서 해제 가능한 강화 ID를 찾는다. 대상별로 같은 ID의 가장 오래된 해제 가능 인스턴스를 기준으로 오래된 순서대로 `steal_buff`의 이전 정책을 적용한다. 행동자가 이미 보유한 ID, 해제 불가 강화, 신규 강화 차단으로 이전에 실패한 인스턴스는 원래 보유자에게 남는다. 후보가 없으면 상태 변경이 없고 후보 선택은 난수를 소비하지 않는다.

`(transfer_buffs COUNT)`와 `(transfer_all_buffs)`는 살아 있는 적 대상의 해제 가능한 강화 인스턴스를 전이한다. `COUNT`는 0 이상의 정수이며 후보에서 최대 그 수만큼 균등 비복원 추첨한다. 전체 전이는 인스턴스 ID 순서로 처리한다. 각 인스턴스마다 행동자를 포함한 생존 아군 전체에서 수신자를 균등 추첨한다. 확률 실행은 강화와 수신자 추첨에 기존 Seed/Exact 결정을 사용한다.

출처의 면역은 검사하지 않으며 수신자가 없거나 강화 수신이 제한되어도 `Transferred` 사유로 원본을 제거한다. 수신자가 같은 강화 ID를 갖고 있으면 그중 가장 많이 남은 지속시간과 비교한다. 턴 제한이 없으면 유한 기간보다 길고, 동률은 수신자의 기존 강화가 우선한다. 전이가 이기면 비교한 인스턴스만 교체한다. 기존 인스턴스끼리 기간이 같으면 가장 오래된 인스턴스와 비교한다. 전이된 인스턴스는 ID·원래 부여자·값·스택·남은 기간·발동 이력·적용 시점 수정자를 보존한다. 보유자 턴의 지속시간 차감은 기존 부여 턴 정책을 따른다.

발동률·저항이 필요한 경우 `(each chosen (attempt buff_steal 50% normal check (steal_all_buffs)))`처럼 대상당 한 번의 적용 판정을 별도로 선언한다. 저항을 무시하려면 `normal` 자리에 `ignore`를 쓴다. 상태의 `(immunity buff_steal)`은 면역을 검사하는 강탈 판정을 차단한다.

2026-06-16 공식 패치 노트는 풀장의 트릭스터 레지나 S2의 전부 강탈과 최대 레벨의 저항 무시를 명시한다. Outerpedia는 에델바이스 S3의 단일 대상 조건을 설명한다. 실게임에서 동일 ID가 중복되거나 이전이 충돌하는 경우의 처리와 난수 판정 단위는 미확인이다. 해당 경계의 테스트는 합성 엔진 계약을 검증한다. [공식 패치 노트](https://annoucements.outerplane.vagames.co.kr/2026/06/15/0616pne/) · [Outerpedia 에델바이스](https://outerpedia.com/characters/edelweiss#skills)


`(copy_buffs [TURNS])`는 행동자의 활성 Buff를 대상에게 복제한다. 앞선 효과로 부여한 Buff도 복제 시점에 포함한다. 복제본은 원본의 수치, 스택, 부여자 및 적용 시점 Modifier 판정을 보존하고 새 인스턴스 ID와 빈 발동 이력을 갖는다. 기간을 생략하면 원본의 잔여 기간을 사용한다. 기간을 지정하면 유한 상태만 그 기간으로 복제한다. 동일 ID가 이미 있는 경우 독립 중첩 상태만 추가한다. 신규 강화 차단은 원본과 기존 대상 상태를 보존한다.

현재 상태 ID는 정의 조회와 보유자의 중첩 그룹에 함께 쓰인다. 개별 인스턴스 ID는 발동 제한 이력과 부여 시점 Modifier 평가를 식별한다. 같은 효과의 수치 변형을 다른 상태 ID로 만들면 두 정의가 공존할 수 있다.

향후 계열 ID를 도입하려면 중첩 판단을 정의 조회에서 분리하고 교체, 기존 유지, 강한 효과 우선, 공존, 기간 갱신 정책을 명시해야 한다. 정의 ID로 조회하는 면역·해제·상태 조건이 계열을 대상으로 할 수 있는지, 교체 시 인스턴스 발동 이력과 Modifier 스냅샷을 어떻게 처리할지, 피해 Interceptor와 Trigger가 어느 정의를 따를지부터 결정해야 한다. 현재는 기존 상태 저장과 동작을 유지한다.

## 빌더와 콘텐츠 조회

빌더는 DSL의 단일 `scenario` 문서를 생성하고, 별도 콘텐츠 정의 문서와 함께 기존 검증·실행 경계에 보낸다. 현재 편집기를 바꾸지 않고 실행할 수 있으며 생성 DSL을 직접 열어 편집할 수도 있다. 콘텐츠만 있는 문서도 조회할 수 있다. [시나리오 빌더 가이드](SCENARIO_BUILDER_GUIDE.md)

등록 정의는 [콘텐츠 라이브러리](CONTENT_LIBRARY_GUIDE.md)의 Manifest에 선언한 의존성 문서와 함께 전달된다. 실제 스탯과 효과는 기존 DSL에서 컴파일하며 강화·성장·장비 조건은 기존 콘텐츠 구성 순서를 따른다.

유닛은 `(element light)`와 같은 기본 속성 및 `(innate_immunity STATUS_ID ...)`로 등록 상태에 대한 고유 면역을 선언할 수 있다. 참가자가 속성을 지정하면 그 값을 사용하고, 참가자에게 지정된 면역은 정의의 면역과 합친다. `(lower_all_cooldowns N)`은 선택된 객체에 현재 남아 있는 모든 쿨타임을 줄인다.

## 입장 효과와 버스트

`(trigger open entered_battle owner 1 (targets self (ap 25)))`는 전투 입장에 반응하는 패시브를 정의한다. 초기 AP, 상한, 사건별 획득·차감은 [AP·CP 자원 규칙](#apcp-자원-규칙)을 따른다.

스킬에 `(burst 1 100 3 (effect bonus ...))`를 추가하면 성장 3 이상에서 100 AP를 내고 해당 단계를 선택할 수 있다. 순서대로 선언한 각 단계는 하위 단계의 변경을 포함한다. 같은 효과 이름을 사용하면 기존 실행 위치의 효과를 교체한다. `(act luna heavens-fall (burst 3))`으로 광역 버스트를 지정할 수 있으며 `(burst LEVEL)` 생략 시 일반 스킬을 사용한다.

유닛의 선택적 `(growth_range MIN MAX)`는 편성 시 허용되는 성장 범위와 생략 시의 기본 `MIN`을 지정한다. 범위가 없는 정의는 기존과 같이 성장 생략 시 0을 사용한다. 버스트의 성장 조건은 별도로 선언하며, 조건 0은 추가 성장 요구가 없음을 뜻한다. OUTERPLANE 팩은 유닛별 성장 범위와 버스트별 해금 조건을 선언한다. 모든 유닛의 범위 또는 B1~B3 해금 조건을 동일하게 가정하지 않는다.

`(input_targets (if (has_status actor FORM) (targets none) (targets enemies 1)))`은 결정 시점 상태에서 입력 계약을 선택한다. 실제 자동 광역 공격은 스킬 효과에 선언한다. `(if CONDITION THEN ELSE)`는 조건을 한 번 평가한다. `(attack_contact)`는 피해 계수 미확인 공격 접촉, `(attack_contact prevent_counter)`는 해당 대상의 반격 제한을 동반한 접촉이다. `(contacts action)`은 현재 행동에서 공격 접촉을 기록한 서로 다른 대상의 수를 반환한다. `(extend_buffs 1)`은 현재 대상의 유한 Buff를 연장한다. [실행 경계](adr/0021-entry-burst-and-unquantified-attacks.md)

`(attack_variant ID)`는 현재 행동의 공격 형태를 기록한다. 피해나 접촉은 해당 효과에서 별도로 선언한다. `(death_count SELECTOR)`는 선택한 유닛들의 누적 확정 사망 횟수다. 사망·생존 유닛을 모두 집계하려면 `(life SELECTOR any)`를 사용한다.

상태의 `(ends_on_holder_death true)`는 기존 지속시간에 사망 종료 조건을 추가한다. `(event_status_expired STATUS)`는 해당 상태가 기한에 만료된 제거 사건을 구분한다. `(defeat CAUSE)`는 피해 계산을 거치지 않고 원인과 발동 행동을 기록한 뒤 일반 사망 및 사망 반응을 처리한다. [아스테 모델과 잠정 정책](../content/packs/outerplane/observations/demiurge-astei.md)

`(status marked (duration owner_turn_end 2) (ends_on_source_death true))`는 보유자 턴으로 2턴을 세면서 해당 인스턴스의 부여자가 사망하면 즉시 종료한다. 사망 사건 이후 `status_removed`에 `SourceDeath`와 제거 당시의 보유자·부여자 스냅샷을 남긴다. 기한 만료와 해제는 각각 `Expired`와 `Dispelled`를 유지하고, 재부여에 의한 교체는 이전·현재 인스턴스를 담는 `status_replaced`를 유지한다. 자기 부여 상태에서 사망 조건이 동시에 충족되면 명시적 부여자 사망 조건을 기록한다. 기존 `until_event source_died`는 `EndCondition`을 유지한다.

`(damage_policy area block_revival)`은 스킬 또는 버스트의 정량 피해에 광역 범위와 치명 피해의 부활 금지를 지정한다. 범위 `single`과 `allow_revival`도 지원한다. 선택적 마지막 인수는 그 행동의 스탯 피해에 적용하는 관통력 추가량이다. `(eligibility dead false true true)`의 마지막 인수는 부활 가능 사망에 한해 반응을 허용한다. `(interceptor ... (area true))`는 명시된 광역 범위를 보고, `(share_by_max_hp 35%)`가 적용 가능한 피해는 최대 HP로 분담 제공자를 선택한다.

`(lethal_form FORM ENTRY (remove_status STATUS) (replace SKILL VARIANT) ...)`은 피해로 HP가 0에 도달한 유닛의 일회 형태 전환을 정의한다. `ENTRY`는 입력 대상이 없는 숨은 스킬 ID다. 교체 스킬은 동일한 레벨 수의 숨은 변형이며 원래 스킬의 ID·레벨·슬롯 및 쿨타임 키를 공유한다. 전환 뒤 `(form_is UNIT FORM)`이 참이다. 별도 성장·장비 효과는 필요한 형태의 스킬에 선언한다.

`(scaled_damage FACTOR OUTCOME OPTIONS...)`는 [정수 피해 공식](game/DAMAGE_FORMULA.md#정수-피해-모델-stat-damage-v2)을 사용한다. `FACTOR`는 퍼밀 수치이고 `OUTCOME`은 `normal`, `critical`, `missed`, `roll` 중 하나다. `(attack_rate STAT PERMILLE)`, `(attack_add STAT FLAT)`, `(flat_pierce VALUE)`, `(ignore_defense)`, `(marked)`를 지원한다. `roll`의 회피 확률은 `(evade_rate 25%)`처럼 지정하고 기본값은 0이다.

수신 최종 피해 감소는 피격자의 상태에 `(modifier final_damage_reduction flat 3/4 always dynamic)`처럼 선언한다. 위 예는 750‰ 감소 후보다. 광역 공격은 대상마다 기본 감소 값과 활성 상태의 후보를 비교해 가장 큰 값 하나를 적용한다. 제거된 공격 옵션을 사용하면 DSL 입력 오류가 발생한다.

기존 `(integer_damage FACTOR OUTCOME OPTIONS...)`는 같은 공격으로 읽는다. 기존 `(scaled_damage SCALE MULTIPLIER ...)`도 스케일·배율·`base_bonus`를 한 타격의 기본 피해로 계산한 뒤 같은 모델을 사용한다. 이 형식의 `critical roll|never|always`, `penetration`, `critical_rate`, `critical_damage`, `damage_increase`, `final_damage_increase` 옵션을 읽으며, 피해와 사건은 v2 정산을 따른다.

`(hit FACTOR COUNT OUTCOME)`를 실행 순서대로 붙이면 한 클립을 정의한다. 타격에 `reuse`를 지정하면 직전 타격의 결과를 사용하며 첫 타격은 클립의 `OUTCOME`을 사용한다. 반복 0은 1회다. 타격을 생략하면 계수 1000인 단일 타격을 처리한다.

`(damage_rate PERMILLE)`, `(stat_rate STAT PERMILLE)`, `(missing_targets_rate COUNT PERMILLE)` 옵션은 합산 피해율을 높인다. `STAT`에는 값 식을 쓸 수 있다. 대상 HP 비례 예는 `(stat_rate (stat target max_hp) 30)`이다. `COUNT`는 해당 효과가 요구하는 적중 대상 수이며 1–4의 정수여야 한다.

`(dot_damage STAT PERMILLE [FLAT_PIERCE])`는 스탯 비례 지속 피해를 즉시 한 번 정산한다. 독립적인 상태 주기가 필요하면 상태 트리거에서 이 연산을 호출한다.

유닛의 `(equipment_max_hp ID 35%)`는 장비 선택 시 편성 입력의 최대 HP와 초기 HP를 같은 배율로 보정한다. 적용값은 전투를 준비할 때 사용하며 재구성에는 원래 입력을 사용한다. [드레이칸 모델과 잠정 정책](../content/packs/outerplane/observations/demiurge-drakhan.md)

`fighter`의 `(stat_source assembled)`는 이미 조립한 기본 스탯을 사용한다. 이 경우 속도, 최대 HP, 공격력, 방어력, 효과 적중·저항 및 조립 대상 피해 관련 비율을 명시한다. `equipment_max_hp`는 수동 스탯에만 적용한다. 장비 조건과 버스트 해금은 두 스탯 출처에서 모두 평가한다. `unlock`의 성장 조건에 `(growth 5 manual)` 또는 `(growth 5 assembled)`를 사용하면 출처에 따라 다른 전투 효과를 지정할 수 있다. [OUTERPLANE Import 적용 경계](OUTERPLANE_IMPORT.md)

`(ally_growth_max_hp 4 20%)`는 성장 조건을 충족하는 유닛이 자기 진영의 초기 최대 HP를 올린다. 조립 스탯을 사용하는 제공자의 자기 보정은 생략한다. `(equipment_defense ID 20%)`는 수동 스탯에서 장비에 따른 초기 방어력을 보정한다.

`(equipment_family BASE (alias RANKED 10) (max_hp health 0 20%) (max_hp health 10 35%) (defense extra 10 15%))`는 같은 장비의 장착 표현을 유닛 정의에 등록한다. 기본 ID의 최소 단계는 0이고 별칭의 최소 단계는 선언값이다. 장착한 계열 구성원의 명시 강화와 최소 단계 중 가장 높은 값으로 계열을 한 번 평가한다.

각 스탯의 키마다 조건을 충족하는 가장 높은 단계가 이전 값을 교체한다. 키가 다른 보정과 별개의 장비 보정은 합산한다. 계열 구성원에 붙은 기존 `equipment_max_hp`와 `equipment_defense`도 스탯마다 하나의 단계열로 합성하고, 새 키의 값과 합산한다. 서로 다른 계열에서 같은 ID를 쓰거나 한 단계에서 같은 키를 두 번 선언하면 로드 오류가 발생한다. 계열 외 기존 장비의 정적 스탯과 장비 효과 해금은 기존 ID 계약을 사용한다. 계정 Import의 기본 ID와 명시 강화가 그대로 입력되며, `stat_source assembled`에서는 계열의 수동 보정을 적용하지 않는다.

### 반응 스킬과 협공

`(counter_basic)`을 공격 접촉·타격·피해 트리거의 본문으로 지정하면 상태 보유자가 자신의 현재 기본기로 해당 공격자에게 반격을 예약한다. 예약 및 실행 시 기존 반격 차단, 스킬 봉인, 대상 계약과 상태 활성 조건을 사용한다. 공격자가 실행 전에 사망하면 반격을 건너뛴다. 이 동적 반격은 반격 행동에 응답하지 않는다. 접촉·타격·실제 HP 감소 중 어떤 조건을 사용할지는 효과별 근거에 맞춰 선택한다.

상태의 `(basic_skill_only true)`는 자발적 선택을 유닛의 기존 기본 스킬 정의로 제한한다. 기본 스킬이 없으면 후보도 없다. 버스트는 기존 기본 스킬의 변형으로 취급하고 자동 반응은 이 선택 제한과 별개의 규칙을 사용한다. 침묵의 실제 버스트·반응 범위는 관측이 필요하다. [돌리 공개 스킬 자료](https://kr.outerpedia.com/characters/dolly)

`(provoke_to_source true)`는 일반 턴에 선택 가능한 기본 스킬의 대상을 단일 생존 부여자로 좁힌다. 만료·해제되거나 부여자가 사망하면 제한이 끝난다. 서로 다른 생존 부여자가 여럿이거나 기본 스킬이 해당 대상을 받을 수 없다면 명시적 `unsupported_provocation` 오류로 보고한다. 이 경우의 게임 정책과 추가 턴·자동 반응에 대한 도발의 효과는 미확인이다. [베로니카 스킬](https://kr.outerpedia.com/characters/veronica) · [케이 스킬](https://kr.outerpedia.com/characters/k)

스킬의 `(select_when (>= (status_stacks actor black-sun) 5))`는 선택 시점에 순수 조건을 평가한다. 특정 활성 상태의 모든 독립 인스턴스의 스택을 합산하며, 보유하지 않으면 0이다. 직접 선택, 일괄 실행 및 탐색이 같은 후보를 사용한다. 자동 예약 스킬은 기존 자동 실행 자격을 사용한다. [모나드 요타 공식 예시](https://annoucements.outerplane.major7.kr/2026/01/26/260127_update_kr/)

`(attack_contact roll_critical (critical_rate 20%))`는 피해량을 계산하지 않고 해당 접촉의 치명 여부만 판정한다. 보정값은 선택 항목이며, `event_critical`을 구독하는 리스너가 같은 결과를 읽는다. [비정량 공격 계약](adr/0021-entry-burst-and-unquantified-attacks.md)

`(status_count target debuff)`는 대상의 활성 약화 효과 인스턴스 수다. `buff`와 `unique`도 사용할 수 있다. 내부 스택이 여러 개인 단일 인스턴스는 하나로 세고, 독립 인스턴스는 각각 센다. 해당 분류가 없으면 0을 반환한다. 이 집계 단위는 라플라스 효과를 모델링할 때 사용하는 가설이다. [라플라스 공개 스킬 자료](https://kr.outerpedia.com/characters/laplace)

- 상태의 `(blocks_reaction_skills true)`는 자동 스킬의 예약과 실행에 적용한다. 독립 Trigger 효과는 일반 규칙으로 처리한다.
- `counter_skill_finished`는 반격 스킬 완료에, `debuff_applied`는 성공한 약화 효과 적용·갱신에 대응한다. `(prevents_enemy_responses true|false)`는 스킬 기본·레벨·해금·버스트 변경에서 지정한다. 실제 실행 단계에서 참이면 그 행동의 사건으로부터 적의 반격·복수·신속 대응 예약을 차단한다. 비공격 행동에도 적용된다. 부모 행동의 사건과 이미 예약된 반응은 원래의 원인 행동을 따른다.
- `(targets (highest other_allies attack 2) (assist))`는 최대 두 아군의 기본 스킬을 원래 단일 대상에게 예약한다. 기본 스킬은 첫 슬롯의 선택 가능한 스킬을 사용하며, 슬롯을 지정하지 않으면 첫 선택 가능한 선언을 사용한다.
- `(shorten_debuffs 2)`는 유한한 약화 효과의 남은 턴을 줄인다. 남은 턴이 0이 되면 만료 사건으로 처리한다. [전투 실행과 상태 규칙](game/GAME_RULES.md)

## 데미우르고스 델타 예제의 추가 계약

콘텐츠 DSL은 유닛 기본값으로 `battle_type`과 피해·효과 적용 스탯을 지정할 수 있다. 조건의 `(battle_type target healer)` 및 `(element_is target dark)`는 다른 캐릭터를 하드코딩하지 않고 역할을 필터링한다. `(clear_debuffs 2)`와 `(clear_debuffs all)`은 해제 가능한 약화 효과를 순서대로 제거한다.

상태의 `(burst_cost_reduction 100%)`은 보유자의 버스트 비용 계산에 반영된다. 비용 감면은 스킬 해금이나 성장 조건을 대신하지 않는다. `effect_resisted` Trigger는 저항으로 거부된 적용 시도에 반응한다. 이런 확장은 [델타 관측 기록](../content/packs/outerplane/observations/demiurge-delta.md)의 가설 및 공개 자료 차이를 따른다.

기본 스킬에 `(slot 1)`, `(slot 2)`, `(slot 3)`과 `(display_name 이름)`을 선택적으로 선언할 수 있다. 슬롯과 표시 이름은 기보 화면과 자동 선택의 우선순위에 쓰인다. 슬롯이 없는 스킬은 선언 순서로 표시한다. 명시된 슬롯은 쿨타임 효과에서 동적으로 참조할 수 있다. 슬롯과 표시 이름은 런타임의 유효 행동 열거를 바꾸지 않는다.

## 상태와 공통 장비의 조건부 피해율

`(fighter … (break_damage_bonus N))`은 활성 Break 대상을 공격할 때 해당 참가자의 일반 피해율에 정수 퍼밀 `N`을 합산한다. 생략하면 0으로 평가한다. Import와 장비 재조립은 분쇄 세트가 제공하는 값을 이 필드에 전달한다.

`(revenge_set_tier N)`, `(patience_set_tier N)`, `(swiftness_set_tier N)`은 각각 손실 HP에 비례해 공격력, 방어력, 속도를 높인다. `0`과 생략은 미장착, `1`은 일반형, `2`는 돌파형이다. 현재 HP 비율로 스탯을 읽을 때마다 다시 계산하며 보유 게이지는 유지한다. [조립 기준과 개발 가정](OUTERPLANE_IMPORT.md#손실-hp-비례-방어구-세트)

`(fighter … (fortification_charges N))`은 개전 방벽 보호를 `N`회 부여한다. `1` 또는 `2`를 지정하면 입장 시 보호와 1턴 속도 감소가 함께 적용된다. `0`과 생략은 미장착이다. 보호는 적의 일반 공격 피해율에서 400‰를 빼고 적 스킬의 직접 공격 접촉을 행동당 한 번 소비한다. 속도는 착용자의 첫 턴 종료까지 30% 감소한다. 두 상태는 해제할 수 없으며 입장 속도 감소는 약화 면역을 무시한다.

`(fighter … (weakness_damage_bonus N) (augmentation_damage_bonus M))`은 대상의 약화 효과와 실행자의 강화 효과를 각각 현재 상태에서 확인해 일반 피해율에 퍼밀 `N`과 `M`을 더한다. 생략 시 0으로 평가한다. 고정 피해와 지속 피해에는 적용하지 않는다.

`damage_rate_modifier`는 상태나 공통 장비에서 각 `scaled_damage` 요청의 합산 피해율에 퍼밀 값을 더한다. 스킬 본문을 연결할 필요 없이 실제 실행자와 피해 대상으로 조건을 평가한다. 공통 장비의 `recipient` 범위는 장착자가 해당 요청의 피해 대상일 때만 조건을 평가한다. 퍼밀 값을 그 대상의 일반 피해 감소에 합산하며 양수는 피해를 감소시킨다. 예를 들어 `(damage_rate_modifier water-attacker recipient (when (element_is actor water)) 200)`은 수속성 공격자에게 맞을 때 일반 피해를 200‰ 줄인다.

```lisp
(status focus
  (category buff)
  (duration owner_turn_end 2)
  (damage_rate_modifier break (when (is_break_active target)) 500))

(equipment break-charm
  (damage_rate_modifier break (equipment break-charm (stars 6) (enhancement 10)) self
    (when (is_break_active target)) 100))

(equipment water-support
  (damage_rate_modifier boss other_allies
    (when (and (element_is actor water) (combat_tag target boss))) 500))
```

`actor`는 협공 등을 포함한 실제 피해 실행자, `target`은 현재 피해 대상이다. `owner`는 상태 보유자나 장비 착용자다. 상태는 보유자가 직접 만드는 요청에 적용한다. 장비의 `self`는 착용자, `other_allies`는 살아 있는 착용자와 같은 팀의 다른 실행자에 적용한다. 장비의 옵션 게이트는 기존 장착·강화·성장 규칙을 사용한다. 조건과 값은 현재 스탯, 상태, 속성, Break, 전투 태그 등 요청을 만들 때 읽을 수 있는 결정적 표현을 사용한다.

동일 상태 ID의 활성 인스턴스가 여러 개라도 상태의 선언은 한 번씩 평가한다. 서로 다른 활성 상태, 각각의 장비 착용자와 장비 선언은 독립적으로 기여한다. 한 장비에서 같은 선언 ID에 여러 게이트가 맞으면 기존 장비 합성 순서에서 마지막으로 맞은 선언을 사용한다. 피해 요청의 기존 `damage_rate` 및 능력치 보정과 같은 합산 계층을 사용한다. 고정 피해, DoT, 비정량 접촉에는 이 선언이 적용되지 않는다. [합산 및 정수화](game/DAMAGE_FORMULA.md#조건부-피해율과-지속-피해)

### D9 Find Weakness 전환

D9의 `outerplane-chain-find-weakness-formula`는 7종 캐릭터의 119개 정수 피해 요청에서 상태와 활성 Break를 검사해 직접 500‰를 더한다. 이 상태로 전환하는 콘텐츠 PR에서는 상태 정의에 피해율 선언을 추가하는 변경과, 같은 효과를 계산하는 119개 로컬 항을 제거하는 변경을 함께 적용한다. 기존 레벨·버스트·장비의 별도 피해율 항과 상태 부여 조건·지속시간은 보존한다. 두 경로를 함께 두면 합산 계층에 둘 다 들어간다. 장비 효과를 옮길 때도 같은 단위로 검토한다.

콘텐츠 전환 후에는 기존 연결 캐릭터의 피해가 같은지와 미연결 상태 보유자의 `scaled_damage`에 보정이 적용되는지 각각 확인한다. 합산은 BattleLab의 명시적 모델이다. Find Weakness 부여자 간, Find Weakness와 장비 간 실제 게임 중첩 및 이 타격에서 새로 발생한 Break의 적용 시점은 별도 관측을 따른다. [D9의 적용 범위](OUTERPLANE_D9_C7_CONTENT.md)

## 궁극기, 강화 효과 해제와 후속 공격

- 유닛의 `(ultimate SKILL)`은 다른 스킬에서 `(raise_ultimate_cooldown TURNS)`으로 증가시킬 궁극기를 지정한다. 선언이 없는 대상은 쿨타임이 바뀌지 않는다.
- `set_cooldown`, `raise_cooldown`, `lower_cooldown`, `clear_cooldown`은 스킬 ID 자리에 `(equipped_ultimate)` 또는 `(skill_slot 1|2|3)`도 받는다. 예를 들어 `(targets allies (lower_cooldown (equipped_ultimate) 1))`은 아군별 현재 궁극기만 1턴 줄인다. 이 참조는 효과 실행 시 **대상 유닛**에서 해석한다. 슬롯 미지정 또는 존재하지 않는 스킬이면 그 대상의 연산을 건너뛴다. 번호는 명시 슬롯을 사용하며 중복 시 먼저 선언한 스킬을 선택한다. 레벨과 버스트 변형은 해석된 스킬 ID의 쿨타임을 공유한다.
- `(clear_buffs COUNT)`는 해제 가능한 강화 효과를 오래된 인스턴스부터 제거한다. `all`은 전부 제거한다. `(dispelled_enemy_buffs action)`은 같은 행동에서 실제로 해제된 적 강화 효과의 수를 반환하며 `previous`는 직전 효과의 결과만 센다.
- 대상 선택자 `(contacts action)`과 `(contacts previous)`는 해당 범위에서 공격 접촉을 기록한 대상을 중복 없이 선택한다. 비정량 접촉도 포함한다.
- 스킬의 `(selectable false)`는 직접 선택에서 제외한다. `(follow_up SKILL)`은 별도 입력 대상 없이 해당 스킬을 후속 예약하며 대상 계약, 행동 가능 여부, 쿨타임 검사를 사용한다. `attack_contact prevent_counter`는 공격 대상의 반격을 억제한다. `attack_contact prevent_responses`는 그 접촉에 대한 적의 반격·복수·신속 대응을 억제한다. `attempt`에서 `ap_reduction`은 AP 감소 판정 유형이며 감소는 `ap` 연산으로 명시한다.
- 상태의 `gauge_gain_rate` 수정자는 기준 배율 1에 적용되며 양의 명시적 게이지 가산에만 사용한다. 자연 진행, 값 지정 및 음의 게이지 가산은 이 수정자의 영향을 받지 않는다.
- 스킬 변경의 `(application_bonus VALUE)`는 해당 행동의 효과 저항 판정에 추가 효과 적중을 더한다. 대상별 식을 평가할 수 있으며 `burst_level`은 해당 행동의 버스트 단계다. 후속 행동은 자신의 스킬 설정을 사용한다.

## 초월 HP 보정

유닛의 `(ally_growth_max_hp GROWTH RATE)` 선언은 서로 다른 초월 단계에서 반복할 수 있다. 도달한 각 단계의 보정을 합산하여 초기 아군 최대 HP와 현재 HP를 보정한다. 조립 스탯 참가자 자신에게는 자신의 초월 보정을 재적용하지 않는다. 동일 초월 단계의 중복 선언은 거부한다.
`(fighter boss target red (weakness_gauge 12 8))`는 최대 WG 12와 초기 WG 8을 지정한다. 초기값 생략 시 최대치에서 시작한다. `(targets (contacts action) (wg_damage 3))`는 현재 행동의 접촉 대상에게 WG를 차감한다. 정량 피해량과 AP는 별도로 처리한다. 동일 행동에서 각 대상의 첫 양수 차감만 적용하며, 광역 대상과 별도로 실행되는 협공 행동은 각각 집계한다. 증감 보정은 같은 효과의 최종 차감량에 합산한다.

WG가 0에 닿은 턴의 `turn_ended` 및 이미 예약된 턴 정산 반응을 처리한 뒤 `break_entered`가 발행된다. 활성 브레이크 중 직접 행동은 건너뛴다. `(targets self (restore_wg))`는 WG를 최대로 채우고 대기 중인 진입을 취소한다. 이미 활성 중이면 `break_recovered`를 발행한다. 시나리오 또는 트리거가 회복 경계를 명시한다. 자동 지속시간, 턴 삽입, 피해·저항 배율과 게이지 초기화는 이 계약에 포함되지 않는다. [WG와 브레이크 용어](https://outerpedia.com/guides/general-guides/terminology)

`(is_break_active ROLE)`은 살아 있는 유닛의 현재 활성 Break를 읽는다. WG가 0이 되어도 같은 턴의 후속 효과는 진입 전 상태를 읽는다. `break_entered` 조건과 다음 일반·추가 턴에서는 진입 상태를 읽으며 `restore_wg` 직후에는 거짓이 된다. 이미 활성화된 Break와 WG는 사망 중에도 보존하며, 사망 중에는 조건이 거짓이다. WG 회복은 생존 대상에 적용된다. WG 값과 분노 등 개별 상태 효과는 각각 별도 정보다. [C19 자원 수급과 Break 대조](C19_RESOURCE_SETTLEMENT.md)

`(targets self (recover_wg 3))`는 생존 대상의 양수 WG에 지정량을 더해 최대 WG에서 제한한다. 인수는 0 이상의 정수식이며, 값이 바뀔 때만 `weakness_gauge_changed` 사건을 발행한다. WG가 0인 대상은 기존 Break 정산 경계를 따른다. 전량 회복과 Break 해제는 `restore_wg`로 명시한다.

`(unit helper (assist_skill assist-hit) ...)`는 `(assist)`로 예약된 행동에서만 지정 스킬을 사용한다. 협공 스킬의 직접 선택 가능 여부는 `(selectable false)`로 선언한다. 전용 스킬이 없으면 일반 기본기를 사용하며 반격과 직접 선택은 기존 기본기 계약을 따른다. 협공은 원래 선택 대상과 기존 대상 검증·봉인·쿨타임 보존 정책을 유지한다.

`(assist (damage_rate (if (element_is target dark) 500 0)))`는 예약하는 시점의 협공자 속성을 평가해 해당 협공의 산식 피해 증가율에 500‰를 더한다. `target`은 이 식에서 협공자로 해석된다. 보정은 `scaled_damage`에만 적용되며, 이후 직접 행동·반격·추가 행동에는 이어지지 않는다. 게임에서 별도의 곱셈 계층을 쓰는지는 콘텐츠별로 확인해야 한다.

`scaled_damage`의 `(pierce_rate (if (element_is target fire) 300 0))`는 선택된 각 대상의 유효 속성을 읽고 공격 관통에 퍼밀 보정을 더한다. 기존 `damage_rate`와 `application_bonus`도 대상 조건식을 쓸 수 있다. 장비 보정을 해당 조립 상태에만 추가하려면 `(unlock (equipment ID manual) SKILL ...)` 또는 `(equipment ID assembled)`를 사용한다. 양쪽 입력에서 필요한 대상 한정 효과는 기존 `(equipment ID)`를 사용한다. 조립기에 이미 들어간 수치는 콘텐츠가 해당 경계를 선언한다.

`(passive (equipment ID manual) TRIGGER)`는 장비 장착 및 스탯 조립 방식에 맞게 패시브를 구성한다. 이 패시브에서 부여한 상태의 `(interceptor incoming 0 (scale 70%) (source_element fire) (target_element light))`는 피격 건마다 피해 출처와 피격자의 유효 속성을 평가한다. 두 조건 중 필요한 것만 선언할 수 있고, 스탯 조립에 반영되지 않는 장비 효과는 `(equipment ID)`로 양쪽에 적용할 수 있다.

### 장비 성급·강화와 전투 효과

`fighter`의 `(equipment offhand (seal (stars 6) (enhancement 10)))`은 `offhand`와 `seal`을 장착한다. `seal`에는 성급과 강화 단계를 함께 전달한다. 각 필드는 선택적이며 `(equipment seal)`도 계속 지원한다. 장비 조건 `(equipment seal (stars 6) (enhancement 10))`은 장착한 장비에 두 최소값을 적용한다. 필요한 값이 미확인이면 해당 조건은 충족되지 않는다. `manual` 또는 `assembled`를 마지막에 붙여 스탯 출처까지 제한할 수 있다. 장착 조건은 기존 `passive` 및 `unlock`에 쓴다. 단계별로 같은 발동 효과를 교체하려면 `unlock`으로 스킬의 동일 Trigger ID를 덮어쓴다. 서로 독립인 효과에는 각각의 Trigger ID를 사용한다.

`(equipment (outerplane-weapon-772 (stars 6) (enhancement 10) (breakthrough 4)))`는 원본 정의 772의 무기와 T4 전투 패시브를 장착한다. 돌파 범위는 0–4이며 장비 조건의 `(breakthrough N)`은 최소 단계다. 장비 ID가 있어도 돌파가 없으면 돌파 조건은 충족되지 않는다. 원본 일반 장비 ID는 슬롯당 하나를 받는다. 같은 내장 정의를 수동 스탯 및 조립 스탯 입력이 사용한다. [지원 ID 및 발동 가정](OUTERPLANE_NORMAL_EQUIPMENT_EFFECTS.md#652-지원-범위)

`(event_single_target)`은 스킬 사건의 해결된 대상 목록에 한 명이 있고 해당 행동이 광역으로 표시되지 않을 때 참이다. `(event_action_kind selected)` 등의 기존 사건 조건을 조합해 범위를 지정할 수 있다.

### 공통 장비 정의

최상위 `(equipment ID ...)`를 별도 문서에 한 번 작성하고 해당 ID를 장착한 여러 캐릭터에 사용한다. `display_name`은 표시용이다. 장비 안에서는 `(passive [CONDITION] TRIGGER)`와 `(wg_bonus EFFECT_ID [CONDITION] VALUE)`를 쓴다. 장착을 항상 검사하며, 추가 조건에는 기존 장비·성장·스탯 출처 조건을 쓴다. 상태 부여와 Modifier는 기존 `status` 정의를 참조한다.

```lisp
(equipment seal
  (display_name Synthetic Seal)
  (passive (trigger opening entered_battle owner 1 (targets self (ap 20))))
  (passive (equipment seal (stars 6) (enhancement 10))
    (trigger opening entered_battle owner 1 (targets self (ap 30))))
  (passive (equipment seal (enhancement 10))
    (trigger extra-cp entered_battle owner 1 (targets self (cp 3))))
  (wg_bonus single (if (and (not (action_area)) (not (action_kind assist))) 1 0))
  (wg_bonus single (equipment seal (enhancement 10))
    (if (and (not (action_area)) (not (action_kind assist))) 2 0)))
```

같은 장비에서 동일한 Trigger ID 또는 WG 효과 ID는 선언 순서상 마지막으로 조건을 만족한 값이 첫 활성 항목의 자리를 대신한다. 예제에서 6성·강화 10의 입장 AP는 30이고 별개의 CP 효과는 함께 적용된다. 같은 조건과 ID를 중복 선언하면 검증에서 거부한다. 장비 및 캐릭터의 독립 효과를 합산할 때에는 그 출처에서 의도한 지급만 선언한다. 실행할 때 장비 문서를 시나리오·캐릭터·상태 의존성과 함께 전달한다. 기존 캐릭터에 직접 선언한 전용장비 ID와 효과도 사용할 수 있다. [카탈로그 등록 경계](CONTENT_LIBRARY_GUIDE.md#공통-장비-문서) · [효과 구성 순서](ENGINE_GUIDE.md#공통-장비-효과-구성)

### 장비 사건 조건과 WG 보정

편성 입력의 `(team_talisman (attack 10201 120))`은 원본 옵션 ID와 강화값(‰)을 전달한다. 가능한 스탯은 `attack`, `defense`, `max_hp`, `critical_rate`, `critical_damage`, `effectiveness`, `resilience`, `damage_increase`, `damage_reduction`이다. 이 옵션은 개인 입력 스탯과 분리하여 생존 팀원 중 효과별 최대값을 팀 전체에 적용한다. [GV802 원본과 개발 규칙](OUTERPLANE_IMPORT.md#탈리스만-팀-주옵션)

`(advantage_attack_start_ap GATE AP)`는 전술가의 부적에 쓰는 시작 AP 선언이다. 장비의 선언 순서에서 마지막으로 조건을 만족한 행이 지급량을 정한다. 선택한 스킬이 첫 공격 대상을 한 명으로 확정하면 현재 유효 속성과 스킬이 부여한 강제 우위를 함께 해석한다. 상대에게 최종 우위가 있으면 명중·피해 처리 전에 장착자에게 AP를 한 번 지급한다. 현자의 탈리스만은 같은 판정 경로에 `(advantage_attack_start_cp GATE CP)`를 선언한다. CP는 팀 풀에 지급되며 시나리오의 기존 상한을 적용한다. 다중 대상과 자동 행동의 자격은 게임 관측 과제로 남아 있다.

장비 트리거는 `entered_battle`, `turn_acquired`, `skill_used`, `attack_hit`, `attack_contact` 등의 기존 사건을 사용한다. `(event_area)`와 `(event_critical)`은 원인 사건의 광역·치명 상태를, `(event_action_kind assist)` 등은 원인 행동 종류를 확인한다. `event_burst_level`은 원인 스킬의 버스트 단계다. 참가·반격·추가타 등은 각 행동 종류를 사용하며 체인 개시 스킬은 `selected`, 참가 스킬은 `chain_member`로 구별한다. 다단히트·다중 대상에 대한 `per_action`과 `per_action_target`, 턴·전투별 제한 및 확률 모두 기존 Trigger 규칙을 사용한다. 서로 다른 출처의 지급을 합산할 때는 각 Trigger의 역할을 따로 선언한다. [AP·CP 자원 규칙](#apcp-자원-규칙)

아래 예는 합성 수치다. `seal`의 상위 등급은 광역 공격에서 행동마다 AP를 한 번 지급한다. `badge`는 별도의 치명타 조건과 전투당 한도를 가진다. WG 보너스는 협공과 광역을 제외한 스킬의 기존 양수 WG 차감에 합산한다.

```lisp
(passive (equipment seal)
  (trigger seal-entry entered_battle owner 1 (targets self (cp 2))))
(passive (equipment seal (stars 6) (enhancement 10))
  (trigger seal-area attack_hit owner (per_action 1)
    (when (event_area)) (targets self (ap 4))))
(passive (equipment badge)
  (trigger badge-critical attack_hit owner (per_battle 1)
    (when (event_critical)) (probability 50%) (targets self (cp 3))))
(wg_bonus (equipment seal (enhancement 10))
  (if (and (not (action_area)) (not (action_kind assist))) 1 0))
```

`wg_bonus`는 장착 조건에 맞는 효과식을 모아 스킬 실행 중 `wg_damage`의 기존 양수 값에 합산한다. WG 효과가 없는 스킬이나 0인 차감은 그대로 처리한다. `action_area`는 행동 시작 시 확정된 피해 정책의 범위이고, `action_kind`와 `burst_level`은 현재 실행 중인 스킬을 읽는다. 차감 결과는 기존 행동·대상당 한도에 따라 정산한다. [장비 조립과 Import](OUTERPLANE_IMPORT.md#장착-효과와-강화-입력)

`(damage_policy single allow_revival (suppress_responses counter swift_response))`는 정량 공격의 피해 문맥에서 지정한 적 반응만 억제한다. `revenge`도 개별 지정할 수 있다. 피해·판정·기존 사건과 아군 및 공격자 효과는 유지한다. 같은 `damage_policy`를 스킬 강화·버스트·해금 변경에 배치해 스킬 단계나 장비 조건을 지정한다. 행동 전체의 기존 `prevents_enemy_responses` 및 비정량 접촉 보호와 별개의 적용 범위다.

### 피해 정책 패치

`(damage_policy_patch [(when CONDITION)] PATCH ...)`를 스킬, `level`, `unlock`, `burst`에 선언한다. 콘텐츠 구성 순서는 스킬 기본 → 스킬 레벨 → 일치하는 해금 선언 순 → 선택 버스트까지 낮은 단계부터 누적 → 장비 ID 순의 공통 장비다. 기존 `damage_policy`는 전체를 교체하고 해당 지점까지 쌓인 스킬 패치를 지운다. 스칼라 속성은 마지막으로 적용한 값이 우선한다. 반응 목록의 합집합, 차집합, 전체 교체는 각각 명시한다. 이 순서는 엔진의 콘텐츠 구성 계약이다.

| 패치 | 적용 |
| --- | --- |
| `(scope single)`, `(scope area)` | 공격 범위 |
| `(revival allow_revival)`, `(revival block_revival)` | 치명 피해의 부활 허용 여부 |
| `(penetration_bonus 20%)` | 기존 스탯 피해 관통력 가산분 |
| `(suppress_responses counter revenge swift_response)` | 지정 억제 추가 |
| `(allow_responses counter)` | 지정 억제 제거 |
| `(replace_suppressed_responses revenge)` | 집합 교체. 인수를 생략하면 집합 비움 |

조건은 행동 시작 시 한 번 평가한다. 행동자의 상태·중첩, 상태로 표현한 형태, 스킬 ID, 버스트 단계와 현재 행동 종류 등을 읽을 수 있다. 장비 성급·강화, 초월 및 스킬 레벨에 따른 패치의 공급은 기존 구성 단계를 사용한다. 실제 피해 대상, 현재 사건, 현재 행동의 산출 범위는 이 시점의 조건에서 읽을 수 없다. 대상 수와 무관하게 `action_area`와 행동 Trace의 범위가 고정된다.

아래 조각은 D4용 합성 예다. 루나의 극야를 `polar` 상태로 표현하고 공통 장비의 강화 10에서 S3에 반격 억제만 추가한다. `equipment`의 패치는 `(damage_policy_patch EFFECT_ID [GATE] [(when CONDITION)] PATCH ...)` 형식을 사용한다. 동일 장비 내 같은 ID는 C3.1의 마지막 일치 선언으로 교체할 수 있다.

```lisp
(skill s3 (input_targets enemies 1)
  (damage_policy single allow_revival)
  (damage_policy_patch (when (has_status actor polar)) (scope area))
  (effect hit
    (if (action_area) (targets enemies (damage 20)) (targets chosen (damage 20)))))
(equipment moon-seal
  (damage_policy_patch restraint (equipment moon-seal (enhancement 10))
    (when (skill s3)) (suppress_responses counter)))
```

비엘라 방식의 합성 예에서는 초월이 추가하는 세 반응 억제가 버스트의 범위 패치를 거쳐 유지된다.

```lisp
(skill s1 (input_targets enemies 1)
  (burst 1 100 0)
  (burst 2 150 0)
  (burst 3 200 0 (damage_policy_patch (scope area))))
(unlock (growth 6) s1
  (damage_policy_patch (suppress_responses counter revenge swift_response)))
```

`(with_damage_policy PATCH ... OPERATION)`은 `targets`나 `each` 안에서 피해 또는 접촉 연산 하나를 감싼다. 기존 `if`·`when`과 조합하면 연산 시점의 상태나 대상을 참조할 수 있다. 예를 들어 `(each enemies (when (has_status target marked) (with_damage_policy (scope area) (damage 20))))`는 해당 요청의 범위만 변경한다. 피해·접촉의 `event_area`는 요청 정책을 읽고, `action_area`와 원인 행동 Trace는 시작 정책을 유지한다. [피해 정책의 실행 경계](ENGINE_GUIDE.md#피해-정책의-실행-경계)

### 조건에 따른 우선 대상과 fallback

효과 시점에 표식 후보를 세고, 후보가 있으면 콘텐츠에서 지정한 순서로 대상을 고른다. 예제는 HP가 가장 높은 생존 후보를 고르고, 후보가 비어 있으면 원래 입력인 `chosen`에 피해를 준다. `highest`는 같은 값에서 기존 후보 순서를 유지한다. 예제의 HP 순서는 작성자가 지정한 합성 규칙이다.

```lisp
(effect hit
  (if (> (target_count (where enemies (has_status target mark))) 0)
    (targets (highest (where enemies (has_status target mark)) hp)
      (scaled_damage 1000 normal (marked)))
    (targets chosen (scaled_damage 1000 normal))))
(effect weaken (targets (contacts action) (wg_damage 2)))
```

`input_targets`는 입력 자격을 정하고, 위 분기는 실행 중 실제 피해 대상을 정한다. `chosen`은 원래 입력을 유지한다. WG는 이 예제처럼 실제 접촉을 따라가며, 피격 Trigger는 해당 피해 사건의 대상을 읽는다. 한 행동에서 여러 독립 공격이 있다면 `(contacts previous)`로 직전 효과만 참조할 수 있다. 표식 제거와 사망은 다음 선택 평가에 반영된다. 별도로 `enemies` 전체를 공격하는 광역 효과는 선언한 범위를 유지한다.

## 체인 공격

`(skill chain (chain_cost 10) ...)`은 팀 CP가 10 이상일 때 직접 선택할 수 있다. 양수 비용은 선택한 행동의 첫 효과로 한 번 지불한다. `(chain_member SKILL)`은 참가자 자신의 스킬을 예약한다. `(chain_member SKILL SELECTOR)`는 참가자에게 별도 대상 선택자를 지정한다. `SELECTOR`는 실행 시 참가자 기준으로 평가하며, `chosen`은 언제나 개시 행동의 원래 선택 목록이다. 선택 결과는 참가 스킬의 `input_targets`를 만족해야 한다. 대상 선택자가 없으면 원래 대상을 계승한다. 대상 입력이 없는 참가 스킬은 `(input_targets none)`과 자체 대상 효과를 사용할 수 있다.

`select_when`에서 참가 후보의 수와 생존 조건을 선언한다. `allies`는 개시자와 같은 팀의 생존 참가자를 세고, `(life allies any)`는 사망한 참가자도 포함한다. 아래 조건이라면 팀이 정확히 네 명이고 전원이 살아 있을 때만 개시할 수 있다. 조건에 실패하면 선택지에서 제외되므로 CP를 소비하지 않는다. 실제로 예약하는 참가자는 `chain_member` 효과가 정한다.

행동권을 사용한 개시 스킬은 예약만 수행할 수 있다. 개시자도 공격하게 하려면 `(targets self (chain_member SKILL))`을 원하는 위치에 배치한다. 아래 `starter`, `companion`, `finisher`는 합성 편성의 대상 표시용 상태다. 개시자와 표시된 아군 셋으로 구성한 팀에서 Starter, Companion, 개시자의 참가 스킬, Finisher 순으로 진행한다.

```lisp
(skill start
  (input_targets none) (chain_cost 10)
  (select_when (and (= (target_count allies) 4)
                    (= (target_count (life allies any)) 4)))
  (effect lineup (sequence
    (targets (where other_allies (has_status target starter)) (chain_member first-hit))
    (targets (where other_allies (has_status target companion)) (chain_member join))
    (targets self (chain_member join))
    (targets (where other_allies (has_status target finisher)) (chain_member finish)))))
```

`chain_position`은 1부터 시작하는 예정 순번이고 `chain_count`는 전체 예약 인원이다. `chain_previous`와 `chain_next`는 직전·직후 예정 참가자를 선택한다. 첫 참가의 이전 대상과 마지막 참가의 다음 대상은 빈 목록이며, 기본 대상 생존 필터를 적용한다. 예약이 취소돼도 순번과 이웃은 유지된다. 참가 스킬과 참가 행동을 직접 관측한 Trigger에서 이 값을 읽을 수 있다. 체인 문맥 밖에서는 숫자 값이 0이고 대상 목록은 비어 있다.

역할은 콘텐츠의 스킬과 조건으로 표현한다. Starter 전용 효과는 `(when (= chain_position 1) ...)`, Finisher 전용 효과는 `(when (= chain_position chain_count) ...)`로 참가 스킬 안에서 제한한다. Companion 전용 효과에는 순번 조건이 필요 없다. 일반 실행과 공유하는 Finisher 효과에는 `(> chain_position 0)`도 확인한다. 예를 들어 Starter 스킬은 기존 광역 공격을 사용하고 첫 순번에서만 다음 예정 참가자에게 명시적 AP를 지급할 수 있다.

```lisp
(skill first-hit (selectable false) (input_targets none)
  (damage_policy area allow_revival)
  (effect area (targets enemies (damage 10)))
  (effect starter-bonus (when (= chain_position 1) (targets chain_next (ap 2)))))
```

참가 스킬 ID는 참가자 정의에서 확인하며 `(selectable false)`로 직접 선택을 숨길 수 있다. `self`로 예약한 미정의 스킬은 정의 목록을 알 수 있을 때 DSL 검사에서 거부한다. 동적으로 고른 참가자가 스킬을 갖고 있지 않거나 대상 계약을 만족하지 못하면 그 참가만 취소된다. 참여 자격은 개시자와 같은 팀으로 제한하고, 중복 예약은 개시 행동 안에서 첫 번째 선언을 유지한다. Trigger는 `(event_action_kind chain_member)`와 `(event_skill SKILL)`로 참가 행동을 관측한다. [자원 설정](#apcp-자원-규칙) · [사건 및 사망 정산](ENGINE_GUIDE.md#체인-공격-실행-경계)

C1의 획득 규칙을 참가 공격에 적용할 때는 `(event_action_kind chain_member)`로 범위를 제한한다. 기존 `skill_used`는 개시 스킬과 참가 스킬 각각에서 발생하므로, 개시 스킬을 포함해야 하는 보상은 별도로 명시한다. 여러 적을 타격해도 공격마다 한 번 지급하려면 `(per_action 1)`을 사용한다.

### 공통 개시기

별도 문서에 `chain_opener`를 선언하고, 시나리오의 `enable_chain`에서 개시 가능 객체와 참가 후보를 지정한다. ID는 시나리오의 `fighter` ID를 사용한다. 아래 비용과 인원은 합성 예제의 설정이다.

```lisp
(chain_opener group-open
  (chain_cost 12) (member_count 3) (member_skill chain-strike)
  (normal_turn_only true))

; scenario 내부
(enable_chain group-open
  (openers alpha bravo)
  (members (alpha starter-strike) bravo charlie))
(act bravo group-open alpha charlie bravo)
```

`act` 또는 Runtime 선택의 대상 배열이 서로 다른 참가자를 정확히 `member_count`명 포함해야 한다. 배열 순서가 실행 예약 순서다. 참가 후보는 개시자의 같은 팀에 살아 있고 지정한 스킬을 보유해야 한다. `members`의 `(ID SKILL)`은 공통 참가 스킬 ID를 덮어쓴다. 기본적으로 행동 가능한 후보만 포함하며 `(requires_action false)`로 개시 시 이 필터를 끌 수 있다. 실제 실행의 생존·행동 불가·봉인·쿨타임·대상 재검사는 그대로 적용된다. `(normal_turn_only true)`는 추가 턴에 개시를 숨기며, 생략하면 두 턴 출처에서 사용할 수 있다. `select_when`으로 기존 결정적 선택 조건을 추가할 수 있다. 예를 들어 팀 편성 전체의 생존을 요구하는 규칙을 여기에 선언한다.

공통 개시기의 입력 대상은 참가 명단이다. 참가 스킬에는 기본적으로 빈 대상 배열을 전달하므로 `(input_targets none)`인 광역 참가 스킬은 자체 피해 대상을 정한다. 대상 입력이 필요한 참가 스킬이 있다면 개시기에서 `(member_targets SELECTOR)`를 선언한다. 각 참가자를 기준으로 결정적 선택자를 실행하고 참가 스킬의 입력 계약을 검사한다. 개시기 ID는 사용할 객체의 기존 스킬 ID와 충돌하면 오류다. `skill_used`의 `(event_chain_opener)`는 공통 개시기와 `chain_member`를 선언한 수동 개시기를 구분하는 표지이며, 참가 스킬은 `(event_action_kind chain_member)`로 식별한다.

기존 `chain_member` 선언과 D2 조립 도구는 계속 사용할 수 있다. D2 개시기를 옮길 때는 별도 복사본을 원래 유닛 문서로 교체하고 `chain-open`의 정의와 활성화 선언을 추가한다. 기존 `act` 순서는 유지한다. D2의 정확히 네 명인 생존 팀 조건은 `(select_when (= (target_count (life allies any)) 4))`와 `(member_count 4)`로 표현한다. 동일한 개시 자격을 비교하려면 `(requires_action false)`를 명시한다. 비용은 해당 시나리오에서 쓰던 값을 사용한다.

### 전체 완료와 체인 상태

`chain_finished` Trigger의 주체는 개시자이며 원인 행동도 개시 행동이다. `chain_participants`는 참가 행동과 전체 완료에서 예약 명단을 선택한다. `chain_previous_executed`는 현재 참가보다 먼저 실제로 실행한 마지막 참가자다. `chain_executed_count`는 참가 행동에서는 **앞서 실행한 수**, 전체 완료에서는 **전체 실행 수**다. `chain_executed`와 `chain_cancelled`는 완료 사건에서만 각 결과 목록을 선택한다. 모든 대상 선택자에는 기존 생존 필터가 적용된다. 취소되거나 실행 뒤 사망한 참가자를 포함하려면 `(life SELECTOR any)`를 사용한다. 예약 기준의 `chain_position`, `chain_count`, `chain_previous`, `chain_next`는 그대로 사용한다.

`(duration until chain_finished)` 상태는 활성 체인 안에서 부여되면 기존 상태 인스턴스·중첩·해제 규칙을 따른다. 남은 인스턴스는 마지막 예약 처리와 사망 정산이 끝난 뒤 `EndCondition`으로 제거된다. 완료 Trigger는 제거된 상태를 기준으로 실행한다. 활성 체인 밖의 부여는 상태를 만들지 않는다. 별도 ID의 일반 턴 기반 상태는 기존 지속시간을 따른다.

아래는 D6에서 원본 효과에 맞춰 바꿔 쓸 수 있는 합성 조각이다. 첫 예약 위치에서 참가 명단에 공격력 상태를 부여한다. 상태 부여 효과는 공격 효과 앞에 배치한다. 별도의 소유자 패시브는 개시자 기준의 전체 완료를 관측한다.

```lisp
(status team-chain-power
  (category buff) (duration until chain_finished)
  (modifier attack rate 30% always dynamic))

; 참가 스킬 내부, 공격 효과보다 먼저 배치
(effect chain-power
  (when (= chain_position 1)
    (targets chain_participants (apply team-chain-power))))

; 개시자의 unit 또는 적용 대상의 rule 내부
(passive (trigger on-chain-end chain_finished owner (per_action 1)
  (when (> chain_executed_count 0))
  (targets chain_executed (ap 1))))
```

## AP·CP 자원 규칙

- `fighter`의 `(ap INITIAL)`과 `(max_ap MAXIMUM)`은 해당 참가자의 AP를 설정한다. `scenario`의 `(team_cp TEAM INITIAL [MAXIMUM])`은 편성에 있는 팀의 CP를 초기화한다. 팀마다 한 번 선언할 수 있다. 초기값은 기본 0이며 지정한 상한 이하여야 한다. 상한을 생략하면 기존 정수 상한을 사용한다. 명시적 상한에는 0도 허용된다.
- `(ap VALUE)`는 대상 개인의 AP, `(cp VALUE)`는 대상이 속한 팀의 CP를 변경한다. 양수는 획득, 음수는 차감이며 결과를 0과 상한 사이로 제한한다. 팀에 한 번 지급하려면 `(targets self (cp VALUE))`처럼 한 대상을 선택한다. 여러 아군을 대상으로 하면 같은 팀에 대상 수만큼 연산을 수행한다.
- `turn_acquired owner`는 행동 가능 여부를 확인하기 전의 턴 획득을 관측한다. `(event_turn_source normal)`과 `(event_turn_source extra)`는 원인 사건을 둘러싼 턴을 구분한다. 입장 중에는 둘 다 거짓이다. `skill_used`는 실제 스킬 사용을 관측한다. 일반 직접 행동과 추가 턴의 직접 행동은 `event_action_kind selected`에 턴 출처를 결합해 구분한다. `counter`, `revenge`, `swift_response`, `assist`, `follow_up`, `chain_member`로 자동 스킬 종류를 선택할 수 있다.
- 공격 스킬 사용 자체는 `skill_used`에 `(when (event_skill_class attack))`을 결합해 관측한다. 공격 접촉에 따른 규칙은 `attack_contact owner` 또는 `attack_hit owner`를 사용한다. `attack_contact`는 피해 미산정 접촉도 포함한다. 피격 규칙은 동일 사건에서 주체를 `enemy`로, `(target owner)` 또는 `(target other_ally)`로 피격 관계를 지정한다. 실제 HP 손실이 조건이면 `damage_applied`에 `(when (> event_hp_lost 0))`을 결합한다.
- `unlimited`는 일치 사건마다, `(per_action N)`은 원인 행동마다 최대 N번, `(per_action_target N)`은 원인 행동과 사건 대상의 쌍마다 최대 N번 예약한다. 마지막 한도에는 원인 행동 ID와 사건 대상이 모두 필요하다. 별개 자동 스킬은 자체 행동 ID를 가진다. `scaled_damage` 클립은 대상마다 기존 단일 `attack_hit`을 유지한다. 그 사건에서 `event_clip_hits`는 양수 계수로 판정된 일반·치명 타격 수를 반복 횟수까지 포함해 반환한다. `missed`와 0 계수 타격은 집계에서 제외하며 무적으로 클립 판정을 건너뛴 경우는 0이다. 클립 정보가 없는 사건에서 이 값을 평가하면 오류다. 실드·분담·사망 및 기존 피해 반응은 클립 단위로 처리한다. [클립 정산](game/DAMAGE_FORMULA.md#클립-정산과-전투-이벤트)

다음은 합성 시나리오의 수치다. 장비 `resource-rules`를 선택한 참가자가 일반 턴을 얻으면 AP 2를 받고, `defender`에게 공격 접촉을 내면 행동당 대상마다 AP 1을 받는다. 직접 스킬 사용 뒤에는 자신과 유효 속성이 같은 생존 아군 수만큼 팀 CP를 얻는다. 자기 자신까지 세려면 `other_allies` 대신 `allies`를 쓴다. `element_is`로 특정 속성을 고정할 수도 있다.

```lisp
(passive (equipment resource-rules)
  (trigger opening turn_acquired owner unlimited
    (when (event_turn_source normal)) (targets self (ap 2))))
(passive (equipment resource-rules)
  (trigger defender-contact attack_contact owner (per_action_target 1)
    (when (battle_type event_target defender)) (targets self (ap 1))))
(passive (equipment resource-rules)
  (trigger affinity skill_used owner (per_action 1)
    (when (event_action_kind selected))
    (targets self (cp (target_count (where other_allies (same_element actor target)))))))
```

`scenario`에서 팀의 시작값과 상한을 정하고 참가자의 장비를 활성화한다.

```lisp
(team_cp blue 3 10)
(fighter a caster blue (ap 2) (max_ap 6) (equipment resource-rules))
```

수급은 콘텐츠가 등록한 Trigger와 명시적 효과에서 발생한다. 같은 보상을 공통 패시브로 옮길 때 한쪽 선언에만 둔다. 서로 다른 출처의 보상은 각 Trigger 또는 효과에 따라 합산된다. 기존 장비·성장 조건으로 규칙 등록을 제어할 수 있다. 비용, 발동 및 자원 변경 사건의 순서는 [엔진 가이드](ENGINE_GUIDE.md#자원-정산-순서)를 따른다.

### 팩 공통 자원 규칙

공통 장비, 자원 규칙, 체인 개시의 정의 문서는 [라이브러리](CONTENT_LIBRARY_GUIDE.md)에서 시나리오별로 선택할 수 있다. 실행에서는 참가자의 `(equipment ...)`와 시나리오의 `enable_rule`, `enable_chain`을 각각 작성한다. 정의만 공급한 규칙과 체인은 활성화되지 않는다. 작성하는 편성의 CP와 모드별 사용 조건은 시나리오에서 명시한다.

`(rule ID (scope unit|team) (passive TRIGGER) ...)`는 독립 효과 Trigger를 팩 문서에 정의한다. 시나리오의 `(enable_rule ID [(team TEAM)] [(except FIGHTER ...)])`에서 활성화한다. 팀을 생략하면 양 팀이 대상이다. 같은 시나리오에서 ID 하나를 한 번 활성화한다. 공통 규칙에서 직업·속성·편성은 기존 `battle_type`, `element_is`, `same_element`, `target_count` 등으로 조건을 지정한다.

```lisp
(rule mage-area (scope unit)
  (passive (trigger charge attack_hit owner (per_action_target 1)
    (when (and (battle_type owner mage) (event_area)))
    (targets self (ap 2)))))
(rule team-opening (scope team)
  (passive (trigger opening entered_battle owner 1
    (targets self (cp (+ 1 (target_count (where other_allies (same_element owner target)))))))))
```

예를 들어 시나리오에 `(enable_rule mage-area (team blue) (except guest))`와 `(enable_rule team-opening (team blue))`를 둔다. 예제의 수치는 합성 값이다. 참가자 규칙은 참가자별 발동 이력을 갖는다. 팀 규칙은 팀마다 하나의 발동 이력을 가지며 편성 순서에서 일치하는 첫 참가자를 `owner`로 참조한다. 팀 사건을 관측할 때는 `ally`, 팀 단위 턴 제한에는 `(per_turns all TURNS N)` 또는 `(per_turns ally TURNS N)`를 사용한다. 팀 효과가 대표 참가자의 사망 후에도 CP를 지급하려면 `(targets (life (role owner) any) (cp VALUE))`처럼 수신 대상의 생존 필터를 명시한다.

### 자동 행동의 부모 문맥과 WG 보정

`action_kind`와 `burst_level`은 실제 실행 중인 행동을 읽는다. `event_action_kind`와 `event_burst_level`은 Trigger가 관측한 사건의 행동을 읽는다. 자동 스킬 본문에서 `(parent_skill ID)`, `(parent_action_kind KIND)`, 값 `parent_burst_level`, 역할 `parent_actor`는 그 자동 행동을 직접 예약한 행동을 참조한다. 중첩 호출도 한 단계만 본다. 부모가 없으면 부모 조건은 거짓이고 단계는 0이다. `parent_actor`를 통해 부모의 스탯·속성을 읽기 전에는 `(has_parent_action)` 등으로 존재를 확인한다.

스킬 레벨·버스트에 따라 지급해야 하는 AP·CP 또는 기본 WG가 달라지면 기존 `level`이나 `burst`에서 같은 `effect` ID를 교체한다. 같은 기본기가 자동 행동에도 쓰이면 효과의 `(action_kind selected)` 등으로 지급 조건을 지정한다.

`(wg_modifier [GATE] self|other_allies AMOUNT)`는 유닛 정의에 선언한다. 공통 장비에서는 `(wg_modifier EFFECT_ID [GATE] self|other_allies AMOUNT)`를 쓴다. `AMOUNT`는 `(flat VALUE)` 또는 `(rate floor|ceil VALUE)`다. 실제 WG 차감 시 `owner`는 보정 제공자, `actor`는 스킬 실행자, `target`은 피격 대상이다. `other_allies`는 살아 있는 다른 팀원이 제공하는 보정을 합산한다. 예를 들어 아래 공통 장비는 물 속성 아군의 협공에만 보정을 제공한다.

```lisp
(equipment relay-seal
  (wg_modifier wet other_allies
    (rate floor (if (and (action_kind assist) (element_is actor water)) 70% 0))))
```

`received_ordinary`는 적이 받는 WG 보정을 선언한다. 버스트·협공·체인 개시와 체인 멤버를 제외한다. 제공자·요청 보정을 포함한 차감량을 기준으로 수신자별 배율 보정을 계산한다. 예를 들어 `(wg_modifier received_ordinary (rate floor -50%))`는 WG 4에서 2를, WG 3에서 1을 차감한다.

특정 요청에 붙는 보정은 기존 `assist`, `invoke`, `follow_up`을 감싼다. `(targets other_allies (with_wg_modifier (flat burst_level) (assist)))`는 요청 시점의 버스트 값을 그 협공에 전달한다. 호출자나 다른 자동 행동의 차감에는 붙지 않는다. 가산·비율과 기존 `wg_bonus`의 합성 순서 및 취소 경계는 [엔진 가이드](ENGINE_GUIDE.md#자동-행동과-wg-정산)를 따른다.

### 행동 경계의 대상

스킬 본체 전에 장착자 효과를 적용하려면 `before_skill_effects`를 사용한다. 장착자 본인의 독립 효과를 `ActionStarted` 발행 후 `SkillUsed`와 본체 평가 전에 실행한다. `when`, `probability`와 기존 발동 한도를 사용할 수 있다. 기존 `action_started` 반응은 기존 예약 순서를 따른다.

`event_action_selected`는 원 행동에 확정되어 전달된 선택 ID에 접근한다. `event_action_targets`는 스킬 시작에는 현재 상태에서 해석 가능한 공격 대상, 완료에는 원 행동의 직접 적 접촉 ID를 제공한다. 다단의 반복 접촉은 하나로 합치며 피해 분담으로 새로 생긴 수신자는 제외한다. 결정론적 자동 선택도 시작 대상에 포함된다. 난수나 앞선 효과의 결과에 의존해 시작에 확정할 수 없는 범위에는 대상을 공급하지 않는다. 공격이 아닌 스킬은 확정 선택 또는 시작에 해석한 대상 목록을 사용한다. 셀렉터의 수명 필터는 참조하는 시점에 적용된다.

`(event_action_single_target)`는 해당 경계의 ID가 하나이고 스킬이 광역으로 분류되지 않았는지 확인한다. `(event_action_attack)`과 `(event_action_area)`는 공격과 광역 여부를 확인한다. 광역 선언과 전원 대상 선택 방식은 생존 대상이 한 명이어도 광역으로 취급한다. 기존 `event_target` 및 `(event_single_target)`은 기존의 사건 수신자와 원 행동 입력 범위 의미를 유지한다.

`(event_action_dispelled CATEGORY TARGET)`는 `action_finished`에서 효과 소유자가 해당 행동의 스킬을 직접 실행해 `TARGET`에 속한 유닛의 상태를 실제 해제했는지 확인한다. `CATEGORY`는 `buff`, `debuff`, `unique`를 받는다. 제거 이벤트의 사유는 `Dispelled`여야 하며 제거 수행자와 행동 ID가 일치해야 한다. 같은 스킬의 시작 경계를 쓰는 독립 `before_skill_effects`는 별도 효과다. 대상 선택기는 행동 종료 상태에서 평가한다. 생사를 불문하고 제거 실적을 보려면 `(life allies any)`처럼 생명 필터를 명시한다.


## 보스 광폭화

유닛 정의의 `(rage (own_turns 4) 5 before_own_turn once cancel_on_break (enter windup) (exit recover))`는 자기 턴을 네 번 소비한 뒤 진입한다. `(hp_at_most 600)`은 최대 HP의 600‰ 이하에 처음 도달할 때 진입한다. `repeat`은 자기 턴 기준의 다음 배수 또는 HP가 임계 초과로 회복한 뒤 다시 임계 이하가 된 경우를 허용한다. `once`는 전투당 한 번만 허용한다.

`before_own_turn`은 진입 후 N번째 자기 턴 시작 직전에 만료하고 `after_own_turn`은 해당 턴을 정산한 뒤 만료한다. 진입이 자기 턴 중에 발생하면 진행 중인 턴은 지속 카운트에서 제외한다. `keep_on_break`는 Break 상태에서도 광폭화 진입과 유지를 허용한다. 선택적인 `enter`와 `exit`는 입력 대상이 없는 숨김 스킬을 가리킨다.

조건 `(is_rage_active ROLE)`은 피해 조건의 `target`과 `(where event_action_targets (is_rage_active target))`에서 사용할 수 있다. 후자는 행동 종료 사건의 실제 대상 중 그 시점에 광폭화 중인 유닛을 선택한다. 트리거 `rage_entered`와 `rage_ended`의 출처와 대상은 모두 해당 유닛이다. [정산 경계와 근거](game/GAME_RULES.md#보스-광폭화)
