# 일반 장비: 행동·처치 쿨타임 및 게이지 (#654, #658, #667)

[GV 1.11.802 장비 정의](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment.json)와 [패시브 단계별 설명](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json)의 슬롯·6성·다섯 단계 설명을 대조했다. 아래 36개 ID 중 20개는 6성, 16개는 동일 슬롯과 다섯 단계 설명·수치가 모두 일치하는 저성급 변형이다. 별도 성급의 실제 돌파 가능 여부는 기존 입력·조립 한도를 따른다.

| 효과 | 슬롯, 원본 ID (6성 대표 굵게 표시) | T0 / T1 / T2 / T3 / T4 |
| --- | --- | --- |
| Recuperation | 무기, 21 / 171 / 321 / 471 / 621 / **771** / 92191–92193 | 기본기(버스트 제외) 사용 시 전체 CT -1, 확률 50/62.5/75/87.5/100% |
| Festival Recuperation (#711) | 무기, **649** | 기본기(버스트 제외) 종료 시 전체 CT -1, 확률 30/37.5/45/52.5/60% |
| Cycle | 무기, 7 / 157 / 307 / 457 / 607 / 648 / **757** / 92031–92033 / 93451–93453 | 적 처치 시 궁극기 CT -1, 확률 50/62.5/75/87.5/100% |
| Alacrity | 무기, 23 / 173 / 323 / 473 / 623 / **773** / 92171–92173 | 단일 대상 스킬 사용 시 추가 턴, 확률 6/7.5/9/10.5/12% |
| Wrath: Blessing | 무기, **790** / 92341–92343 | 비공격 스킬 사용 후 AG +10/12.5/15/17.5/20%p, 2턴당 1회 |
| Warm-Up | 장신구, **1662** | 아군 광역 공격 스킬 사용 후 착용자 AG +5/6.2/7.5/8.7/10%p, 2턴당 1회 |

## 공통 계약 적용과 미관측 경계

- #652의 `NormalEquipment` ID/돌파 전달을 재사용한다. 장착 효과는 기존 Trigger와 효과 AST에서 발동하고 정적 조립 스탯은 변경하지 않는다. 여러 돌파 단계가 맞더라도 같은 ID의 가장 높은 단계 한 개만 유효하다.
- 스킬 사용형 효과는 `skill_used` 사건, 체인 개시 제외 및 기존 행동 후 반응 경계다. Recuperation은 기존 Reliability와 동일한 기본기 슬롯 및 행동 종류 판정(협공·체인 제외)에 버스트 레벨 0을 추가한다. 기본기를 사용한 반격은 포함하며 원문의 버스트 제외를 유지한다. 649의 GV802 `BID_FESTIVAL_UO_WEAPON_5`는 `SKT_FIRST/SKILL_FINISH`와 확률만 별도 단계로 확인되어 기존 771과 동일한 기본기 및 행동 후 반응 계약을 사용하며 확률만 별도 단계로 등록한다. 판정 사건의 세부 순서는 실게임에서 미관측이다. Alacrity, Wrath: Blessing, Warm-Up은 기존 Momentum처럼 `Selected`만 사용한다. Alacrity는 입력 대상 하나 및 비광역 표시를 요구하며 비공격 스킬도 이 조건을 만족하면 포함한다. Alacrity, Wrath: Blessing, Warm-Up의 자동 협공·반격·추가타·신속 대응은 제외한다. Alacrity의 무입력 대상은 단일 대상 조건을 충족하지 않는다. 실제 게임의 포함 범위는 미관측이다.
- Cycle은 기존 `death` 사건의 출처가 착용자, 사망 대상이 적인 경우에 궁극기 슬롯을 참조한다. 행동 ID가 있는 적 처치라면 해당 행동 종류와 무관하며, 기존 `per_action 1`대로 한 행동에서 성공 발동 최대 한 번(별도 사망 사건이 있고 이전 확률 판정 실패 시 재판정 가능)이다. 개별 처치·다중 처치·행동 ID 없는 틱 피해의 실제 판정 방식은 미관측이다.
- Warm-Up은 다른 아군의 스킬만 대상으로 하고 자신을 제외한다. 원문의 전체 적을 공격하는 조건은 기존 스킬의 `event_area`와 `event_skill_class attack`으로 해석한다. 광역 표시와 실제 전체 적 공격의 세부 범위가 항상 같은지, 사용자 자신의 광역 공격 포함 여부는 미관측이다.
- 두 AG 효과의 2턴 제한은 기존 `per_turns owner 2 1`에 따라 착용자의 소비 턴 두 번 뒤에 풀린다. 실제 제한의 턴 기준·추가 턴과의 경계는 미관측이다. AG는 기존 게이지 효과의 상한 정책을 그대로 따른다.

## 회귀

`node web/scripts/verify-normal-equipment-actions.mjs` (Native Release Console 빌드 후). 합성 전투 및 정제된 합성 Import fixture로 다음을 대조한다.

- Recuperation/Cycle/Alacrity의 전 단계 Exact 확률, 기본기 버스트 제외, CT 전체/궁극기 구분, 적 단일/복수 처치, 추가 턴에 따른 두 번째 행동자 변화.
- Wrath: Blessing과 Warm-Up의 전 단계 AG, 연속 발동 제한 및 착용자 턴 두 번 뒤 재발동, 단일/광역/비공격, 아군/자신/적, 실제 자동 협공에서 제외 및 Recuperation의 실제 반격 적용.
- 일반 무기와 장신구 Import의 ID/돌파 전달 및 장착 해제, 같은 유한 장비 조합의 기존 재조립으로 패시브 교체, 제거 및 기존 상태/스킬 입력의 보존. 상대 팀 가설에서도 다른 아군 광역 사용에 의한 Warm-Up AG 지급과 장비 제거 후 미지급을 대조한다. 여러 실행 호스트를 같은 `verifyNormalEquipmentActions(native, peers)` 함수에 전달할 수 있다.

위 내용은 공개 원본과 채택된 실행 계약에 관한 개발 증거이며 실제 게임에서 동일한 결과를 관측한 것은 아니다.
## 처치·피격·약화·치명 및 아군 광역 AG

[#658의 GV802 자료](https://github.com/0xc0deab1e/BattleLab/issues/658)에서 고유 옵션 그룹과 단계별 설명을 대조한 [38개 장신구 정의](../src/BattleLab.Outerplane/NormalEquipmentPassives.cs)를 지원한다.

| 대표 ID | GV802 조건 | 돌파 0~4 |
| --- | --- | --- |
| 1762 Harvest | `OWNER_KILL` | 적 처치당 AG +15/18.5/22/25.5/30%p |
| 1766 Chill | `CASTER_DAMAGED` | 피격 시 AG +10%p, 확률 50/62.5/75/87.5/100%, 턴당 한 번 |
| 1789 Resolution | `CASTER_TEAM_DEBUFF_ATTACK` | 자기 턴 약화 성공 시 AG +20/25/30/35/40%p, 소유자 2턴당 한 번 |
| 1796 Ambition: Mystery | `CASTER_CRITICAL` | 치명 접촉 시 AG +7.5/9/11.5/13/15%p, 턴당 한 번 |
| 1794 Ambition: Determination | `CASTER_TEAM_ALLRANGE_ATTACK` | 타 아군의 선택 광역 공격 종료 시 AG +7.5/9/11.5/13/15%p, 소유자 2턴당 한 번 |

- Harvest는 기존 사망 사건의 가해자에게 귀속한다. Chill은 HP를 잃거나 방벽에 피해를 흡수시킨 피격을 사용한다. Chill과 Ambition: Mystery는 현재 전투 턴 전체에 성공 한도를 공유하며 자동 행동도 같은 한도에 포함한다. 같은 턴의 확률 판정 실패 뒤 다른 피격 기회는 기존 Trigger 제한을 따른다.
- Resolution은 `OnDebuffApplied`가 확인한 약화 부여·교체·갱신·스택 변경만 사용한다. 면역과 저항, 강화 부여는 지급 대상에서 빠진다. 소유자와 현재 `TurnActor`가 같아야 하며, 상대 턴의 반격으로 부여한 약화는 지급 대상에서 빠진다.
- Ambition: Determination은 1662 Warm-Up과 동일한 `OnSkillUsed`의 행동 후 경계와 소유자 2턴 제한을 공유한다. 착용자 자신의 공격, 단일 공격, 체인 개시와 자동 행동은 지급 대상에서 빠진다. 광역 한 행동의 여러 타격과 대상은 한 번의 스킬 사용으로 정산한다.
- 첫 기회에 바로 발동할 수 있고, 성공 뒤 제한된 턴 수만큼 재충전한다고 가정한다. 원본의 `startCool`과 실게임의 첫 발동, 다단 정산, 자동 행동 귀속은 추가 관측이 필요하다. 합성 Seed/Exact 검증은 단계별 AG, 면역·저항, 중복·재충전, Import 및 장비 후보·상대 가설을 다룬다.

## #715 반격 완료 AG — Veronica’s Special Training (1646)

GV1.11.802 [장비 파생 설명](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json) 및 [구조화 버프](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/buffs.json)의 `BID_EVENTITEM_UO_ACC_06`은 장신구 1646의 `BT_ACTION_GAUGE / ME / OWNER_RUN_COUNTER / SKILL_FINISH`를 각 돌파 단계 50/62/75/87/100‰(AG +5/6.2/7.5/8.7/10%p), 확정 발동으로 설명한다. 별개로 장비 목록의 이름은 Princess’s Resolve이다.

- 고유 반격, 반격 세트 및 Preservation 등 공통 반격 경로의 실제 완료된 소유자 스킬(`OnCounterSkillFinished`)에 자기 AG를 지급한다. 반격 종류와 무관하며 선택 스킬·협공·체인 및 실행되지 않거나 취소된 반격은 지급하지 않는다.
- 원본 `startCool=1/cool=1`과 “턴당 1회”는 동일 원본 재충전 조건의 Vanguard와 기존 #658/#672의 소유자 턴 소비 기준으로 해석한다. 개전 최초 유효 반격은 충전된 상태이며, 지급 후 소유자 턴 하나를 소비한 다음 다시 지급 가능하다. 다른 적/아군 턴만 진행되어서는 충전되지 않는다. 최초 충전과 소유자 턴 범위 해석은 실제 게임에서 미관측인 개발 가정이다.
- 공통 AG 가산과 다음 행동 후보 선정은 변경하지 않는다. 동일 행동이나 턴의 여러 반격이 중복 지급하지 않음을 검증하고, 각 실제 공격·WG·반격 사건은 기존 계약을 유지한다.

`CounterGaugeEquipmentTests` 및 [Runtime 검증](../web/scripts/verify-normal-equipment-counter-gauge.mjs)은 합성 단계별 지급, 고유·세트·Preservation 반격, 완료/취소·행동 종류 및 재충전, AG에 따른 다음 후보, Import·제거·후보 재조립·상대 가설에 대해 공통 Seed/Exact Native/HTTP/WASM 비교를 수행한다. 실제 게임 관측 또는 동치 주장이 아니다.

## 행동 종료 조건부 AG (#717)

GV 1.11.802의 `BT_ACTION_GAUGE` 및 `SKILL_FINISH` 조합을 [일반 장비 등록표](../src/BattleLab.Outerplane/NormalEquipmentPassives.cs)에 연결했다. 무기 629·998과 장신구 1647의 돌파 T0–T4 계수는 25/31/37/43/50‰이며, 현재 AG에 각각 2.5/3.1/3.7/4.3/5%p를 더한다. [고정 장비 원본](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/equipment.json) · [고정 효과 원본](https://github.com/Sevih/outerpedia/blob/6207d5964d5c5a0bf4e699b92163bdd9503bc275/data/generated/damage/buffs.json) · [공개 단계 설명](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment-passives.json)

- **629·998 (I'll Finish it Quickly)** — 특수 옵션 그룹 4001의 `BID_EVENTITEM_UO_WEAPON_01`, `TARGET_HAS_BUFF=6`. 공격 종료 시 기존 실제 공격 접촉 목록에 살아 있는 방어력 감소 대상이 하나 이상 있으면 장착자에게 지급한다. `outerplane-defense-down`과 같은 범주의 지속시간 변형 `tamamo-defense-down-short`를 인정한다. 대상의 상태 및 HP는 공격 종료 시점에 확인한다. 캐릭터 고유 방어 감소와 스탯 보정은 각각의 별도 효과 범주에 속한다.
- **1647 (Aer’s Special Training)** — 특수 옵션 그룹 4018의 `BID_EVENTITEM_UO_ACC_07`, `CASTER_REMOVE_DEBUFF`와 `MY_TEAM_WITHOUT_ME`. 장착자가 직접 실행한 스킬에서 아군의 Debuff가 실제로 해제된 경우, 종료 시 장착자 외 생존 아군 전원에게 지급한다. 공개 설명은 아군 단수 표현을 쓰므로 전원 지급은 구조화 대상 범위를 채택한 잠정 규칙이다.

두 효과의 다단·복수 대상·복수 해제는 장착자 기준 행동당 한 번 지급하는 개발 가설이다. 원본 두 효과의 호출 범위는 `SKT_ALL`이다. 기존 `SKILL_FINISH` 경계를 따라 장착자 소유의 자동 스킬도 각자 행동 ID와 조건으로 판정한다. 반격·협공·연계·추가 스킬별 실게임 포함 범위, 복수 대상 및 해제 지급 단위, 부활이나 접촉 차단이 섞인 경우의 원본 판정은 미관측이다. [#717](https://github.com/0xc0deab1e/BattleLab/issues/717) · [합성 엔진 검증](../tests/BattleLab.Dsl.Tests/NormalEquipmentActionGaugeTests.fs) · [호스트·재조립 검증](../web/scripts/verify-normal-equipment-action-gauge.mjs)
