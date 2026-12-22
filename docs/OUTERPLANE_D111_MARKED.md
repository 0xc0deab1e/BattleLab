# OUTERPLANE D11.1: 표식 체인 역할 (부분)

기준 BattleLab `85f0d461`, [C8.1 #153](https://github.com/0xc0deab1e/BattleLab/pull/153). GV 1.11.801 [피해/상태 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json)에서 아래 다섯 체인 효과는 같은 `BT_MARKING`, `ENEMY`, `createRate: 1000`, `CHAIN_STRIKER_FINISH`, `ON_TURN_END` 2턴이다.

| Companion | 역할 효과 ID | 설명 |
| --- | --- | --- |
| 릴리 | `2000011_chain_1_1` | [도감](https://outerpedia.com/characters/lily) |
| 메로 | `2000040_chain_1_1` | [한글 도감](https://kr.outerpedia.com/characters/mero): 대상 한 명 |
| 모나드 요타 | `2000111_chain_1_1` | [공식 출시 패치](https://annoucements.outerplane.major7.kr/2026/01/26/260127_update_kr/) |
| 페스케트 | `2000041_chain_1_1` | [도감](https://outerpedia.com/characters/pesketh) |
| 타마라 | `2000060_chain_1_1` | [도감](https://outerpedia.com/characters/tamara) |

정수 피해 단계는 [고정 분석의 피해 공식](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/docs/specs/damage-formula.md)를 따른다. 표식은 방어 및 합산 피해율 이후, 속성/빗나감/최종 감소 이전의 별도 **1150‰ 곱셈**이다. 일반 `damage_rate` +150‰로 대체하지 않고 기존 `(marked)`를 사용한다. 이는 원본 분석과 합성 검증이며 새로운 인게임 실측이 아니다.

- 다섯 Companion은 체인 참가 공격/WG 이후 생존 적과 실제 접촉 기록이 모두 단일인 경우에만 해당 적에게 `outerplane-chain-marked`를 시도한다. 원본 발동률 100%와 저항/면역을 구분한다. 생존 적이 둘 이상이거나 처치된 타격을 포함해 실제 접촉이 둘 이상이면 수신자를 추측하지 않는다.
- 모나드 요타의 기존 정량 체인은 광역 분류를 유지하고, 적이 한 명 남아 있고 그 적이 이미 표식일 때 기존 피해 배율을 적용한다. 복수 대상은 공격 및 반응 순서를 바꾸지 않기 위해 기존 피해 요청을 유지한다. 자기 Companion 부여는 자기 공격 뒤이므로 그 타격에는 소급되지 않는다. 다른 네 캐릭터 체인의 미확인 피해/클립은 정량화하지 않았다.
- 페스케트의 선택 기본기 `wire-bind`는 수동 지정 대상(`chosen`)을 유지한다([#564](https://github.com/0xc0deab1e/BattleLab/issues/564)). 다른 적에게 표식이 있어도 공격을 옮기지 않는다. 실제 지정 대상에 표식이 있을 때만 기존 피해 배율을 적용하며, WG와 피격 반응도 지정 대상의 접촉·피해 사건을 따른다. 비선택 행동은 기존 경로다.
- 적용 범위는 이 두 소비 경로뿐이다. 릴리 S1을 포함한 기존 독립 표식 표지, 다른 공격/협공, 전역 아군 대상 강제, 복수 표식 우선순위, 다중 접촉의 체인 부여 대상 및 실제 예외/정산 시점은 추가 확인이 필요하다. 보류 블로커는 완료로 집계하지 않는다.

[기존 콘텐츠 라이브러리 합성 시나리오](../content/packs/outerplane/scenarios/d11-marked-role.battle)는 릴리 부여 후 모나드 요타 피해 1150을 확인한다. Native 집중 회귀는 다섯 부여자, 면역, 복수 접촉, 선택 공격 Lv.1–5의 지정 대상 보존, 표식 유무별 피해·WG·반응 귀속을 별도로 검증한다.
