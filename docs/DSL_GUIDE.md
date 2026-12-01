# BattleLab 외부 DSL

콘솔에서 사용자 정의 시나리오를 실행한다.

```powershell
dotnet run --project src/BattleLab.Console -- --scenario examples/scenarios/basic-battle.battle
```

문법은 괄호로 구분한 이름 있는 폼을 사용한다. 줄바꿈은 공백이며 세미콜론부터 줄 끝까지는 주석이다. FParsec은 각 폼과 원자의 파일 위치를 보존한다. 의미 검증은 중복 선언, 참조, 수치, 실행 범위를 확인한 뒤 전투 구성과 Engine AST를 만든다. 처음 발견한 오류를 파일명·행·열과 함께 보고한다. [FParsec 패키지](https://www.nuget.org/packages/FParsec/1.1.1)

## 전투 객체와 구성

```text
(unit scout
  (stats (speed 100) (max_hp 100) (attack 20))
  (skill shot
    (cooldown 2)
    (effect hit (targets chosen (scaled_damage (stat actor attack) 1.2)))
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

`act ID SKILL [TARGET ...]`는 스케줄러 순서에 맞춘 명시적 스킬 선택이다. 대상을 지정하지 않은 스킬은 `self` 등 효과 내 선택자를 사용할 수 있다. 계획에 없는 턴에는 엔진의 스킬 선택 불가 정책이 적용된다. 턴 한도나 종료 시 소진되지 않은 행동이 있으면 실행 오류를 보고한다.

## 효과와 상태

- `(targets SELECTOR OP)`는 하나의 연산을 같은 스냅샷에서 평가한다. `(each SELECTOR EFFECT ...)`는 대상별로 순차 실행한다. 선택자는 `self`, `chosen`, `allies`, `other_allies`, `enemies`, `previous` 및 `(limit SOURCE N)`, `(highest SOURCE STAT)`, `(random SOURCE N)`이다.
- `(sequence EFFECT ...)`, `(when CONDITION EFFECT)`, `(chance RATE THEN ELSE)`를 전체와 단일 대상 범위에서 각각 사용할 수 있다. `each` 안의 새 `targets`나 `each`는 의미 오류다. `(attempt STATUS RATE normal|ignore check|ignore EFFECT)`는 단일 대상에만 사용한다. 기본 발동률을 이미 검사했다면 `RATE`에 `skip`을 쓴다.
- 연산은 `damage`, `scaled_damage SCALE MULTIPLIER`, `heal`, `gauge`, `apply STATUS [VALUE]`, `remove STATUS`, `extend_status STATUS TURNS`, `extra_turn`, `invoke SKILL SELECTOR`를 지원한다. 호출은 `self` 범위에서 자신이 보유한 스킬을 별도 행동으로 예약한다.
- 값은 십진수와 분수, 백분율, `(stat actor|owner|target STAT)`, 전위 산술 `(+ A B)` 등을 지원한다. `target`은 단일 대상 범위에서 읽는다. 조건은 수치 비교, `alive`, `has_status`, `event_status`, `and`, `or`, `not`이다. 확률과 비율에서 `30%`는 3/10이고, 게이지에서 `30%p`는 30이다. 십진 입력은 정밀도를 넘으면 거부한다.
- `(trigger ID EVENT SOURCE BATTLE_LIMIT EFFECT)`는 상태, 스킬 또는 `(passive TRIGGER)`에 등록한다. 지원 사건은 `turn_started`, `turn_ended`, `attack_hit`, `status_applied`, `status_duration_extended`다. 주체는 `owner`, `any`, `ally`, `other_ally`, `enemy`다. 상태에 붙은 Trigger에서 스킬 호출은 현재 지원하지 않는다.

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

첫 버전은 위 문법을 지원한다. 미지원 폼은 의미 오류다. 개별 상태 인스턴스 연장, 전체 Engine AST, 인터셉터의 텍스트 정의, 사용자 정의 난수 알고리즘, AP·CP·WG와 자동 전투는 제공하지 않는다. 더 많은 예제는 [시나리오 폴더](../examples/scenarios)에 있다.
