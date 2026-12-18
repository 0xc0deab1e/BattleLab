# 그노시스 넬라 (2000091)

최대 체력 기반 강격, 강화 불가와 쿨타임 증가, 해제/기절, 입장·부활 표식, 버스트·초월·전용 장비

## 원본과 검증 범위

- https://annoucements.outerplane.major7.kr/2026/11/02/1103pne/
- https://annoucements.outerplane.vagames.co.kr/2026/05/04/260506_update_kr/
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
- **action-timed-death-passive**: 원본 PreDIE와 광역 피해·반응이 만나는 정확한 정산 순서 및 기존 사망 반응 방식 소생의 생사 경계는 미확인이다.
- **growth-assembly**: 4·5성 효과 적중 비례 피해 증가의 계수 및 두 성장 단계의 합산 여부와 6성 조립 스탯 중복 취급이 불명확하여 성장 피해·HP 가산은 생략한다.
- **effect-immunity-granularity**: B2/B3 강화 지속시간 단축은 원본의 단축 전용 판정 경계 대신 기존 강화 해제 판정을 공유한다.

- GV 1.11.801 관통 보완: 한 광역 안에서 보스와 비보스를 분리 재시전하지 않습니다. 보스에게 +30%p을 가산하고 다른 대상은 기존 관통률을 유지합니다.

- 전용장비 조립 경계: 이미 계정 스탯에 들어간 장비 효과는 수동 스탯 시나리오에만 가산합니다. 상태·타격·반응·AP 같은 전투 효과는 기존 장비 조건을 유지합니다. [GV 1.11.801 조립 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/solver/ee-passives.json).

## 최후의 낙인 생사 경계

공식 2026년 5월 6일 패치 노트는 입장과 부활 때 낙인을 부여하고, 사망 시 적 전체의 강화 효과를 해제하고 침묵과 속도 감소를 2턴 부여하며, 소생 때는 발동하지 않는다고 명시한다. 모델은 [#514](https://github.com/0xc0deab1e/BattleLab/pull/514)의 확정 사망·대체 소생 경계를 사용한다. `Died`에서 인스턴스가 반응을 예약하고 사망으로 소모되며, 실제 `Revived`에서 새 인스턴스를 받는다. 효과 판정은 공통 해제·약화 판정을 사용한다. [공식 패치 노트](https://annoucements.outerplane.vagames.co.kr/2026/05/04/260506_update_kr/) · [낙인 정의](../statuses/gnosis-nella-last-brand.battle)

데미우르고스 델타 S3의 `2000100_3_2` 부여만 피해 사망 대체에 연결한다. 공식 캐릭터 소개는 코드 리버스의 아군 전체 1턴 소생을, 효과 가이드는 해당 스킬의 HP 0 소생을, GV 1.11.801의 `BT_REVIVAL` 행은 복귀 HP 300‰를 뒷받침한다. [공식 캐릭터 소개](https://newsroom.smilegate.com/bbs/board.php?bo_table=news&wr_id=1908) · [HP 0 소생 가이드](https://games.mtlv.tech/outerplane/) · [GV 1.11.801](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json)

일반 세이란 S2 B3(`2000023_u_3`)와 모나드 에바 S1 B3(`2000084_u_3_2`)의 원본은 타입과 회복률을 확인해 주지만, 각 소생 경로의 사망·낙인 사건과 직접 처치 또는 혼합 갱신의 선후를 보여주지 않는다. 해당 경로에는 기존 사망 반응을 사용한다. 미확인 소생이 가능한 동안은 낙인 발동을 보류한다. 부활 금지 확정 사망은 낙인이 발동한다. 후속 전환에는 스킬별 HP 0, 사망·처치 반응 발생 여부, 소생 및 낙인 관측과 혼합 갱신 사례가 필요하다. [공통 소생 정의](../statuses/outerplane-revival.battle)

합성 전투에서 실제 넬라·델타·세이란 정의를 사용해 확정 사망 1회, 대체 소생 0회, 부활 뒤 새 낙인의 재사망 1회와 동일 광역의 혼합 생사 결과를 비교한다. 실제 게임의 PreDIE 반응 순서와 광역 효과 순서는 검증 범위 밖이다. [콘텐츠 회귀](../../../../tests/BattleLab.Dsl.Tests/GnosisNellaTests.fs) · [#387](https://github.com/0xc0deab1e/BattleLab/issues/387)
