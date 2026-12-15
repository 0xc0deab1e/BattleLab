# A3.1 스탯 역탐색 Runtime

`inverse_search`는 콘텐츠와 시나리오 문서에 유한한 입력 격자를 적용하고, 동일한 행동 정책으로 각 후보를 평가한다. `goals`, `constraints`, `horizon.maxDepth`는 [선언적 분석 계약](ANALYSIS_RUNTIME_AST.md)을 사용한다. 모든 제약이 성립해야 목표를 평가한다. 어느 제약이 거짓이면 그 실행은 제외되며, 제약을 확정할 수 없으면 실행 결과도 미확정이다.

## 변수와 행동 선택

| `field` | 적용 값 |
| --- | --- |
| `speed` | 양수 속도 |
| `initial_gauge` | 0 이상의 게이지 포인트. 100은 100% |
| `initial_ap` | 0 이상의 정수 AP |
| `attack`, `defense` | 0 이상의 정수 스탯 |
| `skill_level` | `skillId`가 가리키는 스킬의 레벨 입력 |

`actorId`는 시나리오 `fighter`의 참가자 ID다. 각 참가자의 동일 필드는 한 번 지정한다. 스킬 레벨은 스킬별로 한 번 지정할 수 있다. 변경은 문서 로드 이후 `UnitConfig`에 적용하고 기존 장비 정의와 초월 설정으로 다시 구성한다. 전투 준비 시 기존 입장 효과, 장비와 상태 보정이 기존 엔진 규칙에 따라 적용된다. 예를 들어 D21 산타 루나 5★의 초기 AP 149와 150은 자체 입장 효과 후 199와 200이다. 공격력과 방어력 축은 장비 조합을 재조립하지 않고 시나리오 스탯 입력을 대체한다.

각 축에 `values` 또는 `range: { start, end, step }`을 지정한다. 범위는 시작에서 양의 간격으로 전진하며 끝을 넘기기 전까지 포함한다. 동일 값은 첫 등장만 유지한다. 후보 평가 순서는 선언한 축과 값의 순서를 따르고 마지막 축이 가장 빠르게 바뀐다. 최소성 비교는 축 선언 순서대로 **숫자 사전식 순서**를 적용한다.

- `first_legal`은 엔진이 제공하는 첫 합법 선택지를 사용한다.
- `recorded`는 문서의 `act`를 사용한 뒤 첫 합법 선택지를 사용한다. 계획의 참가자나 행동이 불일치하면 정책이 거부된다.
- `priorities`는 `actors: [{ actorId, choices }]`에 지정한 행동 중 처음 합법인 행동을 선택한다. 각 행동에 `skillId`, `targets`, `burstLevel`을 넣는다. 등록된 참가자에게 후보 행동이 없으면 정책이 거부된다. 목록 밖 참가자는 첫 합법 선택지를 사용한다.

## 실행과 결과

- `mode: "seed"`는 서로 다른 uint64 문자열 `seeds`를 요청 순서로 평가한다. 성공 비율의 분모는 전체 요청 Seed 수다. 오류, 미확정 및 미실행 Seed는 성공 비율 상한에만 포함된다. 제약 제외와 정책 거부는 따로 표시하며 성공 비율 상한에서 제외한다. 범위는 해당 표본에서 가능한 비율을 뜻한다.
- `mode: "exact"`는 같은 행동 정책에서 모델의 난수 분기를 평가한다. 분수는 정수 문자열 `numerator`와 `denominator`로 전달된다. 성공, 실패, 제약 제외, 정책 거부, 미확정, 미탐색 및 오류 질량을 제공한다. 성공 하한과 상한이 같으면 이 정책 아래 모델의 정확한 성공 확률이다.
- `minSuccess`는 0 초과, 1 이하의 수 또는 분수다. 하한이 기준 이상이면 성공, 상한이 기준 미만이면 실패다. 그 사이에서는 미확정이다. 모든 실행이 제약으로 제외된 후보는 `constraint_excluded`로 표시한다.
- `minimumObserved`는 성공으로 확인된 후보 중 최소 튜플이며 없으면 null이다. `isProvenMinimumOnGrid`는 사전식으로 더 작은 후보가 모두 기준 미달 또는 제약 제외로 확인됐을 때 참이다. 증명 범위는 요청의 유한 격자, 목표, 정책과 평가 모드다. 연속 최적값과 실제 게임 분포는 이 계약의 범위 밖이다.
- `boundaries`는 나머지 축이 같은 인접 확정 성공·실패 쌍이다. `axis`는 요청의 0 기반 축 번호다. `untested`는 평가를 시작하지 못한 튜플이며, 미확정 후보는 `candidates`에 남는다. `complete`는 입력과 실행 예산의 완전성을 나타낸다. 완전한 실행에서도 조건 자체를 판정할 수 없으면 후보가 미확정일 수 있다.

각 축은 최대 64개 값, 요청은 최대 6개 축과 256개 전체 조합을 지원한다. `maxCombinations`의 기본값은 32다. 깊이는 0~250이며 조합 또는 Seed별 `maxNodes` 기본값은 500, 상한은 5,000이다. Seed는 최대 64개이고 `maxSeeds`로 접두부만 실행할 수 있다. Exact의 `maxAttempts` 기본값은 500, 상한은 5,000이며 `maxSplits` 기본값은 128, 상한은 1,000이다. 요청 전체의 예산 곱도 제한한다. Seed는 평가 조합 수 × 실행 Seed 수 × 노드 한도 2,000,000, Exact는 평가 조합 수 × 시도 한도 × 노드 한도 20,000,000까지다. Runtime의 문서·시나리오 공통 한도가 적용된다.

