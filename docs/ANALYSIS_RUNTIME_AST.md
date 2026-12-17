# 선언적 분석 Runtime 요청

`analyze_conditions`는 같은 Native JSONL 및 WASM Runtime에서 기존 Analysis AST를 평가한다. `diagnose_analysis`의 간단한 사건 횟수 입력도 계속 사용할 수 있다.

```json
{
  "op": "analyze_conditions",
  "mode": "seed",
  "documents": [{ "file": "lineup.battle", "source": "(scenario ...)" }],
  "horizon": { "maxDepth": 7 },
  "budget": { "maxNodes": 1200 },
  "goals": [{
    "name": "AP after attack",
    "checkpointAfter": { "event": { "kind": "skill_used", "actorId": "a", "skillId": "hit" }, "number": 1 },
    "condition": { "kind": "compare", "metric": { "kind": "state", "field": "ap", "actorId": "a" }, "operator": "gte", "value": 30 }
  }]
}
```

## 목표와 제약

`goals`는 1~16개이고 `constraints`는 0~16개다. 각 조건은 고유한 이름과 식을 받는다. `scope`는 `final`, `ever`, `always` 중 하나이며 기본은 `final`이다. 대신 `checkpointAfter`를 쓰면 지정한 사건을 처음 포함한 정산 체크포인트에서 평가한다. 사건 범위는 현재까지의 접두부를 읽으며 지정된 경계가 없으면 횟수는 미확정이다. 이벤트 발생 순간의 내부 상태가 필요한 별도 관측은 기존 Runtime 관측 계약에 따른다.

| 식 | 필드 |
| --- | --- |
| `occurs` | `event` |
| `precedes` | `first`, `last`. 둘 다 `event`와 1부터 세는 `number`를 사용 |
| `compare` | `metric`, `operator`, `value`. 비교자는 `eq`, `lt`, `lte`, `gt`, `gte`. 값은 JSON 수 또는 분자·분모 정수 문자열 |
| `and`, `or` | `items`에 식 1~32개 |
| `not` | `item`에 식 하나 |

`count` 지표의 `event`는 `skill_used`, `status_applied`, `status_removed`, `hp_changed`, `break_entered`, `break_recovered` 또는 `unquantified_contact`다. 필요한 `actorId`나 `statusId`는 사건 종류에 따른다. 스킬 사건은 선택적으로 `skillId`와 `actionKind`를 받는다. `range`는 기본 `through_checkpoint`다. `before`와 `after`는 `anchor`, `between`은 `first`와 `last`를 받으며 경계 사건은 횟수에서 제외한다.

`state` 지표는 `field`에 `hp`, `ap`, `cp`, `gauge`, `cooldown`, `status_count`, `stat`을 받는다. 유닛 지표는 `actorId`를, CP는 `teamId`를 받는다. 쿨타임·상태·유효 스탯은 각각 `skillId`, `statusId`, `stat` 이름을 지정한다. 미산정 피해가 포함된 체크포인트의 HP는 미확정으로 평가한다.

`status_count`는 인스턴스 수, `status_stacks`는 내부 중첩의 합이다. 둘 다 선택적으로 `sourceId`를 지정한다. 유닛이 존재하고 조건에 맞는 상태가 없으면 0이다. `status_value`는 선택된 단일 인스턴스의 내부 Rational 값을 읽는다. `sourceId`로 특정 부여자의 인스턴스, 또는 `instanceId` 정수 문자열로 특정 인스턴스를 지정할 수 있다. 선택 결과가 없거나 여러 개면 미확정이다.

`status_stacks_changed` 사건은 `actorId`와 `statusId`를 사용하며 `sourceId`, `instanceId`, `before`, `after`로 좁힐 수 있다. 산타 걸프렌드 루나 예제에서 입장 상자 두 개는 인스턴스 하나의 중첩 2다. B0 Lv1 산타 캐논이 세 번째 상자를 추가하면 같은 인스턴스에서 2→3 사건이 발생한다.

## 누적 정산 피해

