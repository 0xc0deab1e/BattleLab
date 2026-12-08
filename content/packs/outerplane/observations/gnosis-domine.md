# 그노시스 도미네 (2000112)

공개 데이터: GV1.11.801. [한국어 도감](https://kr.outerpedia.com/characters/gnosis-domine) 및 [계수·클립](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json), [효과](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json), [성장](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json), [전용장비](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json).
[공식 업데이트 공지](https://annoucements.outerplane.major7.kr/2026/08/25/steampack/).
수동 입력은 최대 기본치와 진화 보상. 계정 Import는 공식 ID 및 세 스킬을 독립 매핑한다. 실전 관측은 아니다.

## 구현과 검증
- `fading-light` (11201) 원본 단계 계수 1400/1500/1600/1600/1700‰; CT 0/0/0/0/0.
- `will-of-the-shattered-world` (11202) 원본 단계 계수 1100/1200/1200/1300/1400‰; CT 4/4/3/3/3.
- `return-to-origin` (11203) 원본 단계 계수 1930/2030/2030/2130/2130‰; CT 5/5/4/4/4.
- 공격 스케일 DEF 130%와 독립 최대 HP 고정 피해, 행동 완료 스택, S3 보스 피해/관통 및 적 자동응답 차단과 적 관통 감소, B3 S3 초기화와 추가턴. 고정 피해는 기존 정산의 additional_damage로 모델링한다.

## 미구현·미확인
- **WG·CP·체인·연계 실행**: WG·CP 변화와 체인 스킬은 전투 계약에 포함되지 않는다.
- **일반 버프 전이**: S1 한 개/버스트 두 개와 S3 모든 강화 전이는 상태 ID가 동적으로 정해지고 부여자와 임의 개수가 보존되어야 한다.
- **행동 게이지 증가량 역전**: 적 공간 왜곡의 관통 감소 부분만 반영한다. 게이지 증가 반전은 일반 양수 배율 수정자에 음수를 넣어 재현할 수 없다.
- **공격 문맥 조건부 피해 절감**: 자기 공간 왜곡은 기본기를 제외하고 제한된 적중 횟수만 피해를 줄여야 하므로 즉시 정밀히 재현하지 못한다.
- **캐릭터별 협공 클립·협공 정책**: 협공 전용 클립/고정 피해는 일반 기본기 대체와 다르다.
- **전용장비의 대상 속성별 수치**: 명속 대상 효과 적중 주옵션 미지원.
