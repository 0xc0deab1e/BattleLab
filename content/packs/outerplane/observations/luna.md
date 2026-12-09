# 루나 (2000103)

공개 데이터: GV1.11.801. [한국어 도감](https://kr.outerpedia.com/characters/luna) 및 [계수·클립](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json), [효과](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json), [성장](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json), [전용장비](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json).
[공식 업데이트 공지](https://annoucements.outerplane.major7.kr/2026/05/18/0519pne/).
수동 입력은 최대 기본치와 진화 보상. 계정 Import는 공식 ID 및 세 스킬을 독립 매핑한다. 실전 관측은 아니다.

## 구현과 검증
- `moonlight-slash` (10301) 원본 단계 계수 1150/1250/1250/1350/1450‰; CT 0/0/0/0/0.
- `heros-emergence` (10302) 원본 단계 계수 0/0/0/0/0‰; CT 3/2/2/2/2.
- `someday-i-will-reach-the-moon` (10303) 원본 단계 계수 1220/1320/1320/1320/1320‰; CT 6/6/6/5/5.
- S1 보호막 유무에 따라 부가 슬라이스 및 최고 공격력 아군 협공 확률 변경; B1/2 확정 1인, B3 2인 협공.
- S2 팀 약화 1→2개 해제와 최대 HP 15% 실드 2→3턴, Lv5 자기 제외 게이지 +30%p. S3 강화 불가 3턴과 Lv5 저항 무시.

## 미구현·미확인
- **WG·CP·체인·연계 실행**: WG·CP 변화와 체인 스킬은 전투 계약에 포함되지 않는다.
- **대상의 속성별 편성 HP 보정**: 전용장비 +10 수속 아군 최대 HP +30% 중 자기 수동값만 반영한다. 속성이 지정된 아군에 대한 편성 HP 오라는 현 DSL에서 지원하지 않는다.
- **캐릭터별 협공 클립·협공 정책**: 협공의 자체 클립·자기 실드와 장비의 협공 WG 증가를 모델링하지 않는다.
- **서로 다른 스택 해제·지속 정책**: 보유 실드 연계 추가 공격의 타격 슬라이스를 확인한 합산 클립으로 처리했다. 별도 반응/독립 피해로는 정산하지 않는다.
- **전용장비의 대상 속성별 수치**: 화속 상대 받는 피해 전용장비 주옵션은 미지원이다.

## GV 1.11.801 협공 보완

- [원본 스킬 10309/10310](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json)의 지상·공중 타격 구성과 단계별 계수가 일치합니다. 별도 협공 스킬의 Lv.1~5 계수는 1000/1030/1100/1150/1200‰입니다. 부가 효과: 시전자 최대 HP 15%의 1턴 실드.
- 수동 시나리오에서 협공 스킬 레벨을 명시할 수 있습니다. 계정 Import는 일반 3슬롯 레벨만 읽으므로 협공은 별도 입력이 없으면 Lv.1로 실행합니다. 실제 계정의 협공 강화값 상속은 확인하지 않았습니다.
