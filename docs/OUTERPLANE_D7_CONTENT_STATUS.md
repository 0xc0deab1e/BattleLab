# OUTERPLANE D7: 현재 콘텐츠 지원과 통합 blocker

기준 BattleLab main `9ba43fc86b20bf18190e6e389785c0bc9268d0c0` ([D6 #145](https://github.com/0xc0deab1e/BattleLab/pull/145) 병합 이후). 이전 [D0 #130](https://github.com/0xc0deab1e/BattleLab/pull/130), [D1 #132](https://github.com/0xc0deab1e/BattleLab/pull/132), [D2 #135](https://github.com/0xc0deab1e/BattleLab/pull/135), [D3 #138](https://github.com/0xc0deab1e/BattleLab/pull/138), [D4 #140](https://github.com/0xc0deab1e/BattleLab/pull/140), [D4.1 #142](https://github.com/0xc0deab1e/BattleLab/pull/142), [D5 #144](https://github.com/0xc0deab1e/BattleLab/pull/144), D6의 근거를 보존한다. 현재 상태의 기준은 [통합 관리표](../content/packs/outerplane/observations/d7-blocker-registry.csv)다. 오래된 감사 문서의 ‘미지원’은 그 시점의 판단이며 현재 판정을 덮어쓰지 않는다.

## D7 시점 관리표 집계

이 표는 D7 완료 시점의 기준값이다. 이후 반영 결과는 [D8 재검토](OUTERPLANE_D8_CONTENT_REVIEW.md) 및 현재 통합 관리표를 참조한다.

기존 **415개 감사 근거 연결 → 고유 항목 183개**(232개 겹치는 근거를 같은 항목으로 연결). 한 원본 행이 자기 피해 클립 미확인과 역할 효과 미지원처럼 독립적인 두 문제를 지적하면 두 근거 연결로 계산한다. 따라서 415는 CSV 물리 행 총수나 각각 독립적인 결함 개수가 아니다. 이미 해결된 C5의 부모·자동 WG, C6의 다섯 체인 수명과 공통 개시도 닫힌 항목으로 남겨 같은 엔진 작업을 재개하지 않는다.

| D7 완료 시점 상태 | 건수 |
| --- | ---: |
| 해결 | 28 |
| 부분 지원, 후속 작업 있음 | 32 |
| 미해결 | 123 |
| 남은 155건의 주 원인 | 실제 게임 관측 115, 엔진 계약 29, 원본 부족 8, 출처 충돌 3 |

각 OPB ID는 캐릭터/스킬, 원본 효과, 상태, 주원인, 관련 계약과 선행 OPB ID, 해결 조건 및 검증 방법과 과거 감사 위치를 연결한다. 동일 기능 아래 여러 캐릭터가 있어도 호출자·상태·실험 경계가 달라 한 해결로 닫히지 않으면 개별 행으로 유지한다. 엔진 작업 묶음의 영향 행은 중복 가능하여 단순 합산하지 않는다. [후속 계약 및 관측 계획](OUTERPLANE_D7_FOLLOWUP.md)은 기존 번호를 재사용하지 않고 계약별 해결 범위와 우선 실험 7개를 제공한다.

## 실제 콘텐츠 변경

- **슈 `OPB-shu-s1-ee-wg`:** `3801/3819/3820/3821`의 Lv.1–5 선택 S1·버스트 WG 1/2/2/2/2 및 `BID_CEQUIP_2000038` +1을 같은 접촉 정산에 넣었다. 기본/+10 별칭 동시장착은 중복 지급하지 않는다. 자동 협공은 선택 WG를 상속하지 않으며 전용 자동기 클립/수치는 별도 보류다. 이 항목의 해결로 D5 선택 무버스트 S1 WG 잔여 적용 범위가 **131→132종**이 됐다.
- **청운의 꿈 엠버 `OPB-summer-ember-s3-cooldown`:** S3 `10603`의 GV702/GV801 원본 및 [공개 도감](https://kr.outerpedia.com/characters/summer-knights-dream-ember)의 최대 레벨 CT 4에 맞춰 Lv.4–5를 5→4로 수정했다. 실행 후 턴 차감 값은 3이다.
- **청운의 꿈 엠버 `OPB-summer-ember-s3-boss-nonlethal`:** S3의 `2000106_3_5/6` 및 자식 효과를 따라 보스에게만 공격 뒤 대상 최대 HP 8%, 푸른 열정 5중첩이면 16%를 적용한다. 기존 엔진의 비살상 고정 피해 계약을 사용했다. 원래 공격 전 자신의 HP 비례 별도 피해, 스택 제거 및 장비는 바꾸지 않았다. 보스는 추가 피해로 HP 1 아래로 떨어지지 않으며 일반 적은 이 후속 피해를 받지 않는다.

세이란 S3 `2303`(2025-10-23 공식 밸런스 자료와 고정 행이 충돌해 적용 버전 대응 미확인)와 코어 융합 스노우 S2 `352`(Lv.4 raw `cool`만 5이고 `startCool` 및 공개 강화 표기는 3 유지)의 선언값은 바꾸지 않았다. 확인 도구가 두 항목을 **원본값과의 불일치**로 표시하는 것이 곧 구현 버그 판정은 아니다.

## 지원 범위: 분모를 분리한다

최신 공개 [Outerpedia 도감](https://outerpedia.com/characters)과 [버전 파일](https://github.com/Sevih/outerpedia/blob/main/data/generated/game-version.json) 확인 시 GV **1.11.801**이다. [공개 캐릭터 파일](https://github.com/Sevih/outerpedia/blob/main/data/generated/characters.json)의 Git blob `c654d75d963b6e91b6a9f06adac4b9eb1eeb0212`와 실제 대조 바이트가 같다. [고정 원본](https://github.com/Sevih/outerpedia/tree/44ddcafa295d97314524c1616aa380a490c68da6/data/generated)의 캐릭터/스킬 수치와 동일 ID를 비교했다. 최신 공개 명단 밖의 미공개 캐릭터는 분모에 넣지 않는다.

| 항목 | n/m | 기준 |
| --- | ---: | --- |
| 캐릭터 등록 | 132/132 | 공개 플레이어블 ID와 D1 ID 및 등록 파일 1:1 |
| 일반 스킬 | 132/132 | 캐릭터 S1/S2/S3 슬롯별 정의 하나씩. 수동 선택이 아닌 패시브 슬롯 포함 |
| 피해 정량화 | 132/132 | 체인 외 정수 피해가 하나 이상 있는 캐릭터. 모든 형태의 정량 완료가 아님. 일반 슬롯 396개 중 비교 가능한 계수/타격 피연산자 일치 293개 |
| 버스트 | 132/132 | 적어도 한 스킬에 버스트 선언. 동일 AP 비용 확인 130개 슬롯, 발동 의미와 활성 등급은 별도 |
| 초월 | 132/132 | 공통 체인 WG를 제외한 고유 성장 해금이 하나 이상 |
| 전용장비 | 111/132 | 장비 ID를 소비하는 표준 EE 조건/스탯 연산이 캐릭터 DSL 안에서 구조적으로 탐지된 수. 그 외 21종의 게임 효과 부재를 뜻하지 않으며 모든 강화·조립·전투 효과 완료 수가 아님 |
| 체인 공격 | 132/132 | 등록된 체인 스킬. D6 체인 범위 완전 52, 부분 80 |
| 탈리스만 | 15/15 계열 등록, 13/15 효과 일부 실행 | 원본 82 ID; D3/D5 기준 완전 0, 부분 13, 메타데이터만 2 |
| 전체 캐릭터 지원 | 완전 0/132, 부분 132/132, 미지원 0/132 | 소유자·피격자·단계·형태·장비·자원 및 시간/턴 경계 등 관련 알려진 규칙이 모두 관측·실행 확인되고 열린 항목이 없을 때만 완전. 전 등록의 현재 상태는 부분 |

## 재실행

```sh
python3 scripts/build-outerplane-blocker-registry.py --check
python3 scripts/test_verify_outerplane_content.py
python3 scripts/verify-outerplane-content.py \
  --source /path/to/pinned-gv801 \
  --public-characters /path/to/current/characters.json \
  --strict-structure --rows /tmp/outerplane-d7-findings.csv
```

원본 폴더에는 `game-version.json`, `characters.json`, `damage/characters.json`(`damage_characters.json` 이름도 허용)이 필요하다. [재실행 결과 스냅샷](../content/packs/outerplane/observations/d7-content-coverage-gv1.11.801.json)의 분류는 **일치 2,795 / 불일치 2 / 미지원 53 / 자동 판정 불가 420 / 원본 부족 1,000**이다. 결과 한 줄은 검사 한 건이며 blocker 수가 아니다.

검증기는 괄호·인용·주석을 인식하고 스킬 레벨별 선언을 병합한다. 검증 대상은 ID/등록·확정된 상태 의존성, 직접 CT/B0 계수와 타격 순서·반복, 원본 버스트 AP 가격, 문법적으로 단순한 접촉 WG, 감사표의 체인 정량 선언 및 D7 완료 항목의 세 가지 증거다. 인접한 같은 계수의 타격만 목적상 동일한 순서로 접고, 실제 난수 재사용·실드·정수 피해·적용 시점의 동치를 추정하지 않는다. 다중/조건부 클립, AP·CP 획득 경계, 초월/전용장비 실효성, 자기/아군/장비 간 합성은 자동 판정 불가 또는 자료 부족으로 분리한다. `--strict-structure`는 검증된 구조·등록 불일치에서만 실패한다. 따라서 위 두 출처 충돌은 성공적인 명령 실행에서도 행으로 남는다.

기존 Native 회귀·표준 Native/WASM 콘텐츠 검사로 실제 AP/WG/HP/쿨타임과 비살상을 별도로 검증한다. 엔진·DSL 파서와 CI 워크플로 정의는 변경하지 않았다.
