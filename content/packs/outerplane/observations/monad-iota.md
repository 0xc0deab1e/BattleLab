# 모나드 요타 (2000111)

공개 데이터: GV1.11.801. [한국어 도감](https://kr.outerpedia.com/characters/monad-iota) 및 [계수·클립](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json), [효과](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json), [성장](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json), [전용장비](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json).
[공식 업데이트 공지](https://annoucements.outerplane.major7.kr/2026/01/26/pn/).
수동 입력은 최대 기본치와 진화 보상. 계정 Import는 공식 ID 및 세 스킬을 독립 매핑한다. 실전 관측은 아니다.

## 구현과 검증
- `eradicate-creation` (11101) 원본 단계 계수 1300/1400/1400/1500/1500‰; CT 0/0/0/0/0.
- `descent-of-the-solar-deity` (11102) 원본 단계 계수 1445/1552/1552/1552/1552‰; CT 4/4/3/3/3.
- `code-ra` (11103) 원본 단계 계수 1466/1573/1680/1894/1894‰; CT 0/0/0/0/0.
- 검은 태양 5스택 선택 조건 및 전량 소모, S3의 다음 사용자 피해 +500‰ 최대 3회, 보스 관통 100%/일반 30%. 4성 암속 속도, 5성 AP/2협공, 6성 입장 자원·속도.

## 미구현·미확인
- **WG·CP·체인·연계 실행**: WG·CP 변화와 체인 스킬은 전투 계약에 포함되지 않는다.
- **캐릭터별 협공 클립·협공 정책**: 암속 협공의 전용 피해 +50%·WG 추가 및 보조 클립을 일반 협공 보정으로 넘길 수 없다.
- **군중제어 상호 배타·종료 시 경계**: 황금의 저주 1턴 행동 불가와 부여자 사망 종료는 적용한다. 수면·빙결·기절·석화와의 배타 처리 및 저주 적의 행동 턴 종료에 따른 공격·치명 피해 및 고유 저주 피해 보정은 관측과 더 세분한 계약이 필요하다.
- **전용장비의 대상 속성별 수치**: 명속 대상 효과 적중 주옵션은 지원하지 않는다.

## 정량 타격의 반응 억제 후속

S3 Lv.5에만 정량 피해와 적 반응 세 종류 억제를 함께 적용한다. Lv.1–4는 억제하지 않는다. [GV1.11.801 원본](https://github.com/Sevih/outerpedia/tree/44ddcafa295d97314524c1616aa380a490c68da6/data/generated), [BattleLab 피해 정책](../../../../docs/DSL_GUIDE.md). 합성 전투에서 검증했으며 인게임 정산 경계는 미확인이다.

## GV 1.11.801 협공 보완

- [원본 스킬 11109/11110](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json)의 지상·공중 타격 구성과 단계별 계수가 일치합니다. 별도 협공 스킬의 Lv.1~5 계수는 1000/1050/1100/1150/1200‰입니다. 부가 효과: 자신의 행동 게이지 +20%p. 요타의 S1이 부른 암속성 협공자만 피해율 +500‰이며 다른 협공자와 후속 행동에는 보정을 넘기지 않습니다.
- 수동 시나리오에서 협공 스킬 레벨을 명시할 수 있습니다. 계정 Import는 일반 3슬롯 레벨만 읽으므로 협공은 별도 입력이 없으면 Lv.1로 실행합니다. 실제 계정의 협공 강화값 상속은 확인하지 않았습니다.

## D11.1 체인 표식

GV 1.11.801 `2000111_chain_1_1`: 체인 공격 뒤 생존 적과 실제 접촉이 각각 1개일 때에만 2턴 표식을 시도합니다. 복수 접촉 수신자·복수 표식 우선순위는 미확인입니다. [적용/보류 및 피해 검증](../../../../docs/OUTERPLANE_D111_MARKED.md).
