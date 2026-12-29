# 스탯 기반 피해 공식

## 정수 피해 모델 `stat-damage-v2`

Outerpedia의 Steam 1.4.22 클라이언트 분석과 리소스 1.11.702를 출발점으로 삼았다. BattleLab 테스트의 수치는 명세에서 계산한 합성 기대값이다. 독립 인게임 관측은 아직 없다. [조사 기준 커밋](https://github.com/Sevih/outerpedia/tree/50e55644f7920289204c03c473d4527cf89df2c0)

`scaled_damage`는 일반 스탯 공격의 실행 경로다. 공격력·방어력의 유효 스탯을 정수로 절삭하고 비율은 퍼밀로 바꾼다. 기본 피해, 방어, 합산 피해율, 표식, 속성, 빗나감, 최종 피해 보정 순서로 정수 연산한다. 방어 항의 하한은 -999000이고 합산 피해율의 하한은 300‰다. 피해율 또는 타격 계수 0은 즉시 0을 반환하며 다른 경우 최소 1을 요청한다. 중간 계산에는 임의 정밀도 정수를 사용하며 Int32 요청 범위를 넘으면 오류를 반환한다.

피격자의 기본 `final_damage_reduction`과 조건이 활성인 상태의 감소량을 독립 후보로 읽는다. `flat`은 선언된 비율, `rate`는 피격자 기본 감소량에 그 상대 보정 하나를 적용한 비율이다. 후보별로 퍼밀로 절삭하고 가장 큰 값 하나를 최종 피해 배율에서 차감한다. 조건을 충족한 후보의 출처와 중복 횟수는 선택에 영향을 주지 않는다. 공격자의 최종 피해 증가분은 같은 배율에 더한다. 이 수신 보정은 고정 피해와 지속 피해의 계산 대상에 포함되지 않는다.

Preservation은 피해 요청 직전 피격자의 손실 HP 비율에 돌파별 최대치를 곱해 일반 `damage_reduction`에 더한다. 이 잠정 모델에서는 일반 감소 계층을 읽는 공격과 DoT에 해당 보정이 들어간다. 일반 피해율의 하한과 최종 감소 후보 중 최대값을 선택하는 규칙은 각각 기존 공식을 따른다. 최종 단계 뒤에 기존 피해 상한과 보호막을 정산한다. [장비별 근거와 미관측 범위](../OUTERPLANE_NORMAL_EQUIPMENT_EFFECTS.md#preservation과-punishment)

무조건 적용되는 대상 자신의 피해 차단은 무적으로 처리해 RNG 소비 전에 0을 요청한다. 조건부 차단은 기존 Damage Interceptor에서 평가한다. HP 기반 공격 대체를 선언할 때는 효과에서 요구하는 시점의 스탯을 지정해야 한다. 기존 두 입력 형식도 이 경로에 연결하며, 배율 형식에서 계산한 기본 피해는 퍼밀 정밀도로 절삭해 방어 단계에 넘긴다.

### 클립 정산과 전투 이벤트

클립의 명시된 타격을 순서대로 계산한다. 반복 0은 1회이며 총 계수는 실제 실행 계수의 합이다. 대상별로 첫 타격 결과와 진입 스탯을 사용해 총 계수 기준 피해를 계산한다. 개별 타격 합이 그보다 작으면 마지막 양수 계수 타격에 차이를 더한다. 타격 결과를 재사용해도 순수 계산 API는 타격별 스탯을 받을 수 있다. DSL은 대상별 클립 진입 스탯을 사용한다. 양수 `EventEffect`의 실제 실행 경계는 미확인이다.

`roll`을 지정한 그룹의 첫 타격은 BattleLab 난수 계약에 따라 회피부터 판정하고, 회피하지 않으면 공격자의 유효 치명 확률을 판정한다. 반복 타격과 `reuse` 그룹은 이전 결과를 사용한다. 확률 0과 1은 난수 워드를 소비하지 않는다. 그룹별 판정 정책과 회피 확률은 DSL 선언에 따르며 실제 게임의 정확한 RNG 경계와 회피 스탯 조립은 검증이 필요하다.

BattleLab의 클립은 대상별로 단일 공격 접촉 및 피해 요청을 발생시킨다. 양수 계수 타격 중 치명타가 하나라도 있으면 요청을 치명타로 분류한다. HP 변경, 실드, 분담, 피해 상한 및 반응 예약은 기존 파이프라인에서 요청 단위로 정산한다. 타격마다 반응을 예약하는 게임 규칙과 PvP 피해 상한 소비 단위는 추가 관측이 필요하다. 여러 클립을 명시적으로 실행하면 각 클립이 요청을 발생시킨다.

### 조건부 피해율과 지속 피해

스탯 비례 효과는 개별적으로 `min(1000, stat × factor / 1000)`을 계산해 합산 피해율에 더한다. 스탯은 대상·발동자·소유자 등 효과가 요구하는 참조를 DSL에 명시한다. 대상 HP 20,000과 계수 30‰는 피해율 600‰를 더한다. 부족한 적 수에 비례하는 효과는 명시된 적중 대상 수 1–4에 대해 `factor × (4 − count)`를 추가한다. 생존 적 수나 실제 공격 범위와의 관계는 해당 효과의 근거에 따라 선언한다.

상태·장비의 `damage_rate_modifier`는 대상별 요청을 만들 때 퍼밀 식을 0 방향으로 절삭한 뒤 기존 `damage_rate`와 합산한다. 일반·치명 결과가 이 기여분을 공유하며, 치명 피해율과 받는 피해 감소는 기존 공식에서 정산한다. 같은 요청의 후행 WG 변화는 이미 계산한 보정에 소급하지 않는다. 피해율 하한, 표식·속성·최종 감소 적용 순서와 클립 정산은 그대로 적용된다. [출처별 선언과 콘텐츠 전환](../DSL_GUIDE.md#상태와-공통-장비의-조건부-피해율)

지속 피해의 순수 계산은 `스탯 × 계수`에 같은 방어 항을 적용한 뒤 받는 피해 감소를 최대 900‰까지 적용한다. 일반 공격의 치명, 속성, 표식, 빗나감, 합산 피해율 하한 및 최소 피해 1을 적용하지 않는다. `dot_damage`는 주기 피해 프로필로 기존 파이프라인에 전달하며, 계산에 쓰는 스탯 값은 효과 실행 시 읽는다. 실제 상태 부여 시점의 스탯 스냅샷, 폭발, 중첩, 별도 DoT 증가는 검증 대상이다. 고정 피해와 대상 HP 기반 역회복은 각각 별도 효과의 의미를 따른다.

Infraction의 비치명 보정은 일반 분기의 피해율 합에 들어가며, glancing은 그 합으로 계산한 뒤 기존 감산을 적용한다. 치명 분기는 공통 피해율과 치명 수치만 사용한다. [장비별 조건과 개발 가정](../OUTERPLANE_NORMAL_EQUIPMENT_EFFECTS.md#조건부-공격-피해율)

## Rational 피해 모델 `stat-damage-v1`

자료 확인일은 2026-12-01이다. `DamageFormula.calculate`의 독립 계산 계약과 v1 모델의 조사 기록이다. DSL 전투는 v2를 실행한다. 실제 게임 공식의 일치 여부는 실측이 필요하다.

## 공식 공지에서 확인한 규칙

- 피해 증가와 받는 피해 감소는 합산 후 서로 차감한다. 치명타일 때 치명 피해와 받는 치명 피해 감소도 같은 계산 영역에 들어간다. 방어력과 최종 피해 증감은 이후 별도 영역에서 적용된다. [1월 22일 아우터레터](https://annoucements.outerplane.vagames.co.kr/2026/01/22/outerletter_260122_kr/) · [2월 11일 피해 증감 공지](https://annoucements.outerplane.vagames.co.kr/2026/02/11/dmg_increase_n_reduction_kr/)
- 2026년 2월 24일 업데이트로 받는 피해 감소 및 받는 치명 피해 감소를 통한 최대 감소 폭을 70%로 제한했다. 방어력과 최종 피해 감소에는 이 제한이 적용되지 않는다. [2월 24일 업데이트 노트](https://annoucements.outerplane.vagames.co.kr/2026/02/23/patch_note_kr/) · [2월 11일 공지 영문판](https://annoucements.outerplane.vagames.co.kr/2026/02/11/notice-damage-increase-reduction-stat-mechanics-and-upcoming-improvements/)

## 커뮤니티 자료에 근거한 가설

- 방어력 배율의 상수 `K = 1000`, 관통에 의한 유효 방어력 감소, 기본 치명 피해 배율 1.5는 초기 모델에 사용한다. 정확한 방어력 공식과 상수는 실측이 필요하다. [Mirsha Mathematics 101](https://www.reddit.com/r/outerplane/comments/17opgft) · [Outerpedia 스탯 가이드](https://kr.outerpedia.com/guides/general-guides/stats) · [커뮤니티 전투 메커닉 가이드](https://gameplay.tips/guides/outerplane-game-mechanics-guide.html)
- 불은 땅에, 땅은 물에, 물은 불에 우위이며 역방향은 열위다. 빛과 어둠은 서로에 대해 우위다. 우위 1.2, 중립 1, 열위 0.8을 적용한다. 속성이 없는 단위는 중립이다. 실제 속성 보정이 들어가는 계층은 미확인이다. [커뮤니티 유닛 가이드](https://gameplay.tips/guides/outerplane-definitive-unit-guide-types-growth-equipment.html)
- 스킬에 따라 공격력, 최대 체력 또는 방어력이 스케일링에 사용될 수 있다. 스킬별 실제 계수와 추가 피해의 적용 계층은 별도 확인이 필요하다. [Outerpedia 용어 가이드](https://outerpedia.com/guides/general-guides/terminology)

## 엔진 구현 정책

```text
BaseDamage = ScalingStat × SkillMultiplier + BaseBonus
EffectiveDefense = Defense × (1 − clamp(Penetration, 0, 1))
DefenseMultiplier = 1000 / (1000 + EffectiveDefense)
NormalMultiplier = max(0.3, 1 + DamageIncrease − DamageReduction)
CriticalMultiplier = max(0.3, CriticalDamage + DamageIncrease − DamageReduction − CriticalDamageReduction)
FinalDamageMultiplier = max(0, 1 + FinalDamageIncrease − FinalDamageReduction)
Damage = BaseDamage × DamageMultiplier × DefenseMultiplier × ElementMultiplier × FinalDamageMultiplier
```

`BaseBonus`는 선택적인 기본 피해 합산 항이다. 기본 스탯을 대체하는 스킬은 `ScalingStat` 쪽에서 스탯을 선택한다. 위 `0.3` 하한의 적용 지점과 최종 피해 증감의 합산·하한은 구현 가설이다. 최종 피해 증감의 실제 중첩 정책은 효과별로 확인이 필요하다.

스킬은 치명타 판정, 금지, 확정을 선택할 수 있다. 기본 판정은 유효 치명 확률을 0~100%로 제한하고 대상별로 한 번 수행한다. 0%와 100%에서는 난수 워드를 소비하지 않는다. 치명타 판정 단위, 치명타 저항과 특수 강타는 실제 게임에서 추가 확인이 필요하다.

중간 수치는 정확한 `Rational`로 유지한다. 정수 피해 요청을 생성할 때 0 방향으로 절삭하며, 이 절삭 위치는 구현 가설이다. 최소 1 피해와 무작위 피해 편차는 적용하지 않는다. 분담은 기존 요청의 금액을 이전하고, 스탯 공식이나 치명타를 다시 평가하지 않는다. [계산과 Interceptor의 경계](../ARCHITECTURE.md#피해-요청과-interceptor)

공격력 5000, 스킬 계수 1.5, 방어력 2000, 관통력 30%, 치명 피해 250%, 피해 증가 20%, 피해 감소 30%, 치명 피해 감소 50%, 중립 속성, 최종 보정 1인 치명타 예제의 유효 방어력은 1400이다. 피해 증감 배율 1.9, 방어력 배율 `5/12`를 적용하면 정수화 전 피해량은 5937.5이고 요청량은 5937이다. `--formula-demo`는 같은 입력의 v2 전투 결과를 표시한다.

## Blitz의 대상 공격력 피해율

`BT_DMG_TARGET_STAT`는 수신자별 유효 공격력 `A`와 돌파 계수 `p`로 `min(trunc(A × p / 1000), 1000)‰`를 계산해 일반 피해율에 합산한다. 최대 돌파에서 `A=1000/2000/12000`이면 각각 +100/+200/+1000‰다. 치명·방어·감경과 피해 상한·실드는 기존 정량 공격 경로를 따른다. [클라이언트 피해 공식](https://github.com/Sevih/outerpedia/blob/a11721e34249d23f6b0f29f09b2de766556b77c5/docs/specs/damage-formula.md#L581-L630)

단일·광역 정량 공격과 반격 등 같은 경로를 사용하는 자동 공격에서 수신자의 클립을 만들 때 공격력을 읽는다. 해당 클립의 각 타격에는 같은 기여를 적용한다. 고정·추가·지속 피해와 비정량 접촉에는 적용하지 않는다. 실게임의 자동 행동 범위 및 타격 사이 공격력 변화에 대한 재조회 시점은 관측이 필요하다.
