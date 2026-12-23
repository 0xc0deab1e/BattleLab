# OUTERPLANE D11.1: 표식 체인 역할 (부분)

기준 BattleLab `85f0d461`, [C8.1 #153](https://github.com/0xc0deab1e/BattleLab/pull/153). GV 1.11.801 [피해/상태 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json)에서 아래 다섯 체인 효과는 같은 `BT_MARKING`, `ENEMY`, `createRate: 1000`, `CHAIN_STRIKER_FINISH`, `ON_TURN_END` 2턴이다.

| Companion | 역할 효과 ID | 설명 |
| --- | --- | --- |
| 릴리 | `2000011_chain_1_1` | [도감](https://outerpedia.com/characters/lily) |
| 메로 | `2000040_chain_1_1` | [한글 도감](https://kr.outerpedia.com/characters/mero): 대상 한 명 |
| 모나드 요타 | `2000111_chain_1_1` | [공식 출시 패치](https://annoucements.outerplane.major7.kr/2026/01/26/260127_update_kr/) |
| 페스케트 | `2000041_chain_1_1` | [도감](https://outerpedia.com/characters/pesketh) |
| 타마라 | `2000060_chain_1_1` | [도감](https://outerpedia.com/characters/tamara) |

릴리 S1 `2000011_1_1`과 체인 `2000011_chain_1_1`은 GV 1.11.801의 같은 `BT_MARKING` 디버프다. 두 정의 모두 적에게 부여하며 툴팁 36, 최대 1스택, 보유자 턴 종료 기준 2턴이다. S1의 발동률 30/40/50%와 체인 종료 후 발동 조건은 각 스킬에서 유지한다.

[고정 분석의 피해 공식](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/docs/specs/damage-formula.md)은 수신자의 표식을 조회해 방어 및 합산 피해율 이후, 속성·빗나감·최종 감소 이전에 1150‰를 곱한다. `outerplane-chain-marked`가 이 배율을 선언한다. 일반 단일·광역·협공·체인의 정량 공격은 각 피격자의 현재 상태를 공통 정산한다. 표식 적용 전 타격은 당시 상태로 정산하며 해제와 보유자 사망으로 제거된다. 수동 대상과 WG·피격 반응은 실제 접촉을 따른다. 고정 피해와 DoT는 각자의 피해 공식을 사용한다.

- 다섯 Companion은 체인 참가 공격과 WG 정산 뒤에 생존 적과 실제 접촉이 각각 한 명이면 그 적에게 표식을 시도한다. 면역과 저항은 해당 스킬의 기존 부여 계약을 따른다.
- 여러 표식의 부여·교체 순서와 다중 접촉 시 체인 부여 대상은 [#363](https://github.com/0xc0deab1e/BattleLab/issues/363)에 남긴다. 수치는 원본 분석과 합성 검증을 근거로 한다.

[기존 콘텐츠 라이브러리 합성 시나리오](../content/packs/outerplane/scenarios/d11-marked-role.battle)는 릴리 부여 후 모나드 요타 피해 1150을 확인한다. Native 집중 회귀는 다섯 부여자, 면역, 복수 접촉, 선택 공격 Lv.1–5의 지정 대상 보존, 표식 유무별 피해·WG·반응 귀속을 별도로 검증한다.
