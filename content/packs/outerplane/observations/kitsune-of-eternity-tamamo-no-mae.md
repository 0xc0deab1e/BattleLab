# 삼세요호 타마모노마에 (2000086)

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/kitsune-of-eternity-tamamo-no-mae.battle)와 [등록 메타데이터](../registrations/kitsune-of-eternity-tamamo-no-mae.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

## 근거 및 적용

- https://kr.outerpedia.com/characters/kitsune-of-eternity-tamamo-no-mae
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json
- https://annoucements.outerplane.major7.kr/2026/10/19/1020pne/
- https://annoucements.outerplane.vagames.co.kr/2025/11/02/10-23-thu-patch-note-10-22-1600-added/

- 원본 재배포 없이 GV1.11.801 수치·클립을 대조. 수동 기본 능력치는 최대 레벨 기본값 + 진화이며, 조립 스탯이나 게임 실측이 아닙니다. 공유 성장/장비 스탯을 적용할 때 수동과 계정 조립에서 중복 보정되지 않게 분리합니다.
- 해제 불가 저주(대상 최대 HP ×30‰, 독립 지속, 출처 사망 종료)를 입장 및 스킬별·강화별 확률로 적용합니다. S3는 공격 전 보스에게 추가 저주, 공격 후 AP −80 및 저주 폭발을 적용합니다. S3 계수는 같은 단일 미연결 원본 체인(70‰ ×5, 70‰ ×5, 300‰ ×1)으로 연결했습니다. 대상별 피해 게이지와 저주 보유 적 턴 종료 게이지, B3 광역/초기화/추가 턴, 성장 4성 주기 저주·효과 적중, 5성 치명 피해, 6성 피해 중첩 및 아군 생존 중 최종 피해 감소, 장비 (+10 강화 불가)를 반영했습니다.
- 저주 폭발의 원본 계수 공란은 별도 증폭 없음(남은 턴 피해 ×100%)으로 해석했습니다. 별도 CP/WG 및 강격 처리는 미적용입니다.

## 계수 및 기준

- S1 (8601): 1300/1400/1400/1500/1500‰; 클립 [(60, 3), (60, 7), (400, 1)].
- S1 B1 (8619): 1300/1400/1400/1500/1500‰; 클립 [(60, 3), (60, 7), (400, 1)].
- S1 B2 (8620): 1300/1400/1400/1500/1500‰; 클립 [(60, 3), (60, 7), (400, 1)].
- S1 B3 (8621): 1755/1855/1855/1955/1955‰; 클립 [(100, 4), (600, 1)].
- S2 (8602): 1480/1580/1580/1680/1880‰; 클립 [(100, 6), (400, 1)].
- S3 (8603): 1990/2090/2090/2290/2490‰; 클립 [(70, 5), (70, 5), (300, 1)].

## 미지원 / 자료 제한

- 턴 종료 게이지 및 6성 피해 증가 조건은 다른 캐릭터가 부여한 저주 계열을 포함한다. 6성 광역 행동당 1회 제한은 유지하며 대상별 중첩 가능성은 미확인이다.
- **물 속성에 대한 장비 주옵션** (equipment-target-stat): 조건부 장비 주옵션의 수치/계층을 확인하지 못했습니다.
- **WG/체인** (chain-wg-cp): 약점 게이지와 체인 기술 및 CP는 실행하지 않습니다.

## 정량 타격의 반응 억제 후속

5성 S2·S3 정량 타격에 반격·복수·신속 대응 억제를 적용한다. S1은 공식 예외(협공·체인)를 같은 스킬에서 분리할 수 없어 미지원이고, 강격 판정은 별도다. [GV1.11.801 원본](https://github.com/Sevih/outerpedia/tree/44ddcafa295d97314524c1616aa380a490c68da6/data/generated), [BattleLab 피해 정책](../../../../docs/DSL_GUIDE.md). 합성 전투에서 검증했으며 인게임 정산 경계는 미확인이다.
