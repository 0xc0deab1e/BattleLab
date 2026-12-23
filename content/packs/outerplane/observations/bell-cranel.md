# 벨 크라넬 (2000095)

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/bell-cranel.battle)와 [등록 메타데이터](../registrations/bell-cranel.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

단일·광역 화상 및 저항 무시 EE, 헤스티아 패시브 반응과 자기 임의 효과, 강화별 공격력, 버스트 클립·장비·초월 AP

## 원본과 검증 범위

- https://kr.outerpedia.com/characters/bell-cranel
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

공개 원본을 대조한 합성 재현이다. 인게임과 계정 샘플을 검증한 것은 아니다. 편성 스탯 기본값은 최대 원본 기본값+진화 보상이며, 문서에 명시하지 않은 별·신뢰·장비 조립 스탯은 직접 가산하지 않았다.

| 슬롯 | 원본 스킬 ID | Lv1–5 계수(‰) | Lv1–5 CT |
|---|---|---|---|
| 1 | `9501` | 1300/1400/1500/1600/1800 | 0/0/0/0/0 |
| 2 | `9502` | 0/0/0/0/0 | 4/3/3/2/2 |
| 3 | `9503` | 1790/1890/1890/2090/2090 | 5/5/4/4/4 |
| 19 | `9519` | 1300/1400/1500/1600/1800 | 0/0/0/0/0 |
| 20 | `9520` | 1300/1400/1500/1600/1800 | 0/0/0/0/0 |
| 21 | `9521` | 1755/1855/1955/2055/2255 | 0/0/0/0/0 |

## 적용과 경계

- S2는 자신이 S1/S3를 사용한 뒤 준비되었을 때 발동하고, 게이지 100%p·S3 초기화·자기 최대 HP 100% 회복 중 한 가지를 고른다.
- [#344](https://github.com/0xc0deab1e/BattleLab/issues/344)의 채택 규칙에 따라 S2 Lv.5 자체가 일으킨 사건에서 적의 반격·복수·신속 대응만 억제한다. 선행 S1/S3의 반응과 S2 Lv.1–4의 반응은 각 사건의 원래 규칙에 따른다. 합성 전투에서 부모 공격과 S2의 반응을 비교하며, 실게임에서 어떤 비공격 사건이 각 반응을 일으키는지는 관측이 필요하다.
- S3와 B3 화상은 별도의 해제 불가 상태. 기본/각 버스트의 화상 수·기간은 추출 행에서 조정한다. B1/B2 기본 추가량이 필요하다는 인게임 관측은 없다.
- 4성 원본: +50% 아군 전체가 화상 보유 대상에게 입히는 피해 · +1 체인 패시브의 WG 감소량
- 5성 원본: +25 입장 시 AP · 버스트 3단계 해금
- 6성 원본: +5% 피해 증가 · 해제 불가 강화 촉진(능력치 강화 효과 효율 +100%) 상시 적용

## 제외

- **weakness-gauge-chain-backup**: WG·체인 공격/패시브와 전투 백업 계약은 엔진에서 실행하지 않는다.
- **conditional-team-damage-aura**: 4성은 화상 보유 대상을 아군이 공격할 때만 주는 피해를 늘린다. 진영의 대상별 피해 조건 지원이 없다.
- **status-stat-buff-amplification**: 6성 강화 촉진은 기존 능력치 Buff 효율을 2배로 만들고 새 Buff에도 적용해야 한다. 단순 자가 능력치 상승으로 대체하지 않았다.
- **source-conflict**: S3 한국어 공개 툴팁은 화상 확률도 70%→100%라 기재하나 원본 화상 행은 100%로 일정하다. 공개 표기의 단계에 맞췄다.
- **game-rng-weights**: 처녀신의 은총 3가지 결과의 공식 분포는 공개되지 않아 균등 난수 가설을 사용했다.
