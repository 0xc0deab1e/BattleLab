# 성야의 축복 다이안 (2000093)

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/holy-nights-blessing-dianne.battle)와 [등록 메타데이터](../registrations/holy-nights-blessing-dianne.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

단독 피해·동반 행동 게이지, 속도 계수, 무작위 자기 강화와 지속성 연장, 강화 선물, 버스트·초월·장비

## 원본과 검증 범위

- https://annoucements.outerplane.major7.kr/2026/11/16/11-2026-update-preview/
- https://kr.outerpedia.com/characters/holy-nights-blessing-dianne
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

공개 원본을 대조한 합성 재현이다. 인게임과 계정 샘플을 검증한 것은 아니다. 편성 스탯 기본값은 최대 원본 기본값+진화 보상이며, 문서에 명시하지 않은 별·신뢰·장비 조립 스탯은 직접 가산하지 않았다.

| 슬롯 | 원본 스킬 ID | Lv1–5 계수(‰) | Lv1–5 CT |
|---|---|---|---|
| 1 | `9301` | 1560/1660/1660/1760/1860 | 0/0/0/0/0 |
| 2 | `9302` | 1960/2060/2060/2160/2360 | 4/4/3/3/3 |
| 3 | `9303` | 1500/1600/1600/1750/1750 | 5/5/4/4/4 |
| 19 | `9319` | 1960/2060/2060/2160/2360 | 0/0/0/0/0 |
| 20 | `9320` | 1960/2060/2060/2160/2360 | 0/0/0/0/0 |
| 21 | `9321` | 2646/2746/2746/2846/3046 | 0/0/0/0/0 |

## 적용과 경계

- 11/20 수정에 맞춰 아군 동반 S1 행동 게이지와 단독 피해, S2 지속성 공격 때 강화 연장, B3 선관통 후 선물을 적용한다. 속도 1500‰는 기존 간접 피해계층을 따른다.
- 무작위 후보는 공격력·치명 피해·치명 확률·속도 4종으로 이미 있는 강화는 제외한다. 선물은 공개된 8개 표준 강화의 상태 보유 여부와 기간을 재적용한다. 정확한 가중치 및 영구·해제 불가 동계 상태를 갖고 있을 때의 상호작용은 관측하지 않았다.
- 4성 원본: +1 체인 패시브의 WG 감소량 · +25 입장 시 AP · 자신 체력 50% 이하면 공격 후 체력 20% 회복
- 5성 원본: +50% 지속성 대상 받는 최종 피해 감소 · 버스트 3단계 해금 · 매 턴 무작위 버프 +1회
- 6성 원본: +30% 관통력 · 지속성 대상에게 산타, 등장♡ 사용 시 자신 스킬 쿨타임 -1턴

## 제외

- **weakness-gauge-chain-backup**: WG·체인 공격/패시브와 전투 백업 계약은 엔진에서 실행하지 않는다.
- **aggregate-team-status-scaler**: S3 팀 전체가 가진 활성 강화 수에 +100‰씩 피해율을 합산하는 전투 집계 표현식은 없다.
- **source-element-final-mitigation**: 5성 지속성 공격자로부터 받는 최종 피해 -50%는 공격자 속성으로 필터링하는 피해 인터셉터가 없다.
- **filtered-buff-copy**: 선물은 표준 강화 8종을 재적용한다. 동일 계열 임의 ID 및 원본의 동적 상태 값과 부여자 이력을 선별 복제하지 못한다.
- **game-rng-weights**: 무작위 강화의 후보는 확인했지만 서버 난수 가중치는 미확인이다. 가능한 상태만 균등 추첨하는 모델이다.
