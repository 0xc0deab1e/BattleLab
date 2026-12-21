# OUTERPLANE D19: 남은 콘텐츠 계약과 재현 입력

기준 `e0dfefc6eacff2def4f0ec6ab0a26764dd3d92f3`, D13–D17 병합 확인 (#169–#172). 아래는 여섯 후보의 범위 검토다. [D7 후속 실험](OUTERPLANE_D7_FOLLOWUP.md), [D8 인계](OUTERPLANE_D8_ENGINE_HANDOFF.md), [D9 상성](OUTERPLANE_D9_C7_CONTENT.md), [D11 표식](OUTERPLANE_D111_MARKED.md), [D11 피해율](OUTERPLANE_D114_DAMAGE_RATE_GEAR.md), [D15 장비](OUTERPLANE_D15_RESIDUAL_EFFECTS.md), [D17 분석](OUTERPLANE_D17_ANALYSIS_VALIDATION.md)을 재사용했다. 계수와 효과 코드는 [GV 1.11.801 고정 효과 추출](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json) 기준이다. 새 실게임 관측, 범용 엔진/Runtime 변경, 추정 규칙 구현은 없다.

## 1. 비엘라: 기본 최대 HP와 +10 중독 판정은 별도 계약

- **원본.** `BID_CEQUIP_2000108_1`은 비엘라 자신(`ME`), `_2`는 자신을 제외한 지속성 아군(`MY_TEAM_WITHOUT_ME`/속성 조건)에 각각 `ST_HP` +300‰. [D15](OUTERPLANE_D15_RESIDUAL_EFFECTS.md)의 누락을 유지한다. `…_ADD`는 팀의 일반 중독 표적 피해율 +300‰ (`TARGET_HAS_BUFF=4`), 기본 HP와 독립이다.
- **현재.** C8.5 착용자 장비 계열 보정은 외부 착용자를 참조하는 수신자별 초기 HP 구성과 다르다. HP 회복/게이지로 대체하면 전투 첫 프레임과 최대 HP 비례 효과가 달라진다. +10에는 아군에게 공급할 팀 상태가 있지만, 그 [상태 조건](../content/packs/outerplane/statuses/viella-ee-team-poison-damage.battle)은 `laine-poison` ID뿐이다. 코어 융합 노티아의 원본 `2700056_1_2`도 `BT_DOT_POISON`인데 같은 계열 보정을 받지 않는다. 산성독까지 동일 DSL `periodic_damage poison` 계열이어서 `dot_count … poison`만 써도 원본의 일반 중독 범위를 넓히는 문제가 생긴다.
- **최소 계약.** 수동/조립을 구분하는 초기 팀 수신자 스탯 합성(자기와 다른 지속성 아군을 각각 평가, 명시 강화 및 구 별칭 중복 방지), 별개로 원본 표적 그룹을 DoT 계산 계열과 구분하는 상태 분류/조회. 캐릭터 ID 나열로 그룹을 근사하지 않는다.
- **재현.** 기존 [비엘라 입력](../content/packs/outerplane/scenarios/viella-truth.battle)을 복사해 `v`의 장비를 미장착→`(equipment viella-ee)`로 전환한다. 자신과 `a`(지속성), `b`(명속성)의 준비 직후 최대/현재 HP를 비교한다(턴 중 회복이 일어나기 전). 별개 [중독 최소 입력](repro/outerplane-d19/viella-poison-identity.battle)의 적용 상태 한 줄을 바꾼 현 모델 피해는 일반 `laine-poison` **130**, 일반 `core-fusion-notia-poison` **100**, 산성 `gnosis-viella-acid-poison` **100**이다. 향후 계약 검증에서는 처음 두 일반 중독이 **130**, 산성독 **100**, 미장착 **100**이어야 한다. 이는 원본 범위에서 도출한 기대값이며 게임 실측은 아니다.
- **관측 필요.** 복수 공급자·후발 진입·재진입과 손실 HP를 입력받는 경우 현재/최대 HP의 절삭·보존 규칙. 이미 보정된 조립 스탯을 동일 효과로 다시 올리지 않는다.

## 2. 일반 넬라: HP 손실에 따른 속도

- **원본.** `BID_CEQUIP_2000083_ADD` (기본 입장 AP +60과 별도)는 `ME` 대상 `BT_STAT_OWNER_LOST_HP_RATE / ST_SPEED / OAT_RATE 500‰`인 상시 효과. 피해 구간마다 이 값이 어느 기준 속도에 곱해지는지, 엔진 내부 업데이트 지점은 원본 행만으로 확정되지 않는다.
- **현재·최소 계약.** 상태 조건은 HP 비율을 조회할 수 있으나 속도 수정자의 수치가 그 비율의 연속 함수인 동적 스탯 및 스케줄러 반영 경계가 없다. 고정 속도 상태·행동 게이지 직접 가산·임계치 근사를 하지 않는다.
- **재현/관측.** 기존 [넬라 입력](../content/packs/outerplane/scenarios/nella-oath-response.battle)에서 `n`을 동일 속도·최대 HP 1000으로 두고 HP 1000/750/500, 장비 미장착/기본/+10을 교차한다. 원본과 무관한 회복 응답을 피하려면 `e`의 접촉 대조 대신 피해·회복 없는 대기 스킬과 `n` 근처 속도의 비교 유닛을 두고 진입 후 다음 행동자를 기록한다. 이후 피해로 750 → 500, 회복으로 500 → 750이 되는 두 방향을 별도 실측한다. 버프 동시 합성, 표시 반올림, 현재 게이지와 다음 턴 스케줄에 미치는 시점은 관측으로 구분해야 한다.

## 3. 산타 걸프렌드 루나: 45% 수신 피해 상한의 공유 경계

- **원본과 관측 구분.** [출시/원본 근거와 기존 모델](../content/packs/outerplane/observations/santa-sweetheart-luna.md)은 45% 상한, 협공·추가타 포함, 지속 피해 제외를 기록한다. [D7 실험 1](OUTERPLANE_D7_FOLLOWUP.md#1-산타-루나-45-타격자동-행동루트턴-분리-최우선)의 기존 사용자 관측은 연계 피해가 같은 묶음일 가능성을 지지하되, 일반 턴·원인 행동·반응 루트 경계를 서로 확정하지 않는다.
- **현재·최소 계약.** 개별 타격 상한이나 박스·공격 후 스택으로 대체하지 않는다. 같은 수신자의 공용 잔여 피해 예산을 원인 계보로 분류하고, 선택·협공·추가타·적 반격 루트를 어떤 정산 세션이 공유하는지 선언 가능한 계약이 필요하다. DoT 제외와 요청량/실제 HP 손실(실드 이후) 중 차감 기준을 분리한다. 현재 산타의 공격자 측 자동 후속타 및 박스 스택 분석은 별개다.
- **재현/관측.** [D16 산타 자동타](../content/packs/outerplane/scenarios/d16-santa-ten-gifts.battle)와 [D17 노티아·만다라](OUTERPLANE_D17_ANALYSIS_VALIDATION.md#선택-경로와-체크포인트)를 각각 자동 행동/순서의 양성 대조로 쓴다. 상한 자체는 D7의 산타 적 대상, 동일 최대 HP에서 합계 55% 이상인 노티아 S3→조건 S2→만다라로 별도 확인한다. 25% 세 번의 손실이 75%인지 45%인지부터 비교하고 다음 반격 루트·추가 턴·DoT·보호막 군을 갈라 초기화/차감 경계를 결정한다. 관측 전에는 피해 예산 회귀의 기대값을 확정하지 않는다.

## 4. 팀 피해율: 공급자 사망과 수신자 후발 진입

- **원본.** 엠버 `BID_CEQUIP_2000106`은 물속성 팀원의 보스전 +500‰, 비엘라 `…2000108_ADD`와 포르투나 `…2000107`도 팀 대상이다. 엠버의 위 피해율 행에는 별개 푸른 열정 `…2000106_ADD`에 있는 `removeOnCasterDie` 표기가 없다. 이것만으로 장비 공급의 엔진 내부 수명이나 재진입 복원을 증명할 수 없다.
- **현재.** 엠버/비엘라의 `entered_battle` 일회 팀 부여와 영구 수신 상태에 출처 사망 종료가 붙지 않는다. [엠버 사망 최소 입력](repro/outerplane-d19/ember-source-death.battle)에서 보스가 장비 착용자를 먼저 처치해 HP 0, 그 다음 물 아군의 기본 100 요청이 **150**이다(미장착 **100**). 비교용 [산타 팀 선물](../content/packs/outerplane/statuses/santa-luna-team-gift.battle)은 명시적으로 출처 사망에 끝난다. 그 계약이 있다는 이유로 엠버/비엘라에도 적용하지 않는다.
- **최소 계약/관측.** 사망만이 문제이고 출시 규칙이 확인되면 기존 출처 사망 상태로 일부 표현할 수 있다. 아직 부여되지 않았던 적격 수신자, 제공자 재진입/되살아남, 둘 이상 제공자 중 하나만 사망의 조건이 확인되면 원래 장비와 제공자 식별자를 보존하는 상시 적용/해제 경계가 필요할 수 있다. 살아 있음/사망/부활로 같은 공격을 되풀이하고, 그런 후발 참여가 실제 게임 모드에 있다면 사망·부활과 별개로 검사한다. 후발 진입은 이번 Native 입력에서 검증하지 않았다.

## 5. 전술가·현자: 해석된 상성의 시작 지급

- **원본.** 전술가 AP 10/15/20(6★ +10은 30으로 교체), 현자 CP 5/7/10, `SKILL_START`·`ATTACKER_ELEMENT_WIN`·착용자 대상. 현자 6★ +10 별도 광역 WG +1은 유지한다([D8 수치 및 ID](OUTERPLANE_D8_ENGINE_HANDOFF.md#3-실행-중-해석된-상성)).
- **#530 잠정 구현.** 선택한 스킬의 첫 공격 대상이 한 명으로 확정되는 시작 경계에서 피해 계산과 같은 자연·강제 상성 판정을 사용한다. 확정된 대상과 판정을 사용해 장착자에게 한 번 지급한 뒤 명중·피해 처리로 진입한다. 동일한 스카디 공격의 자연 우위·비우위·강제 우위·미장착·강화 대조와, 린의 스킬 내 우위 부여부터 공격까지의 사건 순서를 합성 입력에서 검증한다. 혼합 광역, 자동 행동, 현자 CP, 팀 중복의 실게임 자격은 [#359](https://github.com/0xc0deab1e/BattleLab/issues/359)에 남아 있다.
- **현재·최소 계약.** C7의 대상별 피해 결과와 `event_resolved_advantage`는 원인의 결과를 보존하지만 시작 전 자격/비용 경계를 대신할 수 없다. 손실된 대상 스냅샷을 사후 상태에서 재계산하거나 명중/타격당 지급으로 바꾸지 않는다. 원본이 요구하는 범위가 확인되면, 시작할 때 해석한 공격 대상에서 행동 단위 자격을 보존하고 AP와 팀 CP를 중복 없이 한 번 정산하는 최소 계약을 검토한다.
- **재현/관측.** [미드나잇 러시 스카디의 실스킬 상성 테스트](../tests/BattleLab.Dsl.Tests/MidnightRushSkadiTests.fs)를 양성 대조로 고정한다. 기본 우위/미우위/강제 우위 및 혼합 광역을 별개 군으로, 두 부적은 하나씩 장착하며 미장착 대조에서 AP·팀 CP 상한 여유를 둔다. 광역 한 명만 우위일 때 대상 수/배치를 바꾸고, 비공격·빗나감·자동 행동·버스트 비용을 각각 분리한다. 피해 우위가 검증됐다는 이유로 지급 시점, (입력/하나라도/대상마다), 강제 우위 인정 여부를 확정하지 않는다. 기존 현자 WG 회귀와 AP/CP 부적 실측은 같은 검증이 아니다.

## 6. 공통 표식: 부여 수신자와 소비 공격의 실제 대상

- **원본·현재.** [D11 본문](OUTERPLANE_D111_MARKED.md) 다섯 Companion은 원본 확정 2턴 부여이고, 공통 표식 피해 1150‰는 일반 피해율 합이 아니라 별도 피해 단계다. 현재 체인 부여자는 활성 생존 적 및 실제 접촉이 유일할 때만 부여한다. 모나드 요타 체인은 대상별 표식 피해 계산, 페스케트 S1은 단일 활성 표적이 있을 때 리다이렉트한다. 복수 표식은 기존 선택으로 fallback하며, 바뀐 대상에 WG·반응이 같이 귀속된다. 이 보수적 경로를 게임의 표식 우선순위로 주장하지 않는다.
- **최소 계약/재현.** [기존 합성 입력](../content/packs/outerplane/scenarios/d11-marked-role.battle)과 [회귀](../tests/BattleLab.Dsl.Tests/OuterplaneD6RoleTests.fs)에서 유일 생존+접촉, 복수 접촉, 유일/복수/없음 표식을 그대로 재현할 수 있다. 추가 계약을 전제하지 말고 복수 부여자와 서로 다른 시점의 표식 두 개에서 입력 표적/배치·적 현재 HP·표식 시점을 하나씩 교체해 관측한다. 면역, 표식자/표적 사망·부활, 지원 공격 및 비공격 체인 수신자를 갈라 기록한다. 대상 선택 범위와 피해 보정 트리거의 범위가 다를 수 있으며, 우선순위/동률 규칙이 증명된 뒤에만 기존 선택 정책 재사용 여부와 추가 선별 계약을 판단한다.

## 실행 및 우선순위

다음 입력은 계정/인게임이 아닌 합성 재현이다. 저장소 루트에서 실행하며 로그에서 `DamageResolved`의 `Requested`와 최종 HP를 함께 확인한다.

```bash
pack=content/packs/outerplane
repro=docs/repro/outerplane-d19
dotnet run --project src/BattleLab.Console -- --scenario "$repro/viella-poison-identity.battle" "$pack/units/viella.battle" "$pack"/statuses/*.battle
dotnet run --project src/BattleLab.Console -- --scenario "$repro/ember-source-death.battle" "$pack/units/summer-knights-dream-ember.battle" "$pack"/statuses/*.battle
dotnet test tests/BattleLab.Dsl.Tests --filter 'FullyQualifiedName~OuterplaneTalismanTests|FullyQualifiedName~SantaSweetheartLunaTests|FullyQualifiedName~OuterplaneD6RoleTests|FullyQualifiedName~ViellaTests|FullyQualifiedName~NellaTests|FullyQualifiedName~MidnightRushSkadiTests'
```

Codex 인계 우선: **일반 중독 분류**(범위 오류를 현재 재현) → **초기 팀 HP·동적 속도**(공개 원본 계수 있음; 합성/관측 경계 분리) → **산타 피해 예산**(효과가 크고 기존 관측이 있으나 초기화/차감 구분이 선행). 장비 수명, 탈리스만 지급, 복수 표식은 근거 확보가 먼저다. 이 문서는 기존 blocker를 해결 처리하지 않는다.
