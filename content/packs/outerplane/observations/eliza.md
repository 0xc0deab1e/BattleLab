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
- **dot-family-query**: 출혈 조건(영역 게이지, S3 피해·게이지)은 엘리제가 정의한 출혈 ID에 한정한다.
- **dot-family-amplification**: 영역의 아군 출혈 피해 +50%는 다른 DoT 또는 상대 출혈에는 영향을 주지 않아야 한다. 현재 피해 조정기는 DoT 종류/공격 진영을 함께 검사하지 못한다.
- **equipment-response-protection**: +10 장비의 모든 공격 반격·복수·신속 대응 방지는 피해가 있는 정규 스킬에 장비 선택 여부에 따라 조건부로 부여할 수 없다.
