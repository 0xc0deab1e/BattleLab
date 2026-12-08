# 레조넌스 이한별 (2700021)

## 근거와 적용 범위
- https://annoucements.outerplane.major7.kr/2026/11/16/11-2026-update-preview/
- https://kr.outerpedia.com/characters/resonance-hanbyul-lee
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

- S1 최대 HP 비례와 최고 공격력 협공 요청·아군 게이지, S2 해제·면역·중첩 저항·버스트 회복, S3 반응 차단·저항 무시 게이지/강화 불가, 성장 및 장비 발동
- 고정 원본 최대 기본 수치에 진화 보상을 더한 수동 참조값. 실제 계정 조립값과 게임 재현은 확인하지 않았다.
- 공식과 원본에서 S3 효과 전부 저항 무시. 장비 주기는 전투 엔진 소유자 턴 경계로 표현한다. 원본 S3 계수 1280/1380/1380/1580/1580‰와 HP 환산 225‰는 보호 접촉과 결합할 수 없어 적용하지 않았다.

## 제한
- chain-wg: 체인·협공 전용 클립·보조/약점 게이지 (체인·WG 정산과 별도 지원 행동 계약).
- equipment-main-stat: 게임 내 장비 주옵션 및 계정 합산과의 동치 (장비 수치 조립·관측).
- generic-buff-steal: S3 최고 공격력 적 강화 2개 강탈 및 협공 시 강화 강탈 (이름을 모르는 강화 효과 개수 기반 이전).
- protected-quantified-hit: S3 정량 HP 비례 타격과 반응 차단의 동시 실행 (정량 타격과 적 반응 억제 결합).
- dynamic-ultimate-cooldown: B3 지속성 아군 각자의 필살기 쿨타임 감소 (대상 필살기 ID를 런타임으로 발견해 감소).

## 회귀
- S2 Lv5 B2가 아군 전체를 회복하고 2턴 면역을 부여한다.
