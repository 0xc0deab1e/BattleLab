# 맥스웰 (2000028)

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/maxwell.battle)와 [등록 메타데이터](../registrations/maxwell.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

## 근거

- https://kr.outerpedia.com/characters/maxwell
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

## 반영

- S1·S2는 자신의 턴에 진리의 계시를 쌓고, S3는 5스택 이상에서만 선택할 수 있으며 사용 시 소비한다. 원본 S2 일반 2/2/2/2/3개는 버스트 4/4/4/4/5개로 교체한다. 성장 단계별 전용 클립·피해 및 S3 관통 +30%p를 적용했다. 적이 4명보다 적을 경우 부족한 대상당 +100‰ 피해율을 적용한다.
- 전용장비는 마법형만 공격력·방어력 +30%, +10은 자신의 턴 중 생존 적 단일일 때 관통 +30%p를 독립 적용한다. 대신 반응에서의 정확한 장비 취급은 확인되지 않았다.

- 4/6성 단계의 8번 원본 성장 패시브, 6성 입장 AP +25 및 B2(3성)/B3(5성) 해금을 반영한다. 수동 모델의 기준 스탯에는 최대 기본치와 진화만 사용한다.

## 공격 계수 (‰)

- S1 원본 2801: [840, 840, 940, 1090, 1190].
- S2 원본 2802: [1360, 1460, 1460, 1610, 1760].
- S3 원본 2803: [2650, 2750, 2850, 3000, 3150].
- B1 원본 2819: [1360, 1460, 1460, 1610, 1760].
- B2 원본 2820: [1360, 1460, 1460, 1610, 1760].
- B3 원본 2821: [1360, 1460, 1460, 1610, 1760].

## 미지원·가정

- **chain-wg**: 체인 스킬·약점 게이지·체인 전용 부가 효과
- **assist-clips**: 협공은 기본기 대체 모델; 원본 전용 계수·협공 부가 효과 미적용
- **resource-overflow**: 원본 서비스에서 5 초과분의 유지 여부는 문서에 없어 상태를 5개로 제한하고 S3 사용 시 전부 소비했다.
- **own-turn-action-metadata**: 현재 모델의 +10은 자신의 턴 스탯/마커로 한정한다. 다른 턴의 정규 반응 공격(협공 제외)과 원본 체인 발동 범위는 재현하지 않았다.
