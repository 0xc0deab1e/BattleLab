# 메네

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/mene.battle)와 [등록 메타데이터](../registrations/mene.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

수속성 회복형 세이지, 태생 3성. 2023-07-18 출시.
출처: [한국어 Outerpedia](https://kr.outerpedia.com/characters/mene), [영어 Outerpedia](https://outerpedia.com/characters/mene) (GV 1.11.702, 2026-12-07 조회), [초월 단계](https://outerplane.fandom.com/wiki/Mene), [GameWith 초월표](https://gamewith.jp/outerplane-jp/528298), [강화 부활 정의](https://games.mtlv.tech/outerplane/). Outerpedia 초상화 IMG_2000054.webp를 근거로 Import ID 2000054를 추론했으며 실제 계정 파일은 미검증이다.

## 명세 및 표현

원본 대조: [스킬 행 5401–5421](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/characters.json), [회복 및 버스트 효과 행](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/buffs.json), [한국어 단계별 툴팁](https://github.com/Sevih/outerpediaV2/blob/b9e5e8b44a219d4742fd46d4a9518319f42c5cab/data/character/2000054.json).

- S1 Lv1~5 회복률 7/7/10/10/13%, 최저 HP 비율 아군. B1/2/3 비용 80/120/160, 태생 3성 B2, 5성 B3. B1 전체 회복, B2 해당 대상 AP +70, B3 전체 회복을 32/32/35/35/38%로 교체하고 약화 지속 -2턴. B2/B3 AP는 원본 MY_TEAM으로 자기 포함이다. B3 약화 감소의 원본 조건 ID 9997은 의미 미확인으로, 현재 적용 정책을 유지한다.
- S2 회복률 15/15/25/35/35%, CT 5/4/4/4/3, 약화 지속시간 -2턴. GameWith의 -1턴 설명과 상충하여 현재 한국어/영어 Outerpedia를 우선한다.
- S3 생존 아군 공격력 증가 2턴 → 사망 아군 강화 부활 → 전체 회복 15/15/25/25/35%, CT 7/6/6/5/4. 기존 1턴 공격력 증가 상태를 부여 후 연장한다. revive 1로 먼저 소생시키고 성공한 대상의 모든 CT 초기화 후 전체 회복을 수행한다. 소생 직후 HP는 확인되지 않았으므로 1 HP는 실행 가능한 최소값을 사용하는 명시적 가설이다. 강화 부활의 별도 고유 스택 초기화는 미지원이다. 부활 금지 사망자는 엔진의 revive 거부 정책을 따른다.
- 원본 `BT_HEAL_BASED_TARGET`/`ST_HP`를 대상별 최대 HP 기준으로 적용한다. 스킬 CT는 선언값이고 엔진의 소유자 턴 종료 차감 뒤 표시는 1 낮다. 실전 회복량 직접 관측은 아직 없다.
- 4성/6성 각각 아군 속도 +5, 6성 입장 AP +25. Fandom과 GameWith 단계표가 일치한다. 표시 속도 122에서 자기 초월 10을 뺀 112를 수동 기본값으로 사용한다. 다른 수동 스탯은 공개 Lv.120 6성 기아스 ON 표시값이며 무장비 3성 값이 아니다. assembled 제공자는 자기 속도 보정 생략.
- 미지원: 전용장비 HP 비례 속도 산식 및 화속 피해 감소, +10 WG, 체인과 별도 협공 회복, 강화 부활 시 고유 스택 초기화. 수치는 임의로 확정하지 않는다.

회귀: seed 17 S2 Lv5에서 시전자 최대 HP 1000, 아군 최대 HP 2000 및 현재 HP 200에서 35%인 700을 회복해 900. 로컬 고정 시드 및 강화/버스트 회귀를 확인했다.

## 공격계수 보완

[GV 1.11.702 추출 데이터](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/characters.json) 스킬 5401의 공격계수는 레벨 1–5 순서로 1400/1500/1500/1600/1700‰다. 원본 타격 클립의 계수×회수 1000×1를 그대로 적용한다. 각 레벨을 동속성·방어 0·치명타 0% 합성 테스트로 검증한다. 기존 기타 공격 효과와 별도 WG/체인 제한은 건드리지 않는다.

B1–B3 (5419–5421) 원본의 공격계수와 타격 클립도 기본과 같습니다.
