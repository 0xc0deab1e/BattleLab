# OUTERPLANE D16: 편성 분석 시나리오

[라이브러리 등록](../content/packs/outerplane/registrations/d16-lineup-analysis.json)에 실전 편성에서 나올 법한 선택 문제를 다섯 가지로 나누어, **실제 유닛 DSL과 합성 입력**으로 재현한다. 실제 계정·전투 기록이 아니다. 속도와 HP, 초기 게이지·AP·CP·WG, Seed, 장비 및 스킬 단계는 재현을 위한 입력이다. 생략한 스탯은 등록 정의에서 가져오며, 초기 상태는 기존 입장 효과로 만든다. CP/AP 기본 가설을 따로 활성화하지 않는다.

**실행:** [콘텐츠 라이브러리](SCENARIO_BUILDER_GUIDE.md#등록된-정의-사용)에서 아래 ID를 불러와 일괄 실행하거나, 같은 상태에서 단계별 실행으로 지정한 행동을 제출한다. 등록 JSON에 의존성 목록이 있으며 대응 `.battle`이 실행 입력, `.expected.json`이 Seed 고정 회귀다. 문서의 대안은 해당 `.battle` 사본에 명시된 줄만 수정하고 같은 의존성으로 실행한다. 두 경로의 피해 결과는 각 입력의 모델 결과이지 게임 실측이나 확률 추정이 아니다.

## 아메·델타·데미우르고스 루나: 극야 궁극기 두 번

- **입력:** [네 대상](../content/packs/outerplane/scenarios/d16-ame-delta-polar-loop.battle), [세 대상](../content/packs/outerplane/scenarios/d16-ame-delta-polar-three.battle). Seed 35, 수동 아메 속도 296/게이지 100/4★·전용장비 +10·S2 Lv5, 델타 208/88/5★·S2·S3 Lv5, 루나 190/60/5★·AP 175·S2·S3 Lv5. 적은 HP 10,000씩.
- **두 번 사용:** 아메 깨달음 → 델타 리버스·추가 턴 이카루스(루나) → 루나 아브락사스·추가 턴 극야 S3 → 아메 회개(수동) → 극야 S3. 첫 극야 S3의 선택 턴 정산 직후 루나 AP 225, 게이지 125%, S3 CT 0이다. 만다라 회개의 게이지 반영은 정산에 포함한다.
- **반례:** 세 대상 경로에서는 같은 구간 마지막 선택에서 S3 대신 헤븐즈 폴 B3가 가능하다. 극야 S3는 한 번만 사용하고 AP 25가 남는다. 세 대상과 네 대상은 대상 수와 마지막 행동이 다르므로 총 피해만으로 스킬 배율을 역산하지 않는다.
- **명세/경계:** [아메](../content/packs/outerplane/observations/mystic-sage-ame.md)의 만다라와 [델타](../content/packs/outerplane/observations/demiurge-delta.md) S3 Lv5 추가 턴·S2 Lv4+ 게이지 +70%p, [루나](../content/packs/outerplane/observations/demiurge-luna.md)의 극야 S3 대상당 +25%p·CT −1을 연결했다. 정산 순서와 상대가 행동하기 전의 속도 구간은 이 모델·입력에 한정한다. 이 두 입력에는 실제 적 선택 행동 사건이 없다.

## 백야와 극야: 같은 편성에서 입력·턴·대상 비교

- **동일 입력 대안:** 네 대상 시나리오에서 `max_turns`를 4로 설정하고 아브락사스부터 마지막까지의 행동을 모두 `(act luna moonlight-heralding-dawn foe)` 하나로 교체한다. 루나는 백야 그대로 단일 S3를 쓴다. 첫 적만 HP 8,947이 되고 나머지는 10,000이며 루나 AP 200·게이지 25%·S3 CT 4다.
- **극야 비교:** 같은 원본의 첫 다섯 행동만 남기고 `max_turns`를 5로 두면, 선택 대상이 없는 극야 S3가 적 넷을 타격한다. 아브락사스 직후 추가 턴이고, 위의 AP·게이지·CT 차이를 재현한다. 백야에 적 ID를 빼거나 극야 S3에 이전 대상 ID를 그대로 넘기는 것은 전술 실패가 아니라 대상 계약 위반이다.
- **명세/경계:** 백야 단일/극야 광역과 아브락사스의 형태 전환·추가 턴은 [루나 관측 기록](../content/packs/outerplane/observations/demiurge-luna.md)의 공개 명세 범위를 사용한다. 만다라가 있는 합성 편성의 HP 차이를 형태 자체의 피해량으로 해석하지 않는다.

## 산타 걸프렌드 루나: 6★ 선물 상자 10개

- **입력:** [산타 시나리오](../content/packs/outerplane/scenarios/d16-santa-ten-gifts.battle). Seed 77, 루나 6★·S1 Lv5·게이지 100·AP 150(입장 +50 전)·HP 400/1,000·공격력 100·무장비. 아군 1기, 적 HP 20,000·WG 50.
- **경로:** 기프티 홀리데이 → 산타 캐논 B3 → 추가 턴 홀리데이 → 산타스 프리. 상자 10개, 팀 선물 상태, 두 번의 자동 산타 캐논, 루나 HP 600·적 HP 13,185. **반례:** `growth`를 5로만 바꾸면 같은 행동은 가능하나 상자 9개·팀 상태 없음·자동 산타 캐논 0번·적 HP 16,496이다.
- **명세/경계:** [등록 관측](../content/packs/outerplane/observations/santa-sweetheart-luna.md)의 선물 상자 문턱과 6★ 턴/추가 공격을 사용했다. 대안과의 피해 차이는 상자·자동 공격 전체의 결과다. 다수 대상 자동 공격 및 피해 상한의 미관측 범위는 판단하지 않는다.

## PvE Break: 다이안 Starter와 레이 도적 탈리스만

- **입력:** [체인 시나리오](../content/packs/outerplane/scenarios/d16-break-find-weakness.battle). Seed 23, 시작 CP 50, 베스·다이안·달리아·레이 모두 3★/공격력 100, 레이 도적 탈리스만 6★ +10. 동일 HP 10,000 보스 둘의 WG만 각각 20 중 1·50 중 50으로 다르게 설정한다.
- **경로:** 베스 S1으로 첫 보스를 Break → 레이로 체인 개시, 참가 순서 다이안→레이→달리아→베스. 첫 보스 HP 9,425, 대조 보스 9,694. **반례:** 마지막 `act`에서 레이와 다이안 순서를 맞바꾸면 체인은 성공하지만 다이안 Starter가 발동하지 않아 HP는 9,525·9,694다.
- **명세/경계:** [다이안 체인](../content/packs/outerplane/observations/dianne.md), Find Weakness +50%, [도적 장비](../content/packs/outerplane/registrations/talismans.json) +10의 활성 Break 대상 +10%를 정수 피해율에서 합성한다. 50 CP는 준비 입력으로, 모드별 실제 수급과 브레이크 전환 타이밍은 단정하지 않는다.

## 노티아·삼장법사 아메: 첫 적 행동보다 빠른 중독·만다라

- **입력:** [성공](../content/packs/outerplane/scenarios/d16-notia-mandala.battle), [행동 순서 반례](../content/packs/outerplane/scenarios/d16-notia-enemy-first.battle). Seed 44, 아메 3★·게이지 100·전용장비 +10·S2 Lv5. 노티아 5★·게이지 80(반례 70)·AP 160·공격력 120·효과 적중 999·전용장비 기본·S1 Lv5. 적 HP 10,000·게이지 99·저항 0·WG 30.
- **성공:** 아메 깨달음 → 노티아 기민한 검무 B3(중독) → 자동 결정 쇄도 → 만다라 회개 → 적 첫 대기. 노티아 턴 정산 직후 노티아 AP 0·게이지 45%·결정 쇄도 CT 3, 아메 AP 0·게이지 60%·깨달음 CT 2, 적 WG 24·중독 인스턴스 2개다. 적 첫 행동 뒤에는 노티아 게이지 47%를 기록한다.
- **반례:** 적이 먼저 대기한 뒤 같은 세 행동이 정산된다. 최종 이벤트 개수만 보면 양쪽 모두 노티아 B3·결정 쇄도·아메 회개가 한 번씩이므로 적 첫 행동을 기준으로 순서를 비교한다.
- **명세/경계:** [노티아](../content/packs/outerplane/observations/notia.md)의 중독과 약화 반응, [아메](../content/packs/outerplane/observations/mystic-sage-ame.md)의 만다라를 결합했다. 자동 행동의 상호 정산 순서는 현 엔진의 선택 정책과 효과 판정으로 재현되며, 전 게임 모드의 실제 순서를 보증하지 않는다.

별도 피해 측정 경계 예제: 기존 `lisha-attack-up-cycle`은 정량 S3 다음 비정량 광역 S2의 접촉 3회가 남는다. HP 손실을 0으로 보지 않으며 기존 Runtime의 완전 합계는 `null`이다.
