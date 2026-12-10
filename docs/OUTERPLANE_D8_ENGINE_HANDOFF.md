# OUTERPLANE D8 후속 엔진 계약 인계

기준 BattleLab `1fa6e595744a`. 아래는 구현 지시가 아니라 원본 근거와 재현 경계다. 범용 엔진, DSL, 브레이크 전이 및 기존 콘텐츠를 여기서 수정하지 않는다. 영향 범위는 [D7 통합표](../content/packs/outerplane/observations/d7-blocker-registry.csv)의 **직접 11행**(활성 Break 8, 슬롯/궁극기 1, 해석된 상성 2)이며, 별도 클립/원본 누락 조건이 있는 체인 상성 2행과, D7 직접 11행 밖의 레조넌스 이한별 B3 관측 문서 내 미구현 1건도 대조했다. 계약이 생겨도 표본 부족·자료 충돌 행을 자동 종료하지 않는다.

원본은 GV 1.11.801의 Outerpedia 커밋 `44ddcafa295d97314524c1616aa380a490c68da6` [효과](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json), [스킬·클립](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json), [성장](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json), [탈리스만](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/talisman.json)과 [D2 체인](../content/packs/outerplane/observations/chain-audit-gv1.11.801.csv)·[D3 장비](../content/packs/outerplane/observations/talisman-audit-gv1.11.801.csv)를 대조했다. 링크된 공개 문구와 원본 필드는 서로 보완하지만 실제 게임 실행을 관측한 것은 아니다.

## 선행 PR의 범위

착수 기준 `main`에는 다음 계약이 아직 적용되지 않았다. 열린 브랜치를 전제로 콘텐츠를 보완하지 않았다.

