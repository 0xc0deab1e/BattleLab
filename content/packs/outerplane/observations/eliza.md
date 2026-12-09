# 엘리제 (2000035)

## 근거

- https://annoucements.outerplane.vagames.co.kr/2026/09/21/0922pne/ (공식 밸런스 공지)
- https://kr.outerpedia.com/characters/eliza
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

## 반영

- 가장 빠른 적에게 입장·자기 턴 획득 시 해제 불가/저항 무시 출혈, 영역 팀 피해 감소와 별도 본인 피해 감소, 자기 턴마다 팀 치명 피해 +10%p(3회), 출혈 적의 턴 종료 시 팀 게이지 +10%p를 적용한다. 독립 출혈 스택, S2 버스트의 2/3턴 출혈과 S3 CT 감소, S3 선해제·방어 감소와 출혈 적 게이지 감소를 모델링했다.
- 기본/+10 장비의 광역 해제 불가 출혈은 면역·저항 무시로 구현했다.

- 4/6성 단계의 8번 원본 성장 패시브, 6성 입장 AP +25 및 B2(3성)/B3(5성) 해금을 반영한다. 수동 모델의 기준 스탯에는 최대 기본치와 진화만 사용한다.

## 공격 계수 (‰)

- S1 원본 3501: [1200, 1300, 1300, 1400, 1500].
- S2 원본 3502: [750, 850, 950, 950, 1150].
- S3 원본 3503: [1000, 1100, 1100, 1100, 1300].
- B1 원본 3519: [750, 850, 950, 950, 1150].
- B2 원본 3520: [750, 850, 950, 950, 1150].
- B3 원본 3521: [1012, 1112, 1212, 1212, 1412].

## 미지원·가정

- **chain-wg**: 체인 스킬·약점 게이지·체인 전용 부가 효과
- **assist-clips**: 협공은 기본기 대체 모델; 원본 전용 계수·협공 부가 효과 미적용
- S2 영역 게이지와 S3 피해·게이지는 타 캐릭터의 출혈도 인식한다.
- 9/22 공식 공지에 따라 첫 자기 턴 획득 시 아군 출혈 피해 +50%를 켠다. 아군이 적에게 준 출혈 틱·폭발에만 적용된다. 원본 `2000035_2_5`는 상시 패시브로 분류되어 첫 턴 전 적용 여부 및 다른 증폭과의 중첩은 실전 확인이 필요하다.

## 정량 타격의 반응 억제 후속

전용장비 +10 한정 S1·S2·S3의 정량 공격에 반격·복수·신속 대응 억제를 적용한다. 기본 전용장비에는 없다. [GV1.11.801 원본](https://github.com/Sevih/outerpedia/tree/44ddcafa295d97314524c1616aa380a490c68da6/data/generated), [BattleLab 피해 정책](../../../../docs/DSL_GUIDE.md). 합성 전투에서 검증했으며 인게임 정산 경계는 미확인이다.
