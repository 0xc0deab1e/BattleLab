# 블라다 (2000073)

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

- **+10 공격력 및 지속 대상 주옵션** (equipment-stat-assembly): 공격력 +20%를 조립 스탯에 다시 덧붙이지 않으며 수동용 결합 게이트와 장비 주옵션 값 확인을 남깁니다.
- **전용 협공 화상** (assist-clips): 협공은 현재 기본 S1 경로이고 별도 확률/클립은 분리하지 않았습니다.
- **WG/체인** (chain-wg-cp): 약점 게이지와 체인 기술 및 CP는 실행하지 않습니다.
