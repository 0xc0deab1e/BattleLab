# 레조넌스 엘리제 (2700035)

## 근거와 적용 범위
- https://annoucements.outerplane.major7.kr/2026/09/21/0922pne/
- https://kr.outerpedia.com/characters/resonance-eliza
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

- 출혈과 폭발, 게이지·기절·버스트·침묵 면역·진 선혈의 영역·5/6성 및 양 장비 효과
- 고정 원본 최대 기본 수치에 진화 보상을 더한 수동 참조값. 실제 계정 조립값과 게임 재현은 확인하지 않았다.
- 9/22 공식 공지와 원본 `trancendent_8_2700035_1`에 따라 4성부터 살아 있는 보유자 진영의 출혈 계열 피해에 +100%를 적용한다. S2 행동 후 영역·게이지와 5성 방어력 감소는 부여자에 무관하게 출혈 계열을 검사한다. B3는 자신의 S2 쿨타임을 초기화하고 적 약화를 1턴 연장한다. S3의 150% 증가 설명은 남은 DoT 폭발 배율에 2500‰로 적용했다.

## 제한
- chain-wg: 체인·협공 전용 클립·보조/약점 게이지 (체인·WG 정산과 별도 지원 행동 계약).
- equipment-main-stat: 게임 내 장비 주옵션 및 계정 합산과의 동치 (장비 수치 조립·관측).
- 출혈 증폭은 틱과 폭발에 적용하는 엔진 계약을 사용한다. 다른 출혈 증폭과 중첩될 때 적용 순서·절삭은 실전 미확인이며, 즉시 피해 5000 상한은 아래 항목으로 별도 남긴다.
- conditional-damage-cap: 진 선혈의 영역의 즉시 피해 5000 상한 (상태에 따른 피해 상한 수치/계층).

## 회귀
- S2 Lv5 B2 피해 및 사전·사후 출혈 중첩과 게이지 감소를 검증한다.

## 정량 타격의 반응 억제 후속

전용장비 +10 S1·S2·S3는 기존 정량 클립과 반격·복수·신속 대응 억제를 함께 적용한다. 기본 장비에는 억제를 적용하지 않는다. [GV1.11.801 원본](https://github.com/Sevih/outerpedia/tree/44ddcafa295d97314524c1616aa380a490c68da6/data/generated), [BattleLab 피해 정책](../../../../docs/DSL_GUIDE.md). 합성 전투에서 검증했으며 인게임 정산 경계는 미확인이다.

- 전용장비 조립 경계: 이미 계정 스탯에 들어간 장비 효과는 수동 스탯 시나리오에만 가산합니다. 상태·타격·반응·AP 같은 전투 효과는 기존 장비 조건을 유지합니다. [GV 1.11.801 조립 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/solver/ee-passives.json).
