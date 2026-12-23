# 블라다 (2000073)

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/vlada.battle)와 [등록 메타데이터](../registrations/vlada.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

## 근거 및 적용

- https://kr.outerpedia.com/characters/vlada
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json

- 원본 재배포 없이 GV1.11.801 수치·클립을 대조. 수동 기본 능력치는 최대 레벨 기본값 + 진화이며, 조립 스탯이나 게임 실측이 아닙니다. 공유 성장/장비 스탯을 적용할 때 수동과 계정 조립에서 중복 보정되지 않게 분리합니다.
- 세부 효과를 확인할 수 있는 공식 명세는 확보하지 못해, 도감과 고정 원본의 일치 범위를 채택했습니다.
- 일반 블라다(2000073). S1 화상 두 발동은 지속 대상에서 독립 시도하며 저항만 무시합니다. S2는 화상 잔여 턴 피해를 우세 여부별 배율로 폭발하며, 버스트 2부터 후속 화상을 새로 부여합니다. S3는 화상 두 개와 피해를 준 적당 게이지 +15%p, 처치 초기화를 적용했습니다.
- 원본 폭발 보정 수치 500/700/1000‰는 툴팁의 증가량을 따라 잔여 턴 피해의 1.5/1.7/2.0배로 해석했습니다. S2의 지속성 직접 피해 +20%는 툴팁을 따르며 별도 실전 검증은 하지 않았습니다. 원본의 끝 보정값 1은 게이지 룰에서 의미 미확인이라 제외했습니다.

## 계수 및 기준

- S1 (7301): 1200/1300/1300/1400/1500‰; 클립 [(200, 1), (150, 1), (100, 5), (150, 1)].
- S2 (7302): 946/1046/1146/1346/1346‰; 클립 [(167, 6)].
- S2 B1 (7319): 946/1046/1146/1346/1346‰; 클립 [(167, 6)].
- S2 B2 (7320): 946/1046/1146/1346/1346‰; 클립 [(167, 6)].
- S2 B3 (7321): 946/1046/1146/1346/1346‰; 클립 [(100, 6), (400, 1)].
- S3 (7303): 1370/1470/1470/1570/1770‰; 클립 [(30, 14), (50, 2), (50, 4), (140, 1), (140, 1)].

## 미지원 / 자료 제한

- **WG/체인** (chain-wg-cp): 약점 게이지와 체인 기술 및 CP는 실행하지 않습니다.

## GV 1.11.801 협공 보완

- [원본 스킬 7309/7310](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json)의 지상·공중 타격 구성과 단계별 계수가 일치합니다. 별도 협공 스킬의 Lv.1~5 계수는 1000/1050/1100/1150/1200‰입니다. 부가 효과: 대상에게 70% 확률 2턴 화상.
- 수동 시나리오에서 협공 스킬 레벨을 명시할 수 있습니다. 계정 Import는 일반 3슬롯 레벨만 읽으므로 협공은 별도 입력이 없으면 Lv.1로 실행합니다. 실제 계정의 협공 강화값 상속은 확인하지 않았습니다.

- 전용장비 조립 경계: +10 공격력 +20%는 수동 입력에만 더합니다. 기본 키로는 보정이 활성화된 강화 단계 1 이상을 나타냅니다. 수동 +10은 기본 및 +10 키를 함께 지정합니다. [GV 1.11.801 조립 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/solver/ee-passives.json).

### 전용장비 +10 대상 피해

- 고정 GV1.11.801 `BID_CEQUIP_MAIN_DMG_FIRE`의 강화 +10(원본 level 11) 피해 +230‰를 지속성 표적 정량 공격에 가산합니다. [강화 테이블](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/pools.json)과 [버프 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json)을 대조했습니다. 조립 스탯에 미포함인 전투 효과여서 수동·Import 둘 다 적용합니다.
- 강화 +0~+9는 현재 전투 장비 식별자로 구분되지 않습니다. 보조 AP, 비정량·주기 피해는 제외합니다.
