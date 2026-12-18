# 그노시스 넬라 (2000091)

최대 체력 기반 강격, 강화 불가와 쿨타임 증가, 해제/기절, 입장·부활 표식, 버스트·초월·전용 장비

## 원본과 검증 범위

- https://annoucements.outerplane.vagames.co.kr/2026/05/04/260506_update_kr/ (최후의 낙인)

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

## 체인 Starter

GV 1.11.801의 일반 체인 타격·WG (9105/9106)와 4성 WG +1 (2000091_chain_1_1)을 기존 정의에서 실행한다. Lv1 WG는 대상별 3, 4성 조건에서는 4다. 첫 순번에서만 적 최대 체력의 8% 추가 피해를 계산한다. 일반 7타 자체의 피해와 보스 전용장비 보정은 별도다. [고정 원본 대조](chain-audit-gv1-11-801.md) · [합성 실행 회귀](../../../../tests/BattleLab.Dsl.Tests/OuterplaneChainTests.fs)

## 제외

- **weakness-gauge-chain-backup**: 실게임 모드별 체인 개시 자격과 공중·지상 분기, 전투 백업 규칙은 검증 범위 밖이다. 기존 공통 오프너로 실행하는 체인 효과와 별개다.
- **action-timed-death-passive**: 최후의 낙인은 확정 사망으로 실행한다. 원본 PreDIE와 광역 효과 및 다른 반응 사이의 순서는 미확인이다.
- **growth-assembly**: 4·5성 효과 적중 비례 피해 증가의 계수 및 두 성장 단계의 합산 여부와 6성 조립 스탯 중복 취급이 불명확하여 성장 피해·HP 가산은 생략한다.
- **effect-immunity-granularity**: B2/B3 강화 지속시간 단축은 원본의 단축 전용 판정 경계 대신 기존 강화 해제 판정을 공유한다.

- GV 1.11.801 관통 보완: 한 광역 안에서 보스와 비보스를 분리 재시전하지 않습니다. 보스에게 +30%p을 가산하고 다른 대상은 기존 관통률을 유지합니다.

- 전용장비 조립 경계: 이미 계정 스탯에 들어간 장비 효과는 수동 스탯 시나리오에만 가산합니다. 상태·타격·반응·AP 같은 전투 효과는 기존 장비 조건을 유지합니다. [GV 1.11.801 조립 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/solver/ee-passives.json).

## 최후의 낙인 생사 경계

GV 1.11.801 상태 수명과 [#387](https://github.com/0xc0deab1e/BattleLab/issues/387)의 HP 0·확정 사망 구분을 합성 DSL 회귀 `deathMarkFollowsConfirmedDeathAcrossLethalRecoveryAndRevival`로 검증한다. 낙인이 있는 확정 사망은 1회, 사망을 대체하는 소생은 0회, 확정 사망에서 부활해 새 낙인을 얻은 뒤 다시 확정 사망하면 추가 1회가 기대값이다. [재현 테스트](../../../../tests/BattleLab.Dsl.Tests/Tests.fs)

최후의 낙인은 보유자에 대한 `Died`에서 한 번 예약하고, 같은 사건에서 낙인 인스턴스는 종료한다. 예약된 독립 효과는 `requires_status false`와 `owner_life any`로 상태 종료나 이후 부활에 의해 사라지지 않는다. 적 전체에 버프 해제, 침묵과 속도 감소 2턴을 적용한다. 면역·저항과 해제 가능 여부에는 기존 콘텐츠 판정을 재사용한다. 게임이 면역·효과 저항을 무시하는지, PreDIE의 세부 순서는 공개 명세만으로 확정하지 않는다. 기존 `Revived` 패시브는 실제 부활에서 새 낙인을 부여한다.

[고정 GV1.11.801 데이터](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json)의 세이란 B3(`2000023_u_3`), 모나드 에바 B3(`2000084_u_3_2`), 데미우르고스 델타 S3(`2000100_3_2`)는 동일한 `BT_REVIVAL` 300‰(툴팁 31)이다. [공식 넬라 설명](https://annoucements.outerplane.vagames.co.kr/2026/05/04/260506_update_kr/)은 소생과 부활을 구분하고, [공식 세이란 설명](https://annoucements.outerplane.vagames.co.kr/2025/10/22/10-23%EB%AA%A9-%EC%97%85%EB%8D%B0%EC%9D%B4%ED%8A%B8-%EC%95%88%EB%82%B4-10-30-%EC%88%98%EC%A0%95/)도 해당 버스트를 소생으로 명시한다. [델타 공식 소개](https://newsroom.smilegate.com/bbs/board.php?bo_table=news&wr_id=1908)는 1턴 소생, [에바 스킬 자료](https://kr.outerpedia.com/characters/monad-eva)는 2턴 소생으로 표기한다. 부여자에 따라 정산을 달리한다는 근거가 없어 이 세 경로의 기존 공통 상태만 대체 소생으로 전환했다. 회복 비율과 기존 지속시간 모델·갱신 규칙은 바꾸지 않았다. 이 옵션은 피해 정산에만 적용된다. 직접 `defeat`는 이 옵션을 거치지 않고 사망을 확정하므로, 이전 공통 상태의 사망 후 소생이 직접 처치에도 적용되던 시뮬레이션 결과는 달라질 수 있다. 직접 처치와 공통 소생의 실게임 관계는 미검증이다. 다른 개별 부활·장비 정의는 건드리지 않았다.

[콘텐츠 회귀](../../../../tests/BattleLab.Dsl.Tests/OuterplaneSourceAuditTests.fs)는 실제 등록 상태와 넬라 정의를 이용해 사망·대체 소생·실제 부활 후 다시 사망, 그리고 같은 광역 타격 내 소생/확정 사망을 구분한다. 세 스킬의 실제 정의를 각각 실행하여 30% 복귀와 낙인 유지를 검증한다. 델타·세이란은 두 부여 순서 모두에서 기존 인스턴스 갱신으로 처리되며 소생 동작은 바뀌지 않는다는 모델 회귀도 포함한다. 실제 게임에서 관측한 순서는 아니다.

공통 소생으로 치명 피해를 넘긴 경우 사망 사건이 없으므로 아스테의 사망 후 고유 부활도 이 모델에서는 그 타격에 발동하지 않는다. [아스테 공식 설명](https://annoucements.outerplane.vagames.co.kr/2026/01/26/260127_update_kr/)의 발동 조건을 적용한 모델 결과이며, 두 효과가 겹쳤을 때의 실게임 처리 순서는 추가 관측 대상이다.
