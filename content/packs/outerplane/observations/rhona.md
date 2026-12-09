# 로나 (2000008)

## 근거

- https://annoucements.outerplane.major7.kr/2026/11/02/1103pne/
- https://kr.outerpedia.com/characters/rhona
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

## 반영

- 강격 S1–S3/버스트는 원본 최대 HP ×200‰ 공격 기준, 치명 미사용과 별도 피해율 +1000‰, 보스 피해 +500‰를 사용한다. S2/S3는 살아 있는 적이 4명 미만일 때 부족한 대상당 +150‰로 모델링했다. S1은 최대 2명을 입력한다. S3 방어 저하를 먼저 적용하고 공격에 포함된 보스가 있으면 추가 턴을 부여한다.
- S2 일반 회복 10/10/12/12/15%, 버스트 회복은 원본 슬롯에 일반 회복이 없으므로 20/20/22/22/25%로 교체한다. B1부터 방어 증가, B2/3 피해율 +500‰(툴팁 누적), B3는 전용 클립 및 S3 CT −2다. 전용장비 피해 +20%, +10 수속 적 피해 +50%는 수속에게도 기존 속성 배율을 유지한다.
- 전용장비 속도 +40은 조립에서 중복되지 않도록 수동 스탯에만 별도 반영했다. 대상마다 보스 표식을 확인하여 해당 대상의 관통에만 +30%p를 가산한다.

- 4/6성 단계의 8번 원본 성장 패시브, 6성 입장 AP +25 및 B2(3성)/B3(5성) 해금을 반영한다. 수동 모델의 기준 스탯에는 최대 기본치와 진화만 사용한다.

## 공격 계수 (‰)

- S1 원본 801: [1180, 1280, 1380, 1480, 1630].
- S2 원본 802: [1150, 1250, 1300, 1400, 1500].
- S3 원본 803: [1450, 1550, 1650, 1650, 1750].
- B1 원본 819: [1150, 1250, 1300, 1400, 1500].
- B2 원본 820: [1150, 1250, 1300, 1400, 1500].
- B3 원본 821: [1550, 1650, 1700, 1800, 1900].

## 미지원·가정

- **chain-wg**: 체인 스킬·약점 게이지·체인 전용 부가 효과
- **assist-clips**: 협공은 기본기 대체 모델; 원본 전용 계수·협공 부가 효과 미적용
- **equipment-source-element-resistance**: 전용장비 주옵션의 수속성 공격 출처 한정 피해 감소는 별도 적용하지 않는다.

- GV 1.11.801 관통 보완: 한 광역 안에서 보스와 비보스를 분리 재시전하지 않습니다. 보스에게 +30%p을 가산하고 다른 대상은 기존 관통률을 유지합니다.
