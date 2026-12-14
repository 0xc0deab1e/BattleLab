# 엔진 벤치마크

현행 분석 경로의 입력 규모 비교와 Native 호출·할당 프로파일은 [R5 실제 분석 실행 프로파일](RESEARCH_RUNTIME_PROFILE.md)에 기록한다.

확률 구간의 반복 실행량과 중간 상태 보존 비용은 [R8 Exact 접두부 재실행 연구](RESEARCH_EXACT_RESUME.md)에 기록한다.

`benchmarks/BattleLab.Benchmarks`는 BenchmarkDotNet 0.15.8과 MemoryDiagnoser를 사용한다. 전투 실행 중 파일 읽기와 콘솔 출력 비용은 제외한다. 합성 입력을 준비하고 대상 작업만 반복한다.

```powershell
# 전체 목록
dotnet run -c Release --project benchmarks/BattleLab.Benchmarks -- --list flat
# 전체 정식 실행
dotnet run -c Release --project benchmarks/BattleLab.Benchmarks -- --filter '*'
# 초기 측정에 사용한 축약 실행
dotnet run -c Release --project benchmarks/BattleLab.Benchmarks -- --job short --inProcess --filter '*ParseAndValidate*' '*ExecutePrepared*' '*BranchTen*'
```

| 그룹 | 작업 범위 |
| --- | --- |
| Schedule | 2, 4, 8개 객체 각각 일반·초과 게이지·추가 턴 획득. 공개 `Battle.advance` 전체 비용. |
| Modifier | 없음, 3개, 20개 및 동적·부여 시점 조건 각 5개에서 유효 공격력 계산. Setup에서 기대값을 검사한다. |
| Damage·Formula | 단순·스탯 기반 치명타·실드 및 HP 하한·분담·복합 피해의 결정 제출과 독립된 순수 피해 공식. |
| Battle | 1대1과 2대2 준비 완료 시나리오 실행. |
| Relay | 파싱·의미 검증·구성, 유닛 한 개의 별도 구성, 준비, 준비된 전투 실행, 입력 전체 경로, 동일 결정에서 1·10·100회 분기. |

## 초기 측정

기준 부모 커밋은 `45ce64d24c4259616a31c11bc5f54237c73f0020`이다. 아래는 이 문서와 함께 추가된 벤치마크 및 변경된 입력 대상 계약을 사용한 2026-12-02 측정이다.

Windows 10 22H2 빌드 19045.6466, Ryzen 3 3200G 3.60 GHz, 물리·논리 코어 각 4개, SDK 11.0.100, .NET 11.0.0 x64 RyuJIT, Concurrent Workstation GC를 사용했다. 프로젝트는 Release로 빌드했다. InProcessEmitToolchain의 호스트 런타임은 보고서에서 `DEBUG`로 표시됐다. ShortRun은 시작 1회, 워밍업 3회, 측정 3회이며 빌드·파일 읽기·Setup·JIT 준비 표본은 아래 평균에 포함되지 않는다.

| 작업 | Mean | Error | StdDev | Gen0 / 1,000 op | Allocated / op |
| --- | ---: | ---: | ---: | ---: | ---: |
| Relay 파싱 및 검증 | 257.5 µs | 56.52 µs | 3.10 µs | 136.2305 | 279.13 KB |
| Relay 준비된 전투 실행 | 921.8 µs | 362.29 µs | 19.86 µs | 518.5547 | 1,059.06 KB |
| Relay 동일 결정 10회 분기 | 210.1 µs | 43.60 µs | 2.39 µs | 119.1406 | 243.59 KB |

Relay 전체는 8개 객체, 5턴, 7행동, 132사건이다. 준비 실행 평균을 작업량으로 나누면 약 184 µs/턴이다. 실행 벤치마크에는 턴별 사건·행동 계수 확인이 포함된다. 10회 분기의 결과는 `OperationsPerInvoke`를 통해 분기 1회당으로 표시했다. 이 실행에서 보고된 Gen1·Gen2 수집은 0이었다.

아래는 같은 ShortRun 설정의 두 번째 측정이다.