- [C7.1 #149](https://github.com/0xc0deab1e/BattleLab/pull/149): `is_break_active`는 Break 입장/회복 경계의 기록을 읽는다. 낮은 계층에서 WG만 0으로 조립하는 경우와 다르므로 개별 시나리오를 실제 WG 소진으로 준비한다.
- [C7.2 #151](https://github.com/0xc0deab1e/BattleLab/pull/151): `(equipped_ultimate)`, `(skill_slot N)`을 대상별 쿨타임 연산에 쓴다. 아나키와 레조넌스 이한별은 슬롯 번호보다 궁극기 메타데이터가 직접 대응한다.
- [C7.3 #150](https://github.com/0xc0deab1e/BattleLab/pull/150): `event_resolved_advantage`는 공식 피해 요청의 실제 상성 결과를 사건에 노출한다. `SkillUsed`에는 결과가 아직 없다. 원본 `SKILL_START` 자원 지급은 이 쿼리만으로 충족됐다고 보지 않는다.

## 1. 활성 Break 읽기

공통 Find Weakness 원본: 아군 전체(`MY_TEAM`)에 확정 부여(`createRate 1000`), 2턴 `ON_TURN_END`, `SKT_ALL`, 적용 중인 유닛이 **Break인 피해 대상**에게 주는 피해 +50%(`BT_DMG_TARGET_BREAK`, `OAT_RATE 500`). 원본은 Lv.1 한 행이며 체인 Lv.2–5의 일반 피해/WG 강화는 이 수치를 바꾸는 행이 아니다. 별도 버스트/초월/전용장비 해금은 이 효과 행에서 확인되지 않는다.

| D7 대상 | 원본 효과 / 스킬 ID | 역할·정산 태그 |
| --- | --- | --- |
| [달리아](https://outerpedia.com/characters/dahlia) | `2000068_chain_1_1` / `6805, 6806` | Starter 첫 위치, `CHAIN_STARTER_START`; 공개 문구는 공격 후라고 설명 |
| [엡실론](https://outerpedia.com/characters/epsilon) | `2000070_chain_1_1` / `7005, 7006` | Starter 첫 위치, `CHAIN_STARTER_START`; 공개 문구는 공격 후라고 설명 |
| [다이안](https://outerpedia.com/characters/dianne) | `2000074_chain_1_1` / `7405, 7406` | Starter 첫 위치, `CHAIN_STARTER_FINISH` |
| [비엘라](https://outerpedia.com/characters/viella) | `2000108_chain_1_1` / `10805, 10806` | Starter 첫 위치, `CHAIN_STARTER_FINISH` |
| [이터널](https://outerpedia.com/characters/eternal) | `2000043_chain_1_1` / `4305, 4306` | Companion 위치 무관, `CHAIN_STRIKER_FINISH` |
| [시그마](https://outerpedia.com/characters/sigma) | `2000052_chain_1_1` / `5205, 5206` | Companion 위치 무관, `CHAIN_STRIKER_FINISH` |
| [이한별](https://outerpedia.com/characters/hanbyul-lee) | `2000021_chain_1_1` / `2107` | Finisher 마지막 위치의 finish 타격, `CHAIN_FINISHER_FINISH` |
| [도적의 탈리스만](https://outerpedia.com/equipment/rogues-charm) | 장비 `10203`, `BID_OOPART_CP_6_03_lv10` | 6★ +10에만 추가되는 착용자 영속 패시브. Break 대상 피해 +10%(`OAT_RATE 100`), `SKT_ALL`. 기존 4/5/6★ 치명 CP 및 자동 행동의 치명 자격과 별개 |

- 현재 [DSL 가이드](DSL_GUIDE.md) 및 [Battle.fs](../src/BattleLab.Engine/Battle.fs)는 WG 차감·회복과 `break_entered`/`break_recovered` 사건을 갖는다. 현재 활성 판정은 `canAct`의 **WG가 존재하고 0인 상태**로 모델링된다. 독립 Break 수명 카운터나 DSL 조건은 없다. 새 읽기 계약은 현재 권위 상태를 재사용하되, 콘텐츠에 0 비교 또는 합성 상태를 복제하지 않는다. WG 미설정·일반 행동 불가·분노를 Break로 오인하지 않으며 WG 전이, 회복, 대기열을 바꾸지 않는다.
- **이식 시 검증**: 대상별 상태를 피해 계산 시점에 독립적으로 비교한다. WG가 충분한 적, 사전 Break인 적, 같은 공격이 WG를 0으로 만든 적, 회복 직후 적을 섞어 HP/피해와 WG 결과를 분리한다. 달리아/엡실론은 공개 문구와 태그 사이의 적용 경계, 특히 자신의 첫 타격에 버프가 적용되는지를 인게임에서 확인할 때까지 선택하지 않는다. 이후 참가자·소유자의 일반 턴·2턴 만료, 중첩·동시 지급, DoT/고정추가피해 포함 여부도 별도 검증한다. +50%/+10%가 같은 계층에서 어떻게 합성되는지는 원본 종류만 보고 단정하지 않는다.
- 같은 효과 타입인 각성 `Awakening_Break_Dmg_1/2`, 무기 `BID_EVENTITEM_UO_WEAPON_07`, 세트 `BID_ITEM_UO_SET_17/17_1`는 별도 후보이며 위 D7 영향 건수에 넣지 않았다.

## 2. 동적 스킬 슬롯과 궁극기

**OPB-chain-role-anarky**: [아나키](https://outerpedia.com/characters/anarky) Companion, 스킬 `11605/11606`, 효과 `2000116_chain_1_1`. 공중/지상 참가 공격 완료(`CHAIN_STRIKER_FINISH`) 이후 위치와 무관하게 발동. `MY_TEAM`(시전자 포함, 사망 아군 처리 미확인), `BT_COOL3_CHARGE` +1 충전은 공개 설명의 **아군 각자의 궁극기 재사용 대기시간 1턴 감소**와 일치한다. 성공률 100%, 지연/지속 없이 즉시, 원본 Lv.1 단일 값. 체인 Lv.2–5의 피해/WG 증가는 별개이고 초월/장비로 감소량을 변경하는 근거는 없다. `2000116_0`은 자신 DEF 1300‰의 공격 척도 패시브로 이 쿨타임 효과와 다르다. [자동 스킬 순서](../content/packs/outerplane/observations/d7-blocker-registry.csv)의 별도 blocker와도 섞지 않는다.

**레조넌스 이한별**: [11/20 공식 업데이트](https://annoucements.outerplane.major7.kr/2026/11/16/11-2026-update-preview/)와 [관측 문서](../content/packs/outerplane/observations/resonance-hanbyul-lee.md)의 스타 샤인(S2) B3, 스킬 `2171`, 원본 `2700021_U_3`: `MY_TEAM_ELEMENT_EARTH_ALL` 지속성 아군 전체 각자의 필살기 CT −1. `BT_COOL3_CHARGE` +1, `SKT_BURST_3`의 `SKILL_FINISH`에서 확정·즉시 적용. B3 AP 140/현 정의 성장 5★ 해금, 스킬 Lv.1–5 모두 동일 1턴, 앞선 회복 및 CT 강화 레벨과 별개다. 공식 캐릭터는 지속성이며 관련 원본의 `ALL`에 시전자 제외는 없지만, 속성 변형(현재 유효 속성 대 기본 속성)과 사망 아군 처리의 실제 게임 경계는 별도다. 기존 `element_is target earth`는 현재 유효 속성 조회이며, 동적 CT 감소가 생기더라도 팀 전체/모든 스킬로 넓히지 않는다. 대조 테스트는 S2 일반/B2/B3, 성장 4★/5★, 지원 속성 아군과 비지속성 아군, CT가 남은 서로 다른 궁극기를 나눈다. GV 1.11.801의 캐릭터 효과(`20…`/`27…`) 중 `BT_COOL3_CHARGE`의 아군 대상은 위 아나키·레조넌스 이한별 두 건이었다. 개인/적 대상 또는 단일 고정 SKILL에 이미 연결된 효과 전체를 이번 범위로 재분류하지 않는다.

- 현재 `(ultimate SKILL)`은 메타데이터를 `BattleUnit.UltimateSkill`에 제공하고 `raise_ultimate_cooldown`은 수신자별 그 ID를 해석한다. `lower_cooldown SKILL`은 정적 ID, `lower_all_cooldowns`는 전체 대상 스킬이어서 대안이 아니다. `(slot N)`은 가이드상 표시·자동선택 메타데이터이며 보편적인 동적 효과 operand가 아니다. 아나키 실제 정의의 `love-and-freedom`을 아군 모두에게 하드코딩하거나, 궁극기를 S3 숫자로 가정하지 않는다. 기존 데이터 조회·쿨타임 상하한 및 스킬 ID 검증을 재사용한다.
- **후속 계약 검증**: 아나키와 함께 서로 다른 궁극기 ID를 가진 아군, 궁극기 미정의 아군, 준비 완료/양수 CT를 각각 구성한다. 일반 S1/S2, 다른 S3의 CT가 바뀌지 않고 정확히 참가자 공격 완료 후 각 현재 궁극기에만 적용되는지 확인한다. 슬롯까지 일반화하는 경우 메타데이터와 현재 형태/대체 슬롯의 어느 식별자를 참조할지 명시하고, 없음/중복/사용 불가 슬롯 처리와 폼 전환을 분리해서 검증한다. 정적 슬롯 재사용이 충분한 다른 기존 CT 구현은 이 인계만으로 바꾸지 않는다.

## 3. 실행 중 해석된 상성

| D7 대상 | 원본과 수치 | 발동·대상 |
| --- | --- | --- |
| OPB-talisman-tacticians-charm [전술가](https://outerpedia.com/equipment/tacticians-charm) | `BID_OOPART_AP_4_01` 10 AP, `…AP_5_01` 15 AP, `…AP_6_01` 20 AP, 6★ +10 행에서 30 AP로 **교체** | `SKILL_START` / `ATTACKER_ELEMENT_WIN`; `ME` 착용자 AP. 확정, 즉시, `SKT_ALL` |
| OPB-talisman-sages-advantage [현자](https://outerpedia.com/equipment/sages-charm) | `BID_OOPART_CP_4_04` 5 CP, `…CP_5_04` 7 CP, `…CP_6_04` 10 CP | 위와 같은 원본 발동, `ME`로부터 팀 CP 1회 연산 후보. 별도 6★ +10 `BID_OOPART_CP_6_04_lv10`은 공격 대상군의 광역 WG +1로, 기존 WG 기능을 유지하고 CP 양에 합산하지 않음 |

- [#119 공격 상성](https://github.com/0xc0deab1e/BattleLab/pull/119)은 `(element_advantage ATTACKER TARGET)`과 피해 계산 모두에서 **현재** 공격자/대상 유효 속성과 활성 강제 우위로 상성 배율을 계산한다. 따라서 전체 상성 로직을 새로 만들 필요가 없으며, 위 조건 자체를 ‘정적 상성만 지원’이라고 설명하면 부정확하다. 그러나 [EffectEvaluator.fs](../src/BattleLab.Engine/EffectEvaluator.fs)의 해당 조건은 상태 재조회이지 원인 공격의 선택/해석 스냅샷이 아니다. `skill_used`로 수신자/대상 선택이 없는 비공격·체인 개시를 공격 취급하거나, `attack_hit`에서만 지급해 원본 `SKILL_START`를 사후/명중 조건으로 바꾸지 않는다. 멀티 타깃 자격(입력 대상·하나라도 우위·대상별), 미스/면역, AP 비용 선후, 협공/반격/체인 지급, 강제 우위가 장비 조건에도 포함되는지는 원본 플래그와 공개 문구만으로 확정되지 않는다.
- 관련 체인 **린**(`2000019_chain_1_1`, chain-passive `1904`, 실제 참가 `1905/1906`): [공개 문구](https://outerpedia.com/characters/rin)는 Companion 자신의 체인에 항상 상성 우위를 명시하지만 고정 효과 목록에서 해당 ID 본문을 찾지 못했다. **코어 융합 스노우**(`2700003_chain_1_1`, `355/356`): [공개 문구](https://outerpedia.com/characters/core-fusion-snow)와 원본 `BT_DMG_ELEMENT_SUPERIORITY`가 일치한다. 자신, 확정, 공중/지상 Companion 참가의 `CHAIN_STRIKER_START`, 해당 행동 `ON_SKILL_FINISH`에서 종료, 별도 레벨 수치 없음. 스피드 기반 피해와 미확정 클립 선택은 별도 문제다. 둘 다 상시 우위 상태로 근사해서 후속 행동이나 상대 공격에 누출하지 않는다.
- **후속 계약 검증**: 자연 우위/열위·강제 우위·중립·광역 혼합 편성에서 원인 행동/대상별 해석 정보와 지급량을 비교한다. 스카디의 기존 강제 우위를 양성 대조로 사용하고, 비공격/실패/자동 행동을 별도 군으로 둔다. 중복 클립 또는 대상에 의한 중복 팀 CP를 검사한다. 이미 확인된 방어/피해 배율과 현자 WG 조건은 회귀로 고정하되, 미확정 장비 지급 순서를 기대값으로 잠그지 않는다. 두 체인 상성 사례는 참가 공격 전후에 별도 일반기/후속기를 배치해 우위 범위를 구별한다.

합성 테스트는 기존 Native/WASM 동일 입력 비교를 이용하고 관측이 필요한 경계는 [D7 실험 6·7](OUTERPLANE_D7_FOLLOWUP.md)의 게임 버전·편성·장비·행동 순서를 그대로 고정한 표본으로 승격한다. 새 관측 관리 체계가 필요하지 않다.
