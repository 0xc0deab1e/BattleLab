# 포르투나 (2000107)

공개 데이터: GV1.11.801. [한국어 도감](https://kr.outerpedia.com/characters/fortuna) 및 [계수·클립](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json), [효과](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json), [성장](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json), [전용장비](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json).
[공식 업데이트 공지](https://annoucements.outerplane.major7.kr/2026/01/26/pn/).
수동 입력은 최대 기본치와 진화 보상. 계정 Import는 공식 ID 및 세 스킬을 독립 매핑한다. 실전 관측은 아니다.

## 구현과 검증
- `execution-of-discipline` (10701) 원본 단계 계수 1250/1350/1350/1500/1500‰; CT 0/0/0/0/0.
- `virtuss-due` (10702) 원본 단계 계수 1800/1900/2050/2050/2050‰; CT 4/4/4/3/3.
- `fate-of-the-traitor` (10703) 원본 단계 계수 2360/2460/2460/2460/2460‰; CT 5/5/4/4/4.
- S3의 약화 인스턴스당 피해율 +200‰, 감속 대상 빙결·출혈과 자체 출혈 대상 후속타. B3 광역+추가턴.

## 미구현·미확인
- **WG·CP·체인·연계 실행**: WG·CP 변화와 체인 스킬은 전투 계약에 포함되지 않는다.
- **DoT 계열 면역/증감·기존 부여 동적 교체**: D15에서 전용장비의 두 출혈 보정을 분리해 반영했다. S3 후속타의 자체 출혈 판정 및 비정수 피해 경계는 이번 작업에서 변경하지 않았다.
- **전용장비의 대상 속성별 수치**: 전용장비 주옵션의 화속 대상 효과 적중은 지원하지 않는다.

## GV 1.11.801 협공 보완

- [원본 스킬 10709/10710](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json)의 지상·공중 타격 구성과 단계별 계수가 일치합니다. 별도 협공 스킬의 Lv.1~5 계수는 1000/1070/1100/1150/1200‰입니다. 부가 효과: 대상에게 60% 확률로 2턴 출혈.
- 수동 시나리오에서 협공 스킬 레벨을 명시할 수 있습니다. 계정 Import는 일반 3슬롯 레벨만 읽으므로 협공은 별도 입력이 없으면 Lv.1로 실행합니다. 실제 계정의 협공 강화값 상속은 확인하지 않았습니다.

## D15 전용장비

원본 `BID_CEQUIP_2000107`은 `MY_TEAM / SKT_ALL / TARGET_HAS_BUFF=3`에 해당하는 일반 출혈 표적에 피해율 +500‰를 준다. 지급받은 아군이 실제 정수 공격 요청을 만들 때 활성 일반 출혈 계열을 조회한다. 타 부여자의 일반 출혈은 포함하고 영원한 출혈·독은 제외한다. `BID_CEQUIP_2000107_ADD`는 +10에서 별도로 적용하는 `BT_BLEED_ENHANCE` +50%로, 살아 있는 장비 소유자의 진영이 적에게 가하는 일반 출혈 피해를 증폭한다. 같은 장비의 정규 ID·+10 별칭을 동시에 넣어도 각 효과는 한 번만 부여한다. 복수 착용자의 DoT 합성, 장비 소유자 사망/후발 진입 시 기본 팀 효과의 수명은 실측하지 않았다.