```powershell
dotnet run -c Release --project benchmarks/BattleLab.Benchmarks -- --job short --inProcess --filter '*ScheduleBenchmarks.Normal*' '*BattleBenchmarks.Execute*'
dotnet run -c Release --project benchmarks/BattleLab.Benchmarks -- --job dry --inProcess --filter '*'
```

| 작업 | Mean | Error | StdDev | Gen0 / 1,000 op | Allocated / op |
| --- | ---: | ---: | ---: | ---: | ---: |
| 일반 획득 2개 객체 | 6.920 µs | 2.011 µs | 0.1102 µs | 5.3101 | 10.84 KB |
| 일반 획득 4개 객체 | 12.155 µs | 4.683 µs | 0.2567 µs | 8.4076 | 17.20 KB |
| 일반 획득 8개 객체 | 22.615 µs | 11.072 µs | 0.6069 µs | 14.6790 | 30.01 KB |
| 1대1 준비 실행 | 24.36 µs | 4.077 µs | 0.223 µs | 19.6228 | 40.12 KB |
| 2대2 준비 실행 | 60.87 µs | 47.660 µs | 2.612 µs | 40.1001 | 81.93 KB |

1대1은 1턴·1행동·14사건, 2대2는 1턴·1행동·17사건이다. 2대2에는 스탯 기반 피해와 실드 부여가 포함되어 객체 수만의 영향을 이 두 사례에서 분리할 수 없다. 일반 획득은 같은 실행 단위에서 객체 수가 증가할 때 시간과 할당량이 함께 증가했다. 나머지 항목을 포함한 전체 30개 구성을 Dry로 실행해 Setup과 실행 경로를 검증했다. Dry 단일 표본은 기준 수치에 포함하지 않았다.

초기 결과에서 준비된 Relay 실행과 분기당 할당량이 컸다. 세 표본의 오차 범위가 넓고 각 작업량이 다르므로 어느 엔진 구성 요소가 원인인지는 별도 프로파일링으로 확인해야 한다. 사건 수집은 실제 엔진 실행에 포함되며 현재 Trace만 독립적으로 끄는 경로는 없다. 정식 반복 측정과 할당 프로파일로 이벤트 목록·상태 사본·정확 수치 계산의 기여도를 확인할 수 있다. WASM에서는 동일 시나리오의 실행 시간·할당·워밍업 및 Worker·Interop 비용을 따로 측정해야 한다. Native 결과를 브라우저 성능으로 해석할 수 없다.

## 브라우저 WASM 측정

2026-12-02에 Windows 10 22H2 (19045), Ryzen 3 3200G, Chromium 145.0.7632.6, .NET 11.0.100에서 [브라우저 검증](WASM_GUIDE.md)을 실행했다. Release WASM의 Relay 예제는 8개 객체·5턴·132사건이며 응답은 약 47.5 kB다. 브라우저 프로세스는 headless였고 서버는 같은 PC의 Vite다. 기존 BenchmarkDotNet은 엔진 실행 중심이며, 이 표는 JSON 실행 계약을 포함한다.

| 구간 | Interpreter | AOT + Trimming |
| --- | ---: | ---: |
| Worker 생성 호출 / 시작 요청 왕복 | 0.2 ms / 1,654.9 ms | 0.1 ms / 1,008.2 ms |
| Worker 내부 런타임 초기화 | 1,524.6 ms | 813.3 ms |
| 초기화 후 첫 일괄 요청 왕복 | 960.8 ms | 629.1 ms |
| 반복 일괄 요청 왕복 (10회 중앙값) | 177.0 ms | 34.7 ms |
| 준비 / 준비된 첫 결정까지 진행 | 32.2 ms / 25.7 ms | 9.0 ms / 7.0 ms |
| 동일 결정 `reset` / `hold` / 다시 `reset` | 65.2 ms / 35.5 ms / 27.5 ms | 9.0 ms / 6.1 ms / 8.3 ms |
| 준비 후 `ping` 왕복 | 1.1 ms | 0.9 ms |
| 새 출력 디렉터리에서 Release 게시 | 89.6 s | 284.7 s |

