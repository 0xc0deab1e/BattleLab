# 그노시스 도미네 (2000112)

공개 데이터: GV1.11.801. [한국어 도감](https://kr.outerpedia.com/characters/gnosis-domine) 및 [계수·클립](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json), [효과](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json), [성장](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json), [전용장비](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json).
[공식 업데이트 공지](https://annoucements.outerplane.major7.kr/2026/08/25/steampack/).
수동 입력은 최대 기본치와 진화 보상. 계정 Import는 공식 ID 및 세 스킬을 독립 매핑한다. 실전 관측은 아니다.

## 구현과 검증
- `fading-light` (11201) 원본 단계 계수 1400/1500/1600/1600/1700‰; CT 0/0/0/0/0.
- `will-of-the-shattered-world` (11202) 원본 단계 계수 1100/1200/1200/1300/1400‰; CT 4/4/3/3/3.
- `return-to-origin` (11203) 원본 단계 계수 1930/2030/2030/2130/2130‰; CT 5/5/4/4/4.
- 공격 스케일 DEF 130%와 독립 최대 HP 고정 피해, 행동 완료 스택, S3 보스 피해/관통 및 적 자동응답 차단과 적 관통 감소, B3 S3 초기화와 추가턴. 고정 피해는 기존 정산의 additional_damage로 모델링한다.
- S1은 공격과 고정 피해 뒤 강화 1개를 전이한다. 버스트 1~3단계는 2개를 전이하며 발동률은 Lv.1–2 60%, Lv.3 80%, Lv.4–5 100%다. S3은 공격과 고정 피해를 정산한 뒤 살아 있는 실제 공격 대상의 해제 가능한 강화를 모두 전이하고 자기 공간 왜곡 2회와 적 공간 왜곡 Lv.1–4 1턴·Lv.5 2턴을 부여한다. 5초월 입장 시 자신 3회·적 1턴을 부여한다. [공식 4/7 업데이트 안내](https://annoucements.outerplane.vagames.co.kr/2026/04/06/260407_update_kr/) · [#549](https://github.com/0xc0deab1e/BattleLab/issues/549)
- 공식 문구의 미정 사항은 합성 회귀로 모델을 검증한다. S1은 시전마다 한 번 발동 판정하고 제한 개수는 강화 인스턴스 단위로 비복원 추첨한다. 모든 전이는 시전자 포함 생존 아군 중 강화 인스턴스마다 수신자를 독립적으로 추첨한다. 수신 실패 시 재추첨하지 않으며 동일 강화의 기간이 같으면 아군의 기존 인스턴스를 보존한다. 사망이 확정되기 전의 실제 공격 대상은 전이 범위에 포함한다. 턴 제한 없는 강화는 유한 강화보다 오래 지속되는 것으로 처리한다. 실전에서 이 세부 동작을 관측한 기록은 없다.

- 적 공간 왜곡은 관통 −30%p와 행동 게이지 획득 효율 −10%를 적용한다. 자기 공간 왜곡은 기본기 외 스킬의 최종 피해를 최대 감소 후보 규칙으로 90% 줄인다. 기본기 접촉도 횟수를 소비한다. 다단 하나당 1회 및 0 피해 접촉 소비는 합성 모델 가정이며 실게임 경계는 미확인이다. [공식 4/7 업데이트 안내](https://annoucements.outerplane.vagames.co.kr/2026/04/06/260407_update_kr/)

## 미구현·미확인
- **WG·CP·체인·연계 실행**: WG·CP 변화와 체인 스킬은 전투 계약에 포함되지 않는다.
- **전용장비의 대상 속성별 수치**: 명속 대상 효과 적중 주옵션 미지원.

## GV 1.11.801 협공 보완

- [원본 스킬 11209/11210](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json)의 지상·공중 타격 구성과 단계별 계수가 일치합니다. 별도 협공 스킬의 Lv.1~5 계수는 1000/1050/1100/1150/1200‰입니다. 부가 효과: 방어력 기반 계수와 대상 최대 HP 2% 고정 추가 피해.
- 수동 시나리오에서 협공 스킬 레벨을 명시할 수 있습니다. 계정 Import는 일반 3슬롯 레벨만 읽으므로 협공은 별도 입력이 없으면 Lv.1로 실행합니다. 실제 계정의 협공 강화값 상속은 확인하지 않았습니다.
