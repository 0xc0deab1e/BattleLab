# 일반 장비 보호막·회복·정화 (#656 / #665)

근거는 고정 [GV 1.11.802 장비 정의](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment.json)와 [패시브](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json)이다. 아래 ID는 6성 대표와 슬롯 및 다섯 돌파 단계 설명이 정확히 일치하는 원본만 등록한다. 낮은 성급의 동등 원본 ID는 #652와 동일한 등록 기준을 적용하되 지원 별 외부 성장 가능성을 가정하지 않는다. 원본 전체 및 계정 데이터는 저장하지 않는다.

| 효과 / 슬롯 | 정의 ID | T0 / T1 / T2 / T3 / T4 |
| --- | --- | --- |
| Protection / 장신구 | 1034, 1184, 1334, 1484, 1634, **1663, 1784**, 93181–93183, 93531–93533 | 피격 시 공격력 40/50/60/70/80% 보호막, 턴당 1회 |
| Solidity / 무기 | 10, 160, 310, 460, 610, **760**, 92061–92063 | 행동 시 최대 HP 10/12.5/15/17.5/20% 보호막, 2턴 |
| Uplift / 장신구 | 1013, 1163, 1313, 1463, 1613, 1656, **1763**, 93031–93033, 93501–93503 | 입장 시 공격력 30% 증가 1턴, 확률 50/62.5/75/87.5/100% |
| Moment Frozen in Time / 무기 | 641, 999 | 치명타 시 20% 확률로 HP 10/12.5/15/17.5/20% 회복 |
| Rescue / 무기 | 8, 158, 308, 458, 608, **758**, 92041–92043 | 버스트 시 최저 HP 아군 HP 15/18.5/22/25.5/30% 회복 |
| Consecration / 장신구 | 1014, 1164, 1314, 1464, 1614, **1764**, 93041–93043 | 적 반격 시 착용자 HP 20% 회복, 확률 50/62.5/75/87.5/100% |
| Maneuver / 장신구 | 1022, 1172, 1322, 1472, 1622, **1772**, 93121–93123 | 피격 시 최대 HP 15/18.7/22.5/26.2/30% 회복, 2턴당 1회 |
| Sublimation / 무기 | 15, 165, 315, 465, 615, **765**, 92111–92113 | 행동 시 약화 1개 해제, 확률 50/62.5/75/87.5/100% |
| Blessing / 장신구 | 1024, 1174, 1324, 1474, 1624, **1774**, 93141–93143 | 턴 시작 시 약화 1개 해제, 확률 50/62.5/75/87.5/100% |

82개 원본 ID(6성 41, 동일 슬롯·단계 설명의 낮은 성급 변형 41)를 기존 일반 장비 등록·돌파 contribution 경로로 연결한다. 기존 DSL 이벤트, 실드 인터셉터, 회복 상한·회복 불가, 강화 차단, 해제 불가, 실제 부여 및 상태 정의를 재사용한다. Uplift는 캐릭터와 공유하는 기존 `outerplane-attack-up`을 적용한다. 보호막 효과는 각각의 장비 계열 상태로 동일 인터셉터를 사용한다(새 계열 공통 shield 연산이나 피해 정산 규칙은 없음).

