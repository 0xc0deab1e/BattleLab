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
- **공격 문맥 조건부 피해 절감**: EE 착용 여부에 따른 S2 정량 공격의 반격·복수·신속 대응 방지는 보존하지 못한다.
- **전용장비의 대상 속성별 수치**: 수속 대상 피해를 증가시키는 전용장비 주옵션은 지원하지 않는다.
- **캐릭터별 협공 클립·협공 정책**: 협공 전용 클립·최대 HP 상위 대상에게 +20%p 부여는 기본기 대체와 다르다.
