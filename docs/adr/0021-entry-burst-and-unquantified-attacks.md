# ADR-0021 · 입장, 버스트와 비정량 공격

- 상태 Accepted
- 결정일 2026-12-03 KST
- 관련 기록 [ADR-0009](0009-damage-pipeline.md), [ADR-0013](0013-validated-stepped-simulation.md), [ADR-0015](0015-runtime-protocol-and-handles.md), [ADR-0020](0020-content-library-registration.md)

`Scenario.prepare`는 최초 턴 획득 전 0번 실행 경계에서 참가 순서대로 입장 사건을 발생시키고 초기 반응을 정산한다. 준비 및 일괄 결과에 입장 사건을 보존한다. 단계별 실행은 준비된 상태에서 진행하며 결정 제출이나 분기 생성 때 다시 입장하지 않는다.

버스트 단계는 기존 스킬 ID를 유지하는 행동 선택의 일부다. 대상 계약은 스킬 ID와 단계별로 캡처해 제출 검증에 사용한다. 유효한 대상과 AP를 확인한 뒤 선언된 한 번의 비용을 소비한다. 트리거에 의한 일반 스킬 호출은 단계 0의 계약을 현재 상태에서 평가한다. 스킬 강화와 해금이 적용된 스킬 위에 버스트 변경을 순서대로 겹친다. 상위 단계에서 같은 효과 ID를 덮어쓰면 기존 실행 위치를 유지한다. 숫자 표현 한도 외의 게임 AP 상한, 기본 공격의 묵시적 AP 수급, 자동 버스트 선택은 정의하지 않았다.

피해 계수가 없는 공격은 `UnquantifiedAttackHit`으로 기록한다. 일반 공격 접촉을 구독하는 트리거는 이를 실제 피해 공격의 적중과 함께 구독할 수 있다. `(attack_contact roll_critical (critical_rate 20%))`는 유효 치명 확률에 그 접촉의 스킬 보정을 더하고 0~100%로 제한한다. 각 접촉은 기존 시드·확률 분기 경로에서 한 번만 판정한다. 모든 리스너는 같은 사건에서 `event_critical`을 읽는다. 0%와 100%는 난수 스트림을 소비하지 않는다.

기존 `attack_contact`는 판정 없이 발행한다. 치명 접촉은 `AttackHit`, HP 변경, 피해 적용, 피해 인터셉터를 실행하지 않는다. 치명 접촉은 별도 확률 판정 식별자를 사용하므로 정량 피해 ID와 기존 두 종류의 RNG 계약을 보존한다. `roll_critical` 뒤에 `prevent_counter` 또는 `prevent_responses`를 함께 지정할 수 있다. [노아 스킬 근거](https://kr.outerpedia.com/characters/noa)

엔진에서 일반 접촉은 기존 3필드 `UnquantifiedAttackHit`, 치명 판정을 선택한 접촉은 `CriticalAttackContact`로 기록한다. 두 사건 모두 같은 `attack_contact` 트리거와 응답 차단 규칙을 사용한다. Runtime은 양쪽을 `unquantified_attack_hit`로 내보내고, 치명 판정을 실행한 경우에만 `critical`을 포함한다.
