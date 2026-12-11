# A6 유한 파티 구성 최적화

`optimize_party`는 기준 시나리오에서 지정한 팀의 참가자 슬롯만 교체한다. [선언적 조건](ANALYSIS_RUNTIME_AST.md), [스탯 역탐색의 평가 정책과 모드](INVERSE_RUNTIME.md), [장비 배정의 평가 증거와 목적함수](GEAR_OPTIMIZATION.md)를 사용한다.

## 요청

- `documents`에는 기준 시나리오와 모든 후보에 필요한 콘텐츠 정의를 포함한다. `teamId`는 탐색할 팀 ID다. `slots[].actorId`는 그 팀의 기존 `fighter` ID이며, 나머지 아군과 상대 팀은 고정된다.
- 슬롯마다 `candidates`를 탐색 순서로 선언한다. 각 후보는 슬롯 안에서 고유한 `id`, 캐릭터 정의 `definitionId` 및 완성된 DSL `fighter` 폼 하나를 갖는다. 폼의 참가자 ID·정의 ID·팀은 해당 슬롯과 후보 선언에 일치해야 한다. 스탯, `growth`, `levels`, `equipment`와 입장 자원은 기존 시나리오 문법과 조립 경로를 사용한다. 후보 폼은 기존 폼을 통째로 대체한다.
- `duplicates`는 `definition`, `instance`, `allow`다. 앞의 두 모드는 고정 아군을 포함해 선택 팀 안에서 같은 정의나 인스턴스를 두 번 사용할 수 없게 한다. `instance` 모드에는 모든 기준 아군의 ID를 담은 `baselineInstances`와 각 후보의 `instanceId`가 필요하다. 인스턴스 ID는 호출자가 지정하는 불투명 문자열이다.
- OUTERPLANE 보유 데이터는 [Import](OUTERPLANE_IMPORT.md)에서 조립한 스탯, 성장, 스킬 레벨 및 장비 콘텐츠 ID·등급을 후보 폼으로 넘길 수 있다. 수치가 이미 조립됐다면 DSL의 `stat_source assembled`를 사용한다. Runtime 파티 탐색은 기종별 인벤토리 원본과 독립적으로 실행되며 인스턴스 소유권과 파티·장비의 동시 최적화는 호출 범위 밖이다.
- 기존 `goals`, `constraints`, `policy`, `mode`, `horizon`, `minSuccess`와 전투 예산을 사용한다. `objective.kind`는 `success_probability`, `attack`, `speed`다. 스탯 목적함수는 해당 `actorId`의 구성 입력을 사용하고, 확률 목적함수는 성공 하한으로 순위를 매긴다.

슬롯과 후보의 선언 순서대로 곱집합을 평가하며 마지막 축이 가장 빠르게 바뀐다. 전투의 참가자 순서는 원래 DSL에서 유지된다. 최대 6슬롯, 슬롯당 16후보, 전체 곱 256이다. 각 폼은 8,192자까지 지원한다. `budget.maxCombinations`는 합법 편성 평가 한도이며 기본 32, 최대 128이다. 기준 평가는 별도로 한 번 실행하고 전체 분석 예산에 포함한다.

## 결과

`baseline`은 원래 편성의 비교 행이다. 원래 편성을 탐색에도 포함하려면 원래 폼을 명시적 후보로 지정한다. 각 후보의 `assignment`는 고정 참가자까지 포함하며 `changes`는 교체 슬롯과 이전·이후 정의 및 인스턴스를 제공한다. 선택된 편성은 `bestIndex`로 조회한다. 동점에서는 먼저 평가한 편성을 유지한다.

잘못된 후보 폼, 유효하지 않은 장비·상태·스킬 참조 또는 교체 뒤 사용할 수 없는 기록 `act`는 해당 편성의 실행 오류다. 목표는 같은 참가자 ID에 적용한다. 해당 스킬 사건이 발생하지 않으면 평가한 경로의 사건 조건에 그대로 반영된다. 시작점이나 기준 사건을 찾지 못하면 기존 AST의 미확정 규칙을 따른다. 정책에 합법 선택지가 없으면 Seed/Exact의 정책 거부 증거에 나타난다. 판정은 성공, 실패, 제약 제외, 미확정, 실행 오류를 구분하고, 미탐색 편성은 `untested`로 제공한다.

`slotProduct`는 중복 검사 전 곱, `legalAssignments`는 중복 제한을 통과한 조합 수다. `evaluatedCount`는 평가한 수이며 `completedCount`는 기본 실행 증거가 완료된 평가의 수다. 완료된 전투에서도 목표가 미확정일 수 있다. `budgetExhausted`는 편성 예산으로 남긴 조합이 있음을 뜻한다. 개별 분석 제한과 성공 상·하한은 `evidence`를 읽는다. 최적성은 전체 합법 공간에서 실패 또는 제약 제외로 판정되거나 목적함수로 순위를 매길 수 있는 성공만 남았을 때 확인한다. 확률 목적함수에서는 성공한 편성의 상·하한이 일치해야 한다. 증명은 지정한 후보, 정책과 Seed 표본 또는 Exact 모드에 한정된다.

## D37 인계

[JSON 요청](../examples/analysis/party-request.json)과 [응답 데이터](../examples/analysis/party-result.json)는 동속 아군의 합성 예제다. 선택한 실행 클라이언트에 `PartyOptimizationRequest`를 전달하고 `response.ok`와 `response.data.kind === "party_optimization"`을 검사하면 `PartyOptimizationResult`로 읽을 수 있다. HTTP는 `POST /api/v1/execute/optimize_party`를 사용한다. [TypeScript 계약](../web/src/contracts/protocol.ts) · [실행 클라이언트](EXECUTION_CLIENTS.md)

```powershell
dotnet build src/BattleLab.Console
node web/scripts/verify-party.mjs
```
