# 시뮬레이션 실행 계약

Native Console의 `--runtime-jsonl`은 UTF-8 표준 입력 한 줄당 UTF-8 표준 출력 한 줄을 반환한다. 브라우저는 같은 JSON을 C# `Exports.Handle`로 Worker 안에서 호출한다. 향후 C# 서버는 별도 HTTP 경계에서 이 Runtime의 실행과 투영을 사용할 수 있다.

```json
{"op":"ping"}
```

성공 응답은 `version: 1`, `ok: true`, `data`를 포함하고 실패 응답은 `ok: false`, `error: {code, message, location}`을 포함한다. DSL 위치는 `file`, `line`, `column`이다. 공통 엔진 오류의 코드는 일괄·단계별 실행에 동일하게 적용한다. `unknown_skill`, `unavailable_skill`, `unavailable_burst`, `invalid_action`, `input_target_evaluation_failed`, `pending_action_limit`을 구분한다. 준비 오류는 `prepare_error`, 일괄 행동 계획 오류는 `missing_action`, `action_order_mismatch`, `unconsumed_action`이다. DSL에서 미보유 스킬이나 유효하지 않은 `act` 대상을 발견하면 공통 코드에 파일 위치를 함께 실어 보낸다. Console의 기존 CLI 오류 출력은 호환 형식을 유지한다. `timings`와 `runtimeMs`는 전투 결과와 독립된 진단 정보다. Worker는 `{requestId, request}`를 받고 같은 `requestId`와 `response`, 전송 계측을 돌려준다. Worker 시작이나 Interop 실패는 `transportError`로 전달한다.