반복 일괄 실행의 구간별 중앙값은 Interpreter에서 DSL 파싱·검증 9.35 ms, 준비·전투 실행 25.85 ms, DTO 투영 114.6 ms, Interop 호출 175.75 ms, Worker의 JSON 역직렬화 0.3 ms였다. AOT에서는 각각 1.5 ms, 4.2 ms, 25.4 ms, 32.35 ms, 0.3 ms였다. Interpreter 비교 실행에 사용한 Native Debug의 파싱·검증, 준비·전투 실행, 투영 중앙값은 각각 0.82 ms, 3.59 ms, 11.28 ms였다. Interop은 관리 실행 및 JSON 직렬화를 포함한다. 왕복 시간에는 Worker 스케줄링과 메시지 복제도 포함된다. 구간 중앙값을 합산하거나, Worker 생성 호출 시간만을 실제 기동 비용으로 해석할 수 없다.

초기화에서 실제로 요청한 런타임 파일은 Interpreter 194개, AOT 25개였다. 비압축 합계는 각각 30.04 MB와 17.50 MB, Gzip은 11.65 MB와 5.66 MB, Brotli 품질 5는 10.21 MB와 4.72 MB였다. 압축 수치는 파일에 대해 계산한 크기이며 HTTP 헤더, 캐시, 실제 서버 압축, 네트워크 지연은 포함하지 않는다. 압축 사본과 선택적 리소스를 포함한 Interpreter 정적 배포 디렉터리는 54.26 MB, AOT 실험의 정적 입력 디렉터리는 30.60 MB였다.

두 빌드에서 일곱 DSL 예제와 분기 검증을 통과했다. AOT는 Trimming을 함께 켰으며 F#과 FParsec의 링커 경고가 발생했다. 측정은 PC 한 대의 브라우저 세션 1회씩이다. 게시 시간은 설치된 SDK와 NuGet 캐시를 사용한 단일 표본이다. AOT와 Trimming 각각의 효과는 독립적으로 측정하지 않았다. 기본 빌드는 Interpreter를 사용한다.

## 분석 실행 비용 A4

기준 커밋은 `e0dfefc6eacff2def4f0ec6ab0a26764dd3d92f3`이다. Windows x64 빌드 19045, Ryzen 3 3200G, .NET SDK 11.0.100, Node 24.12.0, Chromium 145.0.7632.6에서 측정했다. Native와 기본 WASM Interpreter를 모두 Release로 빌드했다. 아래 두 분석 측정은 사례별 워밍업 2회, 표본 7회로 중앙값과 최솟값~최댓값을 보고한다. 호스트 쌍마다 실행 순서를 번갈아 바꿨다. 등록 문서 조회, Vite와 Worker의 초기화는 반복 비용에서 제외했다.

```powershell
dotnet build src/BattleLab.Console -c Release
dotnet publish src/BattleLab.Wasm/BattleLab.Wasm.csproj -c Release
npm.cmd --prefix web ci
npm.cmd --prefix web run stage
node web/scripts/benchmark-analysis.mjs --export .local/a4-analysis-fixtures.json
dotnet fsi benchmarks/analysis-cost.fsx .local/a4-analysis-fixtures.json 7
node web/scripts/benchmark-analysis.mjs --samples 7 --warmup 2
dotnet run -c Release --project benchmarks/BattleLab.Benchmarks -- --job short --inProcess --filter '*FormulaBenchmarks*' '*ExecutePrepared*' '*BranchTen*'
```

호스트 측정은 [D16 노티아·루나](OUTERPLANE_D16_LINEUP_ANALYSIS.md), [D17 리샤](OUTERPLANE_D17_ANALYSIS_VALIDATION.md), 합성 Seed 동전의 등록 문서와 동일한 요청을 사용한다. 현재 기준 Runtime의 `diagnose_analysis`는 깊이 5까지 처리하므로 브라우저 루나 사례는 5선택 접두부다. Native 엔진 측정은 루나 7선택 전체를 실행한다. 반례의 사건 순서와 확률 분기, 결과 집계를 각 호스트의 워밍업과 표본에서 비교했다. Native 엔진 측정은 이력 보존 여부에 따른 경로 동치, 반복 사이의 사건과 난수 소비, 정확 분기의 일치와 질량 총합 1을 확인했다.

### Native 분석과 할당

