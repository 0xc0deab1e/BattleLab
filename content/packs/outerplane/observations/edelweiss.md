# 에델바이스 (2000072)

## 근거 및 적용

- https://kr.outerpedia.com/characters/edelweiss
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json

- 원본 재배포 없이 GV1.11.801 수치·클립을 대조. 수동 기본 능력치는 최대 레벨 기본값 + 진화이며, 조립 스탯이나 게임 실측이 아닙니다. 공유 성장/장비 스탯을 적용할 때 수동과 계정 조립에서 중복 보정되지 않게 분리합니다.
- 세부 효과를 확인할 수 있는 공식 명세는 확보하지 못해, 도감과 고정 원본의 일치 범위를 채택했습니다.
- S1 기본·버스트 강화 불가 확률, S2 약화 반응·팀 정화·회복 불가 확률/기간과 입장의 피해 분담 25%를 적용했습니다. S3 1명일 때 관통 50/50/75/75/100%, 여럿일 때 30%와 최대/잃은 체력 보정을 적용했습니다.
- 원본은 단일 상대의 별도 하위 그룹에 강탈을 두고 있어 임의 강화 해제로 대체하지 않았습니다. S2 약화 반응 타이밍은 공용 신속 대응 경계를 사용합니다.

## 계수 및 기준

- S1 (7201): 1200/1300/1300/1450/1450‰; 클립 [(100, 1), (100, 1), (150, 1), (150, 1), (100, 5)].
- S1 B1 (7219): 1200/1300/1300/1450/1450‰; 클립 [(100, 1), (100, 1), (150, 1), (150, 1), (100, 5)].
- S1 B2 (7220): 1200/1300/1300/1450/1450‰; 클립 [(100, 1), (100, 1), (150, 1), (150, 1), (100, 5)].
- S1 B3 (7221): 1620/1720/1720/1870/1870‰; 클립 [(167, 6)].
- S3 (7203): 980/1080/1080/1280/1280‰; 클립 [(143, 7)].

## 미지원 / 자료 제한

- **S3 한 대상 강화 전부 강탈** (buff-steal-generic): 등록된 특정 상태 단위 강탈만 가능하며, 임의 해제 가능한 강화 전부의 소유권 이전을 지원하지 않습니다.
- **전용장비 +10 은신** (stealth-targeting): 은신의 대상 지정과 피해 판정을 구현할 수 없습니다.
- **전용장비 화속 상대 적중**: 공격 대상의 속성과 장비 강화 단계에 따른 대상별 보정은 보류했습니다.
- **WG/체인** (chain-wg-cp): 약점 게이지와 체인 기술 및 CP는 실행하지 않습니다.

- 전용장비 조립 경계: 장비 최대 HP +35%는 수동 스탯에 한 번만 적용하고 조립 최대 HP는 그대로 사용합니다. 이 기본 키는 보정을 받는 강화 단계 1 이상을 나타냅니다. [GV 1.11.801 조립 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/solver/ee-passives.json).
