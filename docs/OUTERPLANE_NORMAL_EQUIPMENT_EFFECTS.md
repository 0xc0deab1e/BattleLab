# 일반 장비 효과 분류와 구현 단위

기준 BattleLab main `ab77a01`, 공개 [Gear Solver GV802 파생 장비 패시브](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json) 및 equipment 정의. 원본 데이터 전체를 복제하지 않는다.

647개 장비 패시브 ID 중 631개는 설명만, 16개는 statsByTier도 제공한다. 숫자와 색상 태그를 제거한 첫 단계 설명으로 전체 94개 패턴, 6성 359개 ID의 74개 패턴을 찾았다. 이는 동치 판정이 아니라 검토 시작점이다. 복합·변형·등급 및 실제 발동 조건/스탯 층이 다르면 같은 이름이라도 분리한다. 별도 multi-tier-passives 213개 ID는 장비 정의상 전용장비 131개와 탈리스만(ooparts) 82개로, 일반 장비 패시브 분모에 합산하지 않는다.

## 구현 원칙

- 원본 장비 정의 ID → 해석된 효과 정의 ID와 돌파 단계. 슬롯·성급·강화·돌파와 장착 인스턴스를 구조적으로 유지하고, 설명 문장을 런타임에서 해석하지 않는다. 기존 정적 옵션은 조립기로, 발동 효과는 공통 DSL/Engine 경로로 전달한다.
- 형태가 같은 효과는 조건, 수신자, 시점, 제한 횟수, 수치 단위를 명시해 기존 효과/상태/Trigger를 재사용한다. 같은 수치만으로 효과를 통합하지 않는다. 복합 장비는 한 장비의 여러 효과를 합성한다.
- 계정 Import와 수동 DSL, 장비·성장·상대 가설 재조립이 같은 효과를 실행하고 새 배정에서 이전 효과가 제거되어야 한다. 해당 장비 원본의 확인된 수치와 발동 계약, 미확정 관측을 분리한다.
- #652로 공통 전달 및 실제 대표 효과 세 가지를 검증한다. 다음 표의 일곱 계열은 탐색/개발 책임 기준이다. 개별 ID 647개를 Issue 647개로 만들지 않는다.

## 6성 패턴 전체 분류

| 효과 계열 | 패턴 | ID | 대표 ID (각각 한 패턴) |
| --- | ---: | ---: | --- |
| 직접 피해율·피해 기반 계산 | 15 | 83 | 754, 764, 767, 769, 772, 775, 784, 787, 1781, 1785, 1790, 1793, 1795, 1798, 1800 |
| 행동·자원·게이지·쿨타임 | 12 | 53 | 629, 755, 757, 770, 771, 773, 790, 1662, 1762, 1766, 1789, 1796 |
| 적 상태 부여·제어 | 7 | 36 | 654, 655, 756, 761, 1783, 1787, 777 |
| 보호막·회복·정화·지속시간 | 13 | 57 | 641, 758, 760, 765, 768, 1663, 1764, 1772, 1774, 1782, 1786, 1788, 788 |
| 입장·행동·조건 버프 | 14 | 56 | 763, 778, 780, 781, 783, 785, 786, 789, 1763, 1765, 1767, 1792, 1799, 1802 |
| 누적·동적 스탯 | 8 | 51 | 759, 766, 1760, 1768, 1770, 1773, 1797, 1801 |
| 특수 합성·타인 공급·사망·반응 | 5 | 23 | 774, 776, 1761, 1769, 1771 |

대표 ID는 정규화 패턴의 첫 원본 ID다. 예를 들어 출혈·보호막은 명칭이 다른 원본도 같은 설명 패턴일 수 있다. 실제 단계 수치·확률·조건을 읽기 전에는 같은 동작이라고 단정하지 않는다.

## 실행 단위

