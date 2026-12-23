# 라일라: 광역 방호와 신속 대응

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/lyla.battle)와 [등록 메타데이터](../registrations/lyla.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

- [한국어 도감](https://kr.outerpedia.com/characters/lyla), 1.11.702의 레벨별 표시와 [고정 레벨 데이터](https://github.com/Sevih/outerpediaV2/blob/b9e5e8b44a219d4742fd46d4a9518319f42c5cab/data/character/2000047.json)를 대조했다. [정량 피해·클립](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/characters.json)과 [효과](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/buffs.json): 4701–4703, 4719–4721.
- S1 공격 계수 1350/1450/1450/1550/1650‰, 300‰ 두 번 뒤 400‰. HP 비율 최저 아군을 라일라 최대 HP의 1.5/1.5/2.5/2.5/3.5%만큼 회복.
- S2 아군 광역 피격 피해 감소 5/5/10/10/15%. 적의 명시된 광역 공격 접촉을 기준으로 행동당 한 번 SwiftResponse를 예약한다. 원본의 턴 종료형 발동을 턴 정산 직후에 연결했고 기본 쿨타임 3/2/2/2/1과 대응 금지 정책을 사용한다. 원본 회복 수치는 수혜자 최대 HP의 15%, S2 1/1/1/2/2턴.
- S3 CT 5/5/4/4/3, 1턴 지속 회복 및 효과 저항 100% 증가 시도(70/85/85/100/100%). B1/B2/B3 AP 80/120/160, 2턴 실드 수혜자 HP의 10/20/20%. B3 팀 AP +50. 전용장비는 S2에 대상 HP 15% / +10에서 20% 실드.
- 회복은 수혜자 턴 시작에 틱으로 모델링했고, 저항은 팀당 한 번 판정하는 가설이다. 반응과 적 추가 턴의 실제 우선순위, 복수 라일라 방호의 중첩, 다른 실드와의 우선순위는 미관측이다. 성장 6성 입장 AP +25는 구현했고, 4·6성 기본 HP 증분의 수동 입력 분리와 WG/체인, 장비 속성 주스탯은 제외했다.
