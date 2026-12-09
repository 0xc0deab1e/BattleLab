# 에리스 (2000117)

## 근거와 적용 범위
- https://annoucements.outerplane.major7.kr/2026/03/10/310pn/
- https://kr.outerpedia.com/characters/eris
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

- 공격계수·S1 쿨타임·버스트 화상/출혈과 폭발·S2 피해 누적·입장 화상·사망 행동 게이지·S3 보스 관통 및 이레귤러 추가 턴·초월·전용장비
- 고정 원본 최대 기본 수치에 진화 보상을 더한 수동 참조값. 실제 계정 조립값과 게임 재현은 확인하지 않았다.
- 보스/이레귤러는 시나리오 combat_tags로 명시한다. 약화 수량은 활성 상태 인스턴스를 센다. B3 폭발은 두 계열 누적 DoT의 남은 피해를 사용한다.

## 제한
- chain-wg: 체인·협공 전용 클립·보조/약점 게이지 (체인·WG 정산과 별도 지원 행동 계약).
- equipment-main-stat: 게임 내 장비 주옵션 및 계정 합산과의 동치 (장비 수치 조립·관측).

## 회귀
- S3 Lv5 사전 화상·출혈과 약화 수에 비례하는 정량 피해를 확인한다.

## 정량 타격의 반응 억제 후속

전용장비 +10 S3는 반격·복수·신속 대응을 막되 기존 레벨별 계수·정량 타격·이레귤러 및 약화 연동 피해 보정은 유지한다. [GV1.11.801 원본](https://github.com/Sevih/outerpedia/tree/44ddcafa295d97314524c1616aa380a490c68da6/data/generated), [BattleLab 피해 정책](../../../../docs/DSL_GUIDE.md). 합성 전투에서 검증했으며 인게임 정산 경계는 미확인이다.