## 개발 가정과 미확인 경계
- Protection 및 Maneuver 피격은 `attack_hit`에 실제 HP 손실 또는 실드 흡수가 양수인 경우로 제한하고, 기존 행동 후 Trigger 경계에서 처리한다. 현 엔진에서 빗나감이 감산 피해를 정산하면 이 조건에 포함된다. HP 손실·실드 흡수가 모두 0인 접촉은 활성화하지 않으며, 이 경계의 실제 게임 의미는 미확인이다. 다단 피해 중간에 보호막을 소급 지급하지 않는다. 원본의 "턴"은 전체 턴으로 가정하며, Protection의 생명주기 수치는 원본에 없어 잠정 1 보유자 턴으로 둔다. 두 보호막은 각각 자기 계열의 재부여 시 교체하고, 다른 원본 계열과 별도 유지한다. 모든 보호막 사이의 실제 갱신 우선순위는 미관측이다.
- Solidity 및 Sublimation 행동은 스킬 실행(`skill_used`)이며 선택/버스트와 후속 호출 등의 스킬 실행을 포함하되 장비의 독립 반응 자체가 다시 자신을 발동하지 않는다. Heal/Shield 및 약화 해제는 기존 행동 후 경계를 사용한다. 별도 추가 턴은 정상 새 스킬 실행으로 취급한다.
- Rescue는 현재 생존 아군 중 HP **비율** 최저(동률 기존 선택) 및 수신자 최대 HP 기준으로 가정한다. Moment Frozen in Time과 Consecration도 회복자의 최대 HP 기준으로 가정한다. 치명타는 개별 `attack_hit` 사건이며 치명 표시와 HP 손실 또는 실드 흡수가 양수인 경우마다 20% 판정한다. Consecration은 기존 적 반격 스킬 완료 사건으로 타격 대상과 관계없이 발동한다.
- Blessing은 착용자의 `turn_started`에서 처리한다. 약화가 없거나 모두 해제 불가이면 공통 해제기가 상태를 제거하지 않는다. 확률 판정 단위, 실드가 전부 흡수한 접촉, 사망한 시전자, 순서 및 복수 장비 동시 발동의 실게임 의미는 추가 관측이 필요하다.

검증: `web/scripts/verify-normal-equipment-recovery.mjs`의 합성 수동 DSL, GV802 실제 ID 기반 합성 Import 및 장착 해제, Seed/Exact 대표 대조. Native와 동일 입력의 WASM/HTTP Native 대조에 연결 가능하다. 실제 플레이어의 장비나 전투 결과를 보장하지 않는다.

## Immortal Pride · Devotion과 세트 흡혈 (#681, #640)

