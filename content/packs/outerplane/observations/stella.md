# 스텔라 (2000039)

## 근거

- https://kr.outerpedia.com/characters/stella
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

## 반영

- 정량 공격은 스피드 기반 피해율을 적용한다. S1 기본기의 지정 대상과 게이지 감소를 반영하고 버스트는 광역으로 교체하며 B3에서 팀 관통을 부여한다. S2는 기절·빙결·석화 면역, 약화 상태 아군이 있을 때 적 턴 종료에서 쿨타임 재사용 규칙을 따르는 복수로 예약하며, 2/5레벨이 각각 팀 디버프 지속시간 1/2턴 단축. S3는 30% 관통 및 장비의 게이지 감소, +10 장비는 협공을 제외한 공격 후 아군 속도형 공격력 +10% 누적(3회).

- 4/6성 단계의 8번 원본 성장 패시브, 6성 입장 AP +25 및 B2(3성)/B3(5성) 해금을 반영한다. 수동 모델의 기준 스탯에는 최대 기본치와 진화만 사용한다.

## 공격 계수 (‰)

- S1 원본 3901: [910, 1010, 1010, 1110, 1110].
- S2 원본 3902: [830, 830, 830, 930, 1130].
- S3 원본 3903: [2200, 2200, 2300, 2300, 2500].
- B1 원본 3919: [810, 910, 910, 1010, 1010].
- B2 원본 3920: [810, 910, 910, 1010, 1010].
- B3 원본 3921: [810, 910, 910, 1010, 1010].

## 미지원·가정

- **chain-wg**: 체인 스킬·약점 게이지·체인 전용 부가 효과
- **assist-clips**: 협공은 기본기 대체 모델; 원본 전용 계수·협공 부가 효과 미적용
- **ranked-target-union**: 기본 S1에서 직접 지정한 적과 가장 빠른 별도 적을 합치는 대상 집합 연산이 없다. 기본 S1은 지정한 적 한 명만 처리한다.
- **arbitrary-buff-steal**: S3의 모든 강화 훔치기. 현재 훔치기는 개별 상태 ID만 허용하므로 단순 해제로 바꾸지 않았다.
- **revenge-timing**: 복수는 적 턴 종료 경계와 현 반응 시스템을 사용한다. 적의 원인 행동 보호 플래그와 상태 갱신 순서가 원본과 같은지 미관측.
