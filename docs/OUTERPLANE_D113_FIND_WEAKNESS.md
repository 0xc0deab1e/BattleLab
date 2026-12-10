# OUTERPLANE D11.3: Find Weakness 공통 피해율

[C8.3 #158](https://github.com/0xc0deab1e/BattleLab/pull/158)의 상태 `damage_rate_modifier`를 사용한다. [D9](OUTERPLANE_D9_C7_CONTENT.md)의 7종·119개 정수 피해 요청에 있던 로컬 +500‰만 제거하고, 같은 원본 기여를 기존 Find Weakness 상태에 한 번 선언했다. 장비·레벨·버스트·관통력·반응에 관련된 나머지 설정은 유지했다.

- [GV 1.11.801 효과 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json)의 `BT_DMG_TARGET_BREAK`, `SKT_ALL`, `OAT_RATE 500`, `MY_TEAM`, 턴 종료 2턴에 따라 상태를 보유한 현재 피해 실행자가 활성 Break 대상에게 만드는 각 정수 피해 요청에 +500‰를 가산한다. 해당 실행자의 스킬에 로컬 연결이 필요 없다.
- 다이안·비엘라·이터널·시그마·이한별의 기존 체인 부여 위치·생존 대상·공격과 WG 순서·수명은 그대로다. 달리아·엡실론의 원본 시작/공개 설명 공격 후 충돌로 인한 자체 부여 보류도 변경하지 않는다.
- 동일 상태는 C8.3에서 한 번 평가되며 두 겹의 로컬/공통 피해율이 없다. 비정량 접촉, 고정 피해, DoT 등의 적용 범위 및 서로 다른 원본 부여의 실제 중첩은 확인하지 않았다.
- [기존 등록 회귀](../content/packs/outerplane/scenarios/d9-find-weakness.battle)에서 기존 연결 달리아의 같은 대상 피해를 유지하면서 새로 지원되는 두 아군 공격의 활성 Break 대상 손실이 각각 100→150으로 바뀐다. 같은 공격의 일반 대상 피해는 유지한다. 이 입력은 기존 Native/WASM 비교 경로에 포함되어 있다.
