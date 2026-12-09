# 코어 융합 엡실론 (2700070)

## 근거와 적용 범위
- https://annoucements.outerplane.major7.kr/2026/06/01/0602pne/
- https://kr.outerpedia.com/characters/core-fusion-epsilon
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

- 방어력 환산 공격 및 방어력 증가 보유·상성 우위 시 피해 증가, S2/S3 AP 감소, 강화·회복·무적·성장·기본 장비
- 고정 원본 최대 기본 수치에 진화 보상을 더한 수동 참조값. 실제 계정 조립값과 게임 재현은 확인하지 않았다.
- 대체 공격력은 방어력 × 1300‰이다. 모든 버스트는 원본에서 S2 AP 감소 기록을 상속하지 않는다. 융합 레벨 1의 유리 상성 시 피해 증가는 적용하지만 레벨 2 별도 설정은 생략한다.

## 제한
- chain-wg: 체인·협공 전용 클립·보조/약점 게이지 (체인·WG 정산과 별도 지원 행동 계약).
- equipment-main-stat: 게임 내 장비 주옵션 및 계정 합산과의 동치 (장비 수치 조립·관측).
- S2 타격 후 각 적의 강화를 일반 Lv1–3 / Lv4–5 최대 1 / 2개, 버스트 Lv1–4 / Lv5 최대 1 / 2개 이전한다. 일반은 원본 `2700070_2_2`의 면역 무시·저항 검사 유지, 버스트는 `2700070_u_1`의 면역·저항 무시 판정. 실제 선택 가중치와 중복 ID 처리는 미확인이다.
- qualified-boss-class: 5성 및 +10 장비 차원 특이점 보스 전용 관통·방어 상승 (일반 보스와 차원 특이점을 구별하는 태그).
- fusion-stage: 코어 융합 레벨 2의 전속성 강제 우위 (초월과 독립된 융합 레벨 입력 및 판정).

## 회귀
- S3 Lv5의 방어력 환산 피해, 아군 치명 피해 상승과 자신 무적을 확인한다.
