# 쿠로 (2000079)

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/kuro.battle)와 [등록 메타데이터](../registrations/kuro.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

## 근거 및 적용

- https://kr.outerpedia.com/characters/kuro
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json

- 원본 재배포 없이 GV1.11.801 수치·클립을 대조. 수동 기본 능력치는 최대 레벨 기본값 + 진화이며, 조립 스탯이나 게임 실측이 아닙니다. 공유 성장/장비 스탯을 적용할 때 수동과 계정 조립에서 중복 보정되지 않게 분리합니다.
- 세부 효과를 확인할 수 있는 공식 명세는 확보하지 못해, 도감과 고정 원본의 일치 범위를 채택했습니다.
- S1 단계별 표식과 약화 보유 상대 고정 피해, 버스트 피해율·조건별 고정 피해 및 S3 초기화를 구현했습니다. S2 10% 즉시 부활은 실제 사망 반응·쿨타임을 사용하고, 적 전체 단계별 게이지 감소와 최고 공격력 대상 고정 피해는 원본을 따라 적용합니다. 공격 적중에 약화가 이미 있는 경우 팀 피해 +10/12/15%를 행동당 한 번, 최대 3중첩으로 적용합니다.
- S3는 공용 공격·방어·속도·치명 확률 쌍에 한해 강화 역전, 기간 연장, 약화가 전혀 없는 대상에 고정 피해를 지원합니다. 4/6성 아군 효과 적중, 6성 AP, 장비 +10 S1 게이지를 반영했습니다.

## 계수 및 기준

- S1 (7901): 1250/1350/1350/1450/1550‰; 클립 [(100, 1), (200, 1), (200, 1), (500, 1)].
- S1 B1 (7919): 1250/1350/1350/1450/1550‰; 클립 [(100, 1), (200, 1), (200, 1), (500, 1)].
- S1 B2 (7920): 1250/1350/1350/1450/1550‰; 클립 [(100, 1), (200, 1), (200, 1), (500, 1)].
- S1 B3 (7921): 1250/1350/1350/1450/1550‰; 클립 [(100, 1), (200, 1), (200, 1), (500, 1)].
- S3 (7903): 1180/1280/1280/1430/1430‰; 클립 [(75, 4), (75, 4), (100, 4)].

## 미지원 / 자료 제한

- **임의 능력치 강화 역전 및 S3 고정 피해 트리거** (buff-inversion-generic): 등록 상태 ID 쌍만 지원. 해제 가능한 능력치 감소만 집계하는 selector가 없어 약화가 전혀 없는 대상에만 고정 피해.
- **표식에 의한 타 캐릭터 피해/명중 상호작용** (marking-generic): 표식 부여는 적용하지만 상대 표식이 공격 계산에 주는 공용 부수효과는 없음.
- **S2 특수 그룹과 팀 중첩 시점** (proc-boundary): 원본 추가 그룹 26의 효과/시점과 광역에서 처치·약화·표식이 한꺼번에 생길 때 게임의 중첩 횟수 미검증.
- **암속 상대 장비 주옵션** (equipment-target-stat): 대상 속성별 장비 효과 적중 값 및 합산 경계를 확인하지 못했습니다.
- **WG/체인** (chain-wg-cp): 약점 게이지와 체인 기술 및 CP는 실행하지 않습니다.

- 전용장비 조립 경계: 장비 효과 적중 +100%는 수동 입력에만 더합니다. 기본 키로는 보정이 활성화된 강화 단계 1 이상을 나타냅니다. D12에서 기본 키의 명시 +10과 기존 +10 별칭을 동치로 구성하며 동시에 입력해도 동일 트리거를 한 번만 적용합니다. [GV 1.11.801 조립 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/solver/ee-passives.json).
