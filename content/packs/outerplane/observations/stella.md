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
- **revenge-timing**: 복수는 적 턴 종료 경계와 현 반응 시스템을 사용한다. 적의 원인 행동 보호 플래그와 상태 갱신 순서가 원본과 같은지 미관측.

[공개 스킬표](https://kr.outerpedia.com/characters/stella) 기준 S1 B0 지정 적과 최고 유효 속도 적의 접촉마다 WG·AG를 처리한다. 중복이면 차순위, 동률이면 기존 후보 순서, 생존 후보 부족 시 한 명으로 가정한다. 자동 추가 대상에는 은신 제한을 가정하지 않는다. B1~3은 전체 공격이다. S3 피해 후 Lv1~3 85%, Lv4~5 100%로 기존 저항 및 전체 강탈 정책을 적용한다. 장비 AG 감소보다 먼저 처리하는 순서는 합성 가정이며 실게임 미관측이다.

[GV903 2000039_3_1](https://github.com/Sevih/outerpedia/blob/d452d70179fb55dbaaddfde650fa76ea4ffc15ce/data/generated/damage/buffs.json)의 SKILL_FINISH, 850→1000을 대조했다. OWNER_HAS_BUFF 9996 및 DEBUFF_IGNORE_IMMUNE의 실게임 분기는 공개 표에서 확인되지 않아 별도 발동 조건이나 면역 우회를 추가하지 않았다.