| 사례 | Seed 노드 / 보존 사건 | 경로 중앙값과 범위 (ms) | 노드/초 | 할당 중앙값 | 이력 보존 중앙값 / 할당 |
| --- | ---: | ---: | ---: | ---: | ---: |
| D16 노티아 | 4 / 118 | 7.572 (6.381~9.610) | 528 | 1,783,960 B | 7.413 ms / 1,784,000 B |
| D16 루나 | 8 / 288 | 24.471 (21.760~62.953) | 327 | 6,989,944 B | 25.738 ms / 6,990,112 B |
| D17 리샤 | 3 / 61 | 1.731 (1.415~5.645) | 1,733 | 478,760 B | 1.669 ms / 478,768 B |
| 합성 동전 | 2 / 11 | 0.124 (0.118~0.151) | 16,194 | 49,872 B | 0.119 ms / 49,848 B |

같은 스레드의 할당량을 재므로 상태 정산, 사건, 관리 객체를 함께 센다. 엔진의 사건 생성은 두 경로 모두에서 실행된다. 이력 보존 차이는 탐색 반환 시 이력 보관과 관련하며 상태 복사나 Trace 생성 전체의 독립 비용은 분리되지 않는다. 보존 방식 사이의 시간 범위가 겹치고 루나의 최대 표본 변동이 크다. 현재 결과로 자료구조 변경의 효과를 추정하기 어렵다.

| 정확 분석 사례 | 선택 노드 / 시도 / 확률 분기 / 결과 리프 | 집계 (ms) | 리프 보존 (ms) | 집계 / 보존 할당 |
| --- | ---: | ---: | ---: | ---: |
| D17 리샤 | 10 / 42 / 7 / 8 | 14.429 (14.085~15.596) | 13.304 (12.261~16.057) | 4,528,408 / 4,530,512 B |
| 합성 동전 | 2 / 6 / 1 / 2 | 0.382 (0.346~0.508) | 0.334 (0.329~0.345) | 128,216 / 128,600 B |

집계 중앙값 기준 시도율은 리샤 약 2,911회/초, 동전 약 15,703회/초다. 한 리프를 계산하기 위해 실행 경계를 재시도하므로 시도 수와 선택 노드는 별도 작업량이다. 사례의 전투 내용과 분기 구조가 함께 달라 확률 분기 한 건의 독립 비용으로 읽을 수 없다.

이미 확보한 이력에서 조건을 평가하는 중앙값은 노티아 0.035 ms, 루나 0.021 ms, 리샤 0.010 ms, 동전 0.004 ms였다. 정확 분석의 대표 반례 한 건을 기존 투영 함수로 DTO에 옮기는 중앙값은 리샤 0.478 ms, 동전 0.282 ms였다. 만들어 둔 진단 데이터의 JSON 직렬화 중앙값은 각각 노티아 0.203 ms, 루나 0.408 ms, 리샤 0.122 ms, 동전 0.023 ms였다. 반례 투영은 호출 대상 바인딩 이후만 재고, 직렬화는 기존 DTO에서 따로 재었다.

### 동일 요청의 Native와 WASM

| 사례 | Native Runtime (ms) | WASM Runtime (ms) | WASM Interop / 디코드 (ms) | Native / WASM 왕복 (ms) |
| --- | ---: | ---: | ---: | ---: |
| D16 노티아 | 14.348 (12.158~15.296) | 107.200 (92.300~183.000) | 112.000 / 0.000 | 15.369 / 126.400 |
| D16 루나 접두부 | 12.569 (10.531~22.810) | 144.700 (134.200~195.200) | 148.500 / 0.100 | 13.714 / 149.300 |
| D17 리샤 Exact | 7.081 (6.824~8.842) | 89.000 (83.200~94.100) | 92.000 / 0.100 | 7.926 / 92.800 |
| 합성 동전 Exact | 0.874 (0.692~1.714) | 8.300 (7.200~20.600) | 9.400 / 0.000 | 1.192 / 9.800 |

Runtime 시간은 응답 JSON 직렬화 전에 기록된다. WASM Interop에는 관리 코드 실행과 직렬화가 포함되며 디코드 0은 타이머 해상도 안에서 관측된 값이다. 왕복은 통신과 복제를 포함한다. 같은 요청의 Runtime 비교에서 관리 실행 구간의 차이가 가장 컸다. 조건 단독 평가나 디코드는 이 측정에서 우선 병목으로 드러나지 않았다.

