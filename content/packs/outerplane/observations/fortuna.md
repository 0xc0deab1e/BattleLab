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
- **DoT 계열 면역/증감·기존 부여 동적 교체**: EE 피해 보정과 +10 아군 출혈 대미지 +50%는 조건부 팀/계열 정책이 없어서 제외. 타 출처 출혈 여부를 통합 조회하지 않으므로 현 S3 후속타의 출혈 조건은 포르투나의 자체 출혈에 한한다.
- **캐릭터별 협공 클립·협공 정책**: 협공 피해 클립 및 해당 협공의 별도 출혈 확률 60%는 지원하지 않는다.
- **전용장비의 대상 속성별 수치**: 전용장비 주옵션의 화속 대상 효과 적중은 지원하지 않는다.
