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
- 심해의 빛은 각 반복 부여로 채우며 장비 +10 공격 스택은 같은 경계를 따라간다. 전용장비 피해 보정은 최대 체력 × 75‰를 피해율로 적용(1000‰ 상한). 적 광역 타격은 행동당 최대 한 번으로 정규화했으며, 반격 상태에서는 공격을 정량화하지 않는다.

## 제한
- chain-wg: 체인·협공 전용 클립·보조/약점 게이지 (체인·WG 정산과 별도 지원 행동 계약).
- equipment-main-stat: 게임 내 장비 주옵션 및 계정 합산과의 동치 (장비 수치 조립·관측).
- generic-buff-steal: S3 5스택 이상 최고 공격력 적 강화 2개 강탈 (이름을 모르는 강화 효과 개수 기반 이전).
- protected-quantified-hit: 5성 모든 공격 반응 차단과 원래 정량 피해를 동시에 적용 (정량 타격과 적 반응 억제 결합).
- buff-potency: 원본의 강화/감소 계층 중 BT_ENHANCE_ALL (−500‰) (효과 강도 조정과 적용 대상 계약).

## 회귀
- S1 Lv5 회복 임계치, 5레벨 S2 입장량 및 확정 스택을 검증한다.
