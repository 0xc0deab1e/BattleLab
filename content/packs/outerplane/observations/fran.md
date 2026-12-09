# 프랑 (2000105)

공개 데이터: GV1.11.801. [한국어 도감](https://kr.outerpedia.com/characters/fran) 및 [계수·클립](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json), [효과](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json), [성장](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json), [전용장비](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json).
[공식 업데이트 공지](https://annoucements.outerplane.major7.kr/2026/01/26/pn/).
수동 입력은 최대 기본치와 진화 보상. 계정 Import는 공식 ID 및 세 스킬을 독립 매핑한다. 실전 관측은 아니다.

## 구현과 검증
- `surefire-headshot` (10501) 원본 단계 계수 1200/1300/1300/1400/1400‰; CT 0/0/0/0/0.
- `dopamine-boost` (10502) 원본 단계 계수 1500/1600/1600/1800/1800‰; CT 4/4/3/3/3.
- `hidden-event` (10503) 원본 단계 계수 1950/2050/2050/2250/2250‰; CT 5/5/4/4/4.
- S1 최대 HP 최고 아군 게이지 +10/20%p와 B2/3 방어력 감소. S2 팀 속도·효과 적중 증가, 최대 HP 최고 게이지 +20%p.
- S3 팀 반격·대상 최대 HP 비례 실드. +10으로 팀 강화 시간 +1. 4/6성 팀 피해 증가 2/4%p 및 6성 입장 AP +25.

## 미구현·미확인
- **WG·CP·체인·연계 실행**: WG·CP 변화와 체인 스킬은 전투 계약에 포함되지 않는다.
- **고유자원 일괄 제거**: S3의 대상 고유자원 수량 전체 제거는 지원하지 않는다.

## 정량 타격의 반응 억제 후속

GV 원본 기본 장비 옵션 `BID_CEQUIP_2000105`에 따라 S2는 장비 기본 및 +10에서 정량 피해와 반격·복수·신속 대응 억제를 함께 적용한다. 장비 미착용에는 적용하지 않는다. [GV1.11.801 원본](https://github.com/Sevih/outerpedia/tree/44ddcafa295d97314524c1616aa380a490c68da6/data/generated), [BattleLab 피해 정책](../../../../docs/DSL_GUIDE.md). 합성 전투에서 검증했으며 인게임 정산 경계는 미확인이다.

## GV 1.11.801 협공 보완

- [원본 스킬 10509/10510](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json)의 지상·공중 타격 구성과 단계별 계수가 일치합니다. 별도 협공 스킬의 Lv.1~5 계수는 1000/1050/1100/1150/1200‰입니다. 부가 효과: 최대 HP가 가장 큰 아군 1명의 행동 게이지 +20%p.
- 수동 시나리오에서 협공 스킬 레벨을 명시할 수 있습니다. 계정 Import는 일반 3슬롯 레벨만 읽으므로 협공은 별도 입력이 없으면 Lv.1로 실행합니다. 실제 계정의 협공 강화값 상속은 확인하지 않았습니다.

### 전용장비 +10 대상 피해

- 고정 GV1.11.801 `BID_CEQUIP_MAIN_DMG_EARTH`의 강화 +10(원본 level 11) 피해 +230‰를 수속성 표적 정량 공격에 가산합니다. [강화 테이블](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/pools.json)과 [버프 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json)을 대조했습니다. 조립 스탯에 미포함인 전투 효과여서 수동·Import 둘 다 적용합니다.
- 강화 +0~+9는 현재 전투 장비 식별자로 구분되지 않습니다. 보조 AP, 비정량·주기 피해는 제외합니다.
