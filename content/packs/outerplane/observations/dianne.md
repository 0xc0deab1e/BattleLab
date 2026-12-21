# 다이안

명속성 회복형 세이지, 태생 3성. 출처: [한국어 Outerpedia](https://kr.outerpedia.com/characters/dianne), [영어 Outerpedia](https://outerpedia.com/characters/dianne), [GameWith](https://gamewith.jp/outerplane-jp/528242), [출시 당시 초월표](https://outerplane.fandom.com/wiki/Dianne). 공개 스킬표 GV 1.11.702를 사용한다. 수동 기본값은 Lv.120 6성 기아스 ON 표시값이며, 속도 122에서 표시된 자체 초월 +10을 빼고 112로 둔다. 다른 상시 스탯은 표시값을 채택하므로 3성의 실제 무장비 값으로 해석하지 않는다. 실제 계정 Import ID는 초상화 파일 IMG_2000074에서 추론, 계정 검증 미실시.

## 스킬 효과 감사

- S1: 최고 공격력 아군에게 AG +10/10/10/10/20%p. 발동률 85/85/100/100/100%. 최고 공격력에 자신을 포함한다는 모델은 유지했다.
- S2: 대상별 최대 HP 10/10/10/10/20% 회복, CT 5/5/5/4/4턴. Lv3부터 아군의 유한 강화 지속시간 +1턴. 기본/B1–2의 피해 대상당 AG +10%p는 원본 DAMAGE 행을 따른다. 현재는 피해 대상의 고유 수 대신 접촉 대상을 세므로 차단 등 경계에서 다를 수 있다.
- B1은 AG를 아군 전체로 바꾸고 가장 빠른 아군에 AP +25. B2부터 아군 전체에게 대상별 최대 HP 15%의 1턴 지속 회복을 부여한다. 현행 공통 상태의 턴 시작 회복을 사용하고 자체 강화 연장 뒤에 부여한다. 발동 시점·재부여 순서는 게임 검증 전이다. B3는 지속 회복을 상속하고 AP를 전체 +50으로 교체한다. B3 원본은 전체 AG 부여용 SKILL_FINISH 행은 있으나 B1–2의 100‰ DAMAGE 행이 직접 연결되지 않는다. B3의 기존 전체 AG 산식은 보존했다.
- S3: 약화 전체 해제, 면역 2/2/2/2/3턴, 대상별 최대 HP 15/15/15/25/35% 회복. CT 5/5/4/4/4턴. 원본 해제의 OWNER_HAS_BUFF 9997이 정확히 어떤 조건인지 미확인이라 한국어 설명대로 전체 해제를 유지했다.
- GV 1.11.702를 수치 기준으로 삼고 별도로 고정한 GV 1.10.602 한국어 스킬 데이터와 일치하는 항목을 교차 확인했다. 별도의 고정 캐릭터 초월 표에서 4/6성 각각 팀 속도 +5, 6성 입장 AP +25를 확인했다. GameWith의 다른 표는 변경 근거로 삼지 않았다. 수동은 전원, assembled 제공자는 다른 아군만 부여하는 기존 방식을 유지했다.
- 전용장비는 공격 명중 시 아군 전체 AG +5/8%p를 attack_contact owner Trigger로 표현하고 전체 턴당 1회 제한한다. [고정 전용장비 데이터](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/equipment/passives.json)가 +5/+8%p와 턴당 1회를 확인한다. 원본은 SKILL_FINISH의 OWNER_NONMISS로 정의하므로 실제 명중 대 접촉 차이, 처리 순서와 턴 경계는 가설이다. 피격 AP 및 별도 WG·CP·체인 규칙은 이번 변경 범위가 아니다.

## 회귀

Seed 17, 두 적 대상 S2 Lv5: 최대 HP 1000인 아군의 HP 400→600, 시전자 AG +20%p. 집중 테스트는 다른 최대 HP, 각 강화 단계와 B2·B3의 지속 회복 부여·첫 회복을 검증한다. 실제 게임 관측은 미실시.

## 공격계수 보완

[추출 데이터](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/characters.json), GV 1.11.702. 피해 증가 보정은 [효과 데이터](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/buffs.json)의 발동 단계와 계층을 따른다. 클립 표기는 계수와 반복 횟수다.
- S1 (`hubby-captured`, 원본 7401): Lv.1–5 980/1080/1080/1180/1180‰, 클립 [(200, 1), (350, 1), (450, 1)]
- S2 (`not-letting-you-go`, 원본 7402): Lv.1–5 720/820/820/820/820‰, 클립 [(175, 1), (275, 3)]
  - B1 원본 7419: 720/820/820/820/820‰, 클립 [(175, 1), (275, 3)].
  - B2 원본 7420: 720/820/820/820/820‰, 클립 [(175, 1), (275, 3)].
  - B3 원본 7421: 972/1072/1072/1072/1072‰, 클립 [(333, 2), (333, 1)].
- S3 (`blessed-wedding-road`, 원본 7403): Lv.1–5 940/1040/1040/1040/1040‰, 클립 [(250, 4)]


## D9 Find Weakness 부분 반영

GV 1.11.801 원본 `2000074_chain_1_1`의 피해율 500‰와 활성 Break 조건을 반영했다. 첫 순번 Starter의 참가 공격 및 해당 WG 정산 뒤 살아 있는 아군 전체에 2턴 효과를 부여한다. D11.3에서는 상태 공통 규칙을 소비하므로 받은 아군의 기존 정수 피해 요청에 모두 적용한다. 접촉만 구현된 공격, 고정 피해와 DoT에는 증폭을 적용하지 않는다. 조건·지속시간은 합성 회귀로 확인했으며 실제 게임 동시 부여·중첩은 미확인이다.

## 이노센트 러브 암속성 피해율 (#527)

GV1.11.802 [장비 설명](https://outerpedia.com/equipment/innocent-love) 및 [고정 장비 원본을 정규화한 표](https://github.com/Sevih/outerpedia/blob/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/data/generated/damage/equipment.json)에서 장비 `2000074`의 주옵션 그룹 `2000074` → `20074` → `BID_CEQUIP_MAIN_DMG_LIGHT`을 확인했다. +0~+10의 암속성 대상 정량 피해율은 순서대로 170/175/180/185/191/197/203/209/216/223/230‰다. [장비 ID](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/equipment.json) · [옵션](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/options.json) · [강화별 수치](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/buffs.json).

기존 Import는 장착 ID를 `dianne-ee`와 강화 단계로 전달한다. 조립 경로는 이 옵션을 전투 전용으로 분류하므로 일반 피해 증가 스탯에 더하지 않는다. 전투에서는 기존 장비 피해율 계약으로 피해 대상마다 한 번 적용한다. 정식 +10과 기존 `dianne-ee-plus10`이 함께 전달되어도 한 번만 적용하며 기존 게이지 +5/+8%p를 유지한다. 피격 AP·명중 경계·실게임 피해 절삭은 이 변경으로 검증하지 않았다.
