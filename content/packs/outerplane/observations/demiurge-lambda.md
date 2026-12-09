# 데미우르고스 람다 (2000124)

## 근거와 적용 범위
- https://annoucements.outerplane.major7.kr/2026/10/19/1020pne/
- https://kr.outerpedia.com/characters/demiurge-lambda
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

- 심해의 빛과 단계별 공격·회복·게이지·추가 턴, 전체 피격 반응, 명속 우위·DoT 반감·성장 장벽/관통·전용장비
- 고정 원본 최대 기본 수치에 진화 보상을 더한 수동 참조값. 실제 계정 조립값과 게임 재현은 확인하지 않았다.
- 심해의 빛은 각 반복 부여로 채우며 장비 +10 공격 스택은 같은 경계를 따라간다. 전용장비 피해 보정은 최대 체력 × 75‰를 피해율로 적용(1000‰ 상한). 적 광역 타격은 행동당 최대 한 번으로 정규화했으며.

## 제한
- chain-wg: 체인·협공 전용 클립·보조/약점 게이지 (체인·WG 정산과 별도 지원 행동 계약).
- equipment-main-stat: 게임 내 장비 주옵션 및 계정 합산과의 동치 (장비 수치 조립·관측).
- S3 타격 전 심해의 빛 5스택 이상에서 최고 공격력 적의 해제 가능한 강화 최대 2개를 저항 검사 없이 이전한다 (`2000124_3_3`). 실제 무작위 가중치는 미확인이다.
- buff-potency: 원본의 강화/감소 계층 중 BT_ENHANCE_ALL (−500‰) (효과 강도 조정과 적용 대상 계약).

## 회귀
- S1 Lv5 회복 임계치, 5레벨 S2 입장량 및 확정 스택을 검증한다.

## 정량 타격의 반응 억제 후속

5성부터 S1·S2·S3 공격의 정량 피해와 적 반응 세 종류 억제를 동시에 적용한다. S1 각 버스트와 모든 강화 클립·계수는 4성 이하의 정량 경로와 같다. [GV1.11.801 원본](https://github.com/Sevih/outerpedia/tree/44ddcafa295d97314524c1616aa380a490c68da6/data/generated), [BattleLab 피해 정책](../../../../docs/DSL_GUIDE.md). 합성 전투에서 검증했으며 인게임 정산 경계는 미확인이다.
