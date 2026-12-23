# 풀장의 트릭스터 레지나 (2000085)

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/poolside-trickster-regina.battle)와 [등록 메타데이터](../registrations/poolside-trickster-regina.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

## 근거 및 적용

- https://kr.outerpedia.com/characters/poolside-trickster-regina
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json
- https://annoucements.outerplane.vagames.co.kr/2026/06/15/0616pne/

- 원본 재배포 없이 GV1.11.801 수치·클립을 대조. 수동 기본 능력치는 최대 레벨 기본값 + 진화이며, 조립 스탯이나 게임 실측이 아닙니다. 공유 성장/장비 스탯을 적용할 때 수동과 계정 조립에서 중복 보정되지 않게 분리합니다.
- S1 처치 소생 금지와 자기 선택 턴의 처치 추가 턴 60→75→100%. S2 기본 게이지, B1 전용 피해 보정, B2/3 공격 후 관통, B3 추가 턴. S3 계수는 같은 단일 미연결 원본 체인(유효 100‰ ×10)을 사용하며, 강화가 없는 대상에서 S2 쿨타임 감소 또는 초기화를 적용합니다.
- 아군이 전원 물 속성이면 공격력 +30%. 4성 피해율, 5성 자기 치명 확률과 AP, 6성 화속 공격 관통(단일 S2/S3), 전용장비 대상 공격력 비례 피해율 및 보스 적중 후 치명 피해 3회 누적을 모델링했습니다. S2 버스트 원본에 별도 클립의 후속타가 포함되어 있어 중복 호출하지 않습니다.

## 계수 및 기준

- S1 (8501): 830/930/930/1130/1130‰; 클립 [(250, 1), (150, 5)].
- S2 (8502): 2190/2290/2290/2490/2490‰; 클립 [(200, 1), (150, 1), (50, 3), (500, 1)].
- S2 B1 (8519): 2190/2290/2290/2490/2490‰; 클립 [(200, 1), (150, 1), (50, 3), (500, 1), (50, 4), (100, 1)].
- S2 B2 (8520): 2190/2290/2290/2490/2490‰; 클립 [(200, 1), (150, 1), (50, 3), (500, 1), (50, 4), (100, 1)].
- S2 B3 (8521): 2190/2290/2290/2490/2490‰; 클립 [(200, 1), (150, 1), (50, 3), (500, 1), (50, 4), (100, 1)].
- S3 (8503): 2750/2850/2850/3050/3050‰; 클립 [(100, 10)].

## S2 전체 강탈

- Lv1–4는 피해 뒤 전체 강탈을 시도한다. Lv5는 피해 전에 강탈하고 저항을 무시한다. 기존 강탈 면역과 상태 이전 제한은 유지한다.
- 기존 B0 클립의 선택 기준은 공격 전의 보스 여부 또는 강화 개수다. Lv5 선강탈로 새롭게 무강화가 되더라도 현재 모델에서 클립이 추가되지는 않는다. 이 판정 시점과 별도 추가 공격 사건의 실게임 동작은 미확인이다. 기존 버스트 클립을 중복 실행하지 않는다.

## 미지원 / 자료 제한

- **S2 기본의 강화 강탈 후 추가타** (conditional-linked-hit): 공개 원본 추가 클립은 보스 또는 공격 전 무강화 상대로 적용했습니다. 강탈 처리 후 무강화가 된 상대 및 별도 추가 공격의 이벤트 경계는 미지원입니다.
- **S3 쿨타임 조건의 해제 가능 강화 검사** (status-selector): 현재 강화 개수 검사로, 강화가 전혀 없을 때는 정확하나 해제 불가 강화만 있는 경우는 발동하지 않습니다.
- **S3 적 고유 자원 전체 감소** (generic-unique-resource): 다른 캐릭터의 개별 DSL 상태와 내부 자원을 일괄 식별할 수 없습니다.
- **6성 화속 대상 광역 관통/화속에게 받는 최종 피해 감소, 장비 화속 주옵션** (elemental-defense-policy): 광역 대상별 관통 및 피해 인터셉터 공격자 속성 조건과 장비 수치가 필요합니다.
- **WG/체인** (chain-wg-cp): 약점 게이지와 체인 기술 및 CP는 실행하지 않습니다.
