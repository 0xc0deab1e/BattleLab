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
| [#659](https://github.com/0xc0deab1e/BattleLab/issues/659) | 행동·턴 시작·치명·피격 누적 스탯 | #652 |

일반적인 효과는 기존 DSL로 먼저 구현하고, 실행 문맥이 실제로 부족할 때만 범용 계약을 별도 등록한다. 피해 분담, 부활, 피해 감소 무시, 손실 HP 복합 반격의 합성·선후관계는 그 원본과 기존 계약을 먼저 대조한다. #639 반격 세트가 일반 장비 반격 확률과 어떤 공통 경로를 구성하는지도 확인한다. 현재 분류 결과를 전체 구현 완료나 전체 후속 Issue 목록으로 해석하지 않는다.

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
