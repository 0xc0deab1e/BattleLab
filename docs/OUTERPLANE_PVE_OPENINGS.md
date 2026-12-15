# OUTERPLANE PvE 공개 모델: 오프닝 비교 (D03)

관련: [#418](https://github.com/0xc0deab1e/BattleLab/issues/418), [#391](https://github.com/0xc0deab1e/BattleLab/issues/391), [#397](https://github.com/0xc0deab1e/BattleLab/issues/397), [#399](https://github.com/0xc0deab1e/BattleLab/issues/399), [구스타프 #437](https://github.com/0xc0deab1e/BattleLab/pull/437). 검토 기준은 2026-12-15이며 실제 게임 실행·캡처·개인 계정 자료는 사용하지 않았다.

## 사용

1. **시나리오 빌더 → PvE 공개 모델 재현**에서 실험을 선택한다.
2. **오프닝 재현**은 등록 문서와 의존성만 따로 실행한다. 빌더의 현재 편성은 바꾸지 않는다. 상대 WG, 행동 순서와 미산정 접촉은 기보로 확인한다.
3. **목표 분석**은 같은 등록 입력·Seed 12로 선택된 오프닝의 목표를 검사한다. 후보 간 차이는 별도 두 실행의 기보를 비교한다. **DSL 편집기에서 열기**로 합성 시작 조건·아군·행동을 명시적으로 바꿀 수 있다.
4. 보스만 재사용하려면 **도감 → 고급 콘텐츠 관리 → 콘텐츠 라이브러리** 또는 빌더의 도감 추가에서 미확인 키메라·시치후샤를 고른다. 보스 정의에 WG 최대치와 시작값이 내장되는 것은 아니다. 편성에서 WG를 각각 63/60으로 지정하고 아래의 모델 범위를 유지한다.

## 출처와 상충 처리

- [Outerpedia 미확인 키메라 가이드](https://outerpedia.com/guides/special-request/chimera) 표의 생태 조사 13단계, [시치후샤 합동 챌린지](https://kr.outerpedia.com/guides/joint-challenge/shichifuja) 2026년 12월/베리 하드 표의 스탯·스킬 설명을 인용했다. 배치와 속성은 Outerpedia GV 1.11.802, 커밋 [a7143c1](https://github.com/Sevih/outerpedia/tree/a7143c1f85c3c0032a07f34e13ef245a4f821bd9)의 [encounters.json](https://github.com/Sevih/outerpedia/blob/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/data/generated/encounters.json)과 [monsters.json](https://github.com/Sevih/outerpedia/blob/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/data/generated/monsters.json)으로 교차 확인했다. 키는 키메라 `50101013 → 403400262`(2웨이브, 땅), 시치후샤 `90300200 → 4634084`(어둠)이다. 몬스터 성장 범위의 max를 스테이지 시트로 대체하지 않았다. [공개 코드 라이선스](https://github.com/Sevih/outerpedia/blob/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/LICENSE)는 별도로 확인했다. 여기에는 필요한 사실값과 새 DSL만 있으며 데이터셋 전체, 이미지, 가이드 원문, 외부 코드를 복제하지 않았다.
- [공식 12/8 업데이트 공지](https://annoucements.outerplane.major7.kr/2026/12/03/12-8-tue-update-details/)는 베리 하드 및 시치후샤 합동 챌린지·랭킹 구간을 확인하는 데만 사용했다. [별도 차원 특이점 키메라의 공식 공지](https://annoucements.outerplane.major7.kr/2026/09/07/0908pne/)는 생태 조사 수치로 가져오지 않았다. [공식 알려진 문제](https://annoucements.outerplane.major7.kr/2026/12/08/issues-known-issues-12-8-maintenance/)는 스토리 베리 하드에서 일부 툴팁과 실제 실행이 다를 수 있다고 밝힌다. 구스타프의 기존 부분 모델을 유지했다.
- 키메라: HP 167,393, ATK 7,756, DEF 5,013, SPD 176, WG 63. 선택 가능한 기본 2대상/방어 증가 중 광역, 두 광역기의 CT 5/4, 공용 방어·속도 증가를 5턴 적용한다. 피격 AG 10%p는 **피격 행동당 한 번**이라는 모델 경계를 사용한다. 빙결만 기존 공용 면역으로 연결했다. 공격 피해, 화상·스턴, 저체력 보정, 실드·격노·특정 속성 추가 WG 보정은 넣지 않았다. 공용 방어·속도 증가 배율과 RNG는 기존 BattleLab 규칙이다.
- 시치후샤: HP 2,000,000, ATK 5,000, DEF 0, SPD 200, WG 60. 세 광역기의 범위와 CT 2/5, 기절·빙결·침묵·도발 면역, 단일 생존 아군이 비마법형일 때 기본기 후 WG 완전 회복을 구현했다. 공격력 -90%는 별도 공격력 비율 보정이 없는 오프닝 입력에서만 비교한다. 실제 다인 편성의 **최좌측**을 이 명령으로 대체하지 않는다. 최대 WG 60과 달리 초기 WG 55는 버튼이 붙은 합성 상태다. 턴 시작 WG 회복, 일반 공격 WG 감소율, 마법형이 주는 피해 배율, 독·상태 저항 무시, 격노 및 점수는 넣지 않았다.

## 대표 검산 결과

| 입력 | 모델 결과 |
| --- | --- |
| 키메라 시작 AG 95 | 에어 → 키메라 → 이터널. 대상 HP 감소 합계 1,049, WG 63→61→60. |
| 키메라 시작 AG 82 | 에어 → 이터널 → 키메라. 대상 HP 감소 합계 1,153, WG 63→61→60. |
| 초기 WG 2인 키메라 | Lv2 에어 첫 공격에서 WG 2→0 및 Break 진입. |
| 시치후샤를 이터널 한 명이 상대 | WG 55→53, 기본기 후 53 유지. |
| 시치후샤를 에어 한 명이 상대 | WG 55→53, 기본기 후 60으로 회복. |

두 키메라 실험의 목표는 이터널의 선행과 대상 정산 피해 1,100 이상을 함께 확인한다. 에어·이터널의 스탯 및 스킬은 현재 BattleLab 모델에 합성 속도·가속 입력을 붙인 것이며 계정 수치가 아니다. 보스 접촉 피해는 미산정이라 생존·클리어·점수 판정을 성공으로 표시하지 않는다. 한 Seed의 결과가 게임이나 정책 전체의 기대값은 아니다.

## 남은 PvE 계약과 재현 경계

| 범위 | 다음 검증이 필요한 이유 / 최소 재현 |
| --- | --- |
| 스토리·파밍 웨이브, 장기전 | 승인된 스테이지 편성과 스킬 계수, 상태 이월, 타깃 우선순위가 필요하다. 키메라 13의 1웨이브를 완료한 뒤 2웨이브에 AP·CP·CT·상태가 어떻게 넘어가는지 보여주는 명세 또는 정제 관측이 시작점이다. |
| 생태 조사 돌입/격노/실드 | 실드가 살아 있을 때만 WG를 막는 조건, 지속/해제 및 턴 종료 순서를 정해야 한다. 같은 공격을 실드 활성·해제 상태에 적용해 WG와 부가 효과를 비교해야 한다. |
| 합동 챌린지 점수 | 전투 배치와 기간 버전, 맨 왼쪽의 결원/사망 처리, WG 정수화·차감/회복 순서, 점수 계산과 보너스를 별도로 확인해야 한다. 현재 두 단일 아군 재현을 실제 두 자리 교환 판정으로 확대할 수 없다. |
| [월드 보스 라그나케우스](https://outerpedia.com/guides/world-boss/ragnakeus) 등 레이드·점수형 | 두 단계와 팀 교체가 별도 규칙이며 가이드의 리그/페이즈 표만으로 전환·종료/랭킹 점수나 페이즈 지속시간을 확정하지 못했다. 동일 조합에서 첫 팀→둘째 팀 전환 시 행동·상태·피해/점수 누적을 비교할 입력이 필요하다. |

기존 라이브러리 회귀가 모든 등록 `.expected.json`과 새 WG/접촉 불변식을 검사한다. 브라우저의 최소 경로는 Console/Server를 같은 구성으로 빌드하고 `cd web && node scripts/stage.mjs --native-test-fixtures && node scripts/verify-pve-openings.mjs`로 재현한다. 기본 구성은 Debug이며 Release를 검사할 때 `BATTLELAB_CONFIGURATION=Release`, 재사용할 Chromium 경로는 선택적으로 `BATTLELAB_CHROMIUM`으로 지정한다. 이미 WASM을 스테이징한 디렉터리에서는 Native 전용 스테이징 대신 해당 라이브러리를 사용한다.
