# 브린 (2000076)

## 근거 및 적용

- https://kr.outerpedia.com/characters/bryn
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json

- 원본 재배포 없이 GV1.11.801 수치·클립을 대조. 수동 기본 능력치는 최대 레벨 기본값 + 진화이며, 조립 스탯이나 게임 실측이 아닙니다. 공유 성장/장비 스탯을 적용할 때 수동과 계정 조립에서 중복 보정되지 않게 분리합니다.
- 세부 효과를 확인할 수 있는 공식 명세는 확보하지 못해, 도감과 고정 원본의 일치 범위를 채택했습니다.
- S1 공격 및 실드 보유 협공(버스트 확정), 본인 선택 행동에서 아이돌력 1→2 획득. 아이돌력 5에서만 S3를 선택하고 5개 전부 소비한 뒤 저항을 무시하고 강화 해제, 관통 30% 공격을 실행합니다. S2 카리스마와 공격력 비례 30/40/40/50/50% 실드, 4/6성 아군 치명 확률·6성 AP와 별도 B3 계수를 반영했습니다.

## 계수 및 기준

- S1 (7601): 1300/1400/1400/1500/1650‰; 클립 [(125, 1), (125, 1), (250, 3)].
- S1 B1 (7619): 1300/1400/1400/1500/1650‰; 클립 [(125, 1), (125, 1), (250, 3)].
- S1 B2 (7620): 1300/1400/1400/1500/1650‰; 클립 [(125, 1), (125, 1), (250, 3)].
- S1 B3 (7621): 1755/1855/1855/1955/2105‰; 클립 [(200, 5)].
- S3 (7603): 2450/2550/2650/2800/2800‰; 클립 [(200, 5)].

## 미지원 / 자료 제한

- **카리스마가 일으키는 전용 반응/EE 상호작용** (charisma-reaction): 부여와 지속은 표시하되 카리스마 소유자와 상대를 매개로 하는 별도 행동·EE 효과를 대체 구현하지 않았습니다.
- **장비 실드 보유 팀원 피해 +30/60%** (conditional-shield-aura): 지원하는 modifier 조건에는 수혜자 실드 여부가 없습니다.
- **WG/체인** (chain-wg-cp): 약점 게이지와 체인 기술 및 CP는 실행하지 않습니다.

## GV 1.11.801 협공 보완

- [원본 스킬 7609/7610](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json)의 지상·공중 타격 구성과 단계별 계수가 일치합니다. 별도 협공 스킬의 Lv.1~5 계수는 1000/1050/1100/1150/1200‰입니다. 부가 효과: 시전자 유효 공격력 30%의 1턴 실드.
- 수동 시나리오에서 협공 스킬 레벨을 명시할 수 있습니다. 계정 Import는 일반 3슬롯 레벨만 읽으므로 협공은 별도 입력이 없으면 Lv.1로 실행합니다. 실제 계정의 협공 강화값 상속은 확인하지 않았습니다.