### 기존 합성 벤치마크 대조

현재 레코드 계약에 맞춰 기존 Relay 및 Schedule Fixture를 빌드한 뒤 BenchmarkDotNet ShortRun InProcess에서 워밍업 3회와 측정 3회를 사용했다. 계산은 Rational을 쓰는 독립 피해 공식 전체다. 순수 Rational 연산 오버헤드와 전투 중 상태 복사는 별도의 프로파일 없이 나눌 수 없다.

| 작업 | 평균 | 표준편차 | 할당 / op |
| --- | ---: | ---: | ---: |
| 합성 피해 공식 | 3.190 µs | 0.0205 µs | 2.53 KB |
| Relay 준비 실행 | 2.195 ms | 0.0580 ms | 1,694.92 KB |
| Relay 10분기 중 분기당 | 1.180 ms | 0.0085 ms | 610.85 KB |

이 측정은 변경 전후 최적화 실험의 기준선이다. 상태·사건·분기 연산을 바꾸는 효과는 동일 조건의 재측정으로 판정해야 한다.

## 분석 비용 분해 A4.1

최신 `main` 기준 `6515fa3`에 A3.1과 A5를 적용한 `7b1649c25b2def051c948fe8df75f8170400556a`에서 측정했다. Ryzen 3 3200G, Windows 빌드 19045, .NET 11.0.100, Node 24.12.0, Chromium 145.0.7632.6에서 Native Release와 WASM Release Interpreter를 사용했다. A4와 같은 D17 리샤 진단 입력을 재구성했다. 이전 측정에 저장된 요청과 비교해 두 상태 문서의 줄바꿈만 CRLF에서 LF로 달랐다.

```powershell
dotnet build src/BattleLab.Console -c Release
dotnet publish src/BattleLab.Wasm -c Release
npm.cmd --prefix web run stage
node web/scripts/benchmark-analysis.mjs --extended --export .local/a41-fixtures.json
node web/scripts/benchmark-analysis.mjs --extended --samples 7 --warmup 2
dotnet fsi benchmarks/analysis-cost.fsx .local/a41-fixtures.json 7
dotnet run -c Release --project benchmarks/BattleLab.Benchmarks -- --job short --inProcess --filter '*AnalysisComponentBenchmarks*' '*ExecutePrepared*'
```

### 호스트 비용

워밍업 2회 뒤 7개 표본의 중앙값과 표본 표준편차다. 호스트 순서를 번갈아 실행했고 응답 데이터는 빌드 식별자를 제외한 전체가 일치했다.

| 요청 | Native Runtime 중앙값 / 표준편차 (ms) | WASM Runtime 중앙값 / 표준편차 (ms) | WASM Interop / 디코드 중앙값 (ms) |
| --- | ---: | ---: | ---: |
| D16 노티아 반응 | 13.68 / 2.00 | 130.8 / 35.5 | 137.3 / 0.1 |
| D16 루나 추가 턴 접두부 | 13.21 / 2.39 | 201.8 / 136.9 | 207.8 / 0.1 |
| D17 리샤 Exact | 8.67 / 1.28 | 193.7 / 47.7 | 196.0 / 0.1 |
| 동전 Exact | 0.97 / 0.47 | 11.7 / 9.2 | 13.3 / 0.0 |
| 동전 AP 역탐색 | 1.05 / 0.30 | 10.9 / 2.7 | 13.1 / 0.0 |
| D24 장비 배정 | 12.70 / 0.81 | 209.6 / 55.7 | 215.4 / 0.2 |

첫 Native `ping` 왕복은 330 ms였고, WASM 초기 `ping` 왕복은 1,539 ms였다. Worker가 보고한 런타임 초기화는 1,285 ms였다. 각 값은 한 번 관측한 시동 비용으로 OS 프로세스, 스크립트 로딩 및 호스트의 시간 기준이 서로 다르다.

