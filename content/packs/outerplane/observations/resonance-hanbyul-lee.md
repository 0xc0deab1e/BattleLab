# 레조넌스 이한별 (2700021)

## 근거와 적용 범위
- https://annoucements.outerplane.major7.kr/2026/11/16/11-2026-update-preview/
- https://kr.outerpedia.com/characters/resonance-hanbyul-lee
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

- S1 최대 HP 비례와 최고 공격력 협공 요청·아군 게이지, S2 해제·면역·중첩 저항·버스트 회복, S3 반응 차단·저항 무시 게이지/강화 불가, 성장 및 장비 발동
- 고정 원본 최대 기본 수치에 진화 보상을 더한 수동 참조값. 실제 계정 조립값과 게임 재현은 확인하지 않았다.
- 공식과 원본에서 S3 효과 전부 저항 무시. 장비 주기는 전투 엔진 소유자 턴 경계로 표현한다.

## 제한
- chain-wg: 체인·협공 전용 클립·보조/약점 게이지 (체인·WG 정산과 별도 지원 행동 계약).
- equipment-main-stat: 게임 내 장비 주옵션 및 계정 합산과의 동치 (장비 수치 조립·관측).
- S3는 타격 전에 최고 공격력 적의 해제 가능한 강화 최대 2개를 저항 검사 없이 이전한다 (`2700021_3_1`). 실제 무작위 가중치는 미확인이다. 협공 1개 강탈은 전용 클립 항목으로 분리한다.
- B3 궁극기 CT 감소의 사망 아군 처리 및 기본/변경 속성 경계는 실게임 미확인이다.

## 회귀
- S2 Lv5 B2가 아군 전체를 회복하고 2턴 면역을 부여한다.

## 정량 타격의 반응 억제 후속

S3 원본 2153 클립의 125‰ ×8 및 Lv.1–5 계수 1280/1380/1380/1580/1580‰를 반영했다. S1과 같은 최대 HP ×225‰ 공격 기준값을 사용한다. 정량 타격에서 반격·복수·신속 대응만 억제하며 기존 저항 무시 효과를 보존한다. [GV1.11.801 원본](https://github.com/Sevih/outerpedia/tree/44ddcafa295d97314524c1616aa380a490c68da6/data/generated), [BattleLab 피해 정책](../../../../docs/DSL_GUIDE.md). 합성 전투에서 검증했으며 인게임 정산 경계는 미확인이다.

## D8 전용장비 강화 단계

GV 1.11.801 장비 `2700021`의 +10은 일반 이한별과 달리 추가형이다. 기본 패시브 `2700021`(피격 시 자신 게이지 +40%p, 2턴에 1회)을 유지하고 `2710021`(피격 시 적 전체 게이지 −10%p, 3턴에 1회, 저항 무시)을 추가한다. 기본 장비 ID에 강화 +10을 명시해도 기존 +10 별칭과 같은 결과를 내며, 두 표현을 함께 입력해도 각 효과는 한 번만 적용된다. 기존 소유자 턴 경계 및 적용 조건을 바꾸지 않았다.

## D9 스타 샤인 B3

GV1.11.801 `2700021_U_3` (`2171`) 및 위 공식 업데이트 설명을 반영했다. 스타 샤인 버스트 3(AP 140, 5성 해금)의 기본 해제·면역·효과 저항·회복을 유지하고, 완료 시점 효과로 자기 자신을 포함한 생존 지속성 아군의 지정 궁극기 CT를 1턴 줄인다. 스킬 Lv.1–5에 공통이며 일반 사용·B1·B2에는 적용하지 않는다. 대상 속성은 현재 엔진이 해석하는 유효 속성이고, 실제 게임의 속성 변경과 사망 처리까지 검증한 것은 아니다.
