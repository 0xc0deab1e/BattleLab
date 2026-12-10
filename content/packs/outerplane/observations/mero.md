# 메로 (2000040)

## 근거

- https://kr.outerpedia.com/characters/mero
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

## 반영

- S1 확률형 최고 공격력 아군 협공, S2 아군 흡혈 20%·회복 사건을 표시한 뒤 아군 턴 종료 시 S2 CT −1·5레벨 자기 강화 연장, B1 방어 감소 및 B2/3 팀 행동 게이지 +20%p, B3 방어 감소 저항 무시. S3 선행 아군 공격 증가와 원본 발생 단계에 맞춘 반격(선행)·불사(후행).
- 흡혈은 정량 공격으로 실제 감소한 HP를 기반으로 처리하며, 실드만 감소하거나 비정량 접촉인 경우는 회복하지 않는다. 실제 게임의 흡혈 기준은 별도로 검증해야 한다.

- 4/6성 단계의 8번 원본 성장 패시브, 6성 입장 AP +25 및 B2(3성)/B3(5성) 해금을 반영한다. 수동 모델의 기준 스탯에는 최대 기본치와 진화만 사용한다.

## 공격 계수 (‰)

- S1 원본 4001: [1200, 1300, 1300, 1400, 1500].
- S2 원본 4002: [750, 850, 850, 1050, 1050].
- S3 원본 4003: [980, 1080, 1080, 1280, 1380].
- B1 원본 4019: [750, 850, 850, 1050, 1050].
- B2 원본 4020: [750, 850, 850, 1050, 1050].
- B3 원본 4021: [1012, 1112, 1112, 1312, 1312].

## 미지원·가정

- **chain-wg**: 체인 스킬·약점 게이지·체인 전용 부가 효과
- **assist-clips**: 협공은 기본기 대체 모델; 원본 전용 계수·협공 부가 효과 미적용
- **equipment-dynamic-source-aura**: 기본 장비는 메로의 실시간 잃은 체력 비율에 따라 아군 전원의 모든 피해가 증가한다. 동적 타인 HP 출처 표현이 피해 수정자에 없어 적용하지 않았다.
- **team-assist-damage-modifier**: +10 장비의 아군 전체 협공 피해 +20%는 실행 종류를 보는 팀 정량 피해 수정자가 없어 적용하지 않았다.

## D11.1 체인 표식

GV 1.11.801 `2000040_chain_1_1`: 체인 공격 뒤 생존 적과 실제 접촉이 각각 1개일 때에만 2턴 표식을 시도합니다. 복수 접촉 수신자·복수 표식 우선순위는 미확인입니다. [적용/보류 및 피해 검증](../../../../docs/OUTERPLANE_D111_MARKED.md).
