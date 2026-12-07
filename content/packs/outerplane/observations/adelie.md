# 아델리: 관측과 잠정 정책

## 출처
- [한국어 도감](https://kr.outerpedia.com/characters/adelie), GV 1.11.702.
- [레벨·초월](https://github.com/Sevih/outerpediaV2/blob/b9e5e8b44a219d4742fd46d4a9518319f42c5cab/data/character/2000033.json).
- [피해](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/characters.json) 및 [효과](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/buffs.json): 3301–3303, 3319–3321, 2000033_2_1 및 2000033_u_1–3. 게임 원본은 포함하지 않았다.

## 확인한 수치
- S1: 레벨별 1450→1850‰, S3 쿨타임 1턴 감소 확률 10%.
- S2: 920→1320‰, 400/600‰ 2타. 기본 CT 3. 자기 공격 피해로 적 처치 시 해당 행동의 S2 쿨타임 해제.
- S3: 1210/1310/1410/1560/1710‰, 120‰ 5회 뒤 400‰ 1회. 기본 CT 4, 피해 이후 2턴 공격력 +30%.
- S2 B1/B2/B3: 80/120/160 AP. 피해율 보너스는 B1 +300‰, B2/B3 +500‰이며 서로 다른 발동 조건이므로 합산하지 않는다. B3는 추가로 관통 +30%p.
- 수동 스탯에만 4·6성 치명 피해 각 +4%p, 6성 입장 AP +25는 스탯 출처와 무관하다.

## 모델 경계
- 클립 다단히트는 엔진의 대상별 단일 정산 및 판정 재사용 정책을 따른다. 게임의 다단히트 중간 방어 트리거·회피 확률을 추가 관측해야 한다.
- 처치 판정은 같은 S2에 귀속된 적 사망을 대상으로 행동당 한 번 처리한다. WG/체인, 초월 기본 ATK/DEF/HP 보정의 개별 분리, 타이탄 앵커 본체/강화 효과와 속성별 보정은 포함하지 않는다.
