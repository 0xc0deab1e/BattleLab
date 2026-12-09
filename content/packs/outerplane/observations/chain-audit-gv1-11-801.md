# OUTERPLANE 체인 공격 감사와 구현 (D2)

기준 BattleLab `e4676d7`에는 [C2 #133](https://github.com/0xc0deab1e/BattleLab/pull/133)과 [D1 #132](https://github.com/0xc0deab1e/BattleLab/pull/132)가 병합돼 있다. 기존 플레이어블 132종만 범위에 넣었다. 공개 최신 Outerpedia 데이터를 확인한 시점에도 게임 버전은 **GV 1.11.801**이었다. [132종 대조표](chain-audit-gv1.11.801.csv)는 원본 행의 역할, ID·대상·범위·계수·클립·WG·자원·효과 ID와 구현/보류를 연결한다. 원본에서 필드를 추출하지 못한 경우 `null`은 **미확인**, 빈 효과 목록은 **해당 행에 연결된 효과를 찾지 못함**이며, 게임의 0이나 효과 없음으로 해석하지 않는다.

고정 자료: Outerpedia `44ddcafa295d97314524c1616aa380a490c68da6`의 [캐릭터](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/characters.json), [스킬](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/skills.json), [피해·클립](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json), [효과](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json), [초월](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json), [장비](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json). 이후 게임 버전의 변경으로 확인된 항목은 없다. [현재 버전](https://github.com/Sevih/outerpedia/blob/main/data/generated/game-version.json) · [12/8 산타 루나 공식 공지](https://annoucements.outerplane.major7.kr/2026/12/03/12-8-tue-update-details/).

## 등록과 범위

| 역할 | 조사/등록 | D2 확인 범위 완전 | 부분 | 역할 효과 전부 또는 일부 | 일반 정량 | 마지막 전용 정량 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Starter | 23 | 7 | 16 | 15 | 16 | — |
| Companion | 78 | 27 | 51 | 65 | 32 | — |
| Finisher | 31 | 16 | 15 | 30 | 16 | 30 |
| 합계 | 132 | 50 | 82 | 110 | 64 | 30 |

이전 캐릭터 관측 문서나 미지원 표의 체인 관련 메모는 당시 기준이다. 각 등록의 체인 범위와 연결된 이 대조표를 현재 체인 지원 상태로 사용한다. 미등록은 0종. 정량 변형이 하나 이상 있는 캐릭터는 78종이다. 역할 효과 반영 열은 실행 결과가 확인되는 캐릭터 수다. 실제 작동 110종은 **적용 101종·부분 작동 9종**이며, 역할 효과 보류는 22종이다. 공격 등록과 역할 효과 실행은 별도다. 대조표에는 등록 스킬 ID, 적용한 원본 역할 효과 ID, 역할의 실제 실행 상태를 따로 기록했다. 완전은 **검증된 D2 표본**에서 대상·클립·WG·역할 효과가 갖춰졌다는 뜻이며, 아래의 공통 인게임 미확인까지 검증되었다는 의미가 아니다. 선택 순서와 무관하게 대상은 적 전체이며, 직접 선택할 수 없는 `chain-strike` 하나에 전용 효과를 배치했다. 슬롯을 강제하거나 개시자를 맨 앞에 놓지 않는다. 옳은 위치가 아닌 Starter/Finisher도 일반 공격과 WG를 수행한다.

- **정량:** 증가량만 담은 `chain_passive` 행을 실제 참가 피해로 사용하지 않는다. 지상/공중의 원본 계수와 타격 구성이 모두 같은 경우 및 별도로 확인된 마지막 Finisher 행만 정량화한다. 불일치·클립 누락은 같은 광역 공격 분류의 비정량 접촉으로 둔다. 원본의 0 계수 시각 이벤트와 중복 클립은 대조표의 원본 클립 열에 남기며 임의 타격을 추가하지 않는다. 예: 노아 2205/2206의 계수는 같지만 클립이 다르고, 2207은 검증 가능한 전용 마무리다. 데미우르고스 루나와 세이란의 변신 클립은 빠져 있어 기본형과 같다고 처리하지 않는다. 확인 가능한 HP/방어력 치환과 속도 피해율을 적용했다. 에어리얼 선택 계약, 체인의 치명/빗나감 여부와 타격별 난수는 미확인이다. 정량은 [인게임 가이드](https://gamewith.jp/outerplane-jp/528497)가 보고한 일정 피해에 맞춘 고정 일반 피해 모델이며, 치명/빗나감 무효의 실측 결론이 아니다.
- **WG:** 모든 132종 체인에 Lv.1–5에서 3/4/4/4/5, 4★ 이상 +1 및 확인된 역할 추가 WG 14종을 합쳐 대상·행동별 한 번만 차감한다. [공식 4★ 표기](https://annoucements.outerplane.vagames.co.kr/2026/02/23/patch_note_kr/). 초월 +1은 체인 참가 스킬에서만 일시 표지를 사용하고 일반기·계정 Import 스탯에 적용하지 않는다. Starter의 별도 WG 보너스 원본은 선발동 태그가 있는 경우도 있으나, 기존 D1의 타격 후 단일 정산을 사용했고 브레이크 시점을 바꾸는 별도 선행 차감은 넣지 않았다.
- **AP·CP:** 고정 참가 행의 내재 AP/CP는 미확인이다. 확인된 명시적 AP는 16종, CP는 8종(7 Finisher +25와 플랑베르쥬 Companion +15), 예정 다음 참가자 AP는 8종이다. [코어 융합 리샤 공식 표](https://annoucements.outerplane.vagames.co.kr/2026/01/12/260113_update_kr/)는 자기/다음 각각 +25이며 고정 연결 행에는 다음 대상만 나타나므로, 자기 지급의 근거는 공식 표로 구분한다. 명시적인 이전 참가자 효과 행은 발견하지 못했다. 예정 다음 참가자가 취소됐다고 다음 실제 실행자로 이동하지 않는다. 개시와 참가에 임의 AP·CP를 추가하지 않고, 개시의 CP만 한 번 차감한다.
- **전용장비:** 예를 들어 그노시스 넬라의 확인된 정량 공격에는 기존 장비 상태의 보스 피해 보정을 재사용한다. 레이 +10은 화면의 이레귤러 설명과 달리 원본에서 적 팀 상태 4089002가 필요하다. 맥스웰의 단일 공격용 보정을 광역 체인에 강제하지 않는다. 협공/반격/일반기 전용 장비 효과를 체인으로 복제하지 않았다. 탈리스만은 D3 범위다.

## PR #135 후속 실행 검수

- **치명타:** 아이즈 발렌슈타인 `2000096_chain_1_1`(지상/공중 9605/9606)은 해당 공격 치명 피해 +30%, 베라 `2000002_chain_1_1`(205/206)은 해당 공격 치명 확률 +50%p다. 둘 다 `ME`·`CHAIN_STRIKER_START` → `ON_SKILL_FINISH`다. [아이즈 공개 설명](https://outerpedia.com/characters/ais-wallenstein) · [베라 공개 설명](https://outerpedia.com/characters/vera). 기존 `integer_damage normal`의 첫 타격은 일반 판정으로 고정되고 다음 클립도 `reuse`로 이를 재사용한다. 치명 스탯이 바뀌어도 피해·치명 판정·WG가 변하지 않음을 재현했다. [공식 피해 공지](https://annoucements.outerplane.vagames.co.kr/2026/02/11/notice-damage-increase-reduction-stat-mechanics-and-upcoming-improvements/)는 치명 피해가 치명 판정일 때 적용된다는 일반 규칙만 설명한다. 이번에 확인한 공식 자료와 고정 스킬 행에는 일반 체인의 치명타 허용 여부, 이 둘의 별도 판정이나 클립별 규칙이 없다. 무효 상태를 제거하고 역할 효과를 보류했다. 원본 계수·WG와 일반 피해 모델을 유지하고 `roll`을 넣지 않았다.
- **비정량 상성:** 린 `2000019_2_1`과 코어 융합 스노우 `2700003_chain_1_1`의 상성 우위 임시 상태도 제거했다. `attack_contact`는 접촉·반응 및 WG용 사건을 만들지만 상성 피해를 계산하지 않는다. 린의 일반 S2·버스트 상성과 체인 접촉·WG는 유지한다. [코어 융합 스노우 공식 스킬 표](https://annoucements.outerplane.vagames.co.kr/2026/02/23/patch_note_en/)의 속도 비례 피해도 정량 클립 분기가 확인될 때까지 보류한다.
- **케이트 vs 힐데:** 케이트 `2000030_chain_1_1`은 자신에게 효과 적중 비례 +100%, 100% 발동, 2턴, **`ON_TURN_END`**다. 체인이 끝난다고 제거하지 않는다. 원본 `CHAIN_STRIKER_START`와 [공개 툴팁](https://gamewith.jp/outerplane-jp/528262)의 공격 후 설명이 달라, 현재 원본 시점으로 두고 실제 발동 시점은 부분으로 기록한다. 힐데 `2000088_chain_1_1`은 마지막 Finisher 공격 후 자신 포함 아군 전체에게 같은 비례 +100%를 2턴 부여한다. 기존 고정 +100을 비례 상태 재사용으로 수정했다. 두 효과 모두 소유자 턴이 지나며 만료함을 확인했다. 다른 개시자의 체인에 참가하는 것은 상태 보유자의 일반 턴 소비가 아니다. 개시자=케이트일 때의 부여 턴 차감 실게임 관측은 별도다.
- **체인 전체 수명:** 원본 `ON_SKILL_CHAIN_FINISH`가 필요한 행은 리샤 `2000005_chain_1_1`, 로나 `2000008_chain_1_1`, 베스 `2000025_chain_1_1`, 브린 `2000076_chain_1_1`, 카논 `2000071_chain_1_1`이다. 앞 네 팀 효과는 보류했다. 카논은 `ME`·`CHAIN_STRIKER_START`의 DEF +50%가 방어력 비례 자기 타격에 반영되는 부분만 유지했다. 다른 +50% 방어 버프와 합산된 피해도 검증했다. 이 수치 재현용 임시 상태의 자기 타격 후 정리는 전체 체인 종료의 대체가 아니다. 이후 참가자 시점 및 마지막 참가 취소 시에도 종료를 보장하는 전체 체인 범위가 필요하다. 일반 턴이나 마지막 슬롯의 만료로 대체하지 않았다.
- 공격 전 아카리의 지속 팀 공격력과 공격 후 발렌타인의 지속 팀 치명 피해 등은 후속 참가자 또는 이후 일반 공격에서 사용되는 실제 상태다. 자신의 고정 일반 피해만 계산하는 임시 치명 보정과 구분한다. 원본 START 태그와 공개 공격 후 설명이 엇갈리는 다음 참가자 AP는 공격 후·다음 예정 참가자의 실행 전에 지급하는 현재 동작을 유지했다. 확인된 자원 양·대상과 미확인 세부 사건 순서는 구분한다.

## 개시 예제: 수동 순서만 지원

개시기는 도감 전원에게 반복하지 않는다. [공통 템플릿](../../../../scripts/outerplane-chain-opener.battle.in)과 [조립 도구](../../../../scripts/prepare-outerplane-chain.py)가 지정한 유닛 정의 복사본에만 개시 스킬을 붙인다. 기존 유닛 정의에 새 스킬을 추가하는 DSL 오버레이가 없으며, 조립된 파일을 **동일 ID 원본 대신** 로드해야 한다. 상태 및 기본 유닛 의존성은 각 등록 파일을 따른다. **정식 콘텐츠·일반 시나리오 빌더·계정 Import의 개시 미지원:** 기존 로스터를 복제하지 않고 공통 개시 정의와 의존성을 편성에 결합하는 구성 계약, Import의 개체 ID와 명시적 참가 순서 보존, 모드별 허용·비용과 실제 행동 가능 판정의 입력 계약이 각각 필요하다. C3.1이나 UI를 이 PR에서 구현하지 않는다.

```sh
python3 scripts/prepare-outerplane-chain.py --opener maxwell --cost 50 \
  content/packs/outerplane/units/maxwell.battle > /tmp/maxwell-chain-enabled.battle

dotnet run --project src/BattleLab.Console -- --scenario \
  examples/recipes/outerplane-chain-d2.battle /tmp/maxwell-chain-enabled.battle \
  content/packs/outerplane/units/rey.battle \
  content/packs/outerplane/units/demiurge-delta.battle \
  content/packs/outerplane/units/noa.battle content/packs/outerplane/statuses/*.battle
```

```lisp
(team_cp blue 50)
; m = 맥스웰(개시자), r = 레이, d = 데미우르고스 델타, n = 노아
(act m chain-open r m d n)
```

`50`은 [실제 PvE 화면에 표시된 사례](https://img.gamewith.jp/img/dc9918e38432620f78d112558b4f363a.png)이며 도구는 비용을 필수 인자로 받는다. 모든 모드의 기본 비용/상한으로 설정하지 않는다. `select_when`은 적절한 수의 살아 있는 아군과 일반 턴 표지를 확인하고 `chain_cost`는 CP를 한 번 소비한다. `chain_member`가 `chosen`을 입력 순서로 예약하며 참가 스킬의 `input_targets none`은 개시자의 아군 대상 목록을 받지 않는다. 개시 스킬에는 공격 여부 분류 및 접촉을 부여하지 않아 비공격 스킬에 반응하는 캐릭터의 보상을 임의로 켜지 않는다. 개시자의 행동권과 첫 참가자가 다른 조합을 테스트했다. 만다라 추가타의 사용자 관측은 **체인 전체 뒤의 후속 행동 큐**에 관한 것이며, 만다라 전용 분기를 추가하지 않았다.

## 남은 규칙

- 지상/공중 애니메이션의 실제 선택, 조건부 변형, 전체 체인 고유 피해 판정은 실측이 필요하다. 후기 자동 참가 선택 순서는 확정하지 않는다. [수동 배치 사례](https://gamewith.jp/outerplane-jp/528497)는 행동 불가 동료도 개시를 막는다고 설명한다. 현 콘텐츠는 일반 턴·정확히 네 명·전원 생존·CP 조건만 사용한다. 행동 불가 전체를 확인하는 공통 개시 계약이 없으므로 특정 상태 ID의 목록을 임의 하드코딩하지 않았다.
- 일반 아레나 미지원은 [공개 가이드](https://gamewith.jp/outerplane-jp/529113)에 있지만 모든 PvP 규칙을 확인하지 않았고 런타임 기본 모드 제약은 추가하지 않았다. 취소된 인접 참가자 대신 실제 다음 참가자를 해석하는 계약도 없다.
- 팀 전체의 `ON_SKILL_CHAIN_FINISH` 지속 종료(리샤·베스·브린·로나 등), 현재 브레이크 여부에 따른 Find Weakness, Marked의 완전한 동작, 소유 유닛의 동적 궁극기 재사용, 원본 9996 약화/강화 해제 범위는 대조표에 효과 ID와 함께 남겼다. 예정 마지막 참가자의 정리나 일반 턴 만료를 전체 체인 종료와 같다고 가정하지 않았다.
- 일반 AP/CP 자동 수급(D1), 체인 탈리스만(D3), 장비·피해 정책 계약(C3/C4/D4), UI, 분석 및 브레이크 상태 전이/게이지/기간/피해 증폭/저항/회복은 변경하지 않았다.

D4 피해 정책으로 해결할 수 없는 체인의 치명타, 린·코어 융합 스노우의 비정량 타격, 전체 체인 종료와 예정/실제 참가자 경계는 그대로 보류한다. [D4 피해 정책 감사](damage-policy-audit-gv1-11-801.md)

## D6 후속

위 표와 초기 제한은 D2 PR 시점 스냅샷이다. [D6 감사](chain-completion-d6-gv1-11-801.md)에서 별도 공통 개시기와 리샤·로나·베스·브린·카논의 전체 종료 상태를 사용한다. D2의 132종 CSV에는 D2 열을 보존하고 D6 현재 상태·효과·근거 열을 추가했다. 데미우르고스 루나는 확인한 백야만 정량이며 극야는 기존 비정량을 유지한다.