| 요청 `op` | 추가 필드와 동작 |
| --- | --- |
| `catalog` | `documents`의 콘텐츠를 검증하고 정의·원본 위치와 콘텐츠 문서를 조회한다 |
| `analyze_turn_order` | `participants: [{id, team, speed, gauge}]`, `actionCount`로 단순 행동 순서를 분석한다 |
| `initial_gauge_analysis` | 초기 AG 민감도와 층화 승률을 명시 정책으로 평가한다 |
| `analyze_prefix` | `documents`의 `act`에서 앞 `prefix`개 행동을 재제출하고 다음 결정에서 `depth`만큼 탐색한다 |
| `analyze_conditions` | [선언적 조건과 실행 예산](ANALYSIS_RUNTIME_AST.md)을 받는다 |
| `optimize_multi_party` | [복수 전투 파티·장비 공동 배정](MULTI_PARTY_RUNTIME.md)을 평가한다 |
| `inverse_search` | [유한 스탯 역탐색](INVERSE_RUNTIME.md)의 후보별 평가, 최소성 및 경계를 조회한다 |
| `optimize_gear` | [장비 배정](GEAR_OPTIMIZATION.md)을 재조립하고 전투 목표와 목적함수로 평가한다 |
| `optimize_party` | [유한 편성 후보](PARTY_OPTIMIZATION.md)를 조립하고 동일한 전투 목표와 목적함수로 평가한다 |
| `diagnose_analysis` | `documents`, `depth`, `mode`, `goals`로 조건 미충족 경로와 재현 정보를 조회한다 |
| `validate` | `documents: [{file, source}]`의 DSL과 구성을 검사한다 |
| `batch` | `documents`의 행동 계획 전체를 실행한다 |
| `batch_plans` | 같은 `documents`에서 `plans`에 명시한 여러 행동 계획을 [공통 접두부를 공유하며 실행](#행동-계획-일괄-실행)한다 |
| `prepare` | `documents`로 초기 시뮬레이션을 만들고 `simulationId`를 반환한다 |
| `advance` | `simulationId`에서 다음 수동 선택 또는 종료 지점까지 전진한다 |
| `submit` | `decisionId`, `skillId`, `targets`와 선택적 `burstLevel`을 받고 한 턴을 완료한다 |
| `inspect` | `id`의 시뮬레이션 또는 결정을 조회한다 |
| `release` | `id` 하나를 해제한다 |

전투 DSL에는 참가자가 있는 진영이 정확히 두 개 있어야 한다. 팀 ID는 입력에 정의된 값을 사용하며, 팀 수가 맞지 않으면 전투 문서 위치와 `invalid_team_count`를 반환한다. 독립적인 `analyze_turn_order`의 팀 필드는 참가자 그룹을 표시하는 데 쓰인다.

`input_required`는 행동자, 턴 출처와 선택지, `decisionId`를 담는다. 여기서 `events`는 앞선 자동 턴, `decisionEvents`는 현재 선택 이전 사건을 뜻한다. `submit`의 `events`에는 선택 전 사건을 포함한 해당 턴 전체가 들어간다. 이벤트 타임라인을 조립할 때 선택 전 사건은 한 번만 포함한다.

광폭화 선언이 있는 유닛의 상태에는 `rage` 객체가 포함된다. `active`는 생존 중의 활성 여부, `hasEntered`는 과거 진입 여부, `belowThreshold`는 마지막 정산의 HP 임계 상태다. `expiresAtOwnTurn`은 만료를 판단할 자기 턴 번호 문자열 또는 `null`이다. 사건 `rage_entered`는 `unitId`, `rage_ended`는 `unitId` 및 `reason` (`expired`, `break`, `death`)을 돌려준다.

기보 호출은 `prepare`, `advance`, `submit`에 `observe: true`를 붙인다. 관측용 `advance`는 자동 소비 턴 하나를 `turn_advanced`로 반환할 수 있다. 관측 없는 호출은 계속 다음 결정 또는 종료까지 진행한다. `observations`의 `afterEvent`는 응답 사건 배열에 이미 들어간 사건 수다. 결정 응답에서는 `decisionEvents`, 제출에서는 선택 전 사건까지 포함한 전체 `events`가 기준이다. `action` 관측은 `ActionFinished` 직후, `settled` 관측은 사망 확정 직후 상태다. 최종 프레임은 후속 효과와 게이지 반영을 포함한 상태다. 관측은 이벤트 발행 지점의 불변 상태를 읽으며 실제 선택의 RNG를 진행시키지 않는다.

콘텐츠가 `stage_turn_limit`을 선언한 경우 실행 프레임과 `inspect`의 `state.stage`에 `limit`(턴 수, 카운트 단위, 목표, 진영, 근거)과 `countedTurns`를 제공한다. 스테이지 종료 프레임에는 `result`가 있으며 `success` 또는 사유(`defeated`, `draw`, `turn_limit`)를 담은 `failure`다. 콘텐츠 한도 실패의 전투 종료 값은 `stage_turn_limit_failed`다. 분석 `turn_limit` 프레임에서는 스테이지 결과가 아직 없다. 이 필드는 저장 스냅샷과 기보 관측에 포함된다.

같은 콘텐츠의 `analyze_conditions` 응답은 `stage`에 적용 규칙과 성공, 전투 패배, 무승부에 따른 실패, 제한 실패, 정산 전 분석 종료를 제공한다. Seed는 경로 수, 전체 Exact는 확률 질량을 반환한다. `unquantified`는 미산정 피해가 있는 경로 또는 그 질량이며 종료 집계와 중복될 수 있다. 탐색 완결성·정책 제외·실행 오류는 기존 `statistics`에서도 확인할 수 있다. 접두부에서 조건 평가를 조기에 마칠 수 있는 Exact `goal_only`는 스테이지 집계를 제공하지 않는다.

관측용 `prepare`는 실행에 참여하는 어셈블리의 빌드 식별자를 `engine`으로 반환한다. 관측용 결정의 `presentation`은 슬롯·선언 순서, 표시 이름, 사용 불가 사유, 남은 쿨타임 및 자동 정책용 힌트를 제공한다. 기존 `options`와 엔진의 행동 순서는 그대로 사용된다. `analyze_prefix`는 기존 탐색에 복원된 결정과 앞선 이력을 전달한다. 브라우저 경계는 선택 깊이 5, 최대 5,000노드이며 완료 여부를 반환한다.

`diagnose_analysis`의 `goals`는 고유한 `name`과 `event`를 가진 1~16개 조건이다. `skill_used`는 `actorId`와 선택적 `skillId`, `status_applied`와 `status_removed`는 `actorId`와 `statusId`를 받는다. `unquantified_contact`는 전체 비정량 접촉을 센다. 각 조건의 `minimum`은 기본 1이고 `requireQuantifiedDamage`는 기본 거짓이다. 모드는 `seed` 또는 `exact`다. 두 모드 모두 문서의 `act`를 우선 사용한다. 계획 이후 Seed는 선택지를 탐색하고 Exact는 첫 유효 선택을 사용한다. 깊이는 0~5이고 최대 5,000노드를 방문한다. Exact는 최대 5,000번의 시도와 128번의 확률 분기를 사용한다.

응답 `analysis_diagnostics`에는 재현용 `input`, `engine`, 기존 분석 집계에 기반한 `statistics`, 원인별 첫 `counterexamples`가 들어 있다. 반례는 조건 이름·판정·관련 사건과 사건 인덱스, 선택 경로, Seed 또는 순서가 있는 정확 확률 분기를 포함한다. 사건 인덱스는 해당 경로의 접두부에서 0부터 센다. 정확 분기의 `weight`는 대표 경로 하나의 질량이다.

Exact에서 목표 판정이 불가능한 분기는 `indeterminate`에 집계한다. 정량 피해를 요구했을 때 미산정 피해는 `unquantified_damage` 반례로 표시한다. `constraintExcluded`는 명시적 제약에 의해 제외된 분기, `failure`는 판정 가능한 조건 실패다. `total`은 성공, 실패, 미확정, 제약 제외, 정책 거부, 미탐색 및 실행 오류의 질량을 합한다. `successLowerBound`는 확인한 성공 질량이며 상한에는 미확정·미탐색·오류 질량을 더한다. `complete`는 탐색과 실행의 완료, `determinate`는 완료와 미확정 질량 0을 뜻한다. 선택 한도에 도달한 접두부는 분석 범위 안에서 평가한다. 필요한 탐색이 중단된 경우에는 `limit_reached`를 반환한다.

시뮬레이션과 결정은 변경하지 않고 새 값을 등록하므로, 같은 `decisionId`에 재제출하거나 다른 행동을 제출할 수 있다. 제출 오류도 기존 결정을 유지한다. ID는 Worker 또는 Native 프로세스 인스턴스에 묶이며 프로세스 밖 저장이나 재시작 후 재사용 대상에서 제외한다. 해제는 다른 분기에 영향을 주지 않는다. 최대 256개를 보관하므로 다 쓴 ID는 해제한다. 데모 실행 경계는 요청 200만 문자, 합산 DSL 25만 문자, 문서 1~256개, DSL 중첩 128단계, 전투 32개 객체와 250턴으로 제한한다. 문서 개수는 Runtime과 웹이 [공통 설정](../contracts/dsl-limits.json)에서 읽는다.

Rational은 `{"numerator":"-3","denominator":"10"}`처럼 정규화한 10진 정수 문자열 쌍으로 표현한다. 큰 정수인 Seed, 턴 및 난수 카운터와 상태 인스턴스 ID에도 10진 문자열을 사용한다. 제한된 Int32 범위의 HP, 중첩, 쿨타임은 JSON 숫자다. JavaScript에서 정확한 정수 연산에는 `BigInt`를 사용한다.

상태 투영은 유닛·HP·행동 게이지·AP·스탯·쿨타임·상태 효과·시간·Seed·난수 소비 횟수를 담는다. 이벤트는 `{kind, data}`로 종류와 주요 관측 데이터를 투영한다. 내부 RNG 상태, 실행 클로저와 큐, Trigger 카운터, 일부 상세 계산 입력은 엔진 안에 남는다. Native 비교는 동일 투영의 필드와 이벤트 순서를 검사하며 핸들 및 계측 정보는 비교 대상에서 뺀다.

유닛의 `deathCount`는 확정 사망의 누적 횟수를 10진 문자열로 제공한다. 부활로 초기화되지 않으며 현재 사망 여부는 `isDead`에서 확인한다. `defeated` 사건은 직접 사망의 원인과 발동 행동을 제공하고 일반 `died` 사건이 뒤따른다. `attack_variant_declared`는 행동과 공격 형태를 연결한다.

일회성 형태 전환을 완료한 유닛은 선택 필드 `form`에 현재 형태 ID를 제공한다. `form_changed` 사건은 `unitId`와 `form`을 제공하며 해당 전환은 사망 횟수에 포함되지 않는다. 기존 유닛·스킬 슬롯 ID는 유지된다.

WG가 있는 유닛은 `weaknessGauge.current`와 `isBreakActive`를 함께 제공한다. 턴 중 WG는 0이어도 Break가 대기 중이면 `isBreakActive`는 `false`다. `break_entered` 관측의 상태와 다음 턴에는 `true`가 되며 `break_recovered` 관측에서는 `false`다. [자원 수급과 Break 대조](C19_RESOURCE_SETTLEMENT.md)

유닛의 `revivalProhibited`는 현재 사망에 연결된 부활 차단 여부다. `revival_prohibited`는 원인 피해 문맥을, `revival_attempt_blocked`는 대상과 시도한 행동을 기록한다. 활성 상태의 생존 효과 수신 제한이 부활을 막을 때도 같은 시도 차단 사건을 발행한다. 피해 문맥의 `isArea`는 선언된 공격 범위이며 `preventsRevival`은 해당 피해가 사망을 확정할 때 사용할 정책이다.

`catalog`와 `analyze_turn_order`는 핸들을 생성하지 않는다. `catalog`는 정의 ID, 출처의 파일·행·열, 기본 스탯, 스킬의 기본 쿨타임과 대상 정책·강화 범위, 성장 및 장비 조건과 상태 정의를 제공한다. 생성 시나리오와 합쳐 사용할 수 있도록 기존 시나리오 선언의 위치를 공백으로 보존한 콘텐츠 문서를 함께 반환한다.

`analyze_turn_order`의 속도와 게이지는 정확 소수 문자열이다. 기존 TurnSimulator의 참가자 제한 1~8개를 사용하고, 요청마다 0~250행동을 분석할 수 있다. 반환되는 시각, 행동 간격, 전후 게이지와 다음 준비 시간은 Rational DTO다. 상태와 상태 관련 사건에는 `duration: {kind, event, tick}`가 추가되며 `remainingTurns`의 의미는 유지된다. `event`는 `until_event`에서 종료 사건을 제공한다.

콘텐츠 라이브러리는 기존 `catalog`, `prepare`, `batch` 요청에 정적으로 읽은 DSL 문서 집합을 전달한다. 패키지 버전, 출처 범위와 부팅 자산 해시는 브라우저가 실행 스냅샷에 연결하는 표시 정보다. JSON v1의 엔진 입력과 호스트 동작은 기존 계약을 유지한다. [정적 콘텐츠와 출처](CONTENT_LIBRARY_GUIDE.md)

### 외부 계정 스탯 가져오기

`catalog`의 `rules`는 공급된 각 규칙의 `id`와 `location`을 제공한다. 한 문서에 여러 규칙이 있으면 같은 파일 위치의 규칙을 각각 나열한다. `equipment`, `chainOpeners`, `rules`는 공급된 정의 목록이며, 시나리오의 활성화 여부는 실행 DSL에서 정한다.

Native와 WASM의 `import_outerplane` 요청은 [OUTERPLANE Import 계약](OUTERPLANE_IMPORT.md#runtime-요청)을 따른다.

### 복수 상대 가설 평가

`evaluate_opponents`는 공통 `documents`, 아군 `teamId`, `horizon`, `goals`·`constraints`, `minSuccess` 및 기존 Seed/Exact 예산을 받는다. `hypotheses`의 각 행은 `id`, `fighters` 교체 목록과 상대 정책을 받는다. 교체에는 `actorId`, `definitionId`, 기존 DSL `fighter` 형식을 넣는다. 캐릭터 정의, 장비 효과, 스탯과 초기 상태가 가설별로 달라질 수 있다. 슬롯 ID와 팀은 공통 문서의 범위에서 유지한다. `actors`는 해당 정책이 제어하는 참가자 전체의 명시 우선순위다.

`policies`의 아군 정책과 `hypotheses`의 상대 정책은 각각 `actors`, `legalPolicy`, `firstLegal: true` 중 하나를 받는다. `firstLegal`은 기존 합법 행동 열거 순서의 첫 선택이다. `legalPolicy: {}`는 해당 진영에 S3→S2→S1, 버스트 미사용, 합법 행동 열거 순서를 적용한다. `skillSlots`로 1–3의 중복 없는 순서를 지정한다. 지정된 슬롯 뒤에는 슬롯 번호가 없는 합법 스킬이 오며, 생략한 번호의 스킬은 고르지 않는다. `burst`의 `highest_available`은 동일 스킬 우선순위에서 가장 높은 합법 버스트를 고른다. `targets`의 `lowest_hp`는 합법 대상 목록의 현재 HP를 목록 순서대로 비교하고, 동률이면 기존 열거 순서를 유지한다. AP, 쿨타임, 상태, 대상 수, 자동 행동 및 추가 턴 처리는 기존 엔진 선택 계약을 따른다. 일치하는 선택이 없으면 정책 거부를 기록한다.

`requireBattleEnd: true`는 전투 종료까지 도달하지 못한 경로를 실패로 확정하지 않는다. Exact의 행동 깊이·전투 턴 한도는 미탐색 질량으로 남기며 Seed의 해당 경로는 미확정으로 남긴다. 로비 비교는 이 옵션과 승리 목표를 함께 사용한다.

초기 AG 난수는 시나리오 DSL의 `initial_gauge_random`으로 설정한다. ON의 입장 사건 `initial_gauge_rolled`는 `unitId`, 정수 %p `bonus`, 입장 효과 적용 전의 유리수 `gauge`를 보존한다. Seed 실행의 준비 상태·기보에는 기존 Seed와 함께 기록된다. Exact에서는 `initial_gauge` 요청과 수치 결과가 분기 경로에 남으며 기존 시도·분기 한도에서 미탐색 질량을 보존한다. PvP 로비는 ON을 기본 제안하며 조건부 승률은 입력 모델을 따른다. [DSL](DSL_GUIDE.md#전투-객체와-구성)

`evaluate_opponents`의 선택 필드 `witness: { policyId, hypothesisId }`는 지정한 결과 행에 `witnesses.win`과 `witnesses.loss`를 하나씩 반환한다. 각 기보는 같은 예산과 정책으로 관측한 Seed 또는 Exact 분기, 선택 행동, 입장 직후 상태, 최종 상태, 결과와 순서가 보존된 사건을 담는다. 미탐색·정책 거부·미확정 경로, 무승부와 제약 제외는 승패 기보에서 제외한다. 관측되지 않은 방향은 `null`이다. 결과 화면은 실행 시점의 문서·정책·가설 입력을 보존하며 기보를 기존 전투 타임라인에서 연다.

### 초기 AG 층화 평가

`initial_gauge_analysis`는 `initial_gauge_random on`인 최대 8명 시나리오의 `documents`, 승률을 집계할 `winTeam`, 기존 역탐색과 같은 `policy`(`first_legal`, `recorded`, `priorities`), 부호 없는 64비트 정수 문자열 `seed`를 받는다. `mode: "stratified"`는 순서별 조건부 표본을 실행하고 `mode: "seed"`는 같은 루트 Seed에서 생성한 일반 Seed를 실행한다. [정책 입력](INVERSE_RUNTIME.md)

- `maxSamples`(1~4096), `maxDepth`(1~250), `maxNodes`(1~5000)를 지정한다. 선택 필드 `maxSensitivity`(0~256, 기본 0)는 별도의 민감도 전투 예산이다. 두 전투 예산의 합에 `maxNodes`를 곱한 값은 2,000,000 이하다. `maxMilliseconds`(1~60000)는 엔진 준비와 사전 분류부터 적용하는 선택 실행 한도다. 이미 시작한 전투를 끝내고 다음 실행 전에 시간을 확인한다. DSL 로딩 및 응답 투영 시간은 전체 Runtime 시간에 포함된다.
- `actors`는 참가자 순서다. `reversiblePairs`는 입장 효과 전 유효 속도와 초기 AG로 양방향 선행이 가능한 쌍이다. 기본 AG 0에서 느린 쪽의 +5%p가 따라잡을 수 있는 속도비 경계는 100/95다. 정확히 경계이면 높은 속도가 먼저 행동한다. 둘 다 준비 상태이면 높은 AG, 동률이면 높은 속도와 참가자 순서를 적용한다.
- `strategy`가 `group_orders`이면 각 층의 `orders`에 입장 전 역전 관계가 연결된 그룹별 실현 순서가 들어간다. 독립 그룹의 조합은 각 질량을 곱한다. 예산에 비해 가능한 순서 상한이나 분류 작업이 크면 `first_actor`의 공동 조건으로 집계한다. 입장 효과는 기존 엔진으로 적용하며, 입장 전 분류와 실제 첫 행동자가 달라도 표본을 원래 층에 집계한다. 두 값을 비교한 표본 수는 `firstActorCompared`, 서로 다른 수는 `firstActorMismatches`다. 층이 하나뿐이면 원래 격자와 분포가 같으므로 `seed_single_layer`에서 일반 Seed로 실행한다. 그 외에는 호출자가 같은 예산의 전투 결과를 비교해 `mode`를 선택할 수 있다.
- `gridPoints`는 원래 독립 균등 격자의 전체 또는 층별 격자점 수다. `classificationAssignments`는 전체 순서 모드의 그룹별 열거 격자점 합 또는 첫 행동자 모드의 후보별 AG 값 검사 수다. 각 층에서 복원 추출한다. 층을 한 번씩 실행한 뒤 두 번째 표본을 배정하고 이후 질량 대비 표본이 적은 층을 우선한다. 전투에는 원래 AG 결정에 사용하는 RNG 소비와 입장 사건을 유지한 채 선택한 보너스를 적용한다.
- `mass`의 `win`, `loss`, `draw`, `unrun`, `unresolved`, `error`는 합이 1인 유리수다. 실행한 층은 결과 종류별 표본 비율을 원래 층 질량으로 가중하고 표본이 없는 층의 질량은 `unrun`으로 반환한다. 전투나 정책 지평에서 결론이 없거나 미산정 피해가 하나라도 있으면 `unresolved`로 집계한다. 표본별 `seed`, `bonuses`(참가자 순서), 입장 전 예상 첫 행동자, 실제 턴 순서, 미산정 접촉 수 `unquantifiedContacts`, 결과와 탐색 노드를 제공한다. `samples`와 `sampleBudgetRemaining`으로 실행 수를 확인할 수 있다. 결과는 표본 추정치이며 시간 한도는 완료한 표본 수를 바꿀 수 있다.
- `sensitivity`는 동일 Seed에서 초기 AG 난수를 끈 기준과 단독 +5%p, 순서 대표, 중간 AG 사례를 담는다. 각 값은 원래 초기 AG에 더하는 %p다. 승패 및 턴 순서의 변화를 별도로 표시하며 미실행 대표 수는 `unrunSensitivity`다. 같은 초기 순서 내에서도 잔여 AG와 후속 사건으로 결과가 달라질 수 있으므로 대표 사례의 승패는 질량 계산에 포함하지 않는다. [#624 비교 실험](RESEARCH_INITIAL_GAUGE_624.md)

### 네 자리 상대 스펙 가설

`evaluate_opponent_team_specs`는 같은 아군 정책, 목표, 조건과 Seed/Exact 예산을 받아 기존 상대 평가를 실행한다. `hypotheses` 자리에 `teamSpec`을 사용한다. HTTP 경로는 `/api/v1/execute/evaluate_opponent_team_specs`다.

- `inventory`는 기존 장비 배정과 같은 Import 입력이다. 정규화 결과의 `position`으로 상대 슬롯을 연결한다. 지정한 상대 캐릭터의 정의와 편성 정의가 일치해야 한다. 조립은 연결된 캐릭터에 장착된 장비와 전투 효과를 사용한다.
- `slots`는 정확히 네 개의 `{ actorId, position, profiles }` 행이다. 각 행에 최대 12개의 `{ id, effectiveLevel?, transcendence?, skills? }`를 지정한다. `transcendence`는 내부 랭크, `skills`는 `first`, `second`, `ultimate`의 1–5단계 맵이다. 조립 입력에서 확인된 랭크와 스킬, `inventory.overrides`로 지정한 유효 레벨은 고정한다. 입력·프로필을 합쳐 스킬 세 단계와 랭크가 정해져야 전투에 사용할 수 있다.
- `accountProfiles`는 최대 12개의 `{ id, archiveLevel?, gifts? }` 행이다. 팀당 하나를 네 슬롯에 같이 적용한다. `gifts`는 기아스 노드 ID와 단계의 완전한 가정이고, 빈 객체는 명시적인 기아스 미적용 가정이다. `{ id }`는 입력에 있는 보정을 사용하며 누락된 보정은 미확인으로 유지한다. 도감·기아스가 확인된 입력에 프로필을 덮어쓰면 조립 불가다.
- 상대 팀 정책은 네 상대의 `actors`, `legalPolicy`, `firstLegal: true` 중 하나다. 계정 프로필 순서와 슬롯별 프로필 순서의 곱을 `budget`에 지정한 최대 12개까지 시도한다. 조립 불가도 시도 횟수에 포함된다. 조립된 슬롯의 `levels`는 설정된 스킬 ID와 강화 단계다.

응답은 `coverage`의 총 후보 수, 시도 수, 미탐색 수, 조립 불가 수와 후보별 확인된 단계·가정·진단을 돌려준다. `evaluated_unconfirmed`는 조립 가능한 조건부 입력이다. 계산하지 못한 계정 보정은 그 상태로 표시한다. `evaluation`의 같은 ID에서 승률과 기존 Seed/Exact 근거를 읽을 수 있고, 모든 시도가 조립 불가면 `evaluation`은 `null`이다. 평균과 최악값의 범위는 조립한 후보 집합이다. 표시 전투력을 검증할 근거가 필요한 경우에도 이 경로의 후보 집합은 장비와 성장 프로필로 정해진다. 합성 실행 예제는 [팀 스펙 평가 검증 스크립트](../web/scripts/verify-opponent-specs.mjs)에 있다.

`policies`에 여러 아군 정책을 입력하면 모든 가설에 같은 정책 목록을 적용한다. 정책은 해당 행동 시점의 공개 합법 선택지와 고정 우선순위로 선택한다. 숨은 스탯과 상대 가설 ID를 정책에 노출하지 않는다. `completeInformation`은 가설 ID를 알고 가설별로 제공된 정책 중 하나를 고르는 기준선이다. 탐색이 잘렸으면 최고 하한의 정책 ID와 정책 집합의 가능한 상한을 함께 반환한다. 가설에 대한 새 정책을 생성하는 방식은 별도 연구 범위다.

결과는 목표 성공 하한·상한, 목표 관측, 각 가설의 승리율·기대 생존 인원·아군 누적 정산 HP 피해를 포함한다. 측정 질량이 1 미만이면 기대값은 null이다. 아군 피해에 미산정 접촉이 포함돼도 기대 피해는 null이다. `aggregate`는 목표 성공률의 산술 평균, 최악값과 가중 평균을 반환한다. 가중치는 모두 생략하거나 모두 명시한다. 총합이 양수인 비음수 가중치는 정규화하며 전투 내부 Exact 확률과 구분한다. 가중치를 생략하면 `weighted`는 null이다.

[verify-opponents.mjs](../web/scripts/verify-opponents.mjs)의 `--request`는 전체 JSON 예제다. `dotnet build src/BattleLab.Console -c Release` 후 인수 없이 실행한다. 합성 예제에서 위험·안전 정책의 Exact 성공률은 각각 [0.75, 0] 및 [0.5, 0.5]다. 가설 가중치 [0.75, 0.25]에서는 위험 정책의 평균 0.5625가 높고 최악 가설에서는 안전 정책의 0.5가 높다. 가설 ID를 아는 기준선의 가중 성공률은 0.6875다. 정책의 실제 정보 경계와 전이 한계는 [#431 연구](RESEARCH_IMPERFECT_INFORMATION.md)를 참고한다.


두 상대 평가 작업은 `mode: "stratified"`에서 조립된 시나리오와 양측 정책으로 팀 승리를 층화 추정한다. 초기 AG ON과 최대 8명이 필요하다. `teamId`, `minSuccess`, 루트 `seed`, `maxSamples`, `maxDepth`, `maxNodes`와 선택적 `maxSensitivity`, `maxMilliseconds`를 사용한다. 시간 제한은 조합별로 적용하며 전체 조합 수 × (표본 + 민감도 예산) × 노드 한도는 2,000,000 이하다. 이 모드는 전투 종료 승리를 기준으로 한다. 임의 목표와 조건은 Exact/Seed에서 설정한다.

각 결과의 `evidence.kind`는 `initial_gauge_analysis`다. 층별 질량과 조건부 표본, 승·패·무승부·미확정·미실행·오류 질량이 포함된다. `success.lower`는 추정 승리 질량이며 `success.upper`는 미확정·미실행·오류를 포함한다. 표본 오차에 대한 신뢰구간은 별도로 계산해야 한다. `victoryRate`는 전체 질량이 판명되었을 때만 제공한다. 팀 스펙의 조립 불가·미탐색은 기존 `coverage`에 남는다. 선택한 `witness`에는 실제 선택 행동, 상태, 이벤트와 함께 `replay.seed` 및 참가자 ID별 `replay.initialGaugeBonuses`가 들어간다. 같은 층화 표본을 재생성하려면 원래 가설, 정책, 루트 Seed와 예산을 유지한다.

### 입장 사건, AP와 버스트

`prepare` 응답의 `events`는 턴 0의 입장·초기 반응을 담는다. `batch`는 같은 사건을 결과 앞에 포함한다. 객체의 `actionPoints`와 결정 선택지의 `burstLevel`, `apCost`, `available`을 추가했다. `submit`은 선택적 정수 `burstLevel`을 받으며 생략 시 0이다. 대상 입력 조건은 각 단계 선택지에서 확정한 `count`와 `eligibleTargets`로 검증한다. 대상 조건 실패와 버스트 비용·해금 실패는 각각 `invalid_action`과 `unavailable_burst`를 반환한다. `entered_battle`, `action_points_changed`, `unquantified_attack_hit`은 각각 입장, AP 변동, 피해 미산정 접촉을 투영한다. 오래된 브라우저 저장본에서 AP와 단계가 빠졌으면 0으로 읽는다. [단계별 실행](SIMULATION_GUIDE.md#입장-효과와-행동-계약)

현재 콘텐츠 카탈로그는 정의된 `battleType`도 노출한다. 준비 결과의 `apCost`는 선택 당시 전투 상태에 활성화된 버스트 비용 감소 상태를 반영하며, 선택 제출 시에도 현재 상태로 다시 확인한다. Ether Boost처럼 비용만 줄이는 효과는 버스트 해금, 성장 요구, 행동 가능 조건을 우회하지 않는다.

AP 상한이 선언된 객체는 `maxActionPoints`를, CP 상한이 선언된 팀은 상태의 `teamChainPointLimits`에 팀별 정수 상한을 제공한다. 양수 CP 잔액은 기존 `teamChainPoints`에 실리며, 키가 없는 팀의 잔액은 0이다. `action_points_changed`와 `chain_points_changed`는 기존 스키마로 실제 잔액 변동을 전달한다. [자원 정산 순서](ENGINE_GUIDE.md#자원-정산-순서)

`batch`의 `damageCoverage`는 `resolvedRequests`, `unquantifiedContacts`, `modeledHpLost`, `totalHpLost`를 제공한다. HP 합계는 정수 문자열이며 비정량 접촉이 있으면 `totalHpLost`는 `null`이다. `analyze_prefix`의 `pathsWithUnquantifiedDamage`는 접두부 이후 완료 경로 중 비정량 접촉이 관측된 경로 수다. DSL 피해 집계 범위에 비정량 접촉이 섞이면 Runtime은 `unquantified_damage`를 반환한다.

`damage_calculated`는 실행된 `stat-damage-v2` 클립의 진단 사건이다. `damageId`와 `targetId`는 해당 `damage_resolved` 및 `clip_evade`·`clip_critical` 난수 기록의 피해 ID와 대상에 대응한다. 난수 기록의 피해 ID는 `result.relatedId.damageId`에 있다. `hitRuns`는 보정 전 타격당 피해 정수 문자열과 반복 횟수 `count`를 담는다. 총 계수, 기준 피해, 마지막 타격 보정, 적용 방어·관통 및 최종 보정 수치는 정수 문자열로 제공하며, `requested`는 정수 피해 요청량이다. 무적으로 계산을 건너뛴 요청에는 공식 진단을 생성하지 않는다.

### 체인 개시 및 전체 완료

`documents`에 공통 `chain_opener` 문서와 `enable_chain` 선언이 포함된 시나리오를 전달한다. `catalog.chainOpeners`에 정의와 파일 위치가 표시된다. `prepare`/결정 옵션에는 기존 `skillId`, `cpCost`, `count`, `eligibleTargets`를 사용한다. `submit.targets`는 순서대로 예약할 참가자의 객체 ID를 받는다. 정확한 인원·유효 ID·중복 여부는 기존 선택 계약으로 검증한다.

`skill_used`의 개시 Trace에는 `isChainOpener: true`가 표시되며, 참가 Trace에는 기존 `parentAction` 및 `chainParticipation`이 포함된다. 참가 문맥의 `chainId`와 `reservedActorIds`는 예약, `executedCount`와 `previousExecutedActorId`는 내 행동 전까지의 실제 실행 기록이다. `chain_finished.data`는 `chainId`, 개시 Trace인 `opener`, 예약 순서의 `participants`를 담는다. 각 결과의 `reservedAction`은 예약 내용, `actionId`는 고유 행동 ID, `executed`는 실행 여부다. 일반 행동의 `action_started`, `action_finished`, `action_cancelled` 형식은 유지된다. 체인 지속 상태의 기간은 `until_event`와 `ChainEnded`로 투영한다. [전체 체인 실행 경계](ENGINE_GUIDE.md#체인-공격-실행-경계)

### 피해 정책 투영

산식 피해 사건의 `context.resolvedElementMultiplier`는 해당 피해 요청에 들어간 최종 속성 상성 배율을 Rational로 제공한다. 기본 상성과 강제 상성 우위를 반영한다. 고정 피해, DoT, 분담, 정수 산식이 무적 때문에 생략된 요청에는 이 필드가 없다. 광역과 자동 행동도 각 요청의 `targetId`와 `actionId`로 판독한다.

행동 Trace의 `isArea`는 행동 시작의 범위다. 적용된 행동 패치가 있으면 Trace에 `damagePolicy`도 포함한다. 표준 정책과 다른 정량 피해 및 정책이 명시된 비정량 접촉은 각각 피해 `context.damagePolicy`와 `unquantified_attack_hit.data.damagePolicy`를 제공한다. 정책 객체는 `isArea`, `preventsRevival`, Rational `penetrationBonus`, `suppressedResponses` 배열을 포함한다. 배열 값은 `counter`, `revenge`, `swift_response`다. 정량 피해가 표준 정책이면 필드를 생략한다. 요청 단위 패치로 해당 정책이 원인 행동의 정책과 달라질 수 있다. [피해 정책의 실행 경계](ENGINE_GUIDE.md#피해-정책의-실행-경계)

### 전투 결과 변곡점 탐색

`find_battle_boundaries`는 `inverse_search` Seed 평가 입력에서 `variables` 대신 단일 `variable`을 받는다. 값 목록 또는 오름차순 범위로 최대 64개의 유한 격자점을 지정한다. 기존 역탐색 축과 초기 HP, 최대 HP, 성장, 장비 효과 사용 여부를 지원한다. 장비 효과는 `field: "equipment"`, `equipmentId`와 값 `0`·`1`로 지정한다. 분석 지평·정책·목표·제약은 모든 점에서 공유한다.

`strategy: "uniform"`은 지정된 예산에 맞춰 양 끝을 포함한 등간격 격자점을 평가한다. `"adaptive"`는 양 끝에서 출발해 양 끝의 출력이 다른 가장 넓은 구간을 우선 이분한다. 다르면 중간점 주변 경계를 확인하고, 같은 경우도 예산이 남아 있으면 조사한다. 목표 판정, 행동·스킬 선택지, 사건 종류·순서, HP·생존, AP·CP·쿨다운 및 누적 피해 커버리지의 차이를 검사한다. 관측한 입력의 기록에는 Seed별 사건, 종료 상태, 행동 선택지와 목표 판정이 들어 있다.

`boundaries`는 비교 구간의 양 끝 인덱스와 성공률 변화량, Seed별 최초 사건 차이를 포함한다. 실행이 완결된 인접 격자점 사이만 `provenOnGrid`가 참이다. 끝점이 같은 구간에도 내부 경계가 있을 수 있다. `untested`는 평가하지 않은 격자점이며 `unresolved`는 건너뛴 점이나 미확정 평가가 있는 구간이다. 최초 사건 차이는 관찰 결과다. 연속 구간 전체의 성질이나 사건의 인과관계를 증명하는 근거로 쓰지 않는다.

[verify-boundaries.mjs](../web/scripts/verify-boundaries.mjs)의 `--request`는 속도 사례를 출력한다. `dotnet build src/BattleLab.Console -c Release` 후 해당 스크립트를 실행하면 8점 완전 탐색과 5점 균등·적응 탐색을 비교한다. 선턴은 속도 100, 버스트에 따른 목표 성공은 초기 AP 5, 생존 경계는 공격력 30에서 확인했다. 별도 피해 목표 사례에는 상승과 하강 경계가 모두 있다. Seed 표본의 목표 성공률 변화이며 Exact 변곡점은 이 계약에서 지원하지 않는다.

5점 예산에서 속도의 검증된 인접 경계는 균등 0/1, 적응형 1/1이었다. AP에서는 두 방식 모두 1/7, 공격력에서는 모두 1/4이었다. AP에는 잔여 자원만 바뀐 인접 구간도 포함된다. 중간 점을 건너뛴 구간의 관찰 차이는 검출률 분자에서 제외했다.

### 행동 정책 탐색

`search_policy`는 `documents`의 전투 정의와 초기 편성·장비를 사용한다. `prefix`를 지정하면 문서의 Seed로 앞에서부터 해당 개수의 기록 행동을 복원한 뒤 다음 결정부터 분석한다. 복원된 접두부는 조건 평가에서 이전 이력으로 사용할 수 있다. `search_policy_from_decision`은 같은 세션의 `decisionId`가 가리키는 상태부터 분석하며 핸들을 소비하지 않는다. 두 결정 시작 방식에서는 시작 결정을 얻기까지 이미 정산한 사건을 후속 사건으로 세지 않는다. HTTP Native에서는 각각 `POST /api/v1/execute/search_policy`와 `POST /api/v1/sessions/{id}/execute/search_policy_from_decision`을 사용한다. 기존 요청 크기, 문서·시나리오 제한, 동시 실행 슬롯이 적용된다.

- `optimize`에 `actorId` 또는 `teamId`를 지정한다. `opponent`는 범위 밖 모든 결정에서, `baseline`은 비교 정책에서 사용한다. 두 정책 모두 `{ "actions": [...], "otherwise": "first_legal" }` 형태다. 각 항목에는 `skillId`, `targets`, 선택적 `actorId`와 `burstLevel`이 있다. 순서대로 적용 가능한 합법 행동 하나를 선택한다. `otherwise: "reject"`는 일치하는 행동이 없으면 정책을 거절한다.
- `allowedActions`는 최적화 범위에서 사용할 허용 목록이다. 각 항목에서 명시한 `actorId`, `skillId`, `burstLevel`, `targetId`를 모두 만족해야 한다. `targetId`는 선택 대상 목록에 포함되어야 한다. Runtime은 한 결정에서 최대 5,000개의 합법 행동을 허용한다. 이 상한을 넘으면 요청 오류를 반환한다.
- `horizon.maxDepth`는 시작점 이후 선택 횟수이며 1~250이다. 기본 목표는 해당 지평 안에서 최적화 팀의 승리다. `victoryTeam`을 지정하거나 `analyze_conditions`와 같은 형식의 `goals`와 `constraints`를 사용할 수 있다.
- 기본 승리 목표와 `victoryTeam`은 명시 조건 `{"kind":"victory","teamId":"blue"}`와 같은 판정을 사용한다. 이전에 정산된 접촉은 복원된 접두부나 세션 결정에서도 승리 판정의 근거에 포함된다. 미산정 접촉으로 승리 여부가 달라질 수 있는 경로의 질량이나 표본은 `indeterminate`에 들어간다.
- `search.mode: "exact"`는 Expectimax로 합법 선택과 확률 분기를 탐색한다. `search.mode: "seed"`는 기준 정책과 최대 8개의 `candidates`를 공통 Seed에서 평가하고, 관측 성공률이 가장 높은 정책을 선택한다. 동률이면 기준 정책과 입력 순서를 우선한다. 후보는 위 우선순위 행동 규칙 형식이다. 샘플 비교에서는 미래 난수나 Seed에 따른 개별 행동 목록을 정책으로 사용하지 않는다.
- `verification.mode`는 `"exact"` 또는 `"seed"`다. 선택 정책과 기준 정책을 각각 같은 조건에서 평가한다. Exact의 `maxNodes`, `maxAttempts`, `maxSplits`는 각각 최대 5,000, 5,000, 1,024이며 기본값은 1,000, 1,000, 128이다. Seed의 `maxNodes`는 Seed마다 최대 512이며 생략 시 512다. `seeds`는 최대 32개의 서로 다른 UInt64 문자열이다. 두 단계에서 Seed를 사용하면 목록은 서로 겹칠 수 없다. 관측된 결정과 복원된 접두부 이후에는 Exact를 사용한다.

`policy_search` 응답에서 `firstActions`는 검증이 실제로 만난 첫 결정의 선택들이다. Exact 탐색은 선택 분기의 관측별 규칙을 `policy.kind: "observations"`로 돌려준다. 관측 키는 행동자, 턴 종류, Seed 및 난수 소비 횟수를 제외한 Runtime 전투 상태 투영에 기반한다. 관측에 해당하는 합법 선택이 없거나 관측 키가 충돌하거나 반환 상한인 512개를 넘긴 규칙에는 기준 정책을 적용한다. Seed 탐색은 선택된 우선순위 정책을 반환한다. `search: { "mode": "replay", "policy": ... }`로 같은 입력에서 정책을 재평가할 수 있다. 현재 결정의 핸들은 세션에 종속된다. 세션 밖에서 재현하려면 행동을 문서에 기록하고 같은 Seed와 `prefix`를 사용한다.

`verification`과 `baseline`은 성공, 실패, 미확정, 제약 제외, 정책 거절, 미탐색, 실행 오류를 모두 보존하며 최대 8개의 반례를 반환한다. Exact의 `lower`와 `upper`는 확률 질량 경계이고 Seed의 경계는 제공된 표본의 미확정분을 반영한다. `search.work` 및 각 검증의 `work`는 실행 단계별 계산량을 기록한다. Exact 탐색의 상한과 독립 Exact 검증의 하한이 만나고 검증 정책이 유효하면 `optimalityProven`이 참이다. 부분 탐색에서도 독립 검증으로 성공률 1에 도달하면 같은 판정을 내린다. 완전 탐색의 결과와 실제로 직렬화된 정책의 결과는 각각 `search`와 `verification`에서 확인할 수 있다.

### 행동 계획 일괄 실행

```json
{"op":"batch_plans","documents":[{"file":"battle.battle","source":"..."}],"plans":[{"actions":[{"actorId":"a","skillId":"hit","targets":["b"],"burstLevel":0}]}]}
```

같은 시나리오에서 1~32개 계획을 실행한다. 한 계획은 선택 행동 최대 250개로 구성하며 자세한 순서와 대상은 위의 `actions`가 지정한다. `documents`의 `act`는 DSL 유효성 검사에 참여하고 실행 계획은 `plans`에서 온다. `targets` 배열의 순서와 `burstLevel`을 포함해 같은 선택까지 상태를 공유한다. 가변 효과나 난수는 같은 접두부 안에서 엔진이 한 번만 실행한다. 분기한 계획 각각은 자기 이후의 선택과 사건을 보존한다.

응답 `kind: "plan_batch"`의 `results`는 입력 순서다. 성공 항목 `{ok: true, data}`는 기존 `batch`의 상태·승패·피해 커버리지·전체 기보를 반환한다. 실패 항목 `{ok: false, code, message}`는 해당 계획의 오류다. 턴 한도에 닿은 후에도 행동이 남았거나 다음 선택을 제공하지 않은 경우 기존 계획 오류와 같다. `statistics`에는 실제 진행·제출·정산 턴·발생 사건과, 공유로 생략한 진행·제출 횟수를 담는다. 이 횟수는 공유 없는 같은 계획을 각각 다시 실행할 때 필요한 횟수와의 차이다. [측정과 재현](PRODUCT_POLICY_PREFIX.md)

### 파티·장비 통합 최적화

`optimize_joint`는 `optimize_gear`의 `documents`, `inventory`, `slots`와 공통 Seed/Exact 평가 계약을 받는다. `actors`는 `party`에서 조립한다. `party`에는 `optimize_party`의 `teamId`, `duplicates`, `baselineInstances`, `slots`를 넣는다. 변경하지 않는 아군은 `baselineInstances`로, 파티 후보는 각 `instanceId`로 보유 캐릭터를 지정한다. 상대와 다른 기본 참가자는 DSL로 정한다. 장비 슬롯에 없는 장착 장비는 기존 소유자에게 유지한다. 빈 장비 슬롯 목록도 허용한다.

소유권, 참가자별 장비 슬롯, 전용 장비, 고정 장비 이동 및 장비 인스턴스의 중복을 열거 단계에서 검사한다. 이후 선택 장비와 고정 장비를 합친 각 캐릭터의 최종 장착 목록을 기존 `SpecLoadout.Assess`로 판정한다. 이 함수는 `SpecSpace.Validate`의 장착 규칙을 포함한다. 확인된 위반은 `loadoutStatus: "rejected"`, `result: null` 및 `specEvidence`로 반환하며 전투를 실행하지 않는다. 추가 확인이 필요한 조합은 `"unconfirmed"`로 표시하고 모델에서 실행 가능하면 잠정 전투 결과를 반환한다. 나머지는 `"evaluatable"`이다. 전투 목표·제약 판정은 장착 상태와 별도로 기존 `result`에 표시한다.

`strategy`는 `joint`(기본값), `party_first`, `gear_first`, `alternating` 중 하나다. 편성 축은 선언된 참가자 슬롯별 캐릭터 후보를 변경하면서 요청에 지정한 장비 슬롯 배치를 고정한다. 장비 배치는 참가자 `actorId`와 정규화된 `slot`을 키로, 장비 `itemId` 또는 빈 슬롯을 값으로 비교한다. `characterId`는 해당 평가에서 실제로 장착하는 보유 캐릭터를 나타낸다. 편성이 바뀌면 같은 참가자 슬롯의 보유 캐릭터가 바뀔 수 있다. 고정 장비는 기존 캐릭터 인스턴스에 귀속되고 각 편성에서 다시 검증한다. 장비 축은 편성 후보를 고정하고 장비 배치를 변경한다. 교대 방식은 이 두 단면을 반복한다.

`budget.maxCombinations`는 최대 128개 후보 검사를 허용한다. 위반 후보에 대한 장착 검사도 한 건으로 센다. 전체 슬롯 곱 상한은 4,096이다. `candidateAssignments`는 장착 검증 전 구조적 후보 수이며 `candidates`와 `untested`에 쓰는 `index`의 범위를 정한다. `bestIndex`는 전투 목표·제약을 만족한 후보 중 목적값이 가장 좋은 후보의 인덱스다. 미확인 후보가 선택되면 그 값은 잠정 결과다. `isProvenOptimal`은 최선 후보가 있고, 남은 후보가 없으며, 각 후보가 확인된 장착 위반으로 제외됐거나 장착과 전투 판정이 확정된 경우에 참이다. 미확인 조합이 하나라도 있으면 증명을 보류한다. Seed의 증명 범위는 지정된 Seed 집합이다.

실행된 후보의 `result.evaluationInputs`에는 평가에 사용한 참가자별 장비 효과 ID와 등급·강화, 스킬 강화 목록, 초월과 초기 HP·AP·행동 게이지가 포함된다. 빌더가 기존 조립 스탯과 함께 비교하며, 실행 오류로 입력을 반환하지 않았거나 불일치가 있으면 적용하지 않는다.

[#430의 합성 반례](RESEARCH_JOINT_INVENTORY_SEARCH.md)와 추가 회귀 입력은 [verify-joint.mjs](../web/scripts/verify-joint.mjs)에 있다. `node web/scripts/verify-joint.mjs --request`로 JSON을 출력하고, `dotnet build src/BattleLab.Console -c Release` 후 해당 스크립트를 인수 없이 실행한다. 최초의 12개 배정을 기존 장비 API의 전투 결과와 대조한다. 공격력 141 배치는 선턴과 AP 제약을 충족하지만 이동한 특수 장비의 적합성이 미확인이어서 전수 평가에서도 최적성 증명을 보류한다. 추가 사례에서는 같은 슬롯의 개별 장비가 각각 허용돼도 함께 유지하면 제외되는 경우, 고정 장비 이동과 중복 장착 제외, 캐릭터별 클래스 제한, 참가자 슬롯과 보유 캐릭터가 서로 바뀌는 탐색, 그리고 위반을 제외한 뒤 Seed·Exact 최적성을 증명하는 경우를 검증한다.