| Issue | 실제 우선 연결 범위 | 직접 선행 |
| --- | --- | --- |
| [#652](https://github.com/0xc0deab1e/BattleLab/issues/652) | 공통 ID·돌파 전달, Reliability·Assurance·Momentum | 없음 |
| [#654](https://github.com/0xc0deab1e/BattleLab/issues/654) | Recuperation·Cycle·Alacrity | #652 |
| [#655](https://github.com/0xc0deab1e/BattleLab/issues/655) | Scorching·Hunt·Incision | #652 |
| [#656](https://github.com/0xc0deab1e/BattleLab/issues/656) | Protection·Solidity·Uplift | #652 |
| [#657](https://github.com/0xc0deab1e/BattleLab/issues/657) | 광역·반격·PvP·타 아군 대 보스 피해율 | #652 |
| [#658](https://github.com/0xc0deab1e/BattleLab/issues/658) | 처치·피격·약화 성공·치명 게이지 | #652 |
| [#717](https://github.com/0xc0deab1e/BattleLab/issues/717) | [행동 종료 시 방어력 감소 대상·약화 해제 AG](OUTERPLANE_NORMAL_EQUIPMENT_ACTIONS.md#행동-종료-조건부-ag-717) | #652 |
| [#659](https://github.com/0xc0deab1e/BattleLab/issues/659) | 행동·턴 시작·치명·피격 누적 스탯 | #652 |
| [#665](https://github.com/0xc0deab1e/BattleLab/issues/665) | 회복·약화 해제 | #652 |
| [#666](https://github.com/0xc0deab1e/BattleLab/issues/666) | 행동·피격·처치·턴 조건 강화 | #652 |
| [#667](https://github.com/0xc0deab1e/BattleLab/issues/667) | 비공격·아군 광역 사용 AG | #652 |
| [#694](https://github.com/0xc0deab1e/BattleLab/issues/694) · [#695](https://github.com/0xc0deab1e/BattleLab/issues/695) · [#696](https://github.com/0xc0deab1e/BattleLab/issues/696) | [Splendor·Reincarnation·Solidarity](OUTERPLANE_NORMAL_EQUIPMENT_RECOVERY.md#694696-장신구-개전-보호막부활피해-분담), 27개 동등 ID | 없음 |

일반적인 효과는 기존 DSL로 먼저 구현하고, 실행 문맥이 실제로 부족할 때만 범용 계약을 별도 등록한다. 피해 분담, 부활, 피해 감소 무시, 손실 HP 복합 반격의 합성·선후관계는 그 원본과 기존 계약을 먼저 대조한다. #639 반격 세트가 일반 장비 반격 확률과 어떤 공통 경로를 구성하는지도 확인한다. 현재 분류 결과를 전체 구현 완료나 전체 후속 Issue 목록으로 해석하지 않는다.

## 조건부 공격 피해율

[#657](https://github.com/0xc0deab1e/BattleLab/issues/657)과 [#698](https://github.com/0xc0deab1e/BattleLab/issues/698)은 GV802의 고유 옵션 그룹과 돌파 설명이 일치하는 [37개 원본 ID](../src/BattleLab.Outerplane/NormalEquipmentPassives.cs)를 지원한다. 아래 수치는 돌파 0~4의 일반 피해율 증가량이다.

| 대표 ID와 슬롯 | GV802 구조화 효과 | 조건 및 증가량 |
| --- | --- | --- |
| 784 무기 | `BID_IRREGULAR_UO_WEAPON_4` | 광역 공격 20/25/30/35/40% |
| 787 무기 | `BID_IRREGULAR_UO_WEAPON_7` | 반격 25/31.2/37.5/43.7/50% |
| 1785 장신구 | `BID_ITEM_UO_ACC_20` | 명시적 PvP 20/25/30/35/40% |
| 1790 장신구 | `BID_ITEM_UO_ACC_25` | 장착자가 살아 있을 때 타 아군의 보스 대상 공격 10/12.5/15/17.5/20% |
| 1781 장신구 | `BID_ITEM_UO_ACC_16` | 비치명 공격 20/25/30/35/40% |

`battle_mode`는 [시나리오](DSL_GUIDE.md#전투-객체와-구성)에 명시한다. 자연 상성과 상태가 부여한 강제 상성은 기존 속성 계층에서 독립적으로 정산한다. 광역 여부는 해결된 공격 정책을 따르고 다단 공격은 엔진이 정한 각 타격의 판정에 해당 피해율을 사용한다. Glancing이 감산 피해를 내면 비치명으로 취급한다. 광역·다단·glancing의 실제 게임 정산은 미관측 개발 가정이다. 장비 보정은 기본 피해율에 합산하고 최종 피해 감소는 기존 순서로 적용한다. 고정 피해와 DoT에는 이 장비 보정이 적용되지 않는다.

[삼중 호스트 검증](../web/scripts/verify-normal-equipment.mjs)은 합성 소스와 GV802 장비 ID로 장착/제거, Seed/Exact, Import, 장비 후보 및 상대 가설을 대조한다.

## 동적 일반 피해율 (#697)

[GV802 원본 장비](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/equipment.json) · [구조화 효과](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/buffs.json) · [단계 설명](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json) 및 [#697 완료 조건](https://github.com/0xc0deab1e/BattleLab/issues/697)을 기준으로 세 계열의 25개 동등 ID를 추가했다. [등록표](../src/BattleLab.Outerplane/NormalEquipmentPassives.cs)와 같은 슬롯의 돌파 0~4에 적용된다.

| 효과 | 원본 ID | 단계별 일반 피해율 증가량 |
| --- | --- | --- |
| Powerful Strength (무기) | 14, 164, 314, 464, 614, 764, 92101, 92102, 92103, 93371, 93372, 93373 | 300/375/450/525/600‰ × 현재 손실 HP 비율 |
| Vanity: Precision (장신구) | 1800, 93321, 93322, 93323 | 100/125/150/175/200‰ × 현재 일반 강화 수 |
| Militarism (무기) | 25, 175, 325, 475, 625, 646, 775, 92211, 92212, 92213 | 타 아군 피해율에 공급자 현재 방어 × 25/31/37/43/50 ÷ 1000‰ |

Powerful Strength와 Vanity: Precision은 자신의 적 대상 공격, Militarism은 같은 팀의 살아 있는 장착자 이외 아군의 적 대상 공격에 적용된다. 기존 일반 피해율 선언의 값 표현식에서 현재 HP·강화·유효 방어를 읽으므로 회복·강화 해제·방어 보정·공급자 사망은 이후 피해 요청에 반영된다. 개별 타격을 생성한 공통 피해 요청의 내부 순서는 바꾸지 않는다. 현재 일반 강화는 Buff 범주의 상태 인스턴스 수(Unique, Debuff 제외)로 잠정 정의한다. Militarism은 원본 계수를 사용하여 공급자별 per-mille 값을 정수 절삭 후 일반 피해율에 합산한다(공개 문구의 방어 400/320/270/230/200당 1%와 중간 단계의 근사 관계). 축제 무기 646(#711)의 GV802 `BID_FESTIVAL_UO_WEAPON_2`는 775와 동일한 `BT_DMG_CASTER_STAT/ST_DEF` 계수이나 공개 설명은 방어의 2.5/3.1/3.7/4.3/5%당 피해 1%로 다르게 표기되어 있다. 구조화 계수를 사용한다. 이 절삭, 복수 공급자 중첩, Buff 인스턴스/스택 경계 및 실게임 정산 시점은 미관측 개발 가정이다.

대표 T4 기준 피해 1000은 손실 HP 50%에서 1300, 일반 강화 2개에서 1400, 타 아군 공급자의 방어 1000에서 1050이다. 고정 피해·DoT는 그대로 유지하고 일반·최종 감소는 종전의 계층을 사용한다. [실행 회귀](../web/scripts/verify-normal-gear-dynamic-damage.mjs)는 동등 ID 및 단계, 동일 행동 내 상태 변화, 공급자 생명·다중 공급, 일반/치명/고정/DoT, Seed/Exact, 장착/제거, Import, 보유 장비 재배정과 상대 팀 가설을 공통 호스트 경로에서 대조한다.

## #652 지원 범위

GV 1.11.802의 장비 정의와 패시브 행을 대조하여 아래 33개 원본 ID를 등록했다. 대표 6성 ID는 굵게 표시했다. 나머지 ID는 같은 장비의 성급·획득 변형이며, 설명의 발동 조건과 다섯 단계 수치가 모두 일치한다. [GV802 장비 정의](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment.json) · [GV802 패시브](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json)

| 장비 및 효과 | 원본 정의 ID | T0 / T1 / T2 / T3 / T4 |
| --- | --- | --- |
| Last Hope · Reliability | 22, 172, 322, 472, 622, **772**, 92181, 92182, 92183, 93481, 93482, 93483 | 기본 공격과 기본기 버스트 피해 +20/25/30/35/40% |
| Snow-white Embrace · Assurance | 19, 169, 319, 469, 619, **769**, 92151, 92152, 92153, 93381, 93382, 93383 | 소유자 HP 70% 이상에서 적에게 주는 피해 +20/25/30/35/40% |
| Talisman of Animosities · Momentum | 5, 155, 305, 455, 605, **755**, 92011, 92012, 92013 | 단일 대상 스킬 사용 시 소유자 AG +5/6/7.5/8.5/10%p |

대표 장비 세 가지의 슬롯은 모두 무기다. Last Hope와 Snow-white Embrace의 조건과 T0은 공식 패치에서, T4는 공개 장비 페이지에서 확인했다. Momentum의 단일 대상 조건과 T4도 공개 페이지와 일치한다. 중간 돌파 수치는 GV802 행을 사용했다. [공식 패치](https://annoucements.outerplane.major7.kr/2025/12/15/update-12-16-tue-patch-note/) · [Last Hope](https://es.outerpedia.com/equipment/last-hope) · [Snow-white Embrace](https://outerpedia.com/equipment/snow-white-embrace) · [Talisman of Animosities](https://outerpedia.com/equipment/talisman-of-animosities)

- Reliability와 Assurance는 기존 일반 피해율로 적 대상 스킬 피해 요청마다 평가한다. Reliability는 기본기 슬롯의 스킬을 기준으로 버스트와 같은 기본기를 실행하는 반격을 포함하며 협공과 스킬 체인은 제외한다. Assurance는 각 피해 요청에서 정확한 현재 HP 비율을 비교하며 70%를 포함한다.
- Momentum은 선택한 스킬의 `skill_used` 사건에서 한 번 지급하고 기존 행동 후 Trigger 경계에서 AG를 더한다. 해결된 선택 대상이 하나이고 광역 표시가 없는 경우를 단일 대상으로 본다. 이 조건을 만족하는 기본기·버스트도 포함한다. 협공·반격·스킬 체인 및 별도 입력 대상 없는 스킬은 제외한다. 피해·명중 여부와 지급을 연동하지 않는다.
- 이 발동 단위와 경계는 개발 가정이며 실제 전투 관측은 미확보 상태다.

원본 ID·슬롯·단계별 수치는 [등록표](../src/BattleLab.Outerplane/NormalEquipmentPassives.cs)에 있고, [공통 효과 선언](../src/BattleLab.Dsl/NormalEquipment.fs)이 기존 장비 Trigger와 피해율에 연결한다. 무기와 장신구의 각 슬롯을 독립적으로 공급한다. 정적 패시브 행과 특이점은 스탯 조립이 계속 계산한다. 등록 대상 밖의 설명형 효과는 `equipment-passive/<ID>` deferred로 표시한다. [삼중 호스트 검증](../web/scripts/verify-normal-equipment.mjs)은 수동 DSL, 두 장착 슬롯, 성장 투영, 후보·상대 가설 평가, 브라우저 저장과 복원을 합성 입력으로 실행한다.

## #659 누적 능력치 지원

아래 56개 원본 ID는 GV802의 동일 슬롯과 돌파 단계별 설명 전체가 일치하는 것만 연결했다. 굵은 대표 ID는 이슈의 6성 장비이며 다른 성급과 획득 변형 역시 원본의 같은 효과 의미·단계 수치를 따르는 경우에만 포함했다. 검증 근거는 위의 고정 공개 `equipment.json`과 `equipment-passives.json`이다.

| 장비 효과 | 원본 정의 ID | T0 / T1 / T2 / T3 / T4 및 상한 |
| --- | --- | --- |
| Twin B · Mind's Eye (무기) | 9, 159, 309, 459, 609, **759**, 92051, 92052, 92053, 93361, 93362, 93363 | 수행 행동당 치확 +3/3.7/4.5/5.2/6%p, 최대 5스택 |
| Meteor Mashers · Sword Dance (무기; 647 Agile Frost Sword도 동등) | 16, 166, 316, 466, 616, 647, **766**, 92121, 92122, 92123 | 치명 시 치피 +10%p 확률 50/62.5/75/87.5/100%, 최대 5스택 |
| Death's Hold · Revenge (장신구) | 1010, 1160, 1310, 1460, 1610, **1760**, 93001, 93002, 93003, 93401, 93402 | 피격 시 관통 +1.5/1.9/2.3/2.7/3%p, 최대 7스택 |
| Search and Destroy · Organization (장신구) | 1018, 1168, 1318, 1468, 1618, **1768**, 93081, 93082, 93083, 93511, 93512 | 자기 턴 시작 치확 +3/4/5/6/7%p 확률 50/62.5/75/87.5/100%, 최대 5스택 |
| Memento Mori · Maturation (장신구) | 1023, 1173, 1323, 1473, 1623, **1773**, 93131, 93132, 93133, 93521, 93522, 93523 | 자기 턴 시작 공격력 +4/5/6/7/8%, 최대 5스택 |

- 기존 `AddStacks`와 스택당 Modifier를 사용한다. 치확·치피·관통은 flat(%p), 공격력은 rate이다. 각 효과/수치별 고유 상태는 장비 원본 ID별로 복제하지 않는다. Mind's Eye와 Organization처럼 다른 장비의 치확 스택은 독립적이다.
- 원본은 스택 상한은 명시하지만 수명과 해제 규칙은 명시하지 않는다. 일단 Unique, 영구, 해제 불가, 장착자 사망 시 종료로 모델링한다. 장비 패시브는 독립 효과로 처리해 행동 불능에서도 자기 턴 시작·적 피격 조건이 성립할 수 있다고 가정한다.
- Mind's Eye는 실제 스킬 사용(`skill_used`)의 행동 후에 누적하여 장비 효과 자체를 다시 행동으로 세지 않는다. Sword Dance와 Revenge는 실제 공격 접촉(치명은 명시된 치명 판정일 때만)을 수신하고 한 행동당 최대 한 번 성공한다. 같은 다단 행동의 진행 중에는 새 스탯을 적용하지 않는다. 확률 효과의 복수 접촉 기회 및 이 행동 단위, 자동 스킬 경계는 실제 관측이 필요하다. 상한 이후는 재발동시키지 않는다. 턴 시작 효과는 자기 턴 시작 직후 현재 행동에 반영된다.
- 장비 후보 및 PvP 상대 가설은 기존 컴파일된 시나리오의 참가자만 재구성할 수 있어 스택 정의 자체는 공통 비활성 메타데이터로 공급한다. 해당 장비가 없으면 장비 Trigger도 활성화되지 않는다. 장비 제거·교체는 새 전투의 초기 스택에 이전 장비의 상태를 가져오지 않는다.
- `NormalGearStackTests`는 각 돌파, 반복 치명 피해, 피격 및 자기 턴 스탯·행동 시점, Seed 재현·Exact 확률, 재조립 경계의 합성 회귀를 다룬다.


## 이벤트 누적 장신구 (#713)

GV 1.11.802의 [장비 ID와 고유 옵션 그룹](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/equipment.json), [구조화 효과](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/buffs.json), [단계별 설명](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json)을 대조했다.

| 장비 (ID → 고유 옵션 → 버프) | 돌파 T0–T4 | 효과·상한 |
| --- | --- | --- |
| Operating System / Irregular Inspection (1641 → 4007 → BID_EVENTITEM_UO_ACC_01) | 20/25/30/35/40‰ | 치확 가산(2/2.5/3/3.5/4%p), 최대 5스택 |
| Innocent Play / Blade Sharpening (1644 → 4012 → BID_EVENTITEM_UO_ACC_04) | 25/31/37/43/50‰ | 공격력 비율(2.5/3.1/3.7/4.3/5%), 최대 8스택 |

두 구조화 효과는 BT_STAT/ME, 발동률 1000‰, ON_TURN, 영구(-1)이며, 각각 OAT_ADD / OAT_RATE를 사용한다. #659의 AddStacks 계약과 자기 턴 시작 이벤트를 재사용하되 Organization/Maturation과 독립된 상태 ID 및 상한을 가진다. 자기 턴 시작 스택은 현재 공격에 반영하며 행동 불능으로 턴을 소모해도 부여된다. 기존 장비 영구·해제 불가·사망 제거 정책을 그대로 사용한다. 실제 실게임 턴 경계/해제·사망 처리와 양자화는 미관측 개발 가정이다.


## 이벤트 행동 후 누적 장비 (#740)

동일 GV802 원본에서 Guide Cane-Sword 479 → 1026 → BID_EVENTITEM_UO_WEAPON_12, Fierce Frost Sword 645 → 1038 → BID_FESTIVAL_UO_WEAPON_1을 확인했다. 두 ID는 모두 BT_STAT/ME, ST_CRITICAL_RATE OAT_ADD, SKILL_FINISH, 발동률 1000‰ 및 영구(-1)다. 돌파 T0–T4 치확은 10/12/15/17/20‰(1/1.2/1.5/1.7/2%p)로 기존 Mind's Eye 계열보다 작다. GV802 및 GV904 구조화 버프의 stackCount는 10이지만 사용자가 확인한 인게임 설명은 최대 5스택이다. 인게임 설명 기준 5스택을 채택한다. 이는 설명 확인이며 실제 전투 정산 관측은 아니다.

현재 Mind's Eye의 실제 스킬 사용 후 부여 계약과 5스택 상한을 재사용한다. 다른 장신구의 누적 상태와 독립이며 다타격의 접촉 수로 중복 증가하지 않는다. 장비 효과 자체는 스킬 사용으로 재귀 집계하지 않는다. 사망·새 전투 재조립에 따른 초기화는 기존 누적 상태 정책을 따른다.

Ikazuchi / Shining Barrel (1651 → 4026 → BID_EVENTITEM_UO_ACC_12)은 같은 발동률·SKILL_FINISH·영구·5스택이며, 돌파별 10/12/15/17/20‰다. GV802와 GV904 구조화 데이터의 ST_BUFF_CHANCE(효과 적중) OAT_RATE와 달리 사용자가 확인한 인게임 설명은 행동 후 효과 저항 증가다. 인게임 설명의 효과 저항을 채택하되, 수치는 OAT_RATE로 해석해 기준 효과 저항에 스택별 1/1.2/1.5/1.7/2%를 가산 비율로 적용한다(실제 정산 방식은 미관측 가정). 효과 적중은 변경하지 않는다. 예: 기준 저항 120, T4 1스택 122.4, 5스택 132, 기준 적중 150 유지. 두 효과는 각자의 스택과 한도를 유지하며 다단 공격은 스킬당 한 번, 행동 불능·적의 스킬에는 증가하지 않는다.


## 추가 지원 범위 (#654–656, #659, #665–667, #681)

기존 33 ID에 255개의 동등 원본 ID를 추가하여 총 288개 ID를 지원했다. #681에서 Devotion 9 ID, #675에서 입장 강화/약화 19 ID를 추가하여 당시 총 316개 ID를 지원하며 기존 1652 원본 효과를 수정했다. 아래는 그 추가분의 책임 문서와 실행 증거이며, 647개 전체 패시브를 지원한다는 뜻이 아니다. 각 계열의 공개 설명과 돌파 단계를 일치하는 슬롯의 원본 ID에만 연결했다.

- [행동·처치 쿨타임 및 게이지](OUTERPLANE_NORMAL_EQUIPMENT_ACTIONS.md): 36개 ID.
- [공격 상태 부여 및 조건부 강화](OUTERPLANE_NORMAL_EQUIPMENT_STATUS_EFFECTS.md): 81개 ID.
- [보호막·회복·정화](OUTERPLANE_NORMAL_EQUIPMENT_RECOVERY.md): 82개 ID와 Devotion 9개 ID.
- 위 #659 누적 능력치: 56개 ID.

공통 상태는 기존 콘텐츠의 정의를 그대로 제공하고, 조립 후보가 기존 시나리오의 참여자만 재구성할 때도 상태 정의가 존재하도록 컴파일된 시나리오에 비활성 정의를 포함한다. 원래 명시된 공통 상태 정의가 우선하며 일반 DSL의 참조 검증은 원래 작성한 정의를 기준으로 한다. 장비의 실제 Trigger가 없으면 추가 상태가 부여되지 않는다. 일반 상태 및 보호막·누적 스택의 실게임 발동 경계는 각 책임 문서의 개발 가정과 구분한다.

## #672 추가 보호막·강화 기간 지원

[보호막·회복·정화 책임 문서의 #672](OUTERPLANE_NORMAL_EQUIPMENT_RECOVERY.md#672-최저-hp-아군-보호막반격-보호막강화-기간)에 기록한 25개 원본 ID는 기존 공통 Trigger 전달을 통해 지원한다. 누적 등록은 341개다. 위 #670의 집계는 해당 PR 당시 기준이며 #672 추가분과 구분한다.

## 손실 HP 장신구 (#676)

기존 288개에 Devotion 9개, 입장 효과 19개, 보호막·강화 연장 25개, 손실 HP 장신구 23개를 더해 중복 없는 원본 ID 364개를 지원한다.

[GV 1.11.802 구조화 자료 대조 기록](https://github.com/0xc0deab1e/BattleLab/issues/676)의 equipment.json → buffs.json 연결을 수동 등록했다. 세 종류 모두 BT_STAT_OWNER_LOST_HP_RATE이며 돌파 0~4 최대치는 각각 25 / 31.2 / 37.5 / 43.7 / 50%다. 동치 ID는 [등록표](../src/BattleLab.Outerplane/NormalEquipmentPassives.cs)를 따른다.

| 대표 ID | 고유 옵션과 효과 | HP 50%, 돌파 4 예시 |
| --- | --- | --- |
| 1770 외 11개 | 2011 → BID_ITEM_UO_ACC_11, ST_CRITICAL_DMG_RATE OAT_ADD | 치명 피해 150% + 25%p = 175% |
| 1801 외 9개 | 2037 → BID_IRREGULAR_UO_ACC_09, ST_SPEED OAT_RATE | 기준 속도 100 + 25 = 125 |
| 1653 | BID_FESTIVAL_UO_ACC_1, ST_BUFF_CHANCE OAT_RATE | 기준 효과 적중 80 + 20 = 100 |

1653은 equipment-passives.json의 치명 피해 설명과 구조화 효과가 충돌한다. 구조화 값을 채택했으며 실게임 동치는 미확인이다.

개발 가정으로 전투 입장 시 해제 불가 영구 Unique 상태 하나를 부여하고 사망 후에도 유지한다. HP 0에서 최대치가 적용되며 회복 시 현재 손실률로 다시 읽는다. 기존 손실 HP 세트와 같은 최종 가산 층에서 손실률 × 단계 최대치에 치피는 1, 속도와 효과 적중은 일반 상태 보정 전 기준 스탯을 곱한다. 넬라의 캐릭터 원속도 기준은 유지한다. 이미 정산한 피해와 누적 게이지는 보존하고 이후 타격과 다음 행동 계산에 반영한다. 이 수명, 정산 순서와 반올림 경계는 실게임에서 검증되지 않았다.

## Vanity: Aggression (#742)

[GV802 구조화 옵션](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/equipment.json)의 2034번, [버프](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/buffs.json) `BID_IRREGULAR_UO_ACC_06_2`에 해당하는 1798, 93301–93303 장신구를 등록한다. [공개 설명](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json)과 돌파 0~4 수치는 200/250/300/350/400‰로 일치한다. 구조화 조건은 `CASTER_ENEMY_TEAM_HAS_BUFF=4089002`이며, 채택 모델은 실제 수신자의 명시적인 `Irregular` 전투 태그를 읽는 대상별 일반 피해율이다. 일반 보스 혹은 PvP라는 사실만으로 Irregular를 추정하지 않는다. 고정 피해와 DoT는 기존 정산을 따른다. 적 팀 버프 조건과 혼합 광역의 실제 게임 동치는 미관측이다.

## Blitz 무기 (#721)

GV802 무기 12개 ID를 지원한다. 돌파 0~4의 계수는 50/62/75/87/100‰다. 계산 및 정산은 [피해 공식](game/DAMAGE_FORMULA.md#blitz의-대상-공격력-피해율)을 따른다. [원본 장비 설명](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json)

## 공격 시작·완료 무기 (#671, #674)

[공격 시작·완료 무기](OUTERPLANE_NORMAL_EQUIPMENT_STATUS_EFFECTS.md#공격-시작완료-무기-671-674)의 Derision, Recklessness Aggression·Precision, Irritation Inducer, Shock에 대해 GV 1.11.802의 무기 35개 ID를 기존 장비 등록표에 추가했다.

## 적 턴 종료 약화 감소 및 버스트 은신 (#691, #693)

[상태 효과 책임 문서](OUTERPLANE_NORMAL_EQUIPMENT_STATUS_EFFECTS.md#적-턴-종료-약화-감소와-버스트-은신-691-693)의 Courage 10 ID와 Recklessness: Blessing 4 ID를 연결했다. #705–708 병합 후 등록된 526개에 더해 중복 없는 540개 일반 장비 원본 ID를 지원한다. 실제 정산 및 전체 효과 지원을 의미하지 않는다.

## Encumbrance 장신구 (#722)

GV802 장신구 9개 ID를 지원한다. `BID_ITEM_UO_ACC_22`는 적 팀 공격력을 75/95/115/135/150‰ 낮추는 확정 장비 패시브다. [원본 장비 설명](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json) · [적 팀 공격력 정산](game/GAME_RULES.md#encumbrance의-적-팀-공격력)
## Preservation과 Punishment

GV 1.11.802의 장비 패시브 `textByTier`와 `statsByTier`를 기준으로 한다. 두 효과의 런타임 결과는 합성 테스트에서 검증하며 실게임 관측은 아직 없다. [고정 원본](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json)

| 장비 | 원본 ID | 돌파 0–4 |
| --- | --- | --- |
| Preservation 무기 | 24, 174, 324, 474, 624, 774, 92201–92203, 93391–93393 | 손실 HP 비례 최대 15/17.5/20/22.5/25% |
| Punishment 장신구 | 1011, 1161, 1311, 1461, 1611, 1761, 93011–93013 | 15/18.7/22.5/26.2/30% |

Preservation의 원본 정적 행은 `ST_SPEED / OAT_RATE / -300`이다. Import·재조립에서는 정적 행을 한 번 적용하며 전투 중에는 속도나 AG를 다시 보정하지 않는다. 장착 단계의 정적 행이나 원본 효과 문구가 확인된 계약과 다르면 미해결 경고를 유지한다. 원본 문구에서 피해 감소 계층은 확인되지 않는다. 일반 받는 피해 감소와 최종 피해 감소가 별도 계층이라는 공식 공지 및 현재 피해 모델을 근거로, 일반 받는 피해 감소에 손실 HP 비례 기여분을 잠정 합산한다. [공식 공지 및 피해 공식](game/DAMAGE_FORMULA.md#공식-공지에서-확인한-규칙)

Punishment는 적이 다른 아군에게 일으킨 직접 공격 접촉에 반응한다. 대상을 기준으로 판별하므로 광역에 장착자가 함께 맞아도 다른 아군의 접촉에서 판정할 수 있다. 다단·광역에 여러 유효 접촉이 있어도 원 행동과 장착자별 1회다. 기존 세트의 접촉 경계를 따르며 양의 HP 손실을 요구하지 않는다. 공격자·장착자 생존과 장착자의 행동 가능 여부는 공통 반격 실행 시 재확인한다. 접촉과 실제 피해의 경계, 보호막·피해 분담, 협공과 반격 연쇄, 복수 장착자 및 세트·고유 반격과의 합성은 실게임에서 관측되지 않았다. [공통 장비 반격](game/GAME_RULES.md#반격-방어구-세트)


## 이벤트 장비 조건부 피해율 (#712)

GV 1.11.802의 장비 11 ID를 [공개 장비 패시브 설명](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json)과 [구조화 장비 옵션 그룹](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/equipment.json) 및 [버프](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/buffs.json)에서 대조했다. 기존 일반 피해율에 대상별로 가산하고 치명·방어·감경·실드·피해 상한의 기존 정산은 유지한다. 고정 피해와 DoT에는 일반 피해율을 추가하지 않는다.

| ID (슬롯) | 원본 버프 | 돌파 0–4 일반 피해율 및 조건 |
| --- | --- | --- |
| 633 (무기), 1650 (장신구) | BID_EVENTITEM_UO_WEAPON_05 / BID_EVENTITEM_UO_ACC_11 | 100/125/150/175/200‰; 실제 행동의 B1–3 |
| 637, 638 (무기), 1642, 1649 (장신구) | BID_EVENTITEM_UO_WEAPON_09/10 / BID_EVENTITEM_UO_ACC_02/09 | 100/125/150/175/200‰; `OWNER_HAS_BUFF=9998`, 공격자의 일반 강화 ≥ 1 |
| 639 (무기), 1648 (장신구) | BID_EVENTITEM_UO_WEAPON_11 / BID_EVENTITEM_UO_ACC_08 | 100/125/150/175/200‰; `TARGET_HAS_NOT_BUFF=9998`, 해당 수신자의 일반 강화 없음 |
| 1643 (장신구) | BID_EVENTITEM_UO_ACC_03 | 100/125/150/175/200‰; `TARGET_HAS_BUFF=33`, 공통 `outerplane-freeze` |
| 1645 (장신구) | BID_EVENTITEM_UO_ACC_05 | 100/125/150/175/200‰; `TARGET_HAS_BUFF=4`, 일반 중독 상태 |
| 635 (무기) | BID_EVENTITEM_UO_WEAPON_07 | 75/90/115/130/150‰; `BT_DMG_TARGET_BREAK`, 해당 수신자의 Break 활성 |

일반 강화는 현재 엔진의 `Buff` 상태 범주이며 Unique·Debuff를 포함하지 않는다. 강화 두 개여도 보정 한 번이며 독립 장착 슬롯의 보정은 가산한다. 일반 중독은 `laine-poison`, `core-fusion-notia-poison`, `shichifuja-poison` ID를 확인한다. 산성독은 같은 DoT family를 쓰지만 일반 중독 원본 범주와 구분하므로 포함하지 않는다([D19](OUTERPLANE_D19_CONTENT_CONTRACT_HANDOFF.md)). 추후 새로운 일반 중독 정의 추가 시 이 조건을 근거와 함께 확장한다. Break와 강화/상태의 부여·해제는 현재 수신자 상태를 평가하며 실제 게임에서 다단/광역의 정산 순서와 정확한 범주 동치는 미관측이다.

## Ambition: Precision 장신구 (#741)

10개 ID(1795, 93271–93273, 9921795–9971795의 6개)를 지원한다. [GV802 장비 옵션 그룹](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/equipment.json)의 2031번이 참조하는 [버프 BID_IRREGULAR_UO_ACC_03](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/buffs.json)의 단계별 계수는 1428/1666/2000/2500/3333‰이다. [원본 장비 설명](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json)은 7/6/5/4/3 효과 적중당 피해율 1%, 최대 100%로 설명한다.

**사용자가 채택한 잠정 규칙:** 원본 GV802 및 GV904 구조화 버프의 `BT_DMG_TARGET_STAT`, `ST_BUFF_CHANCE`는 대상 스탯을 가리키는 것으로 해석되지만, BattleLab에서는 장착자 자신의 현재 효과 적중을 사용한다. 상대의 효과 적중이나 상태에 따라 계수가 바뀌지 않으며, 자신의 실효 적중 변화는 다음 타격의 일반 피해율에 반영한다. 실게임 피해 대조는 아직 없다.

일반 피해율 가산량(‰) = min(1000, trunc(장착자 현재 효과 적중 × 단계 계수 / 1000)). 돌파 4에서 효과 적중 70/300/301이면 233/999/1000‰이다. 공통 동적 피해율의 정수 절삭을 재사용하므로 일반 피해에만 적용되며 고정 피해와 DoT의 정산은 유지된다. 게임 내 정수 스탯 사전 절삭 및 표시 설명의 'N당 1%' 계단형 양자화와의 동치는 미확인이다. 엔진의 유리수 스탯에 대한 기존 절삭 경로를 적용한다.

## 이벤트 스킬 시작·종료 부가 효과 (#714, #716)

GV1.11.802의 8개 무기 ID를 [장비 옵션 그룹](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/equipment.json), [구조화 버프](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/buffs.json), [공개 패시브 설명](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json)으로 대조했다. 표의 확률은 돌파 T0–T4의 퍼밀이다.

| ID / 옵션 그룹 / BID_EVENTITEM_UO_WEAPON_ 번호 | 확률(‰) | 적용 모델 |
| --- | --- | --- |
| 630 / 4002 / 02, 643 / 4024 / 16 | 150/187/225/262/300 | 스킬 종료 후 자신 치확 +50%p, 1턴 |
| 634 / 4006 / 06 | 200/250/300/350/400 | B1–3 스킬 종료 후 자신 치피 +50%p, 1턴 |
| 636 / 4010 / 08 | 150/187/225/262/300 | 공격 스킬 시작 전 실제 적 대상별 공격력 −30%, 1턴 |
| 642 / 4023 / 15 | 위와 같음 | 공격 스킬 종료 후 실제 적 대상별 방어력 −50%, 1턴 |
| 631 / 4003 / 03 | 350/437/525/612/700 | 공격 종료 후 생존 적 1명 무작위, 출혈 1턴, 시전자 공격력 ×725‰ |
| 632 / 4004 / 04 | 위와 같음 | 공격 종료 후 생존 적 1명 무작위, 중독 1턴, 시전자 공격력 ×755‰ |
| 640 / 4021 / 14 | 500/625/750/875/1000 | 단일 대상 공격 종료 후 감전 2턴, 시전자 공격력 ×685‰ (기절 아님) |

630의 영어 설명은 'after attacking', 643은 'after performing an action'이나 구조화 행의 `SKT_ALL`·`SKILL_FINISH`·증가량이 동일하다. 이 두 무기는 실제 스킬 종료(비공격 포함), 631·632는 설명의 'after attacking'에 따라 공격에 한정하는 모델을 채택했다. 640은 구조화 `CASTER_SKILL_RANGE_SINGLE`과 기존 실제 공격 범위 계약을 사용하여 광역 공격의 생존 적이 한 명인 경우도 제외한다. 636·642는 구조화 `SKT_FIRST/SECOND/ULTIMATE/BURST_1–3/EXTRA`에 따라 일반·버스트·추가 스킬에서 실제 대상을 사용하며 체인 개시·체인 참여·협공은 제외한다. 시작 이벤트는 공격 정산 전, 종료 이벤트는 해당 스킬의 마지막 타격 정산 후다. 직접 적 대상별 적용 판정은 독립이고 무작위 적은 스킬당 한 번 선정한다. 면역·저항에 실패해도 다시 다른 적을 뽑지 않는다.

기존 공통 강화·약화 정책 및 적용/저항/면역 경로를 사용한다. 일반 출혈은 `outerplane-bleed`, 중독은 별도 AG 감소가 없는 `core-fusion-notia-poison`, 감전은 `sigma-shock`의 기존 순수 DoT 정책을 공유하며, 동일한 원본 정의를 장비 전용 임베딩에도 사용한다. 명시적 콘텐츠 정의가 우선되고 중복 정의를 만들지 않는다. 따라서 기존 #712의 일반 중독 조건과 동일한 기존 ID 및 해당 감전·중독 면역을 보존한다. DoT는 일반 기존 정책에 따라 독립 인스턴스, 시전자 사망 제거, 피격자 턴 시작에 동적 공격력 기준 틱, 턴 종료 지속시간 정산이다. 난수 소비 순서(무작위 적 선정 후 적용 판정), 비공격·자동·반격 호출의 실게임 판정 및 실제 틱/소멸 경계는 미관측 개발 가정이다.
