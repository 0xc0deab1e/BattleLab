# 데미우르고스 세이란 (2000129)

## 근거와 적용 범위
- https://annoucements.outerplane.major7.kr/2026/08/11/0812pnkr/
- https://kr.outerpedia.com/characters/demiurge-saeran
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

- 전환 전 S1/버스트 정량 피해·해제·자해·추가 턴·초기화, S3 방어/치명 피해·팀 AP·자해, 죄업 중 일부 제약과 성장·장비
- 고정 원본 최대 기본 수치에 진화 보상을 더한 수동 참조값. 실제 계정 조립값과 게임 재현은 확인하지 않았다.
- 마신 전환은 일반 부활로 대용하지 않는다. 자해를 모델링하지만 체력 0에 도달하면 엔진은 그대로 사망으로 처리한다. 죄업의 50% 피격 경감은 엔진 인터셉터로 별도 표현하되 자기 고정 피해에는 그 경감을 적용하지 않는다.

## 제한
- chain-wg: 체인·협공 전용 클립·보조/약점 게이지 (체인·WG 정산과 별도 지원 행동 계약).
- equipment-main-stat: 게임 내 장비 주옵션 및 계정 합산과의 동치 (장비 수치 조립·관측).
- transform-before-defeat: HP가 0일 때 마신 전환, AP를 입장 기준 재설정, 효과/장비 갱신, 즉시 별도 공격과 스킬 세트 (사망 전환/형태별 액션·스탯 초기화 계약과 형태 원본).
- status-family-mitigation: 죄업의 실드·부활·소생 등 전부 금지와 강화 촉진 (효과 가족 차단 및 강화 강도 변경).

## 회귀
- 전환 전 S3 강화 지속시간·AP 및 99% 고정 자해를 검증한다.

## 정량 타격의 반응 억제 후속

6성 S1 착용 스탯 출처에 관계없이 정량 피해·버스트별 클립과 반격·복수·신속 대응 억제를 함께 적용한다. 기존 수동 관통과 조립 입력 분리는 유지한다. [GV1.11.801 원본](https://github.com/Sevih/outerpedia/tree/44ddcafa295d97314524c1616aa380a490c68da6/data/generated), [BattleLab 피해 정책](../../../../docs/DSL_GUIDE.md). 합성 전투에서 검증했으며 인게임 정산 경계는 미확인이다.

- 전용장비 조립 경계: 이미 계정 스탯에 들어간 장비 효과는 수동 스탯 시나리오에만 가산합니다. 상태·타격·반응·AP 같은 전투 효과는 기존 장비 조건을 유지합니다. [GV 1.11.801 조립 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/solver/ee-passives.json).
