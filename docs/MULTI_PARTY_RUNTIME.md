# 복수 전투 공동 배정

`optimize_multi_party`는 서로 다른 전투의 파티 및 장비 선택을 하나의 유한 후보 공간에서 평가한다. Native JSONL과 WASM에서 동일 요청을 사용하며 HTTP Native에서는 `/api/v1/execute/optimize_multi_party`로 보낸다. [실행 가능한 두 전투 예제](../web/scripts/verify-multi-party.mjs)

```js
const request = {
  op: "optimize_multi_party",
  goal: "sum",
  characterReuse: "forbid",
  equipmentReuse: "forbid",
  maxAssignments: 64,
  battles: [
    { id: "north", request: northJointRequest },
    { id: "south", weight: 2, request: southJointRequest }
  ]
};
```

각 `request`는 기존 `optimize_joint` 요청이다. DSL 문서, 인벤토리, 고정 참가자의 `baselineInstances`, 교체 대상 및 후보를 담는 `party.slots`, 교체 가능한 장비 슬롯과 후보를 담는 `slots`, 목표·제약·정책을 각각 지정한다. 전투마다 Seed 또는 Exact를 선택할 수 있다. 공동 배정은 각 전투 안에서 결합 후보를 열거한다. 교체 불가능한 장비도 전투 간 장비 재사용 검사에 포함한다. 동일 계정 인스턴스의 식별자는 전투마다 동일한 ID를 사용한다. 합성 시나리오에서도 전투 간 동일 ID는 같은 자원을 뜻한다. `allow`와 `forbid`는 캐릭터와 장비 각각에 필수이며, 전투 내부의 장비 중복·고정 슬롯·소유자 검사는 기존 규칙을 따른다.

| 목표 | 점수를 받는 조건과 값 |
| --- | --- |
| `all_success` | 모든 전투가 `minSuccess` 및 목표·제약을 만족하면 1 |
| `success_count` | 조건을 만족한 전투 수를 최대화한다 |
| `sum` | 모든 전투의 조건을 만족한 배정에서 전투별 `objective × weight`의 합을 최대화한다. `weight`는 기본 1이고 최소화 축에는 음수를 지정한다 |

동점이면 후보 순서상 먼저 나온 배정을 사용한다. 최우선 후보 인덱스는 `bestIndex`이며, `independentBest`에는 각 전투를 따로 최적화했을 때의 조합과 재사용 위반 여부가 들어 있다. `assignments`에서 `choices`는 `battles[].candidates[]`의 기존 파티·장비·전투 평가 증거를 가리킨다. `status`는 점수 평가, 목표 실패, 캐릭터·장비 재사용, 장비 부적합, 불확실 및 두 종류의 미탐색을 기록한다. `determinate`가 거짓이면 코어 성장·장비·미산정 전투 효과 등 기존 계약의 불확실성이 남는다.

2~8개 전투, 최대 4,096개 배정을 지원한다. 각 전투의 `budget.maxCombinations`는 평가할 로컬 후보 수를 제어한다. `maxAssignments`는 재사용 제한을 통과한 조합을 평가하는 별도 한도이며 기본 4,096이다. 같은 전투 후보를 여러 조합이 가리키더라도 전투 평가는 한 번만 한다. 모든 관련 조합에 확정 근거가 있고 채택 가능한 배정이 있을 때 `isProvenOptimal`이 참이다. 로컬 미탐색은 `unexplored_battle`, 배정 한도 초과는 `unexplored_assignment`로 반환한다.
