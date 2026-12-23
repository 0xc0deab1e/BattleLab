# 그노시스 달리아 (2000090)

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/gnosis-dahlia.battle)와 [등록 메타데이터](../registrations/gnosis-dahlia.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

강화 S1 클립·확률과 게이지, 피격 방패·게이지, 치명 반응 S2, 오만 영역, 버스트·초월·장비

## 원본과 검증 범위

- https://annoucements.outerplane.major7.kr/2026/11/02/1103pne/
- https://kr.outerpedia.com/characters/gnosis-dahlia
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

공개 원본을 대조한 합성 재현이다. 인게임과 계정 샘플을 검증한 것은 아니다. 편성 스탯 기본값은 최대 원본 기본값+진화 보상이며, 문서에 명시하지 않은 별·신뢰·장비 조립 스탯은 직접 가산하지 않았다.

| 슬롯 | 원본 스킬 ID | Lv1–5 계수(‰) | Lv1–5 CT |
|---|---|---|---|
| 1 | `9001` | 1650/1750/1750/1750/1850 | 0/0/0/0/0 |
| 2 | `9002` | 1650/1750/1750/1750/1850 | 2/2/2/2/2 |
| 3 | `9003` | 1000/1100/1200/1200/1300 | 5/5/4/4/4 |
| 19 | `9019` | 1650/1750/1750/1750/1850 | 0/0/0/0/0 |
| 20 | `9020` | 1650/1750/1750/1750/1850 | 0/0/0/0/0 |
| 21 | `9021` | 1650/1750/1750/1750/1850 | 0/0/0/0/0 |

## 적용과 경계

- S1 확률 분기와 피해를 동일 효과 안에서 정산한다. B2 피해 가산은 원본에만 기재한 단계로 한정했고 B3는 쿨타임 초기화 및 추가 턴이다. 공격 후 치명 반응은 액션 경계까지 예약한다.
- 동시에 여러 치명 반응이 후보인 경우 기존 엔진 쿨타임/예약 검사 순서를 따르며 인게임을 대조하지 않았다.
- 4성 원본: +8% 아군 치명 피해 · +1 체인 패시브의 WG 감소량 · 최후의 겨울로 적 처치 시 해당 스킬 쿨타임 -2턴
- 5성 원본: +50 입장 시 AP · 버스트 3단계 해금 · 냉혹한 고문 사용 시 자신 체력 10% 회복(버스트 포함)
- 6성 원본: +50% 보스 대상 피해 증가 · 오만의 영역 상시 보유

## 제외

- **weakness-gauge-chain-backup**: WG·체인 공격/패시브와 전투 백업 계약은 엔진에서 실행하지 않는다.
- **action-aggregate-damage-cap**: 오만의 영역 중 95%→70% 최대 HP 피해 상한은 협공·추가타를 포함해 묶고 DoT를 제외해야 한다.
- **ranked-target-tie-policy**: 동일 최대 HP가 여럿이면 엔진 최고 최대 HP 결정적 순서를 사용한다. 동률 우선순위는 원본 실전 자료가 없다.

## 최후의 겨울 Lv.5 방어 무시

최대 HP가 가장 높은 적 한 명의 방어를 본타에서 무시한다. 광역 피해 요청을 계산하기 직전에 기존 대상 순서로 동률을 해소한다. Seed 17 합성 회귀에서 해당 적의 방어력 +50%는 달리아 본타를 바꾸지 않으며, 뒤따르는 만다라 참회의 본타는 방어력에 따라 달라진다. 실제 게임의 최고 HP 동률 선택은 미확인이다. [채택 명세](https://github.com/0xc0deab1e/BattleLab/issues/543)