[공개 장비 설명](https://outerpedia.com/equipment/immortal-pride)은 아군의 받는 회복량 증가를 명시한다. [GV802 장비](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/equipment.json)의 무기 26, 176, 326, 476, 626, **776**, 92241–92243은 고유 옵션 1023을 공유한다. [BID_ITEM_UO_WEAPON_23](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/buffs.json)은 BT_INCREASE_RECEIVE_HEAL, MY_TEAM, PASSIVE, 무기한이며 T0–T4는 100/125/150/175/200‰다. 아레나 맹세와 스테로페는 적용하지 않는다.

[세트 10 원본](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/sets.json)은 ST_VAMPIRIC의 가산값을 지정한다. [2025-12-02 공식 패치](https://annoucements.outerplane.vagames.co.kr/2025/12/01/update-12-02-tue-patch-note/)는 적에게 입힌 피해 비례 회복의 상한을 최대 HP 20%에서 25%로 변경했다. 상한 초기화 단위와 보정 순서는 명시하지 않았다.

다음은 실게임 관측 전 개발 가정이다.

- 장비는 적 대상 `attack_hit` 사건마다 실드·방어 처리 후 실제 HP 감소만 사용한다. 과잉 피해, 완전 흡수, 비정량 접촉, DoT와 추가 고정 피해는 제외한다. 같은 행동의 다른 대상과 다음 타격은 따로 계산한다. 한 사건에 합산된 클립을 다시 나누지 않는다.
- 사건별 `floor(min(HP 감소 × 흡혈률, 착용자 최대 HP × 0.25))`을 Heal에 요청한다. 장비는 해제되지 않는다. [메로](../content/packs/outerplane/statuses/mero-vampiric.battle)의 해제 가능한 공격 스킬 피해 사건별 20%와 [펜리르](../content/packs/outerplane/units/fenrir.battle)의 이전 효과 HP 감소 합계 10%는 별도 요청이다. 상한을 공유하거나 다른 회복에 확대하지 않는다.
- 공통 Heal은 수신자와 같은 팀에서 HP가 남은 생존 착용자(자신 포함)의 보정을 합산하고 `floor(요청량 × (1000 + 합산‰) / 1000)`을 결손 HP까지 채운다. 출처 사망 시 중단하고 부활하면 재개한다. 치료자와 무관하게 직접·지속 회복과 각 흡혈 요청에 적용한다. 사망·회복 차단·최대 HP 도달 시 회복 사건이 없다. 부활 HP, 직접 HP 변경, 보호막은 Heal을 거치지 않는다.
- 최대 HP 10,000과 충분한 결손에서 장비 요청 전 2,300/3,000은 미장착 2,300/2,500, Devotion T4 2,760/3,000이다. 일반 Heal 3,000은 T4에서 3,600이다. 보정 후 상한이나 흡혈 보정 제외 여부는 추가 관측이 필요하다.

빌드와 웹 스테이징 후 `node web/scripts/verify-normal-equipment.mjs --healing-only`로 합성 Import·장비 후보·상대 가설과 [정산 사례](../web/scripts/verify-received-healing.mjs)를 Native, HTTP Native, Chromium WASM에서 대조한다.

## #672 최저 HP 아군 보호막·반격 보호막·강화 기간

GV802 [장비 고유옵션 연결](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/equipment.json) 및 [구조화 효과](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/buffs.json)의 효과 계열·대상·단계가 동일한 25개 ID를 추가한다.

| 효과 / 슬롯 | 정의 ID | T0 / T1 / T2 / T3 / T4 |
| --- | --- | --- |
| Resonance / 무기 | 18, 168, 318, 468, 618, **768**, 92141–92143 | 단일 공격 완료 후 생존 아군 최저 HP 비율 대상 최대 HP 15/18.7/22.5/26.2/30% 보호막 1턴 |
| Vanguard / 장신구 | 1036, 1186, 1336, 1486, 1636, **1786**, 93201–93203, 93441–93443 | 반격 완료 시 착용자 공격력 50/65/70/85/100% 보호막 1턴, 소유자 턴당 1회 |
| Wrath: Precision / 무기 | **788**, 92321–92323 | 광역 공격 완료 시 착용자의 유한 기간 강화 +1턴, 소유자 5/4/3/2/1턴당 1회 |

Resonance는 `BID_ITEM_UO_WEAPON_15`의 `BT_SHIELD_BASED_TARGET/MY_TEAM_LOWEST_HP_RATE`를 기존 Rescue 대상 선택과 수신자 최대 HP 비례량으로 구현한다. Vanguard는 `BID_ITEM_UO_ACC_21`의 `BT_SHIELD_BASED_CASTER/ST_ATK`, `OWNER_RUN_COUNTER`, 1턴 및 cool 1에 대응한다. Wrath: Precision은 `BID_IRREGULAR_UO_WEAPON_8`의 `BT_EXTEND_BUFF`, `SKILL_FINISH/CASTER_SKILL_RANGE_ALL`을 기존 `ExtendBuffs`와 `PerTurns(OwnerTurns,...)`으로 연결한다.

같은 계열 보호막 재적용은 기존 Replace, 다른 계열은 독립 상태이며 기존 공통 강화 차단과 실드 정산을 사용한다. 공격 완료 경계는 스킬 분류 및 실제 피해 정책의 단일/광역 범위를 사용하며 피해 성공 여부와 별도이다. 동률은 기존 선택 규칙, 자기 턴 부여 시 지속시간은 기존 SkipHolderGrantTurn을 따른다. 선택/자동 스킬, 다단 및 실제 동률 순서, 보호막 중첩 우선순위, 원본 cooldown의 소유자 턴 기준 및 실제 부여/만료 순서는 개발 가정이다. 기존 유한 강화 연장 연산은 영구 상태나 약화를 연장하지 않으며 제거된 상태를 재부여하지 않는다.

합성 검증은 `NormalEquipmentStatusTests` 및 `web/scripts/verify-normal-equipment-shields.mjs`를 사용한다. 공통 장비 검증에서 Native·WASM·HTTP Native 입력과 결과를 대조하도록 연결했다. 실제 게임 관측은 아직 없다.

## #694–696 장신구 개전 보호막·부활·피해 분담

#711의 축제 장신구 1654는 GV802 `BID_FESTIVAL_UO_ACC_2`가 1782와 동일한 입장 확률 50/62.5/75/87.5/100%와 최대 HP 25% 보호막, 1턴 지속을 사용하므로 기존 Splendor 경로에 포함한다. 실게임 동치는 미관측이다.

공개 GV1.11.802 [장비 정의·고유 옵션](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/equipment.json), [효과 그룹과 단계](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/buffs.json), [파생 단계 설명](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json)을 대조한 27개 원본 ID를 기존 장신구 등록에 연결했다.

| 효과 / 원본 | ID | T0 / T1 / T2 / T3 / T4 |
| --- | --- | --- |
| Splendor / `BID_ITEM_UO_ACC_17` | 1032, 1182, 1332, 1482, 1632, **1782**, 93161–93163 | 개전 보호막 확률 50/62.5/75/87.5/100%, 최대 HP 25%·1턴 |
| Reincarnation / `BID_ITEM_UO_ACC_10` | 1019, 1169, 1319, 1469, 1619, **1769**, 93091–93093 | 부활 확률 50/62.5/75/87.5/100%, 최대 HP 15/18.5/22/26/30% |
| Solidarity / `BID_ITEM_UO_ACC_12` | 1021, 1171, 1321, 1471, 1621, **1771**, 93111–93113 | 분담 15/18.7/22.5/26.2/30% |

- Splendor는 `ON_SPAWN`의 기존 입장 트리거에서 한 번 확률 판정하여 보호막을 적용한다. 소유자 최대 HP 10,000이면 2,500, 첫 일반 피해 1,000을 흡수하면 1,500이 남는다. 다른 장비 보호막과 동일한 공통 흡수 규칙, 강화 차단·해제, 소유자 턴 종료 수명 경계를 이용한다. 독립 장비 상태이므로 다른 계열 보호막을 덮어쓰지 않는다. 실제 재입장·부활 후 재부여와 복수 실드 우선순위는 미관측이며 현재 입장 계약을 따른다(부활 자체로 재부여하지 않음; 직접 처치로 잔여 보호막을 소모하지 않으면 기존 공통 정책에 따라 남는다).
- Reincarnation은 원본 `BT_REVIVAL`의 개전 시 장착 효과와 공개 설명의 전투당 1회 부활을, 레오 전용장비와 같은 **확정 사망 후 죽은 소유자의 death reaction**으로 연결한다. 일반 `outerplane-revival`의 사망 대체와는 다른 동작이다. 부활 금지·이미 살아 있는 소유자·정상 종료와 기존 `Revive`를 재사용하며, 최대 HP 비례 정수 절삭(최소 1)과 회복 보정 비적용을 따른다. 기존 트리거의 성공 후 횟수 소비 계약이므로 실패한 확률은 부활 기회를 소비하지 않으며 외부 효과로 되살아난 뒤 다시 사망할 때 재판정할 수 있다. 다른 부활과 같은 사망에서 양쪽이 후보이면 공통 예약/실행 자격 순서대로 먼저 실행되는 하나만 살아나게 한다. 실제 RNG/시도 소비·다른 부활 우선순위는 미관측 개발 가정이다.
- Solidarity는 해제 불가 영구 상태로 기존 `ShareDamageByMaxHp`(드레이칸의 충성)을 공급한다. 기본 피해 1,000(다른 정산 없음)의 T4 예시는 대상 700 및 제공자 300. 자기 피격은 자신의 공유에서 제외되며 다른 공급자 포함 생존 후보 중 최대 HP가 가장 높은 하나를 선택한다. 동률은 기존 전투 순서, 분담된 피해의 재귀 전달 방지와 최저 HP 1 유지 및 분담→피해 상한·보호막 순서도 공통 정산을 따른다. `removeOnCasterDie`에 따라 공급자 사망 시 상태가 제거되고 다음 제공자를 평가한다. 부활 시 개전 패시브를 다시 부여하지 않으며, 드레이칸 등 다른 분담 효과와의 경쟁 범위·동률·부활 후 복원은 미관측 개발 가정이다.

`NormalEquipmentSurvivalTests`에서 다섯 단계 Exact 확률/피해 분담, 보호막 수명·차단·해제, 직접 처치·재사망·부활 금지, 공급자 경쟁·사망/부활·광역/상한 등을 합성 검증한다. [Runtime 검증](../web/scripts/verify-normal-equipment-survival.mjs)은 27개 별칭, Seed/Exact와 계정 Import, 미착용, 장비 후보 재조립 및 상대 가설을 기존 Native/HTTP Native/WASM 공통 검증에 연결한다. 실게임에서 수치·경계가 확인된 것은 아니다.
