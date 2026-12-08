# 프란시스카 (2000015)

## 근거

- https://annoucements.outerplane.vagames.co.kr/2026/06/01/0602pne/ (공식 밸런스 공지)
- https://kr.outerpedia.com/characters/francesca
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

## 반영

- S1은 일반/보스 별도 판정 출혈(85%→100%, 2턴, 저항 무시)과 출혈 상대 자기 게이지 +30%p. S2는 출혈 전용 증가 피해 +40%, 출혈 2턴·관통 1턴과 비버스트 별도 추가타 클립을 모델링했다. 기본 클립 도중 새로 부여한 출혈도 추가타 조건에 포함된다(원본 `selfMet`). 기본 클립의 +40% 피해율은 공격 계산 시점의 출혈을 사용한다. 버스트의 추가 1턴 출혈은 독립 인스턴스이며 B3는 게이지 대신 공격 증가 1턴과 추가 턴이다. S3는 공격 전 전체 강화 해제(면역 무시, 저항 판정 유지), 모든 출혈 종류의 각 활성 인스턴스를 공식 +50% 계수로 폭발시킨다. 현 엔진 폭발은 인스턴스당 1회 정산한다.

- 4/6성 단계의 8번 원본 성장 패시브, 6성 입장 AP +25 및 B2(3성)/B3(5성) 해금을 반영한다. 수동 모델의 기준 스탯에는 최대 기본치와 진화만 사용한다.

## 공격 계수 (‰)

- S1 원본 1501: [1500, 1600, 1700, 1800, 1800].
- S2 원본 1502: [1900, 2000, 2000, 2100, 2200].
- S3 원본 1503: [2500, 2500, 2600, 2700, 2800].
- B1 원본 1519: [1900, 2000, 2000, 2100, 2200].
- B2 원본 1520: [1900, 2000, 2000, 2100, 2200].
- B3 원본 1521: [1900, 2000, 2000, 2100, 2200].

## 미지원·가정

- **chain-wg**: 체인 스킬·약점 게이지·체인 전용 부가 효과
- **assist-clips**: 협공은 기본기 대체 모델; 원본 전용 계수·협공 부가 효과 미적용
- **dot-family-query**: 조건 판단은 해당 캐릭터의 두 출혈 ID에 한정되며 엔진에 출혈 종류 존재 판정은 없다. 폭발 동작은 출혈 종류 전체를 정산한다.
- **per-clip-hit-effects**: 원본 호출 지점은 첫 타격/세 번째 타격이지만 정수 클립은 단일 합산 정산 후 출혈을 적용한다. 애니메이션 스킵 클립은 별도 계산하지 않는다.
- **published-spec-conflict**: 6/2 공식 B1 설명은 출혈 지속 +1턴, 원본은 기존 2턴과 별도 1턴 출혈 효과 ID를 함께 준다. 모델은 원본의 두 독립 인스턴스를 유지한다.
