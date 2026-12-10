# 오메가 나쟈 (2000102)

공개 데이터: GV1.11.801. [한국어 도감](https://kr.outerpedia.com/characters/omega-nadja) 및 [계수·클립](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json), [효과](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json), [성장](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json), [전용장비](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json).
[공식 업데이트 공지](https://annoucements.outerplane.major7.kr/2026/11/02/1103pne/).
수동 입력은 최대 기본치와 진화 보상. 계정 Import는 공식 ID 및 세 스킬을 독립 매핑한다. 실전 관측은 아니다.

## 구현과 검증
- `feeding-frenzy` (10201) 원본 단계 계수 1000/1100/1100/1100/1100‰; CT 0/0/0/0/0.
- `species-extinction-protocol` (10202) 원본 단계 계수 770/870/870/870/970‰; CT 3/3/2/2/2.
- `end-of-protoform` (10203) 원본 단계 계수 900/1000/1000/1100/1100‰; CT 5/5/4/4/4.
- 감염 상대 정량 타격 시 자체 턴의 선택 공격에 한해 S2 광역 후속기를 예약한다. S3 최대 HP 기반 광역·도발·보스 HP 8% 고정 피해, 실드와 최속 상대 감염. 4성 명속과 최속 적 입장 감염, 6성 감염 적 자체 강화 감쇠가 2턴.

## 미구현·미확인
- **WG·CP·체인·연계 실행**: WG·CP 변화와 체인 스킬은 전투 계약에 포함되지 않는다.
- **공격 문맥 조건부 피해 절감**: 실드 보유 아군 30% 피해 경감과 감염 적의 DoT 제외 피해 감소, 6성 감염 대상 +50% 팀 조건은 일반 공격 문맥을 보존하며 적용할 수 없다.
- **공개 원본과 게임 표현 의미 추가 확인**: 감염 턴 시작의 상대 진영 약화 시간 단축은 상태 보유자와 시전자 팀 문맥을 동시에 검증하지 못해 제외했다. S2 공격 후 −50%p는 살아 있는 감염 적에 적용한다.
- **전용장비의 대상 속성별 수치**: 명속 대상 피해 감소 주옵션 미지원.

## GV 1.11.801 협공 보완

- [원본 스킬 10209/10210](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json)의 지상·공중 타격 구성과 단계별 계수가 일치합니다. 별도 협공 스킬의 Lv.1~5 계수는 1000/1020/1100/1150/1200‰입니다. 부가 효과: 자기 최대 HP×200‰를 공격 기준으로 쓰며, 50% 확률로 대상에게 1턴 속도 감소.
- 수동 시나리오에서 협공 스킬 레벨을 명시할 수 있습니다. 계정 Import는 일반 3슬롯 레벨만 읽으므로 협공은 별도 입력이 없으면 Lv.1로 실행합니다. 실제 계정의 협공 강화값 상속은 확인하지 않았습니다.

- 전용장비 조립 경계: 이미 계정 스탯에 들어간 장비 효과는 수동 스탯 시나리오에만 가산합니다. 상태·타격·반응·AP 같은 전투 효과는 기존 장비 조건을 유지합니다. 효과 적중 +100%는 정액 +100이 아니라 비율 보정입니다. 최대 HP +35%는 기본 장비 키에서 한 번만 적용합니다. D12에서 명시 +10과 기존 +10 별칭 모두 팀 지속 피해 경감을 켜고 수동 적중을 중복 적용하지 않습니다. 초기 최대 HP는 여전히 기본 키에만 연결되므로 수동 별칭 단독은 HP +35%를 받지 않습니다. 수동 +10은 기본 키에 강화 단계를 지정하거나 기존 기본 및 +10 키를 함께 지정합니다. [GV 1.11.801 조립 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/solver/ee-passives.json).
