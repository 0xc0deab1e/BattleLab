# OUTERPLANE 피해 정책 전수 감사 (D4 · GV 1.11.801)

## 기준과 대조 방법

C4 [#137](https://github.com/0xc0deab1e/BattleLab/pull/137) 및 D3 [#138](https://github.com/0xc0deab1e/BattleLab/pull/138)이 병합된 BattleLab main `c69ed1d` 기준이다. 이미 등록된 플레이어블 132종 전원에서 일반/강화/버스트, 초월, 전용장비, 형태, 조건부·자동 행동, 협공·반격·복수·신속 대응, 체인 참가를 조사했다. 이전 [#130 보완](content-completion-gv1.11.801.md), [D1 자원](resource-audit-gv1.11.801.md), [D2 체인](chain-audit-gv1-11-801.md), [D3 탈리스만](talisman-audit-gv1-11-801.md)의 피해 정책 관련 항목을 같이 확인했다.

- 고정 스냅샷 `44ddcafa295d97314524c1616aa380a490c68da6`: [캐릭터](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/characters.json), [스킬](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/skills.json), [정량·클립](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json), [Buff·관통](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json), [전용장비 효과](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json). [확인한 최신 공개 자료 `6e8e010`](https://github.com/Sevih/outerpedia/tree/6e8e010063fe97577c43704db61b107abe914c6c/data/generated)도 GV 1.11.801이며 비교한 캐릭터·스킬·정량·Buff·장비·버전 7개 파일은 바이트 일치했다.
- [원본 대조 CSV](damage-policy-audit-gv1.11.801.csv)는 132개 캐릭터, 원본 스킬 ID 1,665개, 8,207개 원본 스킬 레벨 행, 클립 1,245개, 관련 Buff ID 132개를 조사해 연속 강화 구간과 조건을 1,822행으로 묶었다. `previous_*`의 `=`는 해당 필드가 기존과 같다는 뜻이다. 명확히 매핑된 범위, 원본의 자동·추가 변형과 DSL이 같은 스킬인지 미확정인 경우, 타격 없는 효과를 구분했다. 대상이 아군 전체라는 이유로 광역 공격으로 세지 않는다.
- 정적 범위 일치 **1,015행**, 그중 정책 변경 없이 일치한 행은 **969행**이다. 이는 피해 정책 전반이나 실전 결과 전체가 확인됐다는 뜻이 아니다. 대표 실행 근거가 연결된 행은 **51행**이며 같은 테스트가 여러 레벨 행을 대표할 수 있다. 원본·DSL·실행이 확인된 **D4 정책 범위**만 완전으로 분류했다. 결과는 완전 39행, 부분 1,261행, 미구현 또는 원본 대응 미확정 101행, 비대상 421행이다. 원본에 효과 표시가 없으면 “없음”으로 단정하지 않았다.
- 실제 수정은 **16종**, 영향이 확인된 **DSL 스킬 29개**, 합성 결과가 달라진 감사 **60행**이다. 수정 구간과 감사행은 일대일이 아니다. 대표 문제를 원인별로 묶으면 범위 오분류 13건(정적 8, 형태/조건 5), 반응/정책 합성 5건, 부활 2건, 관통 5건이다. 하나의 캐릭터에서 두 종류 이상의 문제를 수정한 경우가 있다.

## 변경된 정책

| 구간 | 원본·수정 근거 | 실제 실행에서 확인한 점 |
|---|---|---|
| 데미우르고스 루나 S3·S1 B3 | 원본 11903 백야 단일, 12003 극야 광역, 11921/12021 B3 양쪽 광역. +10 `BID_CEQUIP_2000119_ADD`는 반격만 억제. 기존 백야 관통, 극야 CT/게이지, 부활 허용과 피해·타격은 유지했다. | 미장착/기본/+10, 한 적/다수 적의 실제 피해와 광역 감경, 복수·신속 대응, D3 마법사·예언자, WG. [공개 스킬·전용장비](https://kr.outerpedia.com/characters/demiurge-luna) |
| 그노시스 비엘라 | 원본 10901/10919/10920 단일, 10921 광역. B3는 범위만, 6성 S1~S3는 반격·복수·신속 대응만 수정한다. 추가 관통이나 부활 차단은 만들지 않았다. | 5·6성 일반/B1/B2/B3, 실제 반응 및 +10 관통 피해, 광역 경감, AP·WG, 정상 부활. [공식 공지](https://annoucements.outerplane.vagames.co.kr/2025/11/03/11-04-tue-patch-note/) · [공개 도감](https://kr.outerpedia.com/characters/gnosis-viella) |
| 아메·리샤·아이즈 | 일반 아메 사쿠라 치루 `2000065_1_3`와 B1~B3, 일반 리샤 공격력 증가 `2000005_2_1`, 아이즈 아리엘 `2000096_3_4`의 행동 범위를 조건부로 표기했다. | 기존 타격/접촉, 실제 HP 및 광역 탈리스만 AP. 리샤 비정량 접촉은 피해를 새로 발생시키지 않는다. |
| K·릴리·코어 융합 리샤 | K S3 103, 릴리 S3 1103, 코어 융합 리샤 B3 571의 명시적 광역. 두 명만 선택하는 일반/B1/B2를 광역으로 바꾸지 않았다. 리샤의 B3와 치피 증가가 겹치는 경우는 아래 보류. | 1/2인 생존, 실제 타격/게이지·WG·마법사 AP, 대표 Search/Sweep/Seed/Exact. |
| 데미우르고스 블라다 | 7521/7502/7503 광역. 랩터는 부모 행동과 분리하고 징벌 `2000075_2_7`에서 해당 비정량 요청의 세 반응을 억제한다. | 랩터의 별도 행동·대상·WG와 부모/자식에 귀속되는 실제 반응. [공식 3/24 변경](https://annoucements.outerplane.vagames.co.kr/2026/03/23/260324_update_en/) |
| 미드나잇 러시 스카디 | 11401 정량 클립 유지와 `2000114_1_3` 질주 시 세 반응 제한을 분리했다. 6성 질주 +30%p와 B2/B3 +30%p를 별도 근거로 합성한다. | 질주 추가타 실제 HP·반응, S3 행동 시작과 도중 질주 획득의 차이, 방어 상대 +30%p/+60%p 실제 피해. [공식 5/19](https://annoucements.outerplane.vagames.co.kr/2026/05/18/patch_note_260519_kr/) |
| 삼세요호 타마모노마에 | 5성 S1과 B1~B3의 세 반응 차단. 원본과 공식 설명대로 협공·체인을 제외한다. | 선택/협공/ChainMember 각각에서 실제 반응이 억제 또는 유지된다. [공식 안내](https://annoucements.outerplane.vagames.co.kr/2026/10/19/1020pne/) |
| 페이탈·레이 | 페이탈 7803/`2000078_3_3` 은신 S3, 레이 8703/`2000087_3_2/_3` 수속성 또는 회복형 S3 한정으로 처치 시 부활 차단. 레이 B3 8721은 수속성·회복형에 대상별 +30%p를 적용한다(두 조건 모두 충족해도 1회). | 소생 실제 시도 및 결과 HP, 일반 적 부활 허용, 레이 B3 혼합 대상 피해·WG·AP. [페이탈](https://outerpedia.com/characters/fatal) · [레이](https://outerpedia.com/characters/rey) |
| 그노시스 도미네·모나드 요타·아나키 | `flat_pierce`로 잘못 처리된 원본의 비율 관통 세 건: 도미네 11203 +30%, 요타 11103 일반 30/보스 100%, 아나키 B3 및 +10의 조건부 +30%씩. 조립 스탯이나 별도 고정 피해의 공식을 변경하지 않았다. | 고방어 적에서 실제 피해, 같은 요타 광역의 보스/일반 비교, 아나키 B3 +10 동시 적용. [도미네](https://outerpedia.com/characters/gnosis-domine) · [요타](https://outerpedia.com/characters/monad-iota) · [아나키](https://outerpedia.com/characters/anarky) |

## 평가 경계와 보존 사항

스킬 형태와 전체 공격 범위는 행동 시작의 `damage_policy_patch`로 결정해 `ActionTrace.IsArea`, `action_area`, 피해 사건 및 D3 자원 정산이 기존 C4 경계에서 일치하도록 했다. 범위를 실제 피격 수로 추론하지 않는다. 레이의 부활 제한 및 블라다 랩터의 비정량 반응 억제는 개별 요청 `with_damage_policy`에만 적용한다. 미확인 일반 반응 플래그는 범용 마스크로 일괄 변경하지 않았다.

예를 들어 루나 극야는 기존 상태일 때 `(damage_policy_patch (when (has_status actor demiurge-luna-polar-night)) (scope area))`를 적용한다. +10은 독립적으로 `(damage_policy_patch (suppress_responses counter))`만 붙인다. [D3 실제 장비와 극야 1적 시나리오](../scenarios/d4-luna-polar-policy.battle)는 이 두 조건이 동시에 적용되어도 마법사 AP 30과 기존 피해/쿨타임이 유지되는 것을 Native/WASM에서 비교한다.

- D1의 기본 AP/CP/WG 값, 비용, 상태 및 브레이크 전이는 변경하지 않았다. 올바른 피해 분류에 의한 기존 D3 장비 활성 변화만 의도했다. 공통 장비 문서, 조립/Import, 분석 계층과 UI는 변경하지 않았다.
- D2 132종의 체인 스킬, 피해/클립, 순서, WG 및 역할 자원은 변경하지 않았다. 합성 테스트 조건 때문에 게임의 실제 체인 치명/빗나감, 린/코어 융합 스노우의 비정량 가정, 전체 종료 시점 및 취소 참가자 계약을 확정하지 않았다.
- 기존 스카디 회귀의 Low HP 예상이 293→128로 바뀌는 것은 `11401` 피해 165를 질주 추가타에도 실제 적용한 결과다. 리샤와 블라다의 비정량 이벤트 검사는 C4의 정책 포함 접촉 사건을 읽되 기존 접촉과 대상 수를 유지한다.

## 남은 확인 및 범용 계약

| 항목 | 요구하는 동작과 미확인 경계 |
|---|---|
| 아카리 S3 6403 | `2000064_3_1` Lv.1~4의 80%를 행동당 한 번인지 요청별인지 모른 채 난수로 대체하지 않았다. C4 행동 시작 조건에는 확률 판정 계약이 없다. Lv.5 확정 효과는 유지. |
| 벨 S2 9502 | `2000095_2_4`의 비공격 +5 반응 차단. 기존 행동 플래그의 Lv.1~4 과적용은 피해 요청 마스크로 고칠 수 없다. 비공격에서 레벨별 행동 보호와 피해 외 사건 경계가 필요하다. |
| 코어 융합 리샤 B3 571 | 치명 피해 상승 시 `2700005_2_2`도 B3에 SINGLE을 요구한다. 원본 우선순위를 확인하기 전에는 해당 조합의 대상이나 피해 범위를 가정하지 않는다. |
| 루나 S3 극야 12003 | 정규화 원본에는 별도 계수 1790/1890/2040/2190/2390‰가 있으나 정량 원본에 해당 클립이 없다. 이번 PR은 기존 계수·클립을 보존하고 정책만 수정한다. |
| 블라다 랩터/5성 보스 관통 | 징벌의 정확한 피해·클립과 `2000075_2_2` 적용 타깃은 별도 관측. 5성 `trancendent_8_2000075_1`의 보스 한정 광역 관통은 스킬 종류·조건까지 확인하되 임의 행동 전체 가산은 하지 않았다. |
| 자동·자원·스탯 경계 | C5: 부모 행동과 자동 스킬의 포함 범위, 행동 고유 자원, 조립 Import에서 전용장비 관통이 이미 포함되는지 실계정으로 확인. C6/D6: 실제 체인 치명·빗나감 및 전체 종료. D3 일반 빌더·팀 주옵션은 해결하지 않았다. |

스크립트: `python3 scripts/audit-outerplane-damage-policies.py RAW BASE_UNITS OUTPUT --current content/packs/outerplane/units --annotations content/packs/outerplane/observations/damage-policy-audit-notes-gv1.11.801.json`. RAW에는 위 원본 파일과 `characters-slug-to-id.json`, `equipment_ee.json`, `game-version.json`을 둔다. 원본 파일 전체나 사용자 계정 파일은 저장소에 복사하지 않는다.

## D4.1 후속

극야 S3 클립과 징벌 랩터의 정량화가 해결됐다. 이전 D4 CSV는 당시 정책 감사의 스냅샷; 후속 결과는 D4.1 CSV에 원본 ID를 이어 기록한다. [추가 감사](remaining-source-audit-d41-gv1-11-801.md)
