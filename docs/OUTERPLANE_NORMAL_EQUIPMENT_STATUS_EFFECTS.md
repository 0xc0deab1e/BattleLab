# 일반 장비 공격·상태 강화 효과 (#655, #666)

[GV1.11.802 equipment-passives.json](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json)과 같은 커밋의 [equipment.json](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment.json)의 슬롯 및 다섯 단계 설명이 일치하는 6성과 동등 하위 성급 ID까지 연결한다. 정적 부옵션이 아니라 일반 장비 전투 효과다. 아래 기본형·돌파형 단계는 T0/T1/T2/T3/T4 순이다.

## 공격 발동 상태

| 원본 효과 | 슬롯 | 실제 ID | T0–4 확률 | 범위와 기간 |
| --- | --- | --- | --- | --- |
| Scorching | weapon | 6, 156, 306, 456, 606, 756, 92021–92023 | 50/62.5/75/87.5/100% | 단일 대상 화상 2턴 |
| Hunt | weapon | 11, 161, 311, 461, 611, 761, 92071–92073 | 50/62.5/75/87.5/100% | 단일 대상 표식 1턴 |
| Incision | weapon | 12, 162, 312, 462, 612, 762, 92081–92083, 93461–93463 | 50/62.5/75/87.5/100% | 광역 출혈 1턴 |
| Appearance Fee Bleed-Out | weapon | 655 | 35/43.7/52.5/61.2/70% | 같은 광역 출혈 1턴 |

기존 공격 사건의 실제 원인 행동과 대상별 적용 정책을 사용한다. 원본은 공격 시라는 조건이며, 피해 발생과 동일한 조건이라 단정하지 않는다. 명시적 공격 접촉(피해 미산정·missed 포함)마다 원인 행동×적 대상당 1회 예약한 뒤 공격이 끝나면 적용한다. 다단 타격에서 같은 대상에 중복하지 않으며, 면역 및 저항은 공통 상태 적용 판정으로 처리한다. 다음 공격부터 표식 1150‰를 적용하며 현재 공격의 타격에 소급하지 않는다. 공통 표식의 복수 표식 경쟁과 실게임 교체 순서는 기존 관측 과제 범위다.

화상과 출혈에 독립 보유 상태 ID와 공통 DoT family를 연결한다. 새로운 계산식을 만들지 않고 기존 일반 화상/출혈의 source_attack 500/725‰, 대상 턴 시작, independent 및 출처 사망 시 제거를 그대로 사용한다. 일반 장비 DoT 실게임 계수와 회피·다단 판정 단위는 개발 가정이다. 스킬별 특수 DoT를 장비 상태로 대체하지 않았다.

## 조건부 강화

| 원본 효과 | 슬롯 | 실제 ID | T0–4 확률/간격 | 공통 강화 상태 |
| --- | --- | --- | --- | --- |
| Invigoration | weapon | 13, 163, 313, 463, 613, 763, 92091–92093 | 50/62.5/75/87.5/100% | 버스트 후 자신 포함 팀 방어 +50% |
| Celerity | weapon | 28, 178, 328, 478, 628, 778, 92221–92223 | 동일 | 비공격 스킬 후 자신 속도 증가 |
| Wrath: Aggression | weapon | 786, 92301–92303 | 동일 | 적 처치 후 자신 공격력 증가 및 면역 |
| Wrath: Mystery | weapon | 789, 92331–92333 | 동일 | 버스트 후 자신 효과저항 증가 |
| Indomitable | accessory | 1015, 1165, 1315, 1465, 1615, 1765, 93051–93053, 93411–93413 | 동일 | 자기 턴 시작 약화 보유 시 치명 피해 +50% |
| Vanity: Blessing | accessory | 1802, 93341–93343 | 동일 | 버스트 후 자신 포함 팀 효과적중 증가 |
| Adventurer's Footsteps | weapon | 780 | 15/18.7/22.5/26.2/30% | 행동 후 자신 관통 증가 |
| Adventurer's Perception | accessory | 1491, 1792 | 동일 | 피격 후 자신 관통 증가 |
| Vanity: Determination | accessory | 1799, 93311–93313 | 확정, 5/4/3/2/1 소유자 턴당 1회 | 광역 피격 후 방어 증가 |
| Expansion of Archmonides | accessory | 1652 | 동일 | 광역 피격 후 효과적중 증가 |
| Calm Mind | accessory | 1017, 1167, 1317, 1467, 1617, 1655, 1767, 93071–93073 | 37.5/46.8/56.2/65.6/75% | 입장 시 자신 치명 확률 +50%p 및 효과적중 증가 (각각 독립 판정) |
| Scorn | accessory | 1033, 1183, 1333, 1483, 1633, 1783, 93191–93193 | 동일 | 입장 시 적 각각 치명 피해 -50%p (독립 판정) |