Web 편성 분석의 **누적 정산 피해** 목표에서 출처와 대상을 참가자·팀·전체로 선택할 수 있다. 구간은 평가 시점까지, 스킬 사용 경계 이전/이후 또는 두 경계 사이로 지정한다. 각 경계의 행동 종류와 순번은 독립적이다. 텍스트 편집에서는 기존 AST에 있는 다른 사건 유형도 사용할 수 있다. 스탯 역탐색·장비 최적화·파티 최적화에서는 같은 피해 집계를 기대값 최대화·최소화 목적으로 사용할 수 있다. 역탐색의 격자 내 최소 스탯과 피해 최선 후보는 별개다. 전투 기여도 및 A/B 비교와 마찬가지로 피해는 정산 후 실제 HP가 줄어든 양이다.

`compare.metric`에 `{"kind":"damage","source":{"actorId":"santa"},"target":{"teamId":"red"}}`를 사용할 수 있다. 출처·대상 각각에 참가자 `actorId` 또는 팀 `teamId` 하나를 지정한다. 생략한 쪽은 전체를 포함한다. 팀은 현재 시나리오에서 선언한 ID로 지정한다.

`DamageResolved.Context`를 기준으로 해당 출처·대상의 실제 HP 감소량 `HpLost`만 합산한다. 분담 피해는 최종 수신자에게 적용된 개별 정산을 센다. 보호막 흡수, 오버킬, 치유, 요청 피해와 정산의 보조 사건은 합계에 들어가지 않는다. 대응하는 정산이나 미산정 접촉이 없으면 0이다. 선택자에 속하는 미산정 접촉이 하나라도 있는 구간, 없는 참가자·팀 또는 관측하지 못한 구간 경계에서는 값이 미확정이다.

`range`의 `before`, `after`, `between`은 Count와 같은 사건 회차를 사용한다. F# AST의 피해 지표에서 `BeforeFirst`는 1회차 `Before`와 같다. 전투가 끝나거나 탐색 한도에 도달했을 때도 경계를 관측하지 못했다면 피해 지표는 미확정이다. 경계 사건은 제외하며 첫 번째 궁극기의 `skill_used` 이후 발생한 피해 정산은 두 번째 궁극기 시작 전까지 들어간다. 텍스트에서는 `DAMAGE FROM "santa" TO TEAM "red" BETWEEN 1 OF SKILL "santa" USING "gifty-holiday" AND 2 OF SKILL "santa" USING "gifty-holiday"`로 표현한다. 피해 비교는 [후보의 수치 목적함수](INVERSE_RUNTIME.md#피해-목적함수)에서도 같은 집계를 사용한다.

### 전투 종료 Fallback

`before` 또는 `between`에 `"fallback": "battle_end"`를 지정하면 Count와 Damage의 상단 경계가 지정 사건과 정상 전투 종료 중 먼저 관측한 경계로 확정된다. 지정 사건이 관측되면 기존처럼 그 사건을 제외한다. 승패 또는 무승부로 정상 종료하면 마지막 정산을 포함한다. `between`은 먼저 지정한 시작 사건이 있어야 하며 시작 사건도 제외한다. F#에서는 `EventRange.BeforeOrBattleEnd`와 `EventRange.BetweenOrBattleEnd`를 사용한다. 기존 F# Count의 `BeforeFirst`는 첫 경계가 관측될 때까지 현재 접두부를 센다.

깊이·턴·노드·시도·확률 분기 한도, 분석 체크포인트 및 상태·시간 경계, 정책 거부, 취소와 실행 오류는 Fallback을 확정하지 않는다. 확정된 구간 안의 미산정 피해는 계속 미확정이다. Seed에서 경계 미확정 경로는 `statistics.indeterminatePaths`에 들어간다. Exact는 완료 분기의 미확정 질량을 `statistics.indeterminate`, 예산으로 실행하지 못한 질량을 `statistics.unexplored`로 반환한다.

다음 목표는 상대 `foe`의 첫 `ultimate` 직전까지, 또는 그 전에 전투가 끝나면 마지막 정산까지 `blue` 팀이 입힌 HP 피해가 100 이상인지 평가한다. Native JSONL, WASM과 HTTP Native의 `analyze_conditions` 요청에서 `goals` 배열에 이 항목을 전달한다. 정책 평가와 후보 최적화가 받는 분석 조건과 피해 목적함수에도 동일한 `range`를 사용할 수 있다.

```json
{
  "name": "damage-before-ultimate-or-finish",
  "condition": {
    "kind": "compare", "operator": "gte", "value": 100,
    "metric": {
      "kind": "damage", "source": {"teamId": "blue"},
      "range": {
        "kind": "before", "fallback": "battle_end",
        "anchor": {"number": 1, "event": {"kind": "skill_used", "actorId": "foe", "skillId": "ultimate"}}
      }
    }
  }
}
```

