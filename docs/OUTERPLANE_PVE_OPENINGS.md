# OUTERPLANE PvE 공개 모델: 오프닝 비교 (D03)

관련: [#418](https://github.com/0xc0deab1e/BattleLab/issues/418), [#391](https://github.com/0xc0deab1e/BattleLab/issues/391), [#397](https://github.com/0xc0deab1e/BattleLab/issues/397), [#399](https://github.com/0xc0deab1e/BattleLab/issues/399), [구스타프 #437](https://github.com/0xc0deab1e/BattleLab/pull/437). 검토 기준은 2026-12-15이며 실제 게임 실행·캡처·개인 계정 자료는 사용하지 않았다.

## 사용

1. **시나리오 빌더 → PvE 공개 모델 재현**에서 실험을 선택한다.
2. **오프닝 재현**은 등록 문서와 의존성만 따로 실행한다. 빌더의 현재 편성은 바꾸지 않는다. 상대 WG, 행동 순서와 미산정 접촉은 기보로 확인한다.
3. **목표 분석**은 같은 등록 입력·Seed 12로 선택된 오프닝의 목표를 검사한다. 후보 간 차이는 별도 두 실행의 기보를 비교한다. **DSL 편집기에서 열기**로 합성 시작 조건·아군·행동을 명시적으로 바꿀 수 있다.
4. 보스만 재사용하려면 **도감 → 고급 콘텐츠 관리 → 콘텐츠 라이브러리** 또는 빌더의 도감 추가에서 미확인 키메라·시치후샤를 고른다. 도감에서 추가하면 확인한 최대 WG가 편성에 들어간다(키메라 63, 시치후샤·글리시스 60). PvE 관측 모드에서 최대 WG만 입력하면 최대치로 시작하며, 웨이브 중간을 재현하려면 별도의 초기 WG를 지정한다. PvP·사용자 정의 모드에는 이 빌더 입력을 적용하지 않는다.

## 출처와 상충 처리

- [Outerpedia 미확인 키메라 가이드](https://outerpedia.com/guides/special-request/chimera) 표의 생태 조사 13단계, [시치후샤 합동 챌린지](https://kr.outerpedia.com/guides/joint-challenge/shichifuja) 2026년 12월/베리 하드 표의 스탯·스킬 설명을 인용했다. 배치와 속성은 Outerpedia GV 1.11.802, 커밋 [a7143c1](https://github.com/Sevih/outerpedia/tree/a7143c1f85c3c0032a07f34e13ef245a4f821bd9)의 [encounters.json](https://github.com/Sevih/outerpedia/blob/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/data/generated/encounters.json)과 [monsters.json](https://github.com/Sevih/outerpedia/blob/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/data/generated/monsters.json)으로 교차 확인했다. 키는 키메라 `50101013 → 403400262`(2웨이브, 땅), 시치후샤 `90300200 → 4634084`(어둠)이다. 몬스터 성장 범위의 max를 스테이지 시트로 대체하지 않았다. [공개 코드 라이선스](https://github.com/Sevih/outerpedia/blob/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/LICENSE)는 별도로 확인했다. 여기에는 필요한 사실값과 새 DSL만 있으며 데이터셋 전체, 이미지, 가이드 원문, 외부 코드를 복제하지 않았다.
- [공식 12/8 업데이트 공지](https://annoucements.outerplane.major7.kr/2026/12/03/12-8-tue-update-details/)는 베리 하드 및 시치후샤 합동 챌린지·랭킹 구간을 확인하는 데만 사용했다. [별도 차원 특이점 키메라의 공식 공지](https://annoucements.outerplane.major7.kr/2026/09/07/0908pne/)는 생태 조사 수치로 가져오지 않았다. [공식 알려진 문제](https://annoucements.outerplane.major7.kr/2026/12/08/issues-known-issues-12-8-maintenance/)는 스토리 베리 하드에서 일부 툴팁과 실제 실행이 다를 수 있다고 밝힌다. 구스타프의 기존 부분 모델을 유지했다.
- 키메라: HP 167,393, ATK 7,756, DEF 5,013, SPD 176, WG 63. 선택 가능한 기본 2대상/방어 증가 중 광역, 두 광역기의 CT 5/4, 공용 방어·속도 증가를 5턴 적용한다. 피격 AG 10%p는 **피격 행동당 한 번**이라는 모델 경계를 사용한다. 공개 목록과 대응하는 기존 빙결·황금의 저주·저주·출혈·중독·맹독·감전·강화 불가 상태에 고유 면역을 연결했다. 선택 스킬의 정량 피해, 화상·스턴, 방어/손실 HP 보정 및 S3 실드는 아래 #753 범위를 따른다. 격노·웨이브·공통 갑옷(#756), 자신의 턴당 치명 확률 증가·약화 해제·적 CP 감소 등 미구현 장기전 패시브는 포함하지 않는다. 공용 방어·속도 증가 배율과 RNG는 기존 BattleLab 규칙이다.
- 시치후샤: HP 2,000,000, ATK 5,000, DEF 0, SPD 200, WG 60. 세 광역기의 범위와 CT 2/5, 기절·빙결·석화·침묵·도발 면역, 시치후샤의 기본기는 접촉 후 상대 편성의 맨 왼쪽 유닛이 생존한 비마법형일 때 WG를 완전히 회복한다. 공격력 -90%는 별도 공격력 비율 보정이 없는 오프닝 입력에서만 비교한다. 최대 WG 60과 달리 초기 WG 55는 버튼이 붙은 합성 상태다. 마법형이 주는 특수 피해 배율, 중독 틱 피해, 격노 및 점수는 넣지 않았다. 턴 시작 WG 회복 및 기본기의 독 상태는 아래 #606 범위를 따른다. 아래 D17.1에 시치후샤 S2의 상태 저항·면역 무시를 별도로 기록했다.

**키메라 13 면역 대조 (#556).** [생태 조사 13단계 공개 면역 표](https://outerpedia.com/guides/special-request/chimera)의 이름을 기존 상태 ID에 대응시켰다. 맹독에는 [그노시스 비엘라의 Corrosive Poison](https://outerpedia.com/characters/gnosis-viella)을 쓴다. 면역은 등록된 상태 ID에만 적용하며 영원한 출혈은 같은 범위로 간주하지 않는다. 행동 게이지 감소는 상태 ID가 아닌 적용 종류이므로 이 유닛의 상태 면역 선언으로 대신하지 않았다. 저항을 건너뛰고 면역만 검사한 라이브러리 합성 입력에서 키메라는 해당 상태 23개를 차단하되 방어력 감소는 받으며, 면역 없는 대조군은 24개 모두 받는다. 이 결과는 실게임 전체 규칙 검증이 아니다.

**키메라 13 치명 환경 (#575).** [공개 스킬 표](https://outerpedia.com/guides/special-request/chimera)의 Starving Devil은 “Increases Critical Hit Chance of all enemies by 100% and reduces Critical Damage by 85%.”라고 설명한다. 기존 스탯 보정을 사용해 적 전원에게 치명 확률 +100%p를 적용한다. 치명 피해의 정확한 정산 계층은 명세에 없으므로 공격자 치명 피해 스탯에서 85%p를 차감하는 가정을 채택했다. 기존 치명 판정 및 피해 하한을 재사용하며, 전체 치명 피해에 0.15를 곱하거나 수신 최종 피해 감소로 적용하지 않는다. 해제 불가와 키메라 사망 시 종료 역시 이 부분 모델의 가정이다. 보스와 같은 팀은 영향을 받지 않는다.

## 대표 검산 결과

| 입력 | 모델 결과 |
| --- | --- |
| 키메라 시작 AG 95 | 에어 → 키메라 → 이터널. 보스 HP 감소 1,091, 아군 HP 에어 2,175·이터널 4,343, WG 63→61→60. |
| 키메라 시작 AG 82 | 에어 → 이터널 → 키메라. 보스 HP 감소 1,091, 아군 HP 에어 2,175·이터널 4,343, WG 63→61→60. |
| 초기 WG 2인 키메라 | Lv2 에어 첫 공격에서 WG 2→0 및 Break 진입. |
| 시치후샤를 이터널 한 명이 상대 | 일반기 WG 55→54, 보스 턴 시작 회복 54→60. 마법형 상대이므로 S1 전량 회복은 하지 않는다. |
| 시치후샤를 에어 한 명이 상대 | 일반기 WG 55→54, 보스 턴 시작 회복 54→60. 비마법형 상대의 S1 전량 회복은 이미 60이라 변화가 없다. |

두 키메라 실험의 목표는 이터널의 선행과 대상 정산 피해 1,100 이상을 함께 확인한다. #753에서 실제 시작 CT를 연결하므로 과거 미산정 S2(방어 증가 포함) 대신 합법적인 S1(에어·이터널 지정)을 사용한다. 방어 증가 없이 에어 757+이터널 334의 동일한 보스 피해가 양 조건에서 계산되며 목표 수치는 유지한다. 키메라 공격 계수 1200‰, DEF 5013×100/1000을 정수화한 501‰ 피해율 가산, 기존 기본 피해 증가 180‰ 및 피격자의 속성·방어를 정산한 피해는 에어 5,443·이터널 4,997이다. AG 82에서 이터널만 앞서지만 피해 목표는 둘 다 실패한다. 에어·이터널의 스탯/스킬은 기존 합성 입력이며 계정 수치가 아니다. 보스의 선택 공격이 정량화되어 같은 모델의 생존·격파 비교가 가능하지만 전체 스테이지 클리어·점수는 미확인이다. 임의 보유 편성에서는 해당 S1 기록의 예시 아군 ID를 자동 대체하지 않는다. 자유 행동 탐색 또는 직접 지정한 행동 계획을 사용한다. 한 Seed의 결과가 게임이나 정책 전체의 기대값은 아니다.

## 키메라 13 선택 공격 정량화 (#753)

[GV903 targets](https://github.com/Sevih/outerpedia/blob/d452d70179fb55dbaaddfde650fa76ea4ffc15ce/data/generated/damage/targets.json)·[GV903 buffs](https://github.com/Sevih/outerpedia/blob/d452d70179fb55dbaaddfde650fa76ea4ffc15ce/data/generated/damage/buffs.json)의 403400262 → 131105/131106/131108을 사용한다. 생태 조사 13단계 가이드의 스테이지 스탯은 유지한다. 실제 타격 분할 자료가 없으므로 대상별 합산 단일 클립 가정이다.
- S1: 1200‰ 기본기, 두 대상(자기 방어 증가 시 광역), DEF×100/1000의 피해율 가산(기존 stat_rate 상한 및 절삭). 화상 계열을 지닌 실제 접촉 대상에게 2턴 기절을 정상 저항·면역 판정한다.
- S2: 1500‰ 광역, CT5/시작 CT2. 실제 접촉 대상에게 저항만 무시하고 기존 burn 계열의 동적 시전자 ATK×500‰ 화상을 5턴 부여한다(독립 중첩 및 시전자 사망 시 제거). 원본 피해별 발동은 합산 클립으로 대상당 1회가 되는 가정이다. 자기 방어 증가 50% 5턴은 공격 후 정산한다.
- S3: 1800‰ 광역, CT4/시작 CT1. 잃은 HP 비율×150‰를 기존 일반 피해율에 더한다. 공격 후 최대 HP×100‰ 실드와 속도 증가 30% 5턴을 부여한다. 반복 실드는 기존 교체 정책을 사용한다. 모든 선택 공격의 원본 WG 피해 0, 기존 입장 치명 환경·피격 AG·면역은 유지한다.
- 합성 중립·DEF0 대상, 시전자 ATK1000/기본 피해 증가0/비치명 기준: S1 DEF1000 → 1,320, 방어 증가 후 DEF1500 → 1,380; S2 1,500; S3 HP100%/50% → 1,800/1,935. 최대 HP10,000의 S3 실드 1,000. 기존 명세에서 확인되지 않은 실드/상태의 실제 절삭·발동 순서, 다단 및 AI는 미관측이다.
- 자신의 턴당 치명 확률 +3%p, 약화 2개 해제, 적 CP 감소 15는 현행 부분 모델에 없으며 이 선택 공격 작업에서 새로 지원하지 않는다. #756의 공통 속성·WG/피해 상한 및 실드 조건, 격노·웨이브는 별도다.

## D17 글리시스 13 신규 재현

**시나리오 빌더 → PvE 공개 모델 재현 → 글리시스 13 · 화·수·지속성 첫 빙결**. [특별 의뢰 13단계 공개 가이드](https://outerpedia.com/guides/special-request/glicys) (2026-12-13, GV 1.11.802)의 보스 스탯과 턴 시작 속성 필터를 사용한다. [공식 03/12 공지](https://annoucements.outerplane.major7.kr/2026/03/10/310pn/)는 생태 조사 13단계가 존재한다는 확인용이며 내부 발동값 출처가 아니다. 시치후샤의 공개 면역 목록에서 누락된 석화도 기존 공용 상태에 연결했다.

- Seed 12, 보스 게이지 100과 아군 저항 0은 합성이다. 1행동 종료 시 에어(화)와 스노우(수)는 각각 빙결과 속도 감소 1턴, 로나(지)는 둘 다 없음. 기본기는 로나를 대상으로 하며 #754부터 공개 합산 계수 1200‰로 정량화한다. 목표 분석은 두 상태의 대상뿐 아니라 출처가 글리시스인지 함께 확인한다.
- 속도 감소량과 일반 저항·면역 판정은 BattleLab 공용 DSL이다. 실제 발동 확률·특수 방어 계층 또는 해당 전투에서의 최적 편성을 입증하지 않는다.

**글리시스 13 상태·반응 경계 (#565).** [공개 면역표와 패시브](https://outerpedia.com/guides/special-request/glicys)는 기절·빙결·석화·침묵과 함께 황금의 저주·중독·맹독 면역을 명시한다. 등록된 황금의 저주, 일반 중독 두 종류, 맹독 상태 ID에 연결하며 그 밖의 약화 효과는 차단하지 않는다. #565는 기존 비정량 접촉의 적 반격·복수·신속 대응을 막았다. #754는 정량 S1·자동 S2·S3 및 그 약화 사건에도 같은 행동 단위 반응 억제를 적용한다. 일반 피격 효과와 아군 반응, 글리시스가 피격될 때의 하수인 조건부 WG 회복은 유지한다. 이는 공개 자료와 합성 비교에 근거하며 실제 전체 클리어를 재현하지 않는다.

### 글리시스 13: 보스 직공과 하수인 우선 처치 (#555)

**시나리오 빌더 → PvE 공개 모델 재현**에서 **글리시스 13 · 보스 직공**과 **글리시스 13 · 하수인 우선 처치**의 오프닝을 비교한다. 두 입력은 Seed 12, 최대 WG 60, 초기 WG 55와 초기 배치 얼음 망령을 공유한다. 두 단일 공격의 대상 순서만 바꾸며, WG 4 차감과 하수인 처치는 비교용 합성 효과다.

| 공격 순서 | 글리시스 WG |
| --- | --- |
| 보스 → 하수인 | 55 → 51 → 54 |
| 하수인 → 보스 | 55 → 51 |

살아 있는 `glicys_underling` 태그 아군이 있을 때 글리시스의 단일 피격 행동당 WG 3을 한 번 적용한다. 공격 사건의 범위는 피해 정책에서 읽는다. WG가 0에 닿는 피격의 실제 정산 순서, 자동 소환, 격노와 실제 클리어는 미확인 범위다. #754에서 공개 공격 계수와 자동 추가 공격을 별도로 정량화했다. [글리시스 13 공개 스킬 명세](https://outerpedia.com/guides/special-request/glicys)

### 글리시스 13: 정량 공격과 빙결 대상 추가 공격 (#754)

[GV903 targets](https://github.com/Sevih/outerpedia/blob/d452d70179fb55dbaaddfde650fa76ea4ffc15ce/data/generated/damage/targets.json)와 [buffs](https://github.com/Sevih/outerpedia/blob/d452d70179fb55dbaaddfde650fa76ea4ffc15ce/data/generated/damage/buffs.json), [공개 Stage 13 스킬 명세](https://kr.outerpedia.com/guides/special-request/glicys)의 407600162(50202013)를 사용한다. S1 130804의 계수 1200‰, S2 130805의 자동 광역 추가 공격 1200‰, S3 130806의 광역 계수 1800‰와 CT5를 연결하고, S3의 기존 선택 ID `receive-your-blessings`는 유지한다. 자체 WG 피해는 원본 0이다.

- 실제 각 피격자의 빙결 상태를 기준으로 스탯 피해율 +500‰(4076001_1_1)를 공통 합산 계층에서 계산한다. 분할 타격 계수는 미공개이므로 합산 계수 단일 클립을 사용한다.
- S1 또는 S3의 빙결 대상 피격 판정에서 원 행동당 S2를 한 번만 예약한다(4076001_2_1, BT_RUN_PASSIVE_SKILL_ON_TURN_END). 기존 턴 정산 이후 별도 자동 행동으로 실행하며 S2가 자신을 재귀 예약하지 않는다. S2 종료 효과는 적 전체 AG -20%p, S3 종료 효과는 적 전체 속도 -30% 2턴이다(4076001_2_2, 4076001_3_1). 원본 저항 무시 명시가 없으므로 기존 공통 저항·면역 판정을 사용한다. 자동 예약은 기존 정량 `attack_hit` 사건을 기준으로 하므로 빗나감/무적에 의한 0 유효타격의 실제 발동 경계는 미관측이다.
- S1·S2·S3 모두 적 반격·복수·신속 대응만 막으며 S3의 속도 감소 사건도 억제 대상으로 포함한다. 일반 사건 청취자와 아군 반응은 유지한다.
- 라이브러리의 `glicys-13-frozen-follow-up`은 ATK1000/치명0%/대상 HP100000·DEF0·저항0의 합성 스탯에서 화·수·지 대상의 S3→S2를 비교한다. 화·수 대상만 첫 턴 시작에 빙결되어 두 공격의 +500‰ 보정을 받고, 추가 공격은 한 번만 실행한다. 모든 생존 대상의 AG가 20%p 감소한다.

자동 소환·격노·웨이브 및 공통 속성/WG/수신 피해 보정 #756은 별도다. 하수인 초기 배치 WG 실험과 공개 기본 스탯은 보존한다. 피해 클립 내부 타격 분할, 실제 추가 공격 예약 및 턴 정산 경계, 저항 정산 및 전체 클리어는 실게임 미관측이다.

## D17.1 시치후샤 베리 하드: 중독 중인 대상의 S2 대응

도감에서 시치후샤를 **적군에 추가**한 뒤 PvE 관측 모드를 선택한다. 최대 WG 60은 [베리 하드 스테이지 시트](https://outerpedia.com/guides/joint-challenge/shichifuja)의 값이다. 최대/초기 WG는 분리했으며, 기존 저장 편성의 한 값은 계속 최대치에서 시작한다. 정의에 없는 초기 행동 게이지나 AI 우선순위는 지정하지 않는다.

시치후샤를 확장 대상으로 선택했다. 공개 설명에서 S2 **히가시야마의 주인**의 범위·CT와 독 상태를 조건으로 한 방어·속도 감소가 구체적이다. 이미 중독 중인 접촉 대상에만 두 약화가 각 5턴 적용되며, 이 약화는 적중 확률·저항·면역을 별도로 굴리지 않는다. 독 판정은 기존 BattleLab의 poison DoT 계열을 사용한다. 이 계열 안의 특수 변종을 게임에서 같은 분기로 판정하는지는 검증하지 않았다. 이 검산 입력은 기존 독이 있는 경우다. #606부터 시치후샤가 자체적으로 부여한 S1 중독 상태도 같은 S2 조건으로 처리한다.

[GV 1.11.802 몬스터 정의](https://github.com/Sevih/outerpedia/blob/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/data/generated/monsters.json)에서 시치후샤 `4634084`, 키메라 `403400262`와 스킬 참조를 확인했다. 시치후샤의 참조 `112721/112722/112723`과 키메라 대표 참조 `131105/131106`은 당시 같은 버전의 [공개 기술 테이블](https://github.com/Sevih/outerpedia/blob/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/data/generated/skills.json)에서 계수를 대조할 수 없었다. 키메라는 #753의 GV903에서 선택 스킬 계수를 확인했다. 구스타프의 별도 스토리 부분 모델에서는 이 시치후샤 근거를 전용하지 않았고, 글리시스의 하수인·격노 경계도 기존 문서의 미확인 상태를 유지했다.

**시나리오 빌더 → PvE 공개 모델 재현 → 시치후샤 베리 하드 · 중독 대상 S2**에서 실행하거나 목표 분석을 선택한다. 합성 검산은 시치후샤가 먼저 S2를 사용하며 기존 독이 있는 대상과 없는 대상을 함께 친다. 중독 대상은 높은 저항과 두 상태의 면역에도 방어·속도 감소가 5턴 들어가지만 대조군에는 두 상태가 없다. 당시 모델은 미산정 접촉만 기록했으나 #616부터 공개 합산 계수를 사용한다. 이 재현은 **행동 조건 및 약화 대응 비교**이며 실전 클리어를 입증하지 않는다. 맨 왼쪽 결원·사망 시 처리와 AI 선택 순서는 미확인이다.

## 시치후샤 베리 하드: 맨 왼쪽 자리 교환 (#550)

**시나리오 빌더 → PvE 공개 모델 재현**에서 **맨 왼쪽 마법형**과 **맨 왼쪽 비마법형**의 “오프닝 재현”을 비교한다. 두 모델은 같은 이터널과 에어의 배치 순서만 바꾼다. 등록 입력의 시작 WG 55에서는 둘 다 턴 시작에 60으로 상한에 닿는다. 별도 대조로 시작 WG만 48로 낮추면 턴 시작에 둘 다 54가 되며, 느린 이터널(마법형)이 왼쪽이면 기본기 후 **54 유지**, 에어가 왼쪽이면 S1로 **60까지 회복**한다. 편성 선언 순서를 사용하며 속도, 유닛 ID나 다른 자리의 마법형 유무로 결정하지 않는다.

베리 하드 패시브 표에 따라 시치후샤에 들어오는 일반 WG 피해를 50% 감소시키며 버스트·협공·체인은 기존 값을 적용한다. 홀수는 기존 정수 보정 계약에 따라 남는 WG 피해를 내림하는 합성 가정이다. 기본기의 접촉과 최좌측 직업에 따른 WG 회복도 적용한다. 맨 왼쪽의 사망 슬롯을 그다음 생존자로 대체하지 않으며, 결원·사망 시 게임의 동작은 미확인이다. 피해·중독 틱은 #616부터 합산 계수로 정산한다. AI·실전 클리어·점수는 미확인이다. [시치후샤 공개 스킬 표](https://outerpedia.com/guides/joint-challenge/shichifuja)

## 시치후샤 베리 하드: 적 스킬·턴 시작·중독 (#606)

- 적의 `skill_used` 사건마다 보스 AG +20%p를 한 번 적용한다. 비공격 스킬과 버스트·협공·체인이 아닌 실제 추가/반응 스킬도 포함한다. 버스트, 협공, 체인 개시·참가는 #566의 일반 WG 피해 제외 조건과 일치시켜 제외한다. 다단·광역 접촉이나 입장 효과 횟수에는 비례하지 않는다. 실제 반응 스킬 포함 범위와 선택·정산 경계는 미관측이다.
- 보스 `turn_started`에서 베리 하드 최대 WG 60의 10%인 6을 회복한다. 기존 `recover_wg` 계약으로 최대치에서 제한하며 0 WG/Break를 복구하지 않는다. 합성 최대 WG를 수동 변경해도 이 모델의 고정 회복량은 6이다. 기존 S1 전량 회복 및 왼쪽 자리 규칙과 독립이다.
- S1은 접촉 대상에게 저항·면역을 무시하고 중독을 3턴 부여한다. 등록된 일반 중독 중 레인/노티아는 시전자 ATK 755‰를 쓰지만 시치후샤 원본 참조에서 해당 공식을 확인할 수 없다. 기존 엔진은 독 계열을 공통으로 분류하되 정의별로 틱 기준과 계수를 직접 선언하며, 예를 들어 그노시스 비엘라의 별도 산성 중독은 최대 HP 360‰다. 당시에는 상태 표지만 부여했지만 #616에서 별도의 동일 버전 원본으로 755‰를 확인했다. 반복 부여는 가정으로 지속시간을 갱신한다. S2는 이 상태 또는 기존 poison DoT가 있는 접촉 대상에게만 기존 약화를 적용한다.
- #587의 등록 모델·비교 목표·행동 계획은 그대로다. 등록 결과는 55→60으로 같고, 낮은 WG 48은 기존 입력을 덮어쓰지 않는 별도 인과 대조다. 보스 공격 HP 피해와 S3 계수는 #616에서 정량화한다. 격노, 실전 AI·클리어·점수는 미산정이다.

## 시치후샤 기본 공격 및 중독 계수 (#616)

[GV802 targets](https://github.com/Sevih/outerpedia/blob/ad64f76f62e5d28b7d4255e523d896e9c151658c/data/generated/damage/targets.json), [GV802 buffs](https://github.com/Sevih/outerpedia/blob/ad64f76f62e5d28b7d4255e523d896e9c151658c/data/generated/damage/buffs.json) 및 [GV903 targets](https://github.com/Sevih/outerpedia/blob/d452d70179fb55dbaaddfde650fa76ea4ffc15ce/data/generated/damage/targets.json), [GV903 buffs](https://github.com/Sevih/outerpedia/blob/d452d70179fb55dbaaddfde650fa76ea4ffc15ce/data/generated/damage/buffs.json)에서 같은 값이 확인된다. 몬스터 4634084 → 기술 112721/112722/112723. 기존 공개 스킬 설명의 의미와 일치한다. 실제 게임 원본 전체를 복제하지 않았다.

- S1/S2/S3 합산 피해율 1000/1200/1500‰, CT 0/2/5, 시작 CT 0/0/1. 클립 분할 자료가 없으므로 기존 단일 합산 클립으로 계산하며 실제 다단·절삭·명중 세부 순서를 확정하지 않는다. WG 피해 0은 유지한다.
- event_monster_buff_203_4의 마법형 상대 피해율 +5000‰: 기존 적 공격력 -90% 상태의 피해율 modifier가 마법형 시전자와 시치후샤 대상 표지를 판정한다. 비마법형과 별도 보스에게는 추가 보정하지 않는다. 공통 일반 피해율 합산 계약을 사용하며 일반/최종 감소 계산을 변경하지 않는다.
- event_monster_buff_196의 시전자 공격력 755‰, 3턴, 저항/면역 무시, 시전자 사망 제거. 기존 레인 독과 동일한 dynamic source_attack 및 poison DoT 계약을 사용한다. 반복 부여는 기존 갱신 가정 유지, 실제 중복 규칙은 별도 관측 사항이다.
- S3은 event_monster_buff_201의 독 대상 피해율 +1000‰, event_monster_buff_202의 S3 사용 후 +200‰ 최대 99스택을 적용한다. 독 판정은 공통 poison 계열을 사용한다. 다음 S3부터 누적하며 이번 공격에 소급하지 않는다. S2의 독 약화와 기존 AG·WG는 변경하지 않는다.
- 합성 ATK 5000, 피해 증가 0, 중립/DEF0 예에서 S1/2 = 5000/6000, S3 독 유무 15000/7500, 이후 독 대상 두 번째 S3 = 16500. 별도 ATK 10000, 공격 감소 후 1000, Light/Dark 1200‰ 및 보스 감소 120‰ 대조에서 마법형 7056/비마법형 1056; 별도 보스 1056. 독 틱 원시 피해 3775. 고정/저주 상한은 #607, 격노와 실전 AI·클리어·점수는 이 변경 범위가 아니다.

## 남은 PvE 계약과 재현 경계

| 범위 | 다음 검증이 필요한 이유 / 최소 재현 |
| --- | --- |
| 스토리·파밍 웨이브, 장기전 | 승인된 스테이지 편성과 스킬 계수, 상태 이월, 타깃 우선순위가 필요하다. 키메라 13의 1웨이브를 완료한 뒤 2웨이브에 AP·CP·CT·상태가 어떻게 넘어가는지 보여주는 명세 또는 정제 관측이 시작점이다. |
| 생태 조사 돌입/격노/실드 | 실드가 살아 있을 때만 WG를 막는 조건, 지속/해제 및 턴 종료 순서를 정해야 한다. 같은 공격을 실드 활성·해제 상태에 적용해 WG와 부가 효과를 비교해야 한다. |
| 합동 챌린지 점수 | 전투 배치와 기간 버전, 맨 왼쪽의 결원/사망 처리, WG 정수화·차감/회복 순서, 점수 계산과 보너스를 별도로 확인해야 한다. 현재 두 단일 아군 재현을 실제 두 자리 교환 판정으로 확대할 수 없다. |
| [월드 보스 라그나케우스](https://outerpedia.com/guides/world-boss/ragnakeus) 등 레이드·점수형 | 두 단계와 팀 교체가 별도 규칙이며 가이드의 리그/페이즈 표만으로 전환·종료/랭킹 점수나 페이즈 지속시간을 확정하지 못했다. 동일 조합에서 첫 팀→둘째 팀 전환 시 행동·상태·피해/점수 누적을 비교할 입력이 필요하다. |

기존 라이브러리 회귀가 모든 등록 `.expected.json`과 새 WG/접촉 불변식을 검사한다. 브라우저의 최소 경로는 Console/Server를 같은 구성으로 빌드하고 `cd web && node scripts/stage.mjs --native-test-fixtures && node scripts/verify-pve-openings.mjs`로 재현한다. 기본 구성은 Debug이며 Release를 검사할 때 `BATTLELAB_CONFIGURATION=Release`, 재사용할 Chromium 경로는 선택적으로 `BATTLELAB_CHROMIUM`으로 지정한다. 이미 WASM을 스테이징한 디렉터리에서는 Native 전용 스테이징 대신 해당 라이브러리를 사용한다.

### Builder WG provenance (D17.1 follow-up)

In the observed PvE mode, an omitted maximum uses the selected definition's published stage maximum, if available; an explicitly blank maximum disables WG. A manually set maximum and initial WG belong to the battle slot. Party and joint candidates preserve both fields; definition defaults follow the incoming definition and invalid combinations are rejected, never clamped. Saved drafts with an explicit number keep that number, since previous drafts did not record whether it was entered manually. Resetting to the definition default clears both overrides. Changing battle mode retains the fields but emits WG only in observed PvE.

The DSL supports `(weakness_gauge MAXIMUM [INITIAL])` with `1 <= INITIAL <= MAXIMUM`; setup at WG zero or initially active Break is not supported. An omitted gauge is not active Break. Boss coefficients absent from the public skill table remain unquantified; modeled damage dealt to the boss and scripted/observable actions are not evidence of survivability or a real clear.

### 시치후샤 체인 외 고정 피해와 저주

[베리 하드 공개 패시브](https://outerpedia.com/guides/joint-challenge/shichifuja)의 1,000 상한을 수신 피해 요청마다 실드 전에 적용한다. 일반 공격·추가 피해 중 고정값 요청과 독립적인 `curse` 틱이 해당한다. 체인 개시·참가가 직접 만든 고정 피해에는 상한을 적용하지 않는다. 체인에서 부여된 저주도 이후 보유자 턴에 독립 틱으로 실행되면 상한을 적용한다. 저주 폭발, 실게임 정산 단위, 체인 도중 별도 틱의 실제 사례는 미확인이다. 이번 모델은 폭발을 상한에 포함하지 않는다.
