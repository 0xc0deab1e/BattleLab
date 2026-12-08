# 세이란

지속성 회복형 릴리버, 태생 3성. 2023-04-19 출시.
출처: [한국어 Outerpedia](https://kr.outerpedia.com/characters/saeran), [영어 Outerpedia](https://outerpedia.com/characters/saeran), [2025-10-23 공식 일본어 밸런스 패치](https://annoucements.outerplane.major7.kr/2025/10/23/10-23%EF%BC%88%E6%9C%A8%EF%BC%89%E3%82%A2%E3%83%83%E3%83%97%E3%83%87%E3%83%BC%E3%83%88%E5%86%85%E5%AE%B9%E3%81%AE%E3%81%8A%E7%9F%A5%E3%82%89%E3%81%9B/), [Gacha.gg](https://www.gacha.gg/outerplane/characters/saeran), [MTLV 상태 효과 목록](https://games.mtlv.tech/outerplane/). 2026-12-07 조회.

원본 대조: [스킬 행 2301–2321](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/characters.json), [효과 행](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/buffs.json), [한국어 단계별 툴팁](https://github.com/Sevih/outerpediaV2/blob/b9e5e8b44a219d4742fd46d4a9518319f42c5cab/data/character/2000023.json).

- S1 약화 1개 해제 50/65/65/65/80%, 최저 HP 비율 아군을 대상 최대 HP의 5/5/5/5/15% 회복시킨다. 추출 원본과 공식 공지가 기본 회복 5% 및 최초 해제 50%에 일치한다. 팀 단위 난수 판정과 약화 감지 원본 조건 ID 9997의 정확한 처리는 확인되지 않았다.
- S2 시전자 최대 HP의 15/20/25/35/35%로 전체 회복, 선언 CT 4/4/4/4/3. 자신 제외 AP +25. 지속성 아군 약화 1개 해제 및 대상 최대 HP 15% 지속 회복 1턴. 공통 지속 회복은 보유자 턴 시작에 실행하며 실제 게임 발동 경계는 미관측이다.
- S2 B1/B2/B3는 전체 회복 계수를 30/35/40/50/50%로 교체하며 자신 제외 AP +50을 한 번 준다. B2에서 전체 약화 해제로 바뀌어도 지속 회복은 지속성 한정이다. B3에서 공통 소생 1턴을 더한다. 원본 소생 행의 300‰와 공통 상태의 1 HP는 차이가 있으며 다른 소생 공급자와 공유하는 갱신·소모 정책까지 검증하지 않아 이번에 바꾸지 않는다.
- S3 대상 최대 HP 55/70/85/100/100% 회복, 대상 CT 1/1/1/1/2턴 감소, AG +50/50/50/50/100%p. 모든 약화를 해제하고 지속성 대상에게 무적·공격력 증가를 각 2턴 준다. 2025-10-23 공식 표는 선언 CT 5→4, GV 1.11.702 원본과 도감은 6→5다. 상충을 해소할 후속 근거가 없어 기존 5/5/5/4/4를 유지한다.

- 초월 4/6성 각각 아군 HP +5%, 6성 입장 AP +25. 공식 표 확인. assembled 제공자 자신에게 초월 HP를 중복 적용하지 않는 기존 ally_growth_max_hp 사용.
- 전용장비 S2 사용 시 아군 전체 AG +10%p, +10 강화 시 +20%p로 교체(공식 표와 현행 일치). 수속성 대상 받는 피해 감소는 미구현.
- 기본 스탯: 현행 Lv.120 6성 기아스 ON 표시값의 HP 10930에서 자기 초월 10%를 단순 역산한 근사치 9936을 수동 기본 HP로 사용한다. 실제 무장비 3성 스탯이 아니며 나머지 스탯은 표시값을 유지한다. Import 조립값은 별도 입력으로 우선한다. ID 2000023은 Outerpedia 초상화 IMG_2000023.webp로 추론한 값이며 실제 계정 매핑 검증 전이다.
- 미지원: 정량 피해, WG/CP/체인·협공 전용 효과, 전용장비의 속성별 피해 감소. 실제 게임 검증 없음.

회귀 시나리오: S3 Lv5 시전자 최대 HP 1000, 대상 HP 200/2000 → 2000, AG +100%p. 로컬에서 확인했으며 게임 직접 관측은 아니다.
