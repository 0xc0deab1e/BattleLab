# OUTERPLANE 체인 공격 감사와 구현 (D2)

기준 BattleLab `e4676d7`에는 [C2 #133](https://github.com/0xc0deab1e/BattleLab/pull/133)과 [D1 #132](https://github.com/0xc0deab1e/BattleLab/pull/132)가 병합돼 있다. 기존 플레이어블 132종만 범위에 넣었다. 공개 최신 Outerpedia 데이터를 확인한 시점에도 게임 버전은 **GV 1.11.801**이었다. [132종 대조표](chain-audit-gv1.11.801.csv)는 원본 행의 역할, ID·대상·범위·계수·클립·WG·자원·효과 ID와 구현/보류를 연결한다. 원본에서 필드를 추출하지 못한 경우 `null`은 **미확인**, 빈 효과 목록은 **해당 행에 연결된 효과를 찾지 못함**이며, 게임의 0이나 효과 없음으로 해석하지 않는다.

고정 자료: Outerpedia `44ddcafa295d97314524c1616aa380a490c68da6`의 [캐릭터](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/characters.json), [스킬](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/skills.json), [피해·클립](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json), [효과](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json), [초월](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json), [장비](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json). 이후 게임 버전의 변경으로 확인된 항목은 없다. [현재 버전](https://github.com/Sevih/outerpedia/blob/main/data/generated/game-version.json) · [12/8 산타 루나 공식 공지](https://annoucements.outerplane.major7.kr/2026/12/03/12-8-tue-update-details/).

## 등록과 범위

| 역할 | 조사/등록 | D2 확인 범위 완전 | 부분 | 역할 효과 전부 또는 일부 | 일반 정량 | 마지막 전용 정량 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Starter | 23 | 7 | 16 | 15 | 16 | — |
| Companion | 78 | 29 | 49 | 69 | 32 | — |
| Finisher | 31 | 16 | 15 | 30 | 16 | 30 |
| 합계 | 132 | 52 | 80 | 114 | 64 | 30 |

이전 캐릭터 관측 문서나 미지원 표의 체인 관련 메모는 당시 기준이다. 각 등록의 체인 범위와 연결된 이 대조표를 현재 체인 지원 상태로 사용한다. 미등록은 0종. 정량 변형이 하나 이상 있는 캐릭터는 78종이다. 완전은 **검증된 D2 표본**에서 대상·클립·WG·역할 효과가 갖춰졌다는 뜻이며, 아래의 공통 인게임 미확인까지 검증되었다는 의미가 아니다. 선택 순서와 무관하게 대상은 적 전체이며, 직접 선택할 수 없는 `chain-strike` 하나에 전용 효과를 배치했다. 슬롯을 강제하거나 개시자를 맨 앞에 놓지 않는다. 옳은 위치가 아닌 Starter/Finisher도 일반 공격과 WG를 수행한다.

- **정량:** 증가량만 담은 `chain_passive` 행을 실제 참가 피해로 사용하지 않는다. 지상/공중의 원본 계수와 타격 구성이 모두 같은 경우 및 별도로 확인된 마지막 Finisher 행만 정량화한다. 불일치·클립 누락은 같은 광역 공격 분류의 비정량 접촉으로 둔다. 원본의 0 계수 시각 이벤트와 중복 클립은 대조표의 원본 클립 열에 남기며 임의 타격을 추가하지 않는다. 예: 노아 2205/2206의 계수는 같지만 클립이 다르고, 2207은 검증 가능한 전용 마무리다. 데미우르고스 루나와 세이란의 변신 클립은 빠져 있어 기본형과 같다고 처리하지 않는다. 확인 가능한 HP/방어력 치환과 속도 피해율을 적용했다. 에어리얼 선택 계약, 체인의 치명/빗나감 여부와 타격별 난수는 미확인이다. 정량은 [인게임 가이드](https://gamewith.jp/outerplane-jp/528497)가 보고한 일정 피해에 맞춘 고정 일반 피해 모델이며, 치명/빗나감 무효의 실측 결론이 아니다.
- **WG:** 모든 132종 체인에 Lv.1–5에서 3/4/4/4/5, 4★ 이상 +1 및 확인된 역할 추가 WG 14종을 합쳐 대상·행동별 한 번만 차감한다. [공식 4★ 표기](https://annoucements.outerplane.vagames.co.kr/2026/02/23/patch_note_kr/). 초월 +1은 체인 참가 스킬에서만 일시 표지를 사용하고 일반기·계정 Import 스탯에 적용하지 않는다. Starter의 별도 WG 보너스 원본은 선발동 태그가 있는 경우도 있으나, 기존 D1의 타격 후 단일 정산을 사용했고 브레이크 시점을 바꾸는 별도 선행 차감은 넣지 않았다.
- **AP·CP:** 고정 참가 행의 내재 AP/CP는 미확인이다. 확인된 명시적 AP는 16종, CP는 8종(7 Finisher +25와 플랑베르쥬 Companion +15), 예정 다음 참가자 AP는 8종이다. [코어 융합 리샤 공식 표](https://annoucements.outerplane.vagames.co.kr/2026/01/12/260113_update_kr/)는 자기/다음 각각 +25이며 고정 연결 행에는 다음 대상만 나타나므로, 자기 지급의 근거는 공식 표로 구분한다. 명시적인 이전 참가자 효과 행은 발견하지 못했다. 예정 다음 참가자가 취소됐다고 다음 실제 실행자로 이동하지 않는다. 개시와 참가에 임의 AP·CP를 추가하지 않고, 개시의 CP만 한 번 차감한다.
- **전용장비:** 예를 들어 그노시스 넬라의 확인된 정량 공격에는 기존 장비 상태의 보스 피해 보정을 재사용한다. 레이 +10은 화면의 이레귤러 설명과 달리 원본에서 적 팀 상태 4089002가 필요하다. 맥스웰의 단일 공격용 보정을 광역 체인에 강제하지 않는다. 협공/반격/일반기 전용 장비 효과를 체인으로 복제하지 않았다. 탈리스만은 D3 범위다.

## 개시 예제: 수동 순서만 지원

개시기는 도감 전원에게 반복하지 않는다. [공통 템플릿](../../../../scripts/outerplane-chain-opener.battle.in)과 [조립 도구](../../../../scripts/prepare-outerplane-chain.py)가 지정한 유닛 정의 복사본에만 개시 스킬을 붙인다. 기존 유닛 정의에 새 스킬을 추가하는 DSL 오버레이가 없으며, 조립된 파일을 **동일 ID 원본 대신** 로드해야 한다. 상태 및 기본 유닛 의존성은 각 등록 파일을 따른다.

```sh
python3 scripts/prepare-outerplane-chain.py --opener maxwell --cost 50 \
  content/packs/outerplane/units/maxwell.battle > /tmp/maxwell-chain-enabled.battle

dotnet run --project src/BattleLab.Console -- --scenario \
  examples/scenarios/outerplane-chain-d2.battle /tmp/maxwell-chain-enabled.battle \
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

- 지상/공중 애니메이션의 실제 선택, 조건부 변형, 전체 체인 고유 피해 판정은 실측이 필요하다. 후기 자동 참가 선택 순서는 확정하지 않는다. [수동 배치 사례](https://gamewith.jp/outerplane-jp/528497)에서 행동 불가 동료도 개시를 막지만, 현 콘텐츠는 일반 턴·정확히 네 명·전원 생존·CP 조건만 사용하며 행동 불가 판정은 별도 검증한다.
- 일반 아레나 미지원은 [공개 가이드](https://gamewith.jp/outerplane-jp/529113)에 있지만 모든 PvP 규칙을 확인하지 않았고 런타임 기본 모드 제약은 추가하지 않았다. 취소된 인접 참가자 대신 실제 다음 참가자를 해석하는 계약도 없다.
- 팀 전체의 `ON_SKILL_CHAIN_FINISH` 지속 종료(리샤·베스·브린·로나 등), 현재 브레이크 여부에 따른 Find Weakness, Marked의 완전한 동작, 소유 유닛의 동적 궁극기 재사용, 원본 9996 약화/강화 해제 범위는 대조표에 효과 ID와 함께 남겼다. 예정 마지막 참가자의 정리나 일반 턴 만료를 전체 체인 종료와 같다고 가정하지 않았다.
- 일반 AP/CP 자동 수급(D1), 체인 탈리스만(D3), 장비·피해 정책 계약(C3/C4/D4), UI, 분석 및 브레이크 상태 전이/게이지/기간/피해 증폭/저항/회복은 변경하지 않았다.
