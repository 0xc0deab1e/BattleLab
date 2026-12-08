# 삼세요호 타마모노마에 (2000086)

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
- 저주 폭발의 원본 계수 공란은 별도 증폭 없음(남은 턴 피해 ×100%)으로 해석했습니다. 별도 CP/WG·강격 처리 및 행동 반응 억제는 미적용입니다.

## 계수 및 기준

- S1 (8601): 1300/1400/1400/1500/1500‰; 클립 [(60, 3), (60, 7), (400, 1)].
- S1 B1 (8619): 1300/1400/1400/1500/1500‰; 클립 [(60, 3), (60, 7), (400, 1)].
- S1 B2 (8620): 1300/1400/1400/1500/1500‰; 클립 [(60, 3), (60, 7), (400, 1)].
- S1 B3 (8621): 1755/1855/1855/1955/1955‰; 클립 [(100, 4), (600, 1)].
- S2 (8602): 1480/1580/1580/1680/1880‰; 클립 [(100, 6), (400, 1)].
- S3 (8603): 1990/2090/2090/2290/2490‰; 클립 [(70, 5), (70, 5), (300, 1)].

## 미지원 / 자료 제한

- **5성 공격 반응 억제와 강격 경계** (protected-quantified-attacks): 성장에 따라 정량 공격의 반응 억제를 설정할 수 없고, 강격 판정은 일반 타격과 다를 수 있습니다.
- **외부 저주가 있을 때의 게이지 및 6성 피해 증가** (dot-family-selector): 상태 보유 조건이 특정 ID만 받으므로 자신의 저주만 판정합니다. 광역 행동당 한 중첩인지 대상마다인지 실전 확인이 필요합니다.
- **물 속성에 대한 장비 주옵션** (equipment-target-stat): 조건부 장비 주옵션의 수치/계층을 확인하지 못했습니다.
- **WG/체인** (chain-wg-cp): 약점 게이지와 체인 기술 및 CP는 실행하지 않습니다.
