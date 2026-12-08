# 레조넌스 엘리제 (2700035)

## 근거와 적용 범위
- https://annoucements.outerplane.major7.kr/2026/09/21/0922pne/
- https://kr.outerpedia.com/characters/resonance-eliza
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

- 출혈과 폭발, 게이지·기절·버스트·침묵 면역·진 선혈의 영역·5/6성 및 양 장비 효과
- 고정 원본 최대 기본 수치에 진화 보상을 더한 수동 참조값. 실제 계정 조립값과 게임 재현은 확인하지 않았다.
- 상태 조건은 이 정의가 부여하는 두 출혈 ID를 검사한다. B3는 자신의 S2 쿨타임을 초기화하고 적 약화를 1턴 연장한다. S3의 150% 증가 설명은 남은 DoT 폭발 배율에 2500‰로 적용했다.

## 제한
- chain-wg: 체인·협공 전용 클립·보조/약점 게이지 (체인·WG 정산과 별도 지원 행동 계약).
- equipment-main-stat: 게임 내 장비 주옵션 및 계정 합산과의 동치 (장비 수치 조립·관측).
- dot-family-aura: 4성 출혈 효과 증폭, 다른 캐릭터가 만든 출혈에도 5성·행동 후 반응 적용 (출혈 가족 존재 조건과 대상 DoT 피해 배율/상한 조정).
- conditional-damage-cap: 진 선혈의 영역의 즉시 피해 5000 상한 (상태에 따른 피해 상한 수치/계층).
- protected-quantified-hit: +10 전용장비 아래 정량 타격과 적 반응 억제를 결합 (정량 타격과 적 반응 억제 결합).

## 회귀
- S2 Lv5 B2 피해 및 사전·사후 출혈 중첩과 게이지 감소를 검증한다.
