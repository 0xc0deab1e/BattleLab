# OUTERPLANE D15: 상태·장비 잔여 효과

고정 GV 1.11.801 [피해 효과](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json) 및 [장비 강화 옵션](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/pools.json)을 확인했다. 전체 캐릭터 감사와 엔진/Runtime 확장은 범위 밖이다.

| 판정 | 캐릭터 및 원본 | 구현 경계 |
| --- | --- | --- |
| 부분 개선 | 포르투나 `BID_CEQUIP_2000107`, `BID_CEQUIP_2000107_ADD` | 기본으로 일반 출혈 표적에 대한 진영 정수 피해율 +500‰. +10에서 같은 팀 발원 일반 출혈 틱/폭발에 150% 배율을 별도로 적용. 영원한 출혈·독·정량 공격의 고정 추가 피해에는 적용하지 않는다. 기본 팀 상태 제공자의 사망·후발 진입, 서로 다른 장비 제공자 및 다른 증폭 효과와의 DoT 최종 합성은 실측하지 않았다. |
| 부분 개선 | 청운의 꿈 엠버 주옵션 `BID_CEQUIP_MAIN_DMG_WATER` | +0~+10의 11개 원본 값을 착용자 정수 피해에 전달. 대상이 화속성일 때에만 적용한다. 명시 강화와 두 +10 별칭이 중복되어도 한 번만 계산한다. 보스 피해율 +500‰와 합산하되, 고정 피해 및 푸른 열정은 변경하지 않는다. |
| 보류 | 비엘라 `BID_CEQUIP_2000108_1/2` | 자기 및 지속성 아군의 초기 최대 HP +300‰. 초기 MaxHP/현재 HP 배율에 장비·수신자 속성·조립 스탯을 함께 고려하는 계약이 필요하다. 소유자에게만 적용하는 근사를 하지 않았다. |
| 보류 | 넬라 `BID_CEQUIP_2000083_ADD` | 손실 HP 비율을 참조하는 속도 보정 원본 계수 500‰. 단순 고정 행동 게이지나 임계치별 속도 상태로 바꾸지 않았다. HP 변동으로 속도를 다시 계산하는 수치 식 및 갱신 경계가 필요하고 실측 수치도 미확인이다. |

검토 4종, 변경 2종, 구현 3효과(엠버 강화 곡선은 효과 1건), 개별 보류 범위 2건 부분 개선. S3의 타처 출혈 후속타 조건 등 다른 규칙은 변경하지 않았다. 계정 데이터가 아닌 합성 전투로 검증했다.

[포르투나 상세](../content/packs/outerplane/observations/fortuna.md) · [엠버 상세](../content/packs/outerplane/observations/summer-knights-dream-ember.md) · [등록 Native/WASM 재현 입력](../content/packs/outerplane/scenarios/d15-ranked-gear-damage.battle)