응답의 `input`은 재현용 요청이며 `engine`은 호스트 빌드 식별자다. 후보별 실행 오류는 증거에 남고 잘못된 요청은 공통 오류 응답으로 반환된다. Runtime에는 실행 핸들이 생기지 않는다.

## 피해 목적함수

`inverse_search`, `optimize_gear`, `optimize_party`에서 `objective: {"kind":"damage","direction":"maximize","metric":{"kind":"damage","source":{"actorId":"santa"},"target":{"actorId":"foe"}}}`를 사용할 수 있다. `direction`에 `minimize`를 지정하면 같은 정산 값을 낮추는 후보를 고른다. 행동 횟수 이내의 피해는 기존 `horizon.maxDepth` 또는 `range`로 제한한다.

목표 성공률 하한이 기존 `minSuccess`를 충족한 후보를 동일 정책의 기대 정산 피해로 순위화한다. Seed는 요청한 모든 Seed의 산술 평균이고, Exact는 전체 평가 질량의 확률 가중 평균이다. 우연히 성공한 표본만 골라 평균을 내지 않는다. 미실행·제약 제외·오류·미확정 피해 등 때문에 전체 수치가 확보되지 않으면 `objective`는 null이다. 이 경우 해당 후보는 순위 및 최적성 증명에서 미확정으로 남는다. 타당하지 않다고 이미 확정된 후보는 순위에 영향을 주지 않는다.

역탐색에서는 기존 스탯 최소값과 경계를 계속 반환한다. 피해 목적함수를 설정하면 각 후보의 `objective`, 별도 `bestIndex` 및 `isProvenOptimal`을 반환한다. 조건 비교와 목적함수는 [동일 정산 계약](ANALYSIS_RUNTIME_AST.md#누적-정산-피해)을 따른다. [대표 검증 입력](../web/scripts/verify-damage-metric.mjs)

## Seed 증거 요약

`inverse_search`, `optimize_gear`, `optimize_party`는 선택적으로 `"evidenceDetail": "summary"`를 받는다. Seed 평가의 증거 종류는 `seed_summary`다. `sampleCount`, `unrunSeedCount`, 첫 미실행 `firstUnrunSeed`와 판정별 `groups`를 반환한다. 그룹의 `representativeSeed`는 그 판정을 처음 얻은 Seed이며 `count`는 그 판정의 전체 표본 수다. 성공·실패·미확정·제약 제외·정책 거부·실행 오류를 독립적으로 집계한다. 전체 표본별 이력과 오류 문자열은 기본 `seed` 증거에서 조회할 수 있다.

성공 확률의 하한과 상한, 완료 여부, 후보 ID와 정렬, 목적함수, 최적성 증명, 미평가 후보는 기존 값과 같다. 입력에 Seed 목록과 요약 지정이 남으므로 같은 후보와 대표 Seed를 재실행할 수 있다. Exact는 이미 요약 질량을 사용하므로 기존 `exact` 증거를 반환한다. 전투 상태·엔진 내부 사건·기보의 의미는 기존 분석과 같다. [제품 검증과 측정](PRODUCT_EVIDENCE_SUMMARY.md)

## 편성 빌더에서 사용

[스탯 역탐색 UI 사용 및 재현 안내](OUTERPLANE_D26_INVERSE_UI.md)를 참고한다.

## 호출 예제와 검증

합성 동전 사례의 [JSON 요청](../examples/analysis/inverse-request.json)과 [Native 결과 데이터](../examples/analysis/inverse-result.json)를 제공한다. 다음 명령은 요청을 JSON Lines로 전달하고 `ok`, `data` 또는 `error`, 타이밍이 포함된 전체 응답을 출력한다.

```powershell
dotnet build src/BattleLab.Console
(Get-Content -Raw examples/analysis/inverse-request.json | ConvertFrom-Json | ConvertTo-Json -Depth 100 -Compress) |
    dotnet src/BattleLab.Console/bin/Debug/net11.0/BattleLab.Console.dll --runtime-jsonl
```

Web 호출자는 [TypeScript 계약](../web/src/contracts/protocol.ts)의 `InverseSearchRequest`와 `InverseSearchResult`를 사용한다. [BattleLabClient](../web/src/wasm/client.ts)의 `request`가 작업을 Worker로 전달하고 공통 Runtime 응답을 검증한다. `reply.response.ok`와 성공 시 `reply.response.data.kind === "inverse_search"`를 확인한다. 브라우저 호스트 시작과 빌드는 [WASM 가이드](WASM_GUIDE.md)를 따른다.

[D21 Native 회귀](OUTERPLANE_D21_INVERSE_SEARCH.md)와 [Runtime 호스트 회귀](../web/scripts/verify-inverse.mjs)는 동일한 등록 콘텐츠와 합성 입력을 바탕으로 속도·게이지, 노티아 행동 연쇄, 산타 AP 경계와 Seed·Exact 차이를 검증한다.
