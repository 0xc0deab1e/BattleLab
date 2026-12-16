# D36: 통제 문장으로 분석 목표 작성

**시나리오 빌더 → 콘텐츠 검증 → 편성 검증 → 편성 목표 분석 → 복합 목표와 제약 → 분석 조건 텍스트 (Analysis DSL)** 에서 GUI 조건을 복사·편집할 수 있다. **텍스트를 GUI에 적용**하면 목표와 제약 목록을 함께 교체한다. 이후 이름·범위·논리 그룹 등을 기존 GUI에서 수정하고 **목표 분석 실행**을 누른다. 대상을 잘못 지정한 경우 행·열과 원인을 표시하며 기존 조건은 바뀌지 않는다. 텍스트를 편집하는 동안 GUI에서 조건을 변경했다면 편집 내용을 복사하고 현재 GUI를 다시 불러올 수 있다. 시나리오, 실행 모드, 깊이 및 예산은 텍스트에 들어가지 않는다.

예: [D18의 산타 걸프렌드 루나 + 일반 델타 합성 편성](OUTERPLANE_D18_LINEUP_ANALYSIS.md)에서 참가자 ID가 `santa`, `delta`, `foe`일 때:

```text
GOAL "선행 행동과 재사용" AT FINAL: ALL OF (
  COUNT SKILL "santa" USING "gifty-holiday" AS selected >= 2;
  1 OF SKILL "delta" USING "forbidden-technique" PRECEDES 2 OF SKILL "santa" USING "gifty-holiday";
  COUNT SKILL "foe" AS selected BEFORE 1 OF SKILL "santa" USING "gifty-holiday" = 0)
REQUIRE "첫 궁극기 정산 AP" AFTER 1 OF SKILL "santa" USING "gifty-holiday" AS selected: AP "santa" = 200
```

이 예는 상대 행동의 미관측을 곧바로 성공으로 취급하지 않는다. 산타의 첫 궁극기를 실제로 관측한 뒤 그 사건 이전 상대 행동이 0회였는지를 평가한다. 마지막 조건은 그 궁극기 사건을 처음 포함한 **정산 상태**에서 평가한다. 사건 직후 내부 스냅샷이라는 뜻이 아니다. 경계를 관측하지 못하면 기존 Runtime과 동일하게 미확정일 수 있다. 같은 조건을 스탯 역탐색과 장비 최적화에서도 사용할 수 있으며, 기존 분석 요청 내보내기에는 실행한 AST가 담긴다.

## 문법

예약어는 대문자, 행동/스탯 종류는 기존 Runtime의 소문자 식별자다. 큰따옴표 안에는 JSON 문자열과 같은 이스케이프를 사용할 수 있다. 참가자는 `"참가자 ID"` 또는 `NAMED "표시 이름"`으로 지정한다. 표시 이름은 편성 내 정확히 한 명인 경우만 허용하고 내보낼 때는 ID를 사용한다. 스킬은 표시 이름이나 별칭이 아닌 해당 참가자의 카탈로그 ID, 상태는 현재 검증한 카탈로그 ID, CP는 팀 ID다. 동명이거나 편성이 변경되면 ID를 확인한다. 카탈로그에 노출되지 않은 스킬을 텍스트로 우회 입력할 수는 없다.

```ebnf
row        = ("GOAL" | "REQUIRE") quoted ("AT" ("FINAL" | "EVER" | "ALWAYS") | "AFTER" occurrence) ":" condition
condition  = ("ALL" | "ANY") "OF" "(" condition (";" condition)* ")"
           | "NOT" "(" condition ")" | "HAPPENS" event | occurrence "PRECEDES" occurrence
           | metric ("=" | "<" | "<=" | ">" | ">=") number
occurrence = positive-integer "OF" event
metric     = state | "COUNT" event [ range ] | "DAMAGE" [ "FROM" participant ] [ "TO" participant ] [ range ]
range      = "BEFORE" occurrence [ fallback ] | "AFTER" occurrence
           | "BETWEEN" occurrence "AND" occurrence [ fallback ]
fallback   = "OR" "BATTLE_END"
participant = actor | "TEAM" quoted
actor      = quoted | "NAMED" quoted
```

