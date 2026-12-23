# 엠버 (2000094)

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/ember.battle)와 [등록 메타데이터](../registrations/ember.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

찬란한 의지 분기·도발, 피격 대응 화상, 광역 반응 차단·화상, 버스트 실드/연장 및 아군 초월·장비

## 원본과 검증 범위

- https://kr.outerpedia.com/characters/ember
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

공개 원본을 대조한 합성 재현이다. 인게임과 계정 샘플을 검증한 것은 아니다. 편성 스탯 기본값은 최대 원본 기본값+진화 보상이며, 문서에 명시하지 않은 별·신뢰·장비 조립 스탯은 직접 가산하지 않았다.

| 슬롯 | 원본 스킬 ID | Lv1–5 계수(‰) | Lv1–5 CT |
|---|---|---|---|
| 1 | `9401` | 1000/1100/1200/1300/1400 | 0/0/0/0/0 |
| 2 | `9402` | 0/0/0/0/0 | 0/0/0/0/0 |
| 3 | `9403` | 1180/1280/1280/1480/1580 | 5/5/4/4/4 |
| 19 | `9419` | 1000/1100/1200/1300/1400 | 0/0/0/0/0 |
| 20 | `9420` | 1000/1100/1200/1300/1400 | 0/0/0/0/0 |
| 21 | `9421` | 1000/1100/1200/1300/1400 | 0/0/0/0/0 |

## 적용과 경계

- 표식은 자발적 대상 우선순위에 쓰지 않는 표식 상태로 남겼다. S3는 공격 전 의지를 부여하고, 적의 반응을 차단한다. B2/B3 실드는 자기 공격력의 200%다.
- 4성 원본: +2.4% 아군 받는 피해 감소 · +1 체인 패시브의 WG 감소량
- 5성 원본: 버스트 3단계 해금
- 6성 원본: 아군 받는 피해 감소 +2.4% → +4.8% · +25 입장 시 AP

## 제외

- **weakness-gauge-chain-backup**: WG·체인 공격/패시브와 전투 백업 계약은 엔진에서 실행하지 않는다.
- 원본 `2000094_3_2`에 따라 찬란한 의지 보유 중 아군이 적에게 주는 화상 피해만 +50%. 틱과 폭발은 엔진의 계열 피해 정산에 따르며 실전 중첩 순서는 미확인이다.
- **conditional-team-damage-aura**: 약화 개수당 피해 증가 +5%는 엠버의 행동에만 적용한다. 아군 전체가 주는 피해에 이 조건을 가산할 방법이 없다.
- **target-priority-mark**: 자기 표식은 상태로 기록하지만 표식 대상에 대한 자동 우선 조준은 미지원이다.

- 전용장비 조립 경계: 이미 계정 스탯에 들어간 장비 효과는 수동 스탯 시나리오에만 가산합니다. 상태·타격·반응·AP 같은 전투 효과는 기존 장비 조건을 유지합니다. [GV 1.11.801 조립 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/solver/ee-passives.json).
