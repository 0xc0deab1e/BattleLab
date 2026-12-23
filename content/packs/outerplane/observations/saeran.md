# 세이란

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/saeran.battle)와 [등록 메타데이터](../registrations/saeran.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

지속성 회복형 릴리버, 태생 3성. 2023-04-19 출시.
출처: [한국어 Outerpedia](https://kr.outerpedia.com/characters/saeran), [영어 Outerpedia](https://outerpedia.com/characters/saeran), [2025-10-23 공식 일본어 밸런스 패치](https://annoucements.outerplane.major7.kr/2025/10/23/10-23%EF%BC%88%E6%9C%A8%EF%BC%89%E3%82%A2%E3%83%83%E3%83%97%E3%83%87%E3%83%BC%E3%83%88%E5%86%85%E5%AE%B9%E3%81%AE%E3%81%8A%E7%9F%A5%E3%82%89%E3%81%9B/), [Gacha.gg](https://www.gacha.gg/outerplane/characters/saeran), [MTLV 상태 효과 목록](https://games.mtlv.tech/outerplane/). 2026-12-07 조회.

원본 대조: [스킬 행 2301–2321](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/characters.json), [효과 행](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/buffs.json), [한국어 단계별 툴팁](https://github.com/Sevih/outerpediaV2/blob/b9e5e8b44a219d4742fd46d4a9518319f42c5cab/data/character/2000023.json).

- S1 약화 1개 해제 50/65/65/65/80%, 최저 HP 비율 아군을 대상 최대 HP의 5/5/5/5/15% 회복시킨다. 추출 원본과 공식 공지가 기본 회복 5% 및 최초 해제 50%에 일치한다. 팀 단위 난수 판정과 약화 감지 원본 조건 ID 9997의 정확한 처리는 확인되지 않았다.
- S2 시전자 최대 HP의 15/20/25/35/35%로 전체 회복, 선언 CT 4/4/4/4/3. 자신 제외 AP +25. 지속성 아군 약화 1개 해제 및 대상 최대 HP 15% 지속 회복 1턴. 공통 지속 회복은 보유자 턴 시작에 실행하며 실제 게임 발동 경계는 미관측이다.
- S2 B1/B2/B3는 전체 회복 계수를 30/35/40/50/50%로 교체하며 자신 제외 AP +50을 한 번 준다. B2에서 전체 약화 해제로 바뀌어도 지속 회복은 지속성 한정이다. B3에서 공통 소생 1턴을 더한다. [GV 1.11.801](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json)의 공통 소생 행은 `BT_REVIVAL` 300‰로 일치한다. 소생한 보유자 최대 HP의 30%를 적용하며 엔진에서 내림(최소 1 HP)한다. 기존 갱신·소모·부활 차단은 유지하고 실제 게임의 경계는 미관측이다.
- S3 대상 최대 HP 55/70/85/100/100% 회복, 대상 CT 1/1/1/1/2턴 감소, AG +50/50/50/50/100%p. 모든 약화를 해제하고 지속성 대상에게 무적·공격력 증가를 각 2턴 준다. 2025-10-23 공식 표는 선언 CT 5→4, GV 1.11.702 원본과 도감은 6→5다. 상충을 해소할 후속 근거가 없어 기존 5/5/5/4/4를 유지한다.

- 초월 4/6성 각각 아군 HP +5%, 6성 입장 AP +25. 공식 표 확인. assembled 제공자 자신에게 초월 HP를 중복 적용하지 않는 기존 ally_growth_max_hp 사용.
- 전용장비 S2 사용 시 아군 전체 AG +10%p, +10 강화 시 +20%p로 교체(공식 표와 현행 일치). [2025-10-23 공식 한국어 공지](https://annoucements.outerplane.vagames.co.kr/2025/10/22/10-23%EB%AA%A9-%EC%97%85%EB%8D%B0%EC%9D%B4%ED%8A%B8-%EC%95%88%EB%82%B4-10-30-%EC%88%98%EC%A0%95/)의 클라우드 렐릭 주옵션은 수속성 상대에게 받는 피해 20% 감소다. GV 1.11.801 공개 추출의 [옵션 20023](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/equipment.json)과 [효과 행](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json)을 대조했다. 효과 `BID_CEQUIP_MAIN_DMG_REDUCE_EARTH`는 `BT_DMG_REDUCE / ME / TARGET_ELEMENT=1`이다. 속성 값 1은 수속성으로, 같은 원본의 `BID_CEQUIP_MAIN_DMG_EARTH`와 [산타 루나의 수속성 주옵션](santa-sweetheart-luna.md)에서도 대조할 수 있다. +0부터 +10까지 200/207/214/221/228/235/242/249/256/263/270‰를 일반 공격의 피격자 피해 감소 단계에 합산한다. [한국어 장비 도감](https://kr.outerpedia.com/equipment/cloud-relic)도 +10 27%를 표시한다. 정산 단계는 합성 회귀로 검증한 모델이다.
- 기본 스탯: 현행 Lv.120 6성 기아스 ON 표시값의 HP 10930에서 자기 초월 10%를 단순 역산한 근사치 9936을 수동 기본 HP로 사용한다. 실제 무장비 3성 스탯이 아니며 나머지 스탯은 표시값을 유지한다. Import 조립값은 별도 입력으로 우선한다. ID 2000023은 Outerpedia 초상화 IMG_2000023.webp로 추론한 값이며 실제 계정 매핑 검증 전이다.
- 미지원: WG/CP/체인·협공 전용 효과. 실제 게임 검증 없음.

회귀 시나리오: S3 Lv5 시전자 최대 HP 1000, 대상 HP 200/2000 → 2000, AG +100%p. 로컬에서 확인했으며 게임 직접 관측은 아니다.

## 공격계수 보완

[GV 1.11.702 추출 데이터](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/characters.json) 스킬 2301의 공격계수는 레벨 1–5 순서로 1400/1400/1450/1550/1550‰다. 원본 타격 클립의 계수×회수 1000×1를 그대로 적용한다. 각 레벨을 동속성·방어 0·치명타 0% 합성 테스트로 검증한다. 기존 기타 공격 효과와 별도 WG/체인 제한은 건드리지 않는다.
