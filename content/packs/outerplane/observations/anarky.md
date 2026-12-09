# 아나키 (2000116)

공개 데이터: GV1.11.801. [한국어 도감](https://kr.outerpedia.com/characters/anarky) 및 [계수·클립](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json), [효과](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json), [성장](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json), [전용장비](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json).
[공식 업데이트 공지](https://annoucements.outerplane.major7.kr/2026/07/13/07-14tue-update-notice/).
수동 입력은 최대 기본치와 진화 보상. 계정 Import는 공식 ID 및 세 스킬을 독립 매핑한다. 실전 관측은 아니다.

## 구현과 검증
- `freedom-of-expression` (11601) 원본 단계 계수 1230/1330/1330/1530/1630‰; CT 0/0/0/0/0.
- `uncontainable-inspiration` (11602) 원본 단계 계수 1060/1160/1160/1260/1360‰; CT 4/4/3/3/3.
- `love-and-freedom` (11603) 원본 단계 계수 2200/2300/2300/2400/2500‰; CT 6/6/5/5/5.
- 전 공격 DEF×130% 대체, S2 입장·아군 실드, DEF 증가 최대 3중첩, 적 관통 −20%p; S3 도발·반격·실드 및 게이지 20/30%p. 전용장비는 팀 DEF +20%, +10에 방어력 비교 관통.

## 미구현·미확인
- **WG·CP·체인·연계 실행**: WG·CP 변화와 체인 스킬은 전투 계약에 포함되지 않는다.
- **서로 다른 스택 해제·지속 정책**: S2 방어력 스택의 5%와 10% 계층을 개별 관리한다. 서로 다른 아나키의 계층을 동시에 받은 최대 중첩은 검증하지 않았다.
- **전용장비의 대상 속성별 수치**: 암속성 대상 받는 피해 전용장비 주옵션은 지원하지 않는다.

## GV 1.11.801 협공 보완

- [원본 스킬 11609/11610](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json)의 지상·공중 타격 구성과 단계별 계수가 일치합니다. 별도 협공 스킬의 Lv.1~5 계수는 1000/1050/1100/1150/1200‰입니다. 부가 효과: 시전자 유효 방어력 40%의 2턴 실드를 현재 HP 비율이 가장 낮은 아군에게 적용.
- 수동 시나리오에서 협공 스킬 레벨을 명시할 수 있습니다. 계정 Import는 일반 3슬롯 레벨만 읽으므로 협공은 별도 입력이 없으면 Lv.1로 실행합니다. 실제 계정의 협공 강화값 상속은 확인하지 않았습니다.

- 전용장비 조립 경계: 방어력 +20%는 기본 장비 키에서 한 번만 적용합니다. 수동 +10은 기본 및 +10 키를 함께 지정합니다. [GV 1.11.801 조립 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/solver/ee-passives.json).