모든 부여 기간은 원문 1턴. 현재 공통 상태 정의의 강화 차단, 갱신/해제, 유효 스탯 및 소유자 턴 소모 규칙을 그대로 적용한다. 팀 전체 강화는 원인 행동당 하나의 확률 판정으로 부여한다. 버스트 및 비공격 효과는 action_finished의 원인 스킬을 판단하며, 스킬이 아닌 장비 효과 자체는 행동 후 관통을 다시 발동시키지 않는다. 적 처치는 사망 사건의 실제 피해 출처를 읽으며 복수 적을 처치하면 각 적 사건에서 별도 기회를 갖는다. 약화 보유는 자기 턴 시작 상태를 읽는다. 공통 효과저항 상태는 기존에 부여 턴도 차감되므로 1턴을 보존하도록 턴 정산 후 부여한다. 다른 부여는 행동 후 기존 경계이며, 장비마다 별도 상태 또는 강화율을 만들지 않는다.

명시적 피격 효과의 개발 가정은 적 공격 사건에서 HP 손실 또는 실드 소모가 양수인 경우다. missed 클립은 기존 모델에서 감산 피해가 발생하므로 양수 피해가 있으면 해당하며, 전부 실드가 흡수한 피해도 해당한다. 피해·실드 소모가 모두 없지만 접촉만 존재하는 경우의 실제 발동은 확인되지 않았다. 광역 피격 제한은 착용자 턴으로 계산한다. 원본의 확률 단위, 자동 행동/체인·추가타·다단, 실제 버프 부여/틱 경계는 실게임에서 확인해야 한다.

공통 상태는 OUTERPLANE 콘텐츠 작성본을 빌드 시 그대로 포함한다. 이 정의들은 전투 상태에 직접 효과를 생성하지 않으며 후보 재조립에서 새로운 장비가 들어올 때도 사용할 수 있는 메타데이터다. 명시된 같은 ID 정의가 있으면 중복하지 않는다. 정상 효과가 있는 슬롯/ID와 T0–4만 지원하며, 이외에는 기존 deferred 표기를 유지한다.

검증: NormalEquipmentStatusTests의 고정 Seed·Exact 합성 전투와 등록/동등 ID/단계 검사. 실계정 사용이나 실제 서버의 전투 결과 동치는 아니다.

### #675 입장 강화/약화 및 원본 효과 구분

[GV1.11.802 원본 장비](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/equipment.json)의 uniqueOptionGroups/specialGroups.buffIds와 [동일 버전 buffs.json](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/buffs.json)의 효과 참조를 대조한 결과를 사용한다. Calm Mind의 1655는 별도 raw key이지만 동일 대상, 확률, 효과, 기간의 원본이고 다른 9 ID와 동등하다. 각각의 자기 강화는 독립적인 활성화 판정이며 저항을 검사하지 않는다. Scorn은 적별 활성화 및 일반 약화의 저항/면역 판정을 수행한다. 양쪽 모두 1턴이며 입장 사건에만 발생한다. 치피 감소의 공통 tooltipId는 23이고 Caren의 별도 tooltipId 1023 상태와 혼용하지 않는다.

1652 원문 설명은 방어 증가지만 raw `BID_EVENTITEM_UO_ACC_13`은 `ST_BUFF_CHANCE` +1000‰이다. 1799의 `BID_IRREGULAR_UO_ACC_07`은 `ST_DEF` +500‰로 기존 방어 강화와 일치한다. 발동 조건과 소유자 턴 제한은 동일하되 서로 다른 공통 상태를 적용한다. 신규 장비 19 ID를 연결하며 1652 수정은 기존 지원 ID 중 1개에 해당한다. 실제 게임에서 입장 트리거 간 순서, 동시/독립 판정, 저항/해제 및 버프 기간 경계는 관측하지 않았으므로 개발 가정과 공통 상태 처리 기준이다.

## 공격 시작·완료 무기 (#671, #674)

아래 다섯 계열의 35개 원본 무기 ID는 [등록표](../src/BattleLab.Outerplane/NormalEquipmentPassives.cs)에서 관리한다. 단계 수치와 슬롯을 GV 1.11.802의 [장비 정의](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/equipment.json), [구조화 효과](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/buffs.json), [단계별 설명](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json)과 대조했다.

| 대표 ID | GV802 효과 | BattleLab 적용 시점과 범위 |
| --- | --- | --- |
| 770 Derision | `BID_ITEM_UO_WEAPON_17` | 공격 본체 전에 적 대상별 AP −30. 1·2·3번, 버스트 1–3과 별도 스킬의 공격 경로를 사용하며 체인 시작·체인 멤버·협공은 제외한다. |
| 781 Recklessness Aggression | `BID_IRREGULAR_UO_WEAPON_1` | 실제 단일 대상 스킬 전에 자신에게 방어 증가 1턴. GV802 `ST_DEF` +500‰에 대응한다. |
| 783 Recklessness Precision | `BID_IRREGULAR_UO_WEAPON_3` | 적 전체 공격 전에 자신에게 효과 적중 증가 1턴. `ST_BUFF_CHANCE` +1000‰는 기존 공통 효과 적중 증가로 적용하며 현재 공격의 약화 저항 판정에 반영한다. |
| 654 Irritation Inducer | `BID_EVENTITEM_UO_WEAPON_17` | 단일 공격이 끝난 뒤 생존 대상에게 도발 1턴. |
| 777 Shock | `BID_ITEM_UO_WEAPON_24` | 단일 공격이 끝난 뒤 생존 대상에게 기절 1턴. |