| 형식 | 지원 문법 |
| --- | --- |
| 스킬 | `SKILL actor [USING "skill-id"] [AS action_kind]` (스킬/행동 종류를 생략하면 각각 종류 무관) |
| 상태 적용·제거 | `STATUS_APPLIED actor "status-id"`, `STATUS_REMOVED actor "status-id"` |
| 내부 스택 변경 | `STATUS_STACKS_CHANGED actor "status-id" [FROM actor] [INSTANCE id] [WAS n] [NOW n]` |
| 기타 사건 | `HP_CHANGED actor`, `BREAK_ENTERED actor`, `BREAK_RECOVERED actor`, `UNQUANTIFIED_CONTACT` (전체, 참가자 지정 불가) |
| 상태 지표 | `AP actor`, `CP "team-id"`, `GAUGE actor`, `COOLDOWN actor "skill-id"`, `HP actor`, `STAT actor stat_id` |
| 상태 인스턴스·스택 | `STATUS_COUNT actor "status-id" [FROM actor]`, `STATUS_STACKS actor "status-id" [FROM actor]`, `STATUS_VALUE actor "status-id" [FROM actor \| INSTANCE id]` |

`COUNT`의 구간을 생략하면 평가 시점까지 센다. `BEFORE`/`AFTER` 및 `BETWEEN`의 경계 사건 자체는 포함하지 않는다. `BEFORE` 또는 `BETWEEN`의 끝 사건 뒤에 `OR BATTLE_END`를 붙이면 그 사건이 발생하지 않을 때 정상 전투 종료까지 평가한다. 턴·탐색 한도는 정상 종료가 아니며, 관측되지 않은 `BETWEEN` 시작 경계는 대체하지 않는다. 목표 편집기에서는 **종료 사건이 없을 때**에서 선택한다. `AT FINAL / EVER / ALWAYS`는 마지막 / 관측 중 적어도 하나 / 모든 평가 체크포인트, `AFTER occurrence`는 지정 사건을 처음 포함하는 정산 시점이다. 소수나 분수를 정확한 유리수로 전달한다. 게이지처럼 단위가 있는 지표도 기존 AST 단위를 그대로 사용한다. 예를 들어 100% 행동 게이지는 `GAUGE "santa" >= 1`이다.

## 설계 및 검증

- 기존 `GoalConditions.tsx`의 `formatExpression`과 `formatCondition`은 한국어 설명용이다. 예를 들어 일부 선택 필드나 인스턴스 ID의 위치, 문자열 인용이 일관된 문법으로 인코딩되어 있지 않다. 기존 설명은 재사용하고, 파싱 가능한 정규 문장에는 분리된 Formatter를 사용한다. 두 표현과 GUI가 공유하는 유일한 실행 모델은 기존 Analysis AST다.
- 작은 토크나이저와 한 토큰씩 읽는 재귀 하강 파서로 AST를 작성한다. 고정 키워드와 명시적인 논리 그룹이 있어 AND/OR 우선순위를 추측하지 않는다. GUI에 존재하는 컨트롤 또는 현재 Runtime이 명시적으로 지원하는 필드만 인코딩하고, 유효하지 않은 한정자를 무시하지 않는다. 입력 최대 32,768자·논리식 깊이 32·그룹 항 32·목표와 제약 각각 16개로 제한한다.
- 생략과 동일한 `AT FINAL`, `through_checkpoint`, 소수의 유리수 변환 등은 의미를 보존하는 정규화다. 그 외 유효한 대표 AST를 `parse(format(ast))` 구조 왕복으로 검사한다.
- `cd web && npm run test:analysis-text`: 단위 회귀. `npm run verify`: 기존 Web 검증에서 실제 산타 루나·일반 델타 편성(합성 스탯)의 텍스트 적용, 잘못된 참조/GUI 수정 보존, AST 내보내기, 고정 Seed 판정과 Native/WASM 일치를 검사한다.
- 자유 자연어, 캐릭터/스킬 동의어 추측, AST가 표현하지 않는 사건, 별도 실행 및 저장 계약은 범위 밖이다. 런타임/카탈로그의 향후 확장 시 같은 용어를 파서와 기존 분석 GUI에 반영한다.
