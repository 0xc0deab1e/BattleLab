# OUTERPLANE D13: 전용장비 정적 스탯

[D12 잔여 사례](OUTERPLANE_D12_EQUIPMENT_EXCEPTIONS.md#남은-제약) 중 여섯 종을 C8.5의 `equipment_family`로 연결했다. 기존 전투 효과와 Import 매핑은 바꾸지 않았다. 별도 [페스케트 변경 #162](https://github.com/0xc0deab1e/BattleLab/pull/162)는 포함하지 않는다.

근거: 고정 GV 1.11.801 [장비·강화 목록](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json), [장비 효과](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json). 원본의 기본 패시브 항목은 장비 기본 ID 착용 단계인 DSL 0으로, `level:10, isAdd:true`는 기존 기본 효과를 유지하는 +10 추가 효과로 대응한다. 아래 회귀는 합성 스탯이며 실게임 측정은 아니다.

| 캐릭터 | 원본 장비 / 정적 패시브 | 최소 강화 | 수동 스탯 보정 |
| --- | --- | ---: | --- |
| 오메가 나쟈 | `2000102` / `BID_CEQUIP_2000102_2` | 0 | 최대 HP +35% |
| 그노시스 도미네 | `2000112` / `BID_CEQUIP_2000112_ADD` | 10 | 방어력 +25% |
| 크리스티나 | `2000061` / `BID_CEQUIP_2000061_ADD` | 10 | 최대 HP +35% |
| 모나드 에바 | `2000084` / `BID_CEQUIP_2000084_ADD` | 10 | 방어력 +20% |
| 데미우르고스 드레이칸 | `2000063` / `BID_CEQUIP_2000063_ADD` | 10 | 최대 HP +35% |
| 캐런 | `2000089` / `BID_CEQUIP_2000089_ADD` | 10 | 방어력 +20% |

여섯 건 모두 같은 정적 효과를 기본 ID와 기존 강화 별칭 중 하나만 입력하거나 동시에 입력해도 한 번만 계산한다. 오메가 나쟈의 기본 정적 HP는 +10에서 교체되지 않으며, 나머지 다섯 종의 정적 효과는 +10 미만에서 발동하지 않는다. 조립 경로의 최종 스탯은 장비 효과를 재가산하지 않는다. 독립적인 팀 스탯 및 전투 트리거는 기존 동작을 그대로 유지한다.

**정적 스탯 예외 6건 해결, 통합 `OPB-ee-rank-stages` 1건 부분 개선.** 장비 계열 밖의 미확인 스탯·현장 관측, 팀 범위 효과와 별도 장비 규칙은 이 변경으로 해결되지 않는다.

## 검증

- 기존 장비 구성 비교에서 오메가 나쟈의 별칭 단독 예외를 제거했다.
- 여섯 종의 실제 전투 초기화 결과를 장비 없음·기본·명시 +0/+9/+10·별칭·동시 입력에서 비교한다. 수동 경로에서는 최대 HP와 초기 HP의 동일 배율 내림, 방어력과 강화 문턱을 확인하고, 조립 경로에서는 조립된 최대 HP·초기 HP·방어력을 재보정하지 않는지 검증한다.
- [등록된 대표 시나리오](../content/packs/outerplane/scenarios/d13-equipment-families.battle)로 오메가 나쟈·그노시스 도미네의 전투 상태를 기존 콘텐츠 라이브러리의 Native/WASM 경로에서 비교한다.