시작 무기 17개 ID의 돌파 0–4 발동률은 50 / 62.5 / 75 / 87.5 / 100%다. 완료 무기 18개 ID의 발동률은 15 / 18.7 / 22.5 / 26.2 / 30%다. AP 감소와 제어는 기존 약화 면역·저항을 사용하고 AP는 0을 하한으로 한다. GV802의 `BT_AGGRO` 74행과 `BT_STUN` 158행에 있는 `removeOnCasterDie`를 공통 도발·기절의 출처 사망 제거에 반영했다.

[행동 경계의 대상](DSL_GUIDE.md#행동-경계의-대상)은 선택, 공격 예정 범위와 실제 접촉을 구분한다. 스텔라처럼 지정한 적 외 자동 대상이 있으면 실제 복수 범위를 사용한다. 공격 완료에서는 피해를 이미 정산한 뒤 한 번 판정하며, 다단 접촉은 합치고 사망 대상은 적용에서 제외한다. 광역 공격은 적이 한 명 남아도 광역으로 취급한다.

개발 가정으로 Derision은 시작에 해석 가능한 적마다 독립 판정하고, 일반 자동 스킬에도 같은 대상 경계를 적용한다. Aggression은 전투 시작 시 발동 가능하며, 성공 후 장착자가 턴을 두 번 소비하면 다시 가능하다. 구조화 자료에는 `startCool=2`와 `cool=2`가 있으며 초기 대기 및 턴 단위의 실게임 의미는 미관측이다. 공격 완료 후 같은 경계의 다른 반응과 제어의 실행 순서는 기존 예약·속도 규칙을 따른다. 랜덤 또는 실행 중에 새로 결정되는 공격 대상, 자동 행동 세부 분류 및 실게임 정산 순서는 미확인이다.

## 적 턴 종료 약화 감소와 버스트 은신 (#691, #693)

[GV802 장비 정의](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/equipment.json) · [구조화 효과](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/buffs.json) · [단계별 설명](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json).

| 장비 | 등록 ID | 효과 및 돌파 0–4 |
| --- | --- | --- |
| Courage (장신구) | 1038, 1188, 1338, 1488, 1638, 1657, 1788, 93241–93243 | 적 턴 종료에 자기 약화 기간 −1턴, 50/62.5/75/87.5/100% |
| Recklessness: Blessing (무기) | 785, 92291–92293 | B1–3 완료 후 현재 생존 최저 HP 비율 아군에게 1턴 은신, 확정, 5/4/3/2/1 소유자 턴 제한 |

Courage의 원본은 BID_ITEM_UO_ACC_23, 1657의 BID_FESTIVAL_UO_ACC_5로 다섯 단계가 일치한다. 착용자 자신의 약화 보유 여부를 검사하고 기존 `ShortenDebuffs`를 실행한다. 행동불능은 패시브 자체를 차단하지 않는다. 유한 약화만 줄이며 해제 불가 약화도 기존 기간 감소 계약을 사용한다. 강화와 영구 상태는 유지된다. 적의 연속 턴에서는 성공 후 착용자 턴 1회 소비까지 재발동하지 않는 기존 제한을 사용한다. 영구 약화만 있을 때도 원본의 약화 보유 조건은 충족하지만 기간은 변경되지 않는다.

Blessing의 BID_IRREGULAR_UO_WEAPON_5는 직접 대상·광역·비공격에 관계없이 실제 B1–3의 완료를 읽고 Rescue와 같은 생존 최저 HP 비율 선택 및 기존 동률 순서를 사용한다. 착용자도 후보이며 사망자는 제외된다. 기존 `fatal-stealth` 공통 은신 상태 정의와 대상 제한·갱신·해제·만료 계약을 재사용한다. 은신은 광역 공격 면역이 아니다.

두 효과는 처음 조건을 충족하는 기회에 발동할 수 있고, 성공 후 소유자 턴 소비로 재충전한다고 가정한다. Blessing 장비의 추가 raw BID_IRREGULAR_UO_WEAPON_COOL은 BT_NONE/SKT_RAGE_ENTER1로, 확인된 전투 수치·은신 이외의 효과를 임의로 추가하지 않았다. Blessing의 raw startCool/cool 해석, Courage의 해제 불가 약화/행동불능 및 실제 발동·턴 경계는 미관측이다. 합성 테스트와 Native/HTTP/WASM 비교는 구현 계약 검증이며 실게임 동치 주장이 아니다.
