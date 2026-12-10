# OUTERPLANE D17: 분석 결과와 반례 재현

A1 `#167` 및 A2 `#168`이 병합된 `01e43d9`에서 검증했다. [D16 고정 입력과 의존성](https://github.com/0xc0deab1e/BattleLab/blob/3cf8f5c594f55d307bf1ea3143b930e8940258c1/content/packs/outerplane/registrations/d16-lineup-analysis.json)은 실제 유닛과 합성 스탯의 편성 예제다. D17 회귀는 열린 D16 PR에 의존하지 않는다. 테스트는 같은 유닛으로 최소 재현 입력을 구성하거나 main에 등록된 콘텐츠를 로드한다.

## 선택 경로와 체크포인트

[Native 회귀](../tests/BattleLab.Dsl.Tests/AnalysisDiagnosticsTests.fs)의 A1 조건식으로 노티아 B3 → 결정 쇄도(FollowUp) → 회개(Reaction) → 적의 첫 직접 선택을 엄격한 순서로 검사했다. D16 입력 전체는 단일 계획으로 재생했다. 직접 선택과 자동 행동을 구분하고, 상태는 사건 발생 도중이 아닌 **해당 사건을 담은 첫 완료 체크포인트**에서 읽었다.

| 고정 입력 | 목표 판정 | 첫 목표 행동의 정산 상태 |
| --- | --- | --- |
| `d16-notia-mandala`, 노티아 초기 AG 80 | Yes: 적 첫 행동 전에 연쇄 완료 | 2번째 선택 후 노티아 AP 0/AG 45%/결정 쇄도 CT 3, 아메 AP 0/AG 60%/깨달음 CT 2 |
| `d16-notia-enemy-first`, 초기 AG 70 | No: 동일한 스킬은 모두 한 번씩이지만 적이 먼저 행동 | 3번째 선택 후 노티아 AP 0/AG 45%/결정 쇄도 CT 3 |
| `d16-ame-delta-polar-loop`, 적 4명 | Yes: 아브락사스 뒤 극야 S3 2회 | 첫 극야 S3 후 AP 225/AG 125%/S3 CT 0 |
| `d16-ame-delta-polar-three`, 적 3명 | No: 극야 S3 1회 | 첫 극야 S3 후 AP 225/AG 100%/S3 CT 1 |

D16 전체 행동을 다시 검사하려면 고정 입력의 `act`를 순서대로 재생하는 `PolicyScope.Battle`의 동적 정책을 쓴다. `view.Depth`로 계획의 `(actorId, choice)`를 찾고 현재 actor ID가 일치할 때만 해당 선택을 허용한다. 깊이는 노티아 3, 루나 7. 노티아는 `EventRange.Before`의 첫 적 선택과 `Precedes`를, 루나는 `Count(S3, ThroughCheckpoint) = 2` 및 `Precedes(아브락사스, 첫 S3)`를 함께 쓴다. 반례에서는 Seed 44와 반환된 선택 목록으로 배치를 재생해 같은 증거 이벤트 인덱스를 확인했다.

## Runtime 진단: 실패, 미산정 피해와 탐색 한도

기존 [리샤 입력](../content/packs/outerplane/scenarios/lisha-attack-up-cycle.battle)과 등록 의존성을 `documents`에 넣어 `diagnose_analysis`를 호출한다. 아래는 실제 호출 결과이며, 각 변이는 [기존 라이브러리 검증](../web/scripts/verify-library.mjs)에 들어 있다.

| 입력/목표 | 실제 진단의 의미 |
| --- | --- |
| Seed 17·깊이 2, `lightning-bolt` 최소 2회 | 완료 경로 1개, `condition_failed`. 실제 S2는 1회. 미산정 접촉이 있어도 **스킬 횟수**는 판정할 수 있다. |
| Exact·깊이 2, 같은 S2 최소 1회 + `requireQuantifiedDamage: true` | `unquantified_damage`, 조건 Unknown, 접촉 3회. `constraintExcluded = 1`, `failure = 0`, `unexplored = 0`. 대표 반례의 질량(9261/1000000)은 제외 질량 전체가 아니다. |
| Exact·깊이 2, 기존 적 셋에 `training-target` 적 넷 추가, S2 대신 `(act l meow-meow-zap a)`, 정량 S1 최소 1회 | 모든 피해 요청이 정량이어도 이 입력의 확률 분기 한도에서 `limit_reached`. `complete = false`, `unexplored > 0`, `failure = 0`, `constraintExcluded = 0`. 이는 실패 확률 0을 **증명**하지 않는다. |

D16 `d16-break-find-weakness`에서도 베스의 `chain-strike` 최소 1회에 정량 피해를 요구하면 한 완료 경로에 미산정 체인 접촉 2개가 보고된다. WG·행동 순서 판정에는 사용할 수 있으나 그 접촉의 HP 손실을 0으로 대신하지 않는다.

## 동일 정책의 Seed 표본과 Exact

D16 산타 예제에서 산타를 5★·산타 캐논 Lv1로 두고 적 하나에 B0 한 번만 쓰는 최소 재현을 사용했다. 입장 시 두 상자가 확정이므로 목표는 정산 후 **세 상자**다. 같은 선택에서 Seed 0~15는 12/16이 성공했고, Exact의 모형 질량은 성공 **3/5**, 실패 **2/5**로 완료됐다. Seed 12/16은 선택한 Seed의 결과이지 게임 확률도, Exact의 추정 오차도 아니다. [Native 입력과 실행 기대값](../tests/BattleLab.Dsl.Tests/AnalysisDiagnosticsTests.fs)에서 동일 정책을 사용한다.

## Codex 인계: 확인된 계약 한계

1. **순서·스탯을 Runtime 목표로 보낼 수 없다.** `diagnose_analysis`는 최소 사건 횟수와 깊이 0~5만 지원한다. D16 노티아 쌍에 `skill_used(ame, repent) >= 2`를 요청하면 둘 다 실패한다. 그것으로 적 선후 관계를 판정할 수 없다. 루나 7행동 입력을 깊이 5로 보내면 전체 기보가 아닌 접두부만 평가한다. 위 결과는 Native A1 조건과 선택 깊이 7로 평가했다.
2. **엄격한 경계 미관측이 Boolean 어댑터에서 거짓과 합쳐진다.** D16 `d16-notia-mandala`의 `max_turns`를 2로 줄이고 `(act foe wait)`를 제거한다. 다른 조건 없이 `Count(swift-support, Before(foe 첫 Selected)) = 1`을 최종 체크포인트에 평가하면 A1 `findUsing`은 `Unknown`, 미확정 경로 1개다. 동일 식을 `AnalysisAst.toConstraint` → `AnalysisDiagnostics.fromConstraint`에 넘기면 `ConditionFailed/No`가 된다. 일반 Boolean 변환의 손실이며 A2 전체가 미확정을 처리하지 못하는 것은 아니다. Native에서는 `DiagnosticCondition.Assess`에 `AnalysisAst.assessHistory` 판정을 직접 연결할 수 있다.
3. **상태 인스턴스와 내부 중첩을 구분해야 한다.** 위 산타 입력에서 Runtime `{ "name": "gain-box", "event": "status_applied", "actorId": "luna", "statusId": "santa-luna-gift-boxes" }`는 입장 부여만으로 Exact 성공 1을 반환한다. 세 번째 상자는 `status_stacks_changed`이고 현재 요청 스키마에 목표로 등록할 수 없다. A1의 `StateValue.StatusCount`도 내부 중첩이 아닌 인스턴스 수다. Native 예제는 정산 상태에서 실제 중첩 합을 읽었다.

## 재검증

```text
dotnet test tests/BattleLab.Dsl.Tests --filter "FullyQualifiedName~AnalysisDiagnosticsTests|FullyQualifiedName~AnalysisTests"
dotnet build src/BattleLab.Console -c Debug
cd web
npm run verify:library
```

Native/WASM 비교는 별도 도구 없이 기존 `npm run verify` 및 GitHub CI를 사용한다. 콘텐츠·엔진·분석·Runtime 구현은 수정하지 않았다.
