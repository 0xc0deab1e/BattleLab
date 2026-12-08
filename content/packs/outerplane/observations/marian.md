# 마리안 (Marian, 2000014)

## 근거
- [한국어 Outerpedia](https://kr.outerpedia.com/characters/marian), [영어 Outerpedia](https://outerpedia.com/characters/marian), [주인님의 선물](https://kr.outerpedia.com/equipment/masters-gift). 출시일 2023-04-19.
- Outerpedia GV 1.11.702: [스킬 계수와 타격](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/characters.json), [효과 레코드](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/buffs.json).
- S1: 단일, 저주 2턴, Lv1~3 40%/Lv4~5 50%. S2: CT 3턴, 단일 방어력 −50% 2턴, Lv1/2 50%, Lv3/4 65%, Lv5 80%. B1~3은 확률 70/85/100%; B2/B3은 각각 저주 한 개/두 개를 더 시도한다. AP 80/120/160, 2/3/5성에서 해금.
- S3: 광역 저주 2턴, Lv1~2 85%/Lv3~5 100% 시도, CT 5턴에서 Lv5 4턴. `BT_DOT_CURSE` 계수 30‰를 대상 최대 HP의 3%로 적용한다. 각각 대상 턴 시작마다 틱하고 시전자 사망 시 사라진다.
- 4·5성 자신의 효과 적중 +3%, 6성 +6%로 교체 및 입장 AP +25. 조립 스탯에는 효과 적중을 중복 가산하지 않는다.
- 장비 기본 효과는 S2와 버스트의 독립 저주 2개. +10은 S3의 각 대상에 저주 2개를 추가한다.

## 구현 가설 및 범위
- +10 S3의 경우 한·영 툴팁은 저주 2개로 일치하고 원본에는 광역 행 한 개만 드러난다. 툴팁에 따라 각 대상에 2회 시도한다. 강화 기본 효과와 +10 효과는 서로 다른 스킬에 붙어 공존한다.
- 독립 적용과 일반 면역·저항을 재사용한다. 상태 종류 공통 중첩 제한 및 특정 보스의 피해 상한은 이번 캐릭터 등록에서 보정하지 않는다. 원본 S2 타격 333‰ × 3의 반올림을 그대로 보존한다.
- 화속성 대상 효과 적중 장비 주옵션, 체인·WG 및 별도 협공은 구현하지 않았다.

- +10 전용장비만 구성해도 S2의 기본 장비 효과는 유지한다. 기본·+10 식별자를 함께 적어도 S2 저주 시도를 중복하지 않는다.
