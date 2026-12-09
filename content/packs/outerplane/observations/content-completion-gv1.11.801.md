# OUTERPLANE 콘텐츠 보완: GV 1.11.801

기준: [BattleLab main 07ffef8](https://github.com/0xc0deab1e/BattleLab/tree/07ffef8b91e378e3aebc11d3a99a336103fbd6ce), [고정 게임 원본 44ddcaf](https://github.com/Sevih/outerpedia/tree/44ddcafa295d97314524c1616aa380a490c68da6/data/generated). 기존 132종 정의·관측 기록 및 [#121 누락 항목](remaining-roster-gv1.11.801.md), [#117 기존 감사](https://github.com/0xc0deab1e/BattleLab/pull/117)를 기준으로 정리했다. #122~#128 병합 결과를 사용하되 WG·CP·체인과 엔진·분석 계층은 변경하지 않았다. 열린 #129는 분석 PR이며 변경 경로가 겹치지 않는다.

## 구현 범위와 집계

아래 75건은 캐릭터/스킬/장비 조건 단위로 세었다. 레벨·버스트 검증 행이나 타격 횟수를 합산하지 않았다. 같은 캐릭터가 여러 항목에 들어갈 수 있으며, 오류 수정 9건과 비정량→정량 전환 14스킬을 별도로 표기한다. 14스킬은 반응 억제 항목의 일부이므로 75건에 다시 더하지 않는다.

| 보완 | 누락 효과/경로 | 적용 범위 |
|---|---:|---|
| 전용 협공 및 협공자 피해 보정 | 16 | 15종 전용 타격·고유 효과(Luna·Demiurge Luna·Santa Luna·Monad Iota·Regina·Bryn·Fran·Iota·Fortuna·Omega Nadja·Vlada·Gnosis Viella·Gnosis Domine·Anarky·Bleu) + 모나드 요타가 부른 암속성 협공자 피해 +500‰ |
| 정량 공격에서 반응 억제 | 17 | Akari, Caren, Core Fusion Eternal, Demiurge Lambda/Luna/Saeran, Eliza, Eris, Fran, Gnosis Beth/Viella, 삼세요호, Monad Iota, Mystic Sage Ame, Resonance Eliza/Hanbyul, Idith. 일부 조건은 아래에 따로 남김 |
| DoT 계열과 적/아군 출처 경계, 강화 강탈 | 25 | 아군 DoT 증폭 4, 계열 판정 15, 상한이 명시된 무작위 강탈 경로 6. 강화 전체 강탈이나 아군 재분배로 확장하지 않음 |
| 동일 공격의 대상별 관통 | 3 | Rhona·Gnosis Nella·Demiurge Stella. 보스와 비보스가 함께 맞아도 서로 다른 관통값을 적용 |
| +10 전용장비 표적 속성 조건 피해 | 7 | Pesketh·Bleu·Guizam·Drakhan·Vlada·Fran·Gnosis Viella. +10의 230‰만 반영, 조립 스탯에 없는 효과이므로 양쪽 입력에 적용 |
| 누락 정적 전용장비 보정 | 4 | Iota/Kuro 효과 적중, Vlada 공격력, Edelweiss 최대 HP. 수동에서만 더하고 조립 입력에는 중복하지 않음 |
| 공격 속성 우위 | 3 | Rin S2+B1–3, Roxie S3, 일반 Ame 강화 S1+B1–3. 별도 일반 행동으로 효과를 넘기지 않음 |

비정량 접촉을 **정량 공격으로 바꾼 고유 스킬 14개 / 9종**: Core Fusion Eternal S3, Demiurge Lambda S1·S2·S3, Demiurge Luna S3, Demiurge Saeran S1, Eris S3, Mystic Sage Ame S1·S3, Resonance Eliza S1·S2·S3, Resonance Hanbyul S3, Idith S2. 별도 15종 협공은 기존 정량 기본기 대체를 전용 클립으로 바꾼 것이므로 이 수치에 포함하지 않는다.

확정 오류 수정 **9건**(공용 정의 1건은 영향을 받는 소비자를 여러 번 세지 않음):

- Christina·Akari·Gnosis Nella·Ember·Resonance Eliza·Demiurge Saeran: 정적 전용장비 합산이 수동/조립에 중복된 각 1건.
- Omega Nadja 장비 보정: 효과 적중은 정액 +100이 아닌 비율 +100%. 같은 장비의 기본/+10 별칭으로 합산이 중복되지 않도록 함께 정리했다.
- Anarky 장비: 기본/+10 별칭이 주는 방어력 +20%를 한 번만 적용.
- 일반 Saeran S2 B3·Monad Eva S1 B3·Demiurge Delta S3의 공유 소생: 1 HP 복귀를 대상 최대 HP 30%(최소 1 HP)로 수정.

원본 차분: GV 1.11.702에 이미 있었던 플레이어블의 수정 스킬 행은 코어 융합 노티아 S1(일반/버스트)이었다. [12/8 공식 수정](https://annoucements.outerplane.major7.kr/2026/12/03/12-8-tue-update-details/)과 GV 1.11.801의 계수 및 행동 게이지가 현재와 일치하여 콘텐츠 수치를 다시 고치지 않고 5레벨×4버스트 조건의 테스트를 추가했다. 아이즈의 비단조 B1/B2 원본 행 역시 그대로 유지했다.

## 남은 범용 blocker 및 별도 확인

- **협공 분기와 랭크:** #121 협공 후보 27종 중 14종은 고정 원본의 공중/지상 타격 구성이 달라 단일 정적 `assist_skill`로 재현할 수 없다. 전체 132종에서 원본 두 슬롯의 순서·배율·효과 일치 여부는 68종 일치, 64종 불일치였으나, 일치는 모든 부가 효과의 근거 또는 구현 가능성을 의미하지 않는다. 이번에 설정한 별도 스킬은 수동으로 Lv.1~5를 지정할 수 있다. Import는 일반 세 슬롯만 매핑하므로 별도 설정 없는 협공은 엔진 기본 Lv.1을 사용한다. 게임의 계정 랭크 상속 규칙은 미확인이다.
- **형태별 광역 정책:** 데미우르고스 루나 S3의 극야는 전체 적을 타격하지만 장비와 무관하게 광역 피해·행동 메타데이터는 단일로 남는다. 백야의 분류, 타격 계수·대상과 +10의 반격만 억제하는 동작은 보존했다. 형태별 범위를 동일 행동 ID에서 결정하고 반응 억제와 독립적으로 합성해야 한다. [재현 및 범위 감사](demiurge-luna.md#정량-타격의-반응-억제-후속)
- **적 반응 차단 조합:** 질주/징벌 등 전투 중 상태 조건, 확률형 반응 억제(아카리 Lv.1–4), 행동 종류 예외(삼세요호 S1 협공), 버스트와 초월 정책 합성(그노시스 비엘라 S1 B3), 비공격 효과 발동 뒤 반응 억제(벨) 등. 이미 지원한 것과 구분하여 각 관측에 기재했다.
- **장비:** 강화 +0~+9를 현재 콘텐츠 식별자로 구분할 수 없다. 표적별 저항 일시 변경·정산 클램프, 피해 경감률의 원본 합산 계층, 표적별 치명 확률, 장비 AP 합산 경계는 별도 지원이 필요하다. 정확한 수치라도 적용 계층이나 강화 단계가 다른 표현으로 대체하지 않았다.
- **DoT·강화:** 다중 DoT/추가타 합산 피해 상한 및 폭발 상한, 전체 강화 인스턴스 강탈, 아군 내 재분배, 실제 무작위 가중치와 발동 순서. 현재 선언은 수가 명시된 해제 가능 강화의 균등 선택만 사용한다.
- **기타:** 고유 자원 초과/소비, 해당 조건의 피해 경감/은신/표식/반응 우선순위, 순번이 끊긴 타격 원본(예: 리샤 S2 일반/B1/B2), 공식 자료와 원본 간 불일치. 근거 없는 수치와 WG·CP·체인은 이 PR에서 변경하지 않았다.

## 검증

- 변경에 걸린 Native 집중 회귀 553건, 등록 의존성 기반 132종 카탈로그 파싱, 영향받는 고정 시드 Native 재생 33건을 확인했다.
- 합성 계정에서 실제 Native `import_outerplane → batch`를 거쳐 요타 +10 효과 적중이 10→20이며 재적용으로 40이 되지 않음을 검증했다. 수동 +10도 20, 미장착은 10으로 동일했다. 일반 스킬 3슬롯과 전용장비 게이트도 확인했다.
- Native/WASM 및 웹·콘텐츠 통합은 PR의 기존 CI가 담당한다. 실제 계정·인게임 전투는 재현하지 않았다.
