# 코어 융합 노티아 (2700056)

## 근거와 적용 범위
- https://annoucements.outerplane.major7.kr/2026/03/23/260324_update_en/
- https://kr.outerpedia.com/characters/core-fusion-notia
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

- 축적 중독·폭발·적 행동에 반응하는 결정 쇄도·매서운 공세·S1/S3 게이지·보스 중독·성장/장비
- 고정 원본 최대 기본 수치에 진화 보상을 더한 수동 참조값. 실제 계정 조립값과 게임 재현은 확인하지 않았다.
- 12/8 공식 패치가 코어 융합 노티아 질풍검 오류 수정을 기록했으며, GV1.11.801 원본의 상태별 아군/자기 게이지 매핑을 따른다. S2는 선택 불가, 아군이 선택 행동에서 약화를 새로 적용하면 행동당 한 번만 예약한다. 전용장비 +10 중독 증폭과 융합 레벨 2는 포함하지 않는다.

## 제한
- chain-wg: 체인·협공 전용 클립·보조/약점 게이지 (체인·WG 정산과 별도 지원 행동 계약).
- equipment-main-stat: 게임 내 장비 주옵션 및 계정 합산과의 동치 (장비 수치 조립·관측).
- dot-family-aura: 장비 +10 전체 아군 중독 피해 +50% (대상에 따라 DoT 배율 효과 적용).
- fusion-stage: 융합 레벨 2의 효과 적중 고유 조정 (초월과 독립된 융합 레벨 입력 및 판정).
- reaction-on-debuff-turn-ledger: 원본의 누적 최초 1회/턴 종료와 엔진 반응 계약의 모든 모서리 (턴별 debuff 적중/스택 원장과 선택 외 행동 처리).

## 회귀
- 5성 매서운 공세 상태의 S1 Lv5 아군 게이지·중독과 결정 쇄도를 확인한다.