A4의 리샤 Runtime 중앙값 7.08 / 89.0 ms에 비해 이번 값은 8.67 / 193.7 ms였다. 이번 WASM 범위는 141.9–263.0 ms였다. 표본 편차와 별도 실행 세션을 감안해야 한다. WASM Interop 196 ms 구간 안에 이미 Runtime 193.7 ms가 포함되어 있으므로 두 환경의 전체 실행 차이에는 관리 실행, 런타임 구현, 호스트와 시동 이후 상태가 함께 작용한다. 각 단계 중앙값의 차를 독립 전송 시간으로 해석할 수 없다.

### Native 할당과 실행량

FSI는 같은 스레드에서 워밍업 2회 후 7회씩 실행했다. 결과 경로와 사건 순서, RNG 소비, 정확 확률 질량의 동치성을 검사했다. 순수 Native D16 루나는 7선택 전체이고 호스트 진단은 5선택 접두부다. 순수 Native 리샤는 호스트와 동일 조건에서 리프 보존 비용을 별도 조작한다.

| 작업 | 선택 노드 / 사건 또는 Exact 시도·분할 | 중앙값 (ms) | 중앙 할당 | 측정 7회 GC 0/1/2 |
| --- | --- | ---: | ---: | ---: |
| 노티아 경로 | 4 / 118 | 7.75 | 1,783,960 B | 0/0/0 |
| 루나 경로 | 8 / 288 | 24.17 | 6,989,944 B | 2/1/1 |
| 리샤 Exact 집계 | 10 / 42·7 | 17.75 | 4,528,856 B | 1/0/0 |
| 리샤 Exact 리프 보존 | 10 / 42·7 | 13.39 | 4,530,960 B | 0/0/0 |
| 역탐색 Runtime JSON 전체 | 2후보 × 2노드·6시도·1분할 | 1.27 | 375,832 B | 0/0/0 |
| 장비 배정 Runtime JSON 전체 | 접두부 15, 합법 6 | 23.80 | 5,775,064 B | 0/0/0 |

리샤 이력을 미리 확보한 상태에서 조건 평가 0.0075 ms, 반례 한 건 DTO 투영 0.642 ms, 기존 JSON 데이터 직렬화 0.097 ms였다. 역탐색과 장비 배정의 결과 데이터 직렬화는 0.035 / 0.348 ms였다. 경로 이동과 조건 평가를 함께 수행할 때의 비용에는 이력 생성이 포함된다. 장비 Runtime에는 파일 문자열 파싱, Import, 스탯 조립, 평가와 DTO 작성이 모두 들어간다.

### 자료구조와 계산 마이크로벤치마크

BenchmarkDotNet 0.15.8 ShortRun InProcess에서 워밍업·측정 각 3회다. Relay의 실제 입력에서 잘라낸 작업이다. 숫자는 중앙값 / 표준편차이며 각 작업을 독립 실행한다.

| 작업 | 중앙값 / 표준편차 | 할당 |
| --- | ---: | ---: |
| 전투 유닛 Record 복사 | 48.0 / 2.37 ns | 160 B |
| 기존 Map에서 유닛 조회 | 10.8 / 0.13 ns | 0 B |
| 상태·유닛 Record 및 Map 경로 갱신 | 117.3 / 1.26 ns | 448 B |
| List 꼬리로 진행 | 약 0.5 / 0.007 ns | 0 B |
| Relay 사건 List 역순 정렬 | 955.9 / 22.7 ns | 4,512 B |
| Rational 덧셈과 GCD 정규화 | 194.4 / 3.07 ns | 112 B |
| Rational 비교 | 83.7 / 0.72 ns | 64 B |
| 준비 후 Relay 실행 | 2.344 / 0.052 ms | 1.66 MiB |

두 List 링크를 읽는 측정은 프리미티브 접근 비용이고 예약·취소나 반응 큐 전체를 포함하지 않는다. Rational 덧셈은 정규화를 포함하며 별도의 실전 비중은 측정하지 않았다. Relay는 5턴과 7행동, 133사건에서 상태 정산, AST 해석, 효과 실행, 반응 처리와 기록을 합친다. AST 디스패치, 실제 큐 조작, 객체 복사의 실전 비율과 WASM 할당·GC는 이 실험에서 독립 분리하지 못했다. R1과 R2에서는 단계 경계를 보존하는 효과 변환과 불변 입력에서 제한된 배열 표현을 우선 비교할 수 있다.