한 Seed 경로에서 궁극기 전에 KO를 기록하고 이 목표를 만족하면 `kind: "analysis_conditions"` 응답의 `statistics.successPaths`는 `1`, `statistics.indeterminatePaths`는 `0`이다. 같은 경로에서 KO 전에 깊이 한도에 도달하면 각각 `0`, `1`이다.

## Exact 목표 전용 판정

`conditionResult: "goal_only"`를 지정한 Exact 요청은 기존 기록 우선·첫 유효 선택 정책에서 목표와 제약의 확률 질량만 평가한다. 상세 반례 배열은 비어 있다. `statistics.stoppedMass`는 안정 판정으로 접미부를 실행하지 않은 분기의 질량이다. 그 질량은 확정된 성공·실패·미확정·제약 제외 중 해당 항목에 합산된다. `complete`와 `determinate`는 이 목표 질의의 범위에 해당한다. 중단 전의 오류·정책 거부·시도 및 분기 한도는 기존 질량에 남는다. 생략된 구간의 계획 유효성, 오류, 피해와 최종 상태는 알 수 없다.

`action_prefix`는 `actions: [{ "actorId": "a", "skillId": "open" }]`처럼 분석 경로의 처음부터 선택한 행위자·스킬을 비교한다. 텍스트 표현은 `ACTION_PREFIX ("a" USING "open"; "b" USING "reply")`다. 반응이나 자동 실행은 선택 순서에 포함되지 않는다. 처음 어긋난 선택은 실패를 확정하고 지정 열을 모두 소진하면 성공을 확정한다. 일반 분석의 완료 경계에서 접두부가 모자라면 실패다. `precedes`의 마지막 사건이 관측된 뒤에는 앞선 사건의 순서 위반도 확정할 수 있다.

`{"kind":"victory","teamId":"blue"}`는 지정 팀의 승리를 평가한다. 텍스트 표현은 `VICTORY "blue"`다. 최종 판정은 행동 정책 탐색의 기본 승리 목표와 같으며, 미산정 피해가 승리를 좌우할 수 있으면 미확정이다.

`occurs`, 확정된 사건 순서, 닫힌 사건 구간과 검증된 횟수 경계, 첫 지정 정산 체크포인트, `ever`의 참과 `always`의 거짓을 사용할 수 있다. 복합식은 이후에도 유지되는 논리 결과만 확정한다. 목표와 제약 모두의 판정이 확정되어야 중단한다. 최종 AP·HP·게이지, 누적 피해·회복, 승패와 수치 목적함수에는 별도의 안전한 증명이 필요하다. 미산정 접촉으로 HP를 평가할 수 없는 고정 체크포인트는 미확정이다.

Seed의 경로 열거 요청은 기존 동작을 사용한다. 실제 시도·분할·선택 노드와 정산된 턴·사건 수는 Exact 목표 전용 결과에 기록된다. 확률 분할 전에 폐기된 부분 실행은 정산 턴·사건 수에 포함되지 않는다. 기본 상세 모드에서 반례, 경로와 끝 상태가 필요할 때 기존 종료 경계까지 실행한다. [제품 검증과 측정](PRODUCT_EXACT_GOAL_PROOF.md)

## 실행 범위와 결과

`horizon.maxDepth`는 평가할 선택 수로 0~250이다. 이 깊이에서 관측한 경로는 지정한 범위의 결과다. 실제 실행 예산인 `maxNodes`는 기본 5,000, 허용 범위 1~50,000이다. Exact는 별도로 `maxAttempts`와 `maxSplits`를 사용한다. 기본은 각각 5,000, 128이며 허용 범위는 1~50,000과 0~5,000이다. 모드는 `seed` 또는 `exact`다. 문서의 행동 계획을 우선 사용하고, 계획 이후 Seed는 선택지를 탐색하며 Exact는 첫 유효 선택을 사용한다.

응답 종류는 `analysis_conditions`다. `statistics`는 목표 성공·실패, 제약 제외·미확정 및 탐색 완료를 분리한다. Exact에는 전체 질량과 성공 상·하한이 들어 있다. `counterexamples`는 기존 Runtime 사건, Seed 및 정확 분기 투영을 사용한다.
