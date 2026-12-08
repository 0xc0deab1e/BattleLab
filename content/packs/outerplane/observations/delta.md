# 델타 (2000099)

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

## 제외

- **weakness-gauge-chain-backup**: WG·체인 공격/패시브와 전투 백업 계약은 엔진에서 실행하지 않는다.
- **action-kind-conditional-damage**: 장비 +10의 반격 피해 +50%는 같은 기본기의 직접/반격/협공 피해를 분리하는 현재 행동 종류 기반 피해 조건이 없어 생략했다. 기본 장비 WG 피해도 미지원이다.
