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

## 실행 범위와 결과

`horizon.maxDepth`는 평가할 선택 수로 0~250이다. 이 깊이에서 관측한 경로는 지정한 범위의 결과다. 실제 실행 예산인 `maxNodes`는 기본 5,000, 허용 범위 1~50,000이다. Exact는 별도로 `maxAttempts`와 `maxSplits`를 사용한다. 기본은 각각 5,000, 128이며 허용 범위는 1~50,000과 0~5,000이다. 모드는 `seed` 또는 `exact`다. 문서의 행동 계획을 우선 사용하고, 계획 이후 Seed는 선택지를 탐색하며 Exact는 첫 유효 선택을 사용한다.

응답 종류는 `analysis_conditions`다. `statistics`는 목표 성공·실패, 제약 제외·미확정 및 탐색 완료를 분리한다. Exact에는 전체 질량과 성공 상·하한이 들어 있다. `counterexamples`는 기존 Runtime 사건, Seed 및 정확 분기 투영을 사용한다.
