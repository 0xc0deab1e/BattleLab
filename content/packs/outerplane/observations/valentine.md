# 발렌타인

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/valentine.battle)와 [등록 메타데이터](../registrations/valentine.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

- 근거: [Outerpedia 한국어 스킬/강화표](https://kr.outerpedia.com/characters/valentine) (GV 1.11.702), [영문 스킬표](https://outerpedia.com/characters/valentine), [2025-12-02 공식 밸런스 공지](https://annoucements.outerplane.major7.kr/2025/12/01/update-12-02-tue-patch-note/). 공지 변경 상세는 이미지로 게시되어 단계별 수치는 [고정 스킬 행](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/characters.json), [효과 행](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/buffs.json)과 [한국어 단계별 도감](https://github.com/Sevih/outerpediaV2/blob/b9e5e8b44a219d4742fd46d4a9518319f42c5cab/data/character/2000012.json)을 대조했다. [치명 피해 증가 공통 효과](https://games.mtlv.tech/outerplane/) +50%p.
- 수동 기본값은 공개 페이지의 Lv.120 6성 기아스 ON 표시값(자체 초월 포함)을 채택한다. 3성 기본값이나 실제 Import 조립값과 동일하지 않다. 계정 ID 2000012는 해당 페이지 캐릭터 이미지 리소스 ID에서 추론했다. 실제 계정 매핑 검증은 필요하다.
- S1 최고 공격력 아군 AG +10/10/10/10/20%p와 1턴 속도 증가. B1~B3에서는 별도 원본 행의 전원 AG +20/20/20/20/30%p로 교체한다. B1은 기존 단일 속도 증가를 유지하고 B2/B3은 전원 1턴 속도 증가로 교체한다. B3은 최고 공격력 다른 아군 2명의 협공을 추가한다. 전용장비 협공은 B3에서 중복되지 않는다고 가정한다. +10 화속 아군 속도 +10은 입장 시 살아 있는 아군(자신 포함)에 영속 부여하며 소유자 사망 후 지속/스탯 중복 여부는 미관측이다.
- S2 선언 CT 7/6/5/5/4. 공통 치명 확률·피해 버프를 2/2/2/3/3턴, 자신 제외 화속성 아군의 공통 공격력 증가를 2/2/2/2/3턴 부여하고 추가 턴을 얻는다. 한국어 Lv.4 툴팁에 공격력 증가 3턴이 표시되나 원본 효과의 적용 변경은 Lv.5다. GV 1.11.702 원본을 모델링했으며 실전 확인이 필요하다. [2026-05-19 공식 공지](https://annoucements.outerplane.major7.kr/2026/05/18/0519pne/)의 공격력 증가 중첩 수정에 맞춰 공통 상태를 직접 부여한다.
- S3 선언 CT 5/5/4/4/4. 적 전체 AG 감소 15/15/15/15/25%p, 속성 우위 대상에 추가 5/5/5/5/10%p. 원본처럼 별도 판정으로 모델링하며 Lv.1~4에는 저항을 확인하고 Lv.5만 무시한다. 두 경우 모두 면역을 확인한다.
- 버스트 해금은 3성 B2/5성 B3, 6성 입장 AP 25. [발렌타인 출시 당시 초월 단계 안내](https://www.bluestacks.com/blog/game-guides/outerplane/opcbt-valentine-character-guide-en.html), [현재 Outerpedia](https://kr.outerpedia.com/characters/valentine)의 해금 항목 및 공통 태생 3성 규칙을 대조했다. 초월 아군 피해 증가 4%의 단계별 배분, WG/CP/체인, 협공자로 실행될 때 별도 체인 패시브 AG +20%p, 전용장비 지속성 대상 효과 적중 수치는 미구현. 기존 엔진/DSL은 변경하지 않는다.
- 고정 seed 17 회귀: S3 Lv5 대상 지속성/수속성 AG 60에서 각각 25/35. 실제 게임 관측 없이 명세로 기대값을 도출했다.

## 공격계수 보완

[추출 데이터](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/characters.json), GV 1.11.702. 피해 증가 보정은 [효과 데이터](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/buffs.json)의 발동 단계와 계층을 따른다. 클립 표기는 계수와 반복 횟수다.
- S1 (`trigger-happy`, 원본 1201): Lv.1–5 1200/1300/1400/1500/1500‰, 클립 [(143, 7)]
  - B1 원본 1219: 1200/1300/1400/1500/1500‰, 클립 [(143, 7)].
  - B2 원본 1220: 1200/1300/1400/1500/1500‰, 클립 [(143, 7)]. 피해율 +100‰.
  - B3 원본 1221: 1200/1300/1400/1500/1500‰, 클립 [(143, 7)]. 피해율 +100‰.
- S3 (`my-bloody-valentine`, 원본 1203): Lv.1–5 1000/1100/1200/1300/1300‰, 클립 [(100, 5), (320, 1), (20, 9)]
