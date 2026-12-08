# 카렌 (2000089)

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
- **arbitrary-buff-theft**: S2 강탈 대상은 특정 상태 ID가 아닌 적의 임의 강화 1/2개여야 한다. 해제로 바꾸지 않았다.
- **variant-action-response-policy**: B3에서만 정량 공격과 적 반응 차단을 함께 설정할 수 없어 정량 공격을 보존했다.
