# C05 실제 엔진의 행동 내부 중단·재개

기준 main은 `58f9a7dc72828230c427ced9ffe92f37c06ac86e`다. R8의 AP 명령 모델에서 다음으로 좁힌 범위는 실제 엔진의 선택 행동 내부다. Effect DSL, 피해·상태·자원 처리와 반응·정산은 기존 엔진 함수를 사용한다. 연구 빌드에만 실험 경로와 계측 요청을 컴파일한다. [R8](RESEARCH_EXACT_RESUME.md) · [통합 성능 계측](RESEARCH_EVALUATION_INTEGRATION.md) · [#422](https://github.com/0xc0deab1e/BattleLab/issues/422) · [#398](https://github.com/0xc0deab1e/BattleLab/issues/398) · [#400](https://github.com/0xc0deab1e/BattleLab/issues/400) · [#401](https://github.com/0xc0deab1e/BattleLab/issues/401) · [#402](https://github.com/0xc0deab1e/BattleLab/issues/402) · [#446](https://github.com/0xc0deab1e/BattleLab/pull/446) · [#463](https://github.com/0xc0deab1e/BattleLab/pull/463)

## 기존 경계

| 경계 | 현재 보존하는 것 | 그 안에서 재실행할 수 있는 처리 |
| --- | --- | --- |
| 입장 | 준비된 참가자·룰·트리거와 입장 전 상태 | `EnteredBattle` 순회, 자동 실행, 진입 자원 변경 |
| 진행 `advanceWithContract` | 이전 정산 상태와 시뮬레이션 지평 | 스케줄링, 턴 시작과 스킬 입력 경계까지 진행. 입력이 필요하면 턴 중 상태·선택지·대상 계약을 가진 `ActionDecision` 생성 |
| 제출 `Battle.resume` | `ActionDecision` 및 선택 행동 | 선택 재검증, 버스트 AP 차감, 부모 없는 선택 행동, 반응 큐, 사망 정산, 턴 종료 |
| 공개 체크포인트 | 정산 결과와 각 구간의 사건, 선택, 깊이 | Exact의 사건 중단 경계는 계약의 상태와 사건 접두부를 결합한다. 제출 중 사건에 멈추면 `prior.State`와 해당 사건까지의 접두부를 쓴다. |
| `batch_plans` | 동일 배치에서 일치하는 행동 접두부의 시뮬레이션과 결과 | 다음 행동 선택부터 분기. 현재 실행 중인 행동 내부의 프로그램 위치는 보존하지 않는다. |

정확 탐색은 세그먼트에 불변 시작점을 둔 뒤 답 목록을 새 `ReplayCursor`로 재생한다. 분기는 효과의 조건부 실행, 무작위 대상 목록, 활성화·저항, 피해 치명타·클립, 미산정 접촉 및 트리거 확률에서 발견된다. 커서는 요청 사이트·대상·확률을 구조 비교하며, 답이 끝나면 새 분기 지점이 예외로 올라온다. 불확정 Exact 응답을 소비해도 Seed 스트림을 전진시키지 않는다. 확률 0과 1은 분기하지 않는다. [엔진](../src/BattleLab.Engine/Battle.fs) · [효과 평가](../src/BattleLab.Engine/EffectEvaluator.fs) · [난수 커서](../src/BattleLab.Engine/BattleRandom.fs) · [시나리오](../src/BattleLab.Content/Content.fs) · [Exact](../src/BattleLab.Content/ExactAnalysis.fs)

## 실험 실행 모델

| 모델 | 보존과 재개 비용 |
| --- | --- |
| Replay | 기존 행동·세그먼트 실행. 형제 분기마다 시작점부터 응답을 읽고 접두부 효과를 다시 적용한다. |
| Continuation | 중단된 작업에서 `TurnExecution`과 남은 작업을 캡처한 함수를 이어서 호출한다. 실제 효과 배치 평가·원시 연산·반응 함수를 공유한다. |
| Frame | 같은 실행 단계 표현을 사용하고, `TurnExecution`과 남은 작업을 명시적 프레임에 둔다. 재개 함수는 프레임에서 상태와 작업을 꺼내 같은 실행기에 넘긴다. 두 변형 모두 같은 제한된 작업 스택과 재개 함수 인터페이스를 사용한다. |

작업 스택은 바깥쪽 효과 목록, 원시 연산 목록, `EffectProgram`, 배치 후속 작업으로 구분한다. 효과 문맥에는 현재 대상, 확정 대상 목록, 이전·현재 행동의 사건, 부모 행동과 피해 정책, 상태·트리거 출처가 남는다. 배치 후속 작업은 이전 사건 리스트의 **꼬리 참조**를 유지한다. `TurnExecution`은 예약 반응과 추가 행동, 죽음과 게이지 정산 대기, 트리거 소비, 새 사건·피해·적용 순번을 갖는다. 종료 스냅샷의 `BattleState`만으로는 이 정보를 복원할 수 없다.

프레임에서 불변 맵, AST와 룰 정의, 사건 꼬리는 참조로 공유한다. 자식은 단일 작업 진입 시점의 답 접두부와 자신의 새 답을 사용하고 별도 커서를 만들며, 전투 상태와 실행 레코드의 RNG 경로를 복사해 그 커서를 붙인다. 형제는 소비 위치가 다른 커서를 함께 쓰지 않는다. 한 작업 내부에서 여러 확률 요청을 처리한 뒤 멈추면 그 **작업만** 다시 실행한다. 예를 들어 두 번째 무작위 대상 선택에서 멈추면 첫 선택의 답을 같은 작업에 재생한다. 다단 피해의 클립 판정, 활성화와 저항처럼 한 호출의 로컬에 남아 있는 진행 위치도 같은 이유로 직접 복원하지 않는다.

프로토타입은 선택 행동만 재개한다. 행동 시작 전, 마지막 정산, 턴 종료, 이후 반응의 확률 분기는 제품 세그먼트 실행으로 돌아간다. 재개한 뒤 정산 또는 반응에서 새로운 분기를 만나면 그 자식은 선택 제출 전체를 원래 답 목록으로 재생한다. 공개 사건 중단의 상태·사건 계약과 시도·노드·분할 한도의 회계는 기존 Exact를 공유한다. 중단된 프레임은 한 호출의 DFS 안에서만 유효하며 다른 실행·정책·입력이나 직렬화에 사용하지 않는다. 캐시 무효화가 필요한 세션 간 저장은 비교 범위에 없다.

## 재현과 검증

```powershell
New-Item -ItemType Directory -Force .local | Out-Null
dotnet build src/BattleLab.Console -c Release --artifacts-path .local/c05-standard
dotnet build src/BattleLab.Console -c Release -p:BattleLabC05=true
dotnet publish src/BattleLab.Wasm -c Release -p:BattleLabC05=true
node web/scripts/benchmark-analysis.mjs --profiling --export .local/c05-fixtures.json
$env:DOTNET_TieredCompilation = '0'
try {
    node benchmarks/c05-resume.mjs .local/c05-fixtures.json --wasm --product .local/c05-standard/bin/BattleLab.Console/release/BattleLab.Console.dll --output .local/c05-results.json
} finally {
    Remove-Item Env:DOTNET_TieredCompilation
}
```

Web 패키지와 Chromium은 기존 [WASM 검증 환경](WASM_GUIDE.md)의 준비를 따른다. `--check`는 타이밍 표본 수집을 생략하고 결과 동치만 검사한다. 전투별 DSL 입력은 스크립트 및 기존 공개 콘텐츠 탐색 Fixture에 있다. 각 Exact 모드는 같은 정책, 탐색 한도, 전체 리프 보존 설정을 쓴다. 공개 D16 루나 사례는 #463과 같은 지평 7, 최대 시도 256, 최대 분할 32를 사용한다. `--product`는 연구 기호 없이 빌드한 Console을 사용해 Seed·배치 계획 결과를 교차 검산한다. [재현 스크립트](../benchmarks/c05-resume.mjs)

F# 검산은 시간만 제외한 전체 Exact 보고서를 비교한다. 리프의 경로·확률, 오류 및 제한 판정, 모든 체크포인트의 전체 상태와 RNG, 사건 및 순서를 포함한다. 브라우저와 Native 사이에서는 투영된 전체 리프의 해시, 질량, 사건·행동 종류와 계측 카운터를 비교한다. Seed 대조는 지정하지 않은 난수 선택을 정상 RNG로 수행하는 별도 경로다. 같은 Seed별 결과·난수 소비, 배치 계획과 개별 실행의 일치를 확인하고 공통 행동을 공유하는 카운터가 양수인지 검사한다.

`e0f1f3b8d186e105800dd0eec86ca2adb16bb3b8`에 통합한 뒤 `--check --wasm --product`로 다시 검산했다. Native와 WASM 각각 Exact 20개, Seed 12개와 일반 Console 대조 15개를 통과했다. 리프 해시와 계측 카운터, Seed 해시, 배치 계획 통계는 아래 기존 표본의 검산 기록과 모두 일치했다. 배치는 제출 5회와 진행 6회를 재사용했다.

## 비용 결과

기존 기준 커밋에서 Windows 10 19045, AMD Ryzen 3 3200G, Node 24.12.0과 Chromium 145.0.7632.6으로 측정했다. 모드당 2회 예열 후 7회 표본의 중앙값이다. 실행 시간은 Exact 호출을 포함하고 보고서의 JSON 투영과 호스트 간 전송은 제외한다. Native 할당은 실행 스레드의 누적 할당 바이트다. WASM은 시간만 계측했다. [원본 표본과 동치 검산 해시](../benchmarks/results/c05-resume.json)

| 사례 | Native ms (Replay / Continuation / Frame) | WASM ms (Replay / Continuation / Frame) | Native 할당 B (Replay / Continuation / Frame) |
| --- | ---: | ---: | ---: |
| 분기 없음 | 0.124 / 0.113 / 0.110 | 1.3 / 1.3 / 1.4 | 82,376 / 86,064 / 86,064 |
| 분기 1회 | 0.254 / 0.233 / 0.241 | 2.7 / 1.5 / 1.8 | 162,864 / 127,848 / 127,848 |
| 6개 확률 지점, 짧은 접두부 | 11.073 / 5.223 / 4.725 | 75.8 / 24.6 / 24.5 | 8,620,928 / 2,724,584 / 2,724,584 |
| 6개 확률 지점, 긴 접두부 | 30.063 / 5.629 / 5.848 | 239.4 / 25.7 / 28.6 | 35,293,904 / 3,315,064 / 3,315,064 |
| 피해·상태·자원 혼합 | 6.989 / 3.007 / 2.654 | 70.9 / 21.6 / 23.1 | 3,164,280 / 1,388,544 / 1,388,544 |
| 반응 재생 복귀 | 6.225 / 7.478 / 6.537 | 63.1 / 60.7 / 62.9 | 3,097,320 / 2,955,264 / 2,955,264 |
| 공개 리샤 | 4.471 / 3.163 / 3.559 | 45.2 / 27.8 / 28.4 | 3,547,880 / 2,142,288 / 2,142,288 |
| 공개 루나 Polar | 75.328 / 78.814 / 69.908 | 698.9 / 669.9 / 682.9 | 58,813,312 / 57,715,648 / 57,715,648 |

긴 접두부 사례는 63개 분기와 64개 리프를 유지하면서 원시 연산 호출이 6,802회에서 두 재개 방식 모두 238회로 줄었다. 반응 재생 사례는 각 재개 방식에서 선택 제출 전체로 6회 복귀했고 Native 중앙값은 두 방식 모두 Replay보다 길었다. 공개 루나 Polar에서는 원시 연산 호출이 세 방식 모두 1,350회였다. 두 재개 방식의 시간 우위는 사례와 호스트에 따라 달랐고, 표의 각 사례에서 두 방식의 Native 할당 중앙값은 같았다.

## 적용 판단

불변 상태와 효과 배치를 이용한 좁은 재개는 장시간 결정적 접두부 뒤에 여러 분기가 반복되는 경우에 추가 연구 가치가 있다. 분기가 없거나 쓰는 비용의 대부분이 개별 피해 연산 또는 행동 밖 반응에 있는 경우에는 작업 프레임 관리와 재실행 복귀가 비용을 상쇄할 수 있다.

행동 내부 정산과 자동 행동 각각을 직접 재개하려면 원시 피해 단계, 반응 예약·선택, 진입 및 진행에도 재개 상태를 추가해야 한다. 예외 대신 명시적인 정지 값을 전달하는 설계, 조회용 관측 콜백의 재전달 규칙, 보존 프레임의 독립 최대 힙과 장수 객체 계측, 사용자 정의 실행 콜백의 순수성은 다음 검증 경계다. 실험은 호스트에 공개되는 Runtime 계약을 변경하기 위한 근거로 사용하지 않는다.
