# 카렌 (2000089)

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/caren.battle)와 [등록 메타데이터](../registrations/caren.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

방어력 기반 3스킬, 아군 광역 이후 최고 최대 HP 대상 S2, 버스트 관통/치명 피해 감소/광역, 이레귤러 방어 무시, 초월 AP·아군 방어력 및 장비

## 원본과 검증 범위

- https://annoucements.outerplane.vagames.co.kr/2026/02/23/patch_note_en/
- https://kr.outerpedia.com/characters/caren
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

공개 원본을 대조한 합성 재현이다. 인게임과 계정 샘플을 검증한 것은 아니다. 편성 스탯 기본값은 최대 원본 기본값+진화 보상이며, 문서에 명시하지 않은 별·신뢰·장비 조립 스탯은 직접 가산하지 않았다.

| 슬롯 | 원본 스킬 ID | Lv1–5 계수(‰) | Lv1–5 CT |
|---|---|---|---|
| 1 | `8901` | 1040/1140/1240/1340/1540 | 0/0/0/0/0 |
| 2 | `8902` | 1650/1750/1750/1750/1950 | 4/4/3/3/3 |
| 3 | `8903` | 1270/1370/1370/1520/1720 | 5/5/4/4/4 |
| 19 | `8919` | 1040/1140/1240/1340/1540 | 0/0/0/0/0 |
| 20 | `8920` | 1040/1140/1240/1340/1540 | 0/0/0/0/0 |
| 21 | `8921` | 1040/1140/1240/1340/1540 | 0/0/0/0/0 |

## 적용과 경계

- 상시 방어력 기준 계수 1300‰ 적용. 두 적 선택에서 하나만 생존하면 단일 대상으로 축소한다. B2·B3 관통, B3 광역, S3 이레귤러 분기, S2 최고 최대 HP 적 자동 선택과 장비 관통 반영.
- 처치 후 회복 및 게이지는 행동당 1회, 광역 아군의 S2 예약은 행동 완료를 따른다. 반응 종료 순서는 인게임 미검증이다.
- 4성 원본: +5% 아군 방어력 · +1 체인 패시브의 WG 감소량
- 5성 원본: 버스트 3단계 해금
- 6성 원본: 아군 방어력 +5% → +10% · +25 입장 시 AP

## 제외

- **weakness-gauge-chain-backup**: WG·체인 공격/패시브와 전투 백업 계약은 엔진에서 실행하지 않는다.
- **S2 강화 강탈**: GV1.11.801 효과 `2000089_2_6` 기준 최고 최대 HP 적의 해제 가능한 강화를 타격 전에 이전한다. Lv1–3 최대 1개, Lv4–5 최대 2개이며 저항 검사를 하지 않는다. 선택 및 중복 ID 처리는 엔진 정책이고 실제 가중치는 미확인이다.
- **variant-action-response-policy**: B3에서만 정량 공격과 적 반응 차단을 함께 설정할 수 없어 정량 공격을 보존했다.

## 정량 타격의 반응 억제 후속

S1 B3에만 정량 광역 피해와 적 반응 세 종류 억제를 함께 적용한다. B2에서 누적되는 관통 30%p를 유지하며 B0–B2는 억제하지 않는다. [GV1.11.801 원본](https://github.com/Sevih/outerpedia/tree/44ddcafa295d97314524c1616aa380a490c68da6/data/generated), [BattleLab 피해 정책](../../../../docs/DSL_GUIDE.md). 합성 전투에서 검증했으며 인게임 정산 경계는 미확인이다.
