# 그노시스 넬라 (2000091)

최대 체력 기반 강격, 강화 불가와 쿨타임 증가, 해제/기절, 입장·부활 표식, 버스트·초월·전용 장비

## 원본과 검증 범위

- https://annoucements.outerplane.major7.kr/2026/11/02/1103pne/
- https://kr.outerpedia.com/characters/gnosis-nella
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

공개 원본을 대조한 합성 재현이다. 인게임과 계정 샘플을 검증한 것은 아니다. 편성 스탯 기본값은 최대 원본 기본값+진화 보상이며, 문서에 명시하지 않은 별·신뢰·장비 조립 스탯은 직접 가산하지 않았다.

| 슬롯 | 원본 스킬 ID | Lv1–5 계수(‰) | Lv1–5 CT |
|---|---|---|---|
| 1 | `9101` | 1250/1350/1350/1450/1450 | 0/0/0/0/0 |
| 2 | `9102` | 900/1000/1000/1000/1000 | 4/4/4/4/4 |
| 3 | `9103` | 1180/1280/1280/1280/1480 | 5/5/5/4/4 |
| 19 | `9119` | 900/1000/1000/1000/1000 | 4/4/4/4/4 |
| 20 | `9120` | 900/1000/1000/1000/1000 | 4/4/4/4/4 |
| 21 | `9121` | 1215/1315/1315/1315/1315 | 4/4/4/4/4 |

## 적용과 경계

- 강격 원본의 치명률 −100%와 별도 피해 +100%를 반영했다. 보스 상대 장비 피해율은 공격 대상별로 적용한다.
- B2~B3 지속시간 단축은 엔진의 buff_dispel 접점을 사용한다. 그 접점에서는 면역 및 저항을 별도로 설정할 수 있으나 게임의 단축 전용 면역 분류와 동일하지 않다.
- 4성 원본: +6% 아군 효과 적중 · +1 체인 패시브의 WG 감소량 · 효과 적중 비례 피해 증가 (최대 100%)
- 5성 원본: +20 입장 시 AP +50 , CP · 버스트 3단계 해금 · 효과 적중 비례 피해 증가 (최대 +100%)
- 6성 원본: +35% 자신 체력 증가 · 전체 공격 피격 시 자신 행동 게이지 +40% (1턴에 1회)

## 제외

- **weakness-gauge-chain-backup**: WG·체인 공격/패시브와 전투 백업 계약은 엔진에서 실행하지 않는다.
- **action-timed-death-passive**: 최후의 낙인은 입장·부활 시 기록한다. PreDIE 원본의 적 전체 해제·침묵·속도 감소 연결과 광역 효과 및 다른 반응의 정산 순서는 후속 작업이다.
- **growth-assembly**: 4·5성 효과 적중 비례 피해 증가의 계수 및 두 성장 단계의 합산 여부와 6성 조립 스탯 중복 취급이 불명확하여 성장 피해·HP 가산은 생략한다.
- **effect-immunity-granularity**: B2/B3 강화 지속시간 단축은 원본의 단축 전용 판정 경계 대신 기존 강화 해제 판정을 공유한다.

- GV 1.11.801 관통 보완: 한 광역 안에서 보스와 비보스를 분리 재시전하지 않습니다. 보스에게 +30%p을 가산하고 다른 대상은 기존 관통률을 유지합니다.

- 전용장비 조립 경계: 이미 계정 스탯에 들어간 장비 효과는 수동 스탯 시나리오에만 가산합니다. 상태·타격·반응·AP 같은 전투 효과는 기존 장비 조건을 유지합니다. [GV 1.11.801 조립 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/solver/ee-passives.json).

## 최후의 낙인 생사 경계

GV 1.11.801 상태 수명과 [#387](https://github.com/0xc0deab1e/BattleLab/issues/387)의 HP 0·확정 사망 구분을 합성 DSL 회귀 `deathMarkFollowsConfirmedDeathAcrossLethalRecoveryAndRevival`로 검증한다. 낙인이 있는 확정 사망은 1회, 사망을 대체하는 소생은 0회, 확정 사망에서 부활해 새 낙인을 얻은 뒤 다시 확정 사망하면 추가 1회가 기대값이다. [재현 테스트](../../../../tests/BattleLab.Dsl.Tests/Tests.fs)

후속 연결에서는 `gnosis-nella-last-brand`에 `death any unlimited`와 `(target owner)`를 선언한다. 사망 사건에서 해당 인스턴스를 관측한 뒤 `(ends_on_holder_death true)`가 상태를 종료한다. 예약된 효과가 상태 종료 뒤에도 실행되도록 `(requires_status false)`를, 보유자가 사망 중이거나 실행 전에 부활했어도 실행할 수 있도록 `(owner_life any)`와 `(eligibility any false false)`를 지정한다. 기존 `revival` 패시브가 실제 `Revived`에서 새 낙인을 부여한다. [상태 정의](../statuses/gnosis-nella-last-brand.battle) · [넬라 정의](../units/gnosis-nella.battle)

사망을 대체하는 것으로 확인된 소생 콘텐츠는 `(lethal_recovery 비율)`을 사용해야 이 경계를 공유한다. 현재 공통 `outerplane-revival`은 `Died`를 받은 뒤 `revive`를 실행하므로 해당 경로의 전환은 근거 확인과 함께 후속 작업에 포함한다. 합성 재현은 인게임의 PreDIE 반응 순서나 광역 효과의 순서를 확정하지 않는다. [공통 소생 정의](../statuses/outerplane-revival.battle)
