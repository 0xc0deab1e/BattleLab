# 델타 (2000099)

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/delta.battle)와 [등록 메타데이터](../registrations/delta.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

최대 HP 기반 피해, 조건부 관통, 약화 발생에 복수 및 아군 반격, 버스트 정화, 초월 아군 방어·AP

## 원본과 검증 범위

- https://kr.outerpedia.com/characters/delta
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

공개 원본을 대조한 합성 재현이다. 인게임과 계정 샘플을 검증한 것은 아니다. 편성 스탯 기본값은 최대 원본 기본값+진화 보상이며, 문서에 명시하지 않은 별·신뢰·장비 조립 스탯은 직접 가산하지 않았다.

| 슬롯 | 원본 스킬 ID | Lv1–5 계수(‰) | Lv1–5 CT |
|---|---|---|---|
| 1 | `9901` | 1560/1660/1760/1860/1860 | 0/0/0/0/0 |
| 2 | `9902` | 1900/2000/2000/2200/2200 | 4/4/4/4/3 |
| 3 | `9903` | 2530/2630/2630/2630/2830 | 5/5/4/4/4 |
| 19 | `9919` | 1560/1660/1760/1860/1860 | 0/0/0/0/0 |
| 20 | `9920` | 1560/1660/1760/1860/1860 | 0/0/0/0/0 |
| 21 | `9921` | 2106/2206/2306/2406/2406 | 0/0/0/0/0 |

## 적용과 경계

- S2는 적이 아군에게 약화 부여한 주 행동을 경계로 예약하며 쿨타임을 사용한다. 보스 조건은 S1 Lv5와 S3에 적용한다.
- 행동 단위 관통 상태는 공격 직전에만 부여하고 피해 직후 제거한다. 반격은 공격당 한 번이며 반격으로 반격하지 않는 엔진 기본 정책을 따른다.
- 4성 원본: +5% 아군 방어력 · +1 체인 패시브의 WG 감소량
- 5성 원본: 버스트 3단계 해금
- 6성 원본: 아군 방어력 +5% → +10% · +25 입장 시 AP

## 글레이프니르 +10

- [장비 효과 명세](https://outerpedia.com/equipment/gleipnir): +10의 반격 피해 +50%만 장비 효과로 연결한다. 원본 전용장비 정의 ID `2000099`는 기존 Import에서 `delta-ee`와 실제 강화 단계로 연결된다.
- 보정은 현재 행동이 반격일 때만 적용한다. 직접 S1, 협공 및 약화에 반응하는 자체 S2 복수에는 적용하지 않는다.
- 기본 효과 `BID_CEQUIP_2000099`의 반격 WG +50%는 별개다. 비율 보정 계약은 있으나 홀수 WG 정수화와 다른 보정과의 합성 순서를 확인하지 못해 적용하지 않는다.

같은 Seed(19)의 합성 대조: 반격 피해는 미장착·+0·+9에서 1,560, +10에서 2,340. 직접 S1과 협공은 각각 1,560, S2 복수는 1,900으로 유지된다.

## 제외

- **weakness-gauge-chain-backup**: WG·체인 공격/패시브와 전투 백업 계약은 엔진에서 실행하지 않는다.
