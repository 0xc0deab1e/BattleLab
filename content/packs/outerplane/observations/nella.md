# 넬라 (일반)

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/nella.battle)와 [등록 메타데이터](../registrations/nella.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

암속성 회복형 릴리버, 태생 3성, 2024-09-24 출시. 그노시스 넬라와 별도 정의.
근거: [한국어 Outerpedia](https://kr.outerpedia.com/characters/nella), [영어 Outerpedia](https://outerpedia.com/characters/nella), [Gacha.gg](https://www.gacha.gg/outerplane/characters/nella) (2026-12-07 조회).

원본 대조: [스킬 8301–8321](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/characters.json), [단계별 효과](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/buffs.json), [한국어 단계별 툴팁](https://github.com/Sevih/outerpediaV2/blob/b9e5e8b44a219d4742fd46d4a9518319f42c5cab/data/character/2000083.json).

- S1은 공격 전 자기 HP 비율 85% 이하일 때 자신, 초과하면 최저 HP 비율 아군을 회복한다. 회복 5/5/10/10/15%, 넬라 최대 HP 기준. B1은 같은 계수로 전체 회복, B2/B3는 별도 원본 행의 20/20/25/25/30%로 교체하고 자신 제외 AP +50을 적용한다. B3는 강화 공격과 전체 면역 2턴을 추가한다. 80/120/160 AP. 기존 공통 태생 3성 B2/5성 B3 정책을 적용한다. 접촉 순서는 유지하고 면역은 공통 상태에 지속시간을 직접 지정한다.
- S2 피격 신속 대응: 자기 AG 50/60/60/70/70%p, 전체 회복 10/10/10/10/20%, CT 4/4/3/3/3, 자신 제외 AP +25. 프리미네와 같은 contact 기반 반응을 적용한다. 원본 `CASTER_DAMAGED`와 접촉 간 실드·무적·피해 0 경계 및 다중 피격 시점을 관측하지 못해 이번에는 발동 계약을 바꾸지 않는다.
- S3 생존 아군 AG 10/20/20/20/20%p → 사망 아군 강화 부활 → 전체 회복 10/10/20/20/20% → 면역 1/1/1/1/2턴, 선언 CT 5/5/5/4/4. 부활 HP 1과 성공 대상의 CT 초기화는 잠정 모델. 고유 자원 초기화와 실제 부활 직후 HP는 미확인이다.
- 초월 공개 합계 HP +10%, 입장 AP +25. 4/6성 HP +5%씩 및 6성 AP +25는 단계 가설로 둔다. assembled 자기 HP 중복 적용은 기존 ally_growth_max_hp 계약으로 방지. 수동 기본 HP 9936은 공개 6성 HP 10930에서 10%를 역산한 근사값이며 다른 스탯은 공개 Lv120 6성 기아스 ON 표시값. 3성 실스탯은 아니다.
- 전용장비 로열 로드 입장 AP +60. 기본/+10은 동일 Trigger ID로 중복 방지. +10은 현재 잃은 HP 비율에 따라 속도가 바뀐다. 명속 상대 피해 감소는 미지원.
- Import ID 후보 2000083은 [초상화 리소스](https://img.outerpedia.com/images/characters/full/IMG_2000083.webp)에서 추론. 실제 계정 검증 전.
- WG/CP/체인·협공 별도 회복, 고유 자원 초기화 미지원.

회귀: S2 Lv5 피격 시 시전자 최대 HP 1000, 아군 HP 400→600, 자기 AG +70%p·CT 3, 다른 아군 AP +25를 로컬에서 확인했다. 실제 게임 대조는 미실시.

## 공격계수 보완

[GV 1.11.702 추출 데이터](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/characters.json) 스킬 8301의 공격계수는 레벨 1–5 순서로 1400/1500/1500/1600/1600‰다. 원본 타격 클립의 계수×회수 200×1, 50×5, 550×1를 그대로 적용한다. 각 레벨을 동속성·방어 0·치명타 0% 합성 테스트로 검증한다. 기존 기타 공격 효과와 별도 WG/체인 제한은 건드리지 않는다.

강화 B3 (8321)는 별도 계수 1890/1990/1990/2090/2090‰ 및 클립 [(100, 7), (300, 1)]를 사용한다. 기존 강화 공격 표식을 유지한다.

## 로열 로드 +10 속도

원본 `BID_CEQUIP_2000083_ADD`의 `BT_STAT_OWNER_LOST_HP_RATE / ST_SPEED / OAT_RATE`는 500‰다. [D19 원본 대조](../../../../docs/OUTERPLANE_D19_CONTENT_CONTRACT_HANDOFF.md)

채택한 산식은 캐릭터 기본 속도 × 현재 잃은 HP 비율 × 500‰를 기존 유효 속도에 더한다. 수동 입력은 기본 속도 지정값을, 조립 입력은 유닛 정의의 기본 속도를 사용한다. 엔진은 유리수로 계산하고 여기서 절삭하지 않는다. 기존 게이지를 그대로 두고 다음 턴 스케줄 계산에서 현재 HP를 읽는다. 실제 게임의 정수화 및 갱신 시점은 미확인이다.
