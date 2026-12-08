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
- **캐릭터별 협공 클립·협공 정책**: 협공 전용 클립과 해당 협공의 최소 HP 비율 아군 실드는 일반 기본기 대체 동작에 포함하지 않는다.
- **전용장비의 대상 속성별 수치**: 암속성 대상 받는 피해 전용장비 주옵션은 지원하지 않는다.
