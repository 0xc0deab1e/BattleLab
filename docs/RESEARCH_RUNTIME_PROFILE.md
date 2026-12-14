# R5 실제 분석 실행 프로파일

2026-12-14 기준 엔진은 `fc435a616a643a7afdd35ded20e8d6a7f8ed41ef`이다. 등록 전투와 공개 예제를 현재 제품의 Runtime 및 Content 진입점으로 실행했다. 공개 입력은 제품 경로를 부하시키기 위한 재현 사례다. 실제 사용자 지연의 재현은 [RUNTIME-COST](https://github.com/0xc0deab1e/BattleLab/issues/366)의 외부 착수 조건을 따른다.

A4·A4.1은 고정된 진단 요청과 역탐색·장비 예제, Relay와 독립 연산의 비용을 기록했다. R5에서는 실행 경로를 기록 전투, 반복 Seed, 정확 판정 수, 순서 타임라인, 실제 전투를 실행하는 정책 트리와 A6 파티까지 확장했다. HTTP 클라이언트 비교, 예산 중단 사례, 제품 호출 스택과 할당 tick을 추가했다. 이전 실행과의 시간 차이는 성능 회귀 판정에 사용하지 않는다. [A4·A4.1](BENCHMARKS.md#분석-실행-비용-a4)

- **기록 전투**에서 실행과 별도로 결과 투영이 컸다. 루나 7행동은 Native JSONL에서 실행 7.92 ms, 투영 17.02 ms였고 WASM에서는 각각 101.0 ms, 241.8 ms였다. 준비를 포함한 전투 코어의 호출 스택에서는 대상 선택과 상태 Trigger 수집·정의 비교가 두드러졌다.
- **정확 확률**에서는 선택 노드를 2개로 고정해도 50% 판정 1→6회에 실행 시도가 6→130회로 증가했다. 64리프를 보존할 때의 추가 할당은 약 20 KiB였다. 같은 행동 구간의 반복 실행을 줄일 후보부터 평가할 근거가 있다.
- **편성**에서는 합법 배정 2→12→56개에 후보당 조립·평가가 반복됐다. **행동 순서** 250회에서는 295 kB 응답과 WASM Interop 134.3 ms가 관측됐다. 작은 판정 응답과 긴 이력 응답에 서로 다른 비용이 나타났다.

## 입력과 실행 방법

| 유형 | 입력과 규모 | 정상 진입점과 규모 축 |
| --- | --- | --- |
| 전투 | [D16 아메·델타·루나](../content/packs/outerplane/scenarios/d16-ame-delta-polar-loop.battle) 7명, 기록 계획 1/3/7행동. [D16 노티아](../content/packs/outerplane/scenarios/d16-notia-mandala.battle)와 [아이슬라](../content/packs/outerplane/scenarios/aisla-granted-counter.battle) 반응 대조 | `batch`, 동일 등록 정의에서 턴 제한과 계획 접두부를 함께 절단. 별도 Native `Scenario.runDetailed` |
| 반복 Seed | [동전 예제](../examples/analysis/seed-coin.battle), Seed 0부터 1/8/32개, 그리고 32개 중 8개 실행 제한 | `inverse_search` Seed 모드에서 AP 후보 1개 고정 |
| Exact | 같은 행동에 독립 50% AP 판정 1/3/6개. 6개에서 8분할 제한. 공개 [리샤 발동 주기](../content/packs/outerplane/scenarios/lisha-attack-up-cycle.battle) 진단 대조 | `inverse_search` Exact 모드에서 AP 후보 1개 고정. 리샤는 `diagnose_analysis` |
| 행동 순서·스탯 역탐색 | 속도가 다른 8명, 4/40/250턴. 동전의 초기 AP 및 합성 파티의 선행 행동을 위한 속도, 각 그리드 2/8/32점 | `analyze_turn_order`의 계산과 전체 타임라인, `inverse_search`의 기준 충족 여부와 그리드 최소값 평가 |
| 장비 | [D24 예제](../examples/analysis/gear-request.json)의 공개 산타 루나·델타 정의와 합성 인벤토리, 가변 슬롯 2/4개 및 2후보 예산 | `optimize_gear`의 Import, 슬롯 배정, 스탯 조립, 첫 광역기와 AP 평가 |
| 파티 | [A6 예제](../examples/analysis/party-request.json) 4명, 가변 슬롯 2개에 각각 2/4/8선택, 8개 예산 대조 | `optimize_party`, 정의 중복을 제외하여 합법 배정 2/12/56개. 추가 선택은 합성 정의 |
| 행동 정책·게임 트리 | [R4 PvP 예제](../examples/analysis/expectiminimax-pvp.battle)의 턴 상한을 4로 확장, Max/Min 깊이 1/2/4. 깊이 4에서 4시도 제한 | Native `Expectiminimax.run`으로 선택·Chance·실제 전투를 매번 구성. Runtime 프로토콜에 이 정책 요청이 없어 해당 호출의 호스트 비교는 미측정 |

루나에서는 추가 턴, 광역 행동, 스택 및 AP·CP·게이지 변동을 실행했다. 7행동 응답에는 상태 적용 22개, 스택 변화 11개, CP 변화 1개, 피해 정산 18개가 있다. 장비 예제에는 다단 광역기와 스택 조건이 있고 파생 행동 대조에는 노티아의 협공, 아이슬라가 부여한 반격이 들어간다. CP 부하량, 반격 밀도, 상태 수는 독립 규모 축으로 조작하지 않았다. 등록 문서의 버전과 확정·미산정 규칙은 기준 SHA의 Manifest 및 정의를 사용한다. 실제 계정 파일과 추가 게임 관측은 사용하지 않았다. [Fixture 생성기](../web/scripts/profiling-fixtures.mjs)

```powershell
New-Item -ItemType Directory -Force .local
dotnet build src/BattleLab.Console -c Release
dotnet build src/BattleLab.Server -c Release
dotnet publish src/BattleLab.Wasm -c Release --artifacts-path .local/r5-wasm
npm.cmd --prefix web ci
node web/node_modules/playwright/cli.js install chromium
node web/scripts/stage.mjs .local/r5-wasm/publish/BattleLab.Wasm/release/wwwroot
node web/scripts/benchmark-analysis.mjs --profiling --export .local/r5-fixtures.json
node web/scripts/benchmark-analysis.mjs --profiling --http --samples 7 --warmup 2 > .local/r5-host.json
dotnet fsi --optimize+ benchmarks/runtime-profile.fsx .local/r5-fixtures.json > .local/r5-native.json
```

`--case ID`를 반복하면 일부 요청만 내보내거나 호스트에서 실행한다. 아래 수치의 첫 실행은 26개 요청을 사용했고 반격과 속도 그리드 3개는 같은 워밍업과 표본 수로 별도 실행했다. Windows에서 생성된 전체 요청 배열의 UTF-8 SHA-256은 `6bc6cf2d2dd9f360e7e27adea16431b5d7498a69f402ad29c3cbe25e29b2b6a8`이다. 체크아웃 줄바꿈 설정은 해시에 영향을 줄 수 있다.

Windows 10 22H2 19045 x64, Ryzen 3 3200G 4 논리 코어, .NET SDK 11.0.100 / Runtime 11.0.0, Node 24.12.0, Chromium 145.0.7632.6을 사용했다. Native Release, WASM Release Interpreter에서 요청마다 2회 워밍업 후 7개 표본의 중앙값과 표본 표준편차를 기록했다. 호스트 비교에서는 Native JSONL, Playwright의 실제 Worker, 같은 브라우저의 loopback HTTP 클라이언트 순서를 교대했다. 첫 표본은 앞선 요청의 JIT와 초기화 영향을 받을 수 있다. 초기 `ping`과 첫 전투 요청을 따로 기록했다.

FSI 표본 구간은 동기 호출 스레드의 할당을 재고 GC 0/1/2세대 횟수는 프로세스 전체에서 읽는다. FSI는 Server GC였으며, Native JSONL과 다른 프로세스·JIT·GC 환경이므로 각각의 표본을 비교에 사용했다. FSI의 최고 작업 집합은 워밍업 뒤 측정 구간 전후의 **프로세스 생애 최대치**다. 컴파일과 앞선 사례를 포함한다. `FIXTURES_JSON CASE`로 단독 실행할 수 있어도 FSI 자체 기준선은 남는다. 브라우저 .NET 힙 할당·GC와 프로세스별 동등한 최대 메모리는 미측정이다.

## 규모와 작업량

Native FSI `Runtime.Handle`은 요청 JSON 읽기부터 응답 JSON 작성까지다. 절대값은 호스트 표의 `runtimeMs`와 구간이 다르다. 할당은 호출당 MiB, GC는 측정 7회의 합계, 응답은 UTF-8 바이트다. 장비·파티 증거에는 별도 기준 배정 1회가 포함된다. `—`는 해당 지표가 없거나 Runtime이 노출하지 않는 경우다.

| 사례 | 작업량 | 중앙값 ± 표준편차 (ms) | 할당 MiB | GC 0/1/2 | 응답 B |
| --- | --- | ---: | ---: | ---: | ---: |
| 루나 1 | 57 사건 | 22.80 ± 10.18 | 5.15 | 2/1/1 | 28,640 |
| 루나 3 | 120 사건 | 45.87 ± 10.18 | 8.40 | 0/0/0 | 47,643 |
| 루나 7 | 288 사건 | 76.66 ± 7.01 | 16.03 | 1/0/0 | 105,419 |
| 노티아 | 118 사건 | 27.76 ± 12.35 | 6.09 | 1/0/0 | 41,392 |
| 아이슬라 반격 | 46 사건 | 13.29 ± 2.31 | 2.43 | 0/0/0 | 18,754 |
| Seed 1 | 1/1 실행 | 0.62 ± 0.11 | 0.16 | 0/0/0 | 1,557 |
| Seed 8 | 8/8 실행 | 2.13 ± 0.69 | 0.65 | 0/0/0 | 1,901 |
| Seed 32 | 32/32 실행 | 6.64 ± 0.89 | 2.34 | 1/0/0 | 3,119 |
| Seed 제한 | 8/32 실행 | 1.98 ± 0.56 | 0.66 | 0/0/0 | 2,153 |
| Exact 1 | 2노드, 6시도, 1분할 | 1.35 ± 0.94 | 0.22 | 0/0/0 | 2,049 |
| Exact 3 | 2노드, 18시도, 7분할 | 2.51 ± 2.38 | 0.67 | 0/0/0 | 2,124 |
| Exact 6 | 2노드, 130시도, 63분할 | 17.65 ± 3.28 | 6.85 | 1/0/0 | 2,252 |
| Exact 제한 | 2노드, 20시도, 8분할 | 2.92 ± 0.36 | 0.89 | 0/0/0 | 2,248 |
| 리샤 Exact | 완료, 반례 1개 | 15.58 ± 0.85 | 5.14 | 2/0/0 | 11,989 |
| 역탐색 2 | 2후보, 4노드, 12시도, 2분할 | 1.26 ± 0.08 | 0.36 | 0/0/0 | 2,799 |
| 역탐색 8 | 8후보, 16노드, 48시도, 8분할 | 3.45 ± 1.35 | 1.18 | 0/0/0 | 7,160 |
| 역탐색 32 | 32후보, 64노드, 192시도, 32분할 | 22.98 ± 10.50 | 4.48 | 3/0/0 | 24,678 |
| 속도 역탐색 2 | 2후보 × 1 Seed | 2.19 ± 0.75 | 0.31 | 0/0/0 | 1,896 |
| 속도 역탐색 8 | 8후보 × 1 Seed | 6.84 ± 3.15 | 0.91 | 0/0/0 | 3,551 |
| 속도 역탐색 32 | 32후보 × 1 Seed | 18.42 ± 5.17 | 3.33 | 0/0/0 | 10,189 |
| 순서 4 | 4턴 | 0.40 ± 0.16 | 0.16 | 0/0/0 | 5,949 |
| 순서 40 | 40턴 | 2.90 ± 0.83 | 1.18 | 1/0/0 | 48,282 |
| 순서 250 | 250턴 | 20.06 ± 2.24 | 7.12 | 1/0/0 | 295,150 |
| 장비 2슬롯 | 2후보, 5 배정 노드 | 15.29 ± 2.44 | 3.42 | 0/0/0 | 31,619 |
| 장비 4슬롯 | 6후보, 15 배정 노드 | 28.95 ± 4.66 | 5.51 | 1/0/0 | 37,584 |
| 장비 제한 | 2/6 평가 | 15.76 ± 5.38 | 3.61 | 0/0/0 | 32,869 |
| 파티 2 | 2/2 평가 | 2.68 ± 1.22 | 0.57 | 0/0/0 | 4,756 |
| 파티 4 | 12/12 평가 | 10.81 ± 1.70 | 2.27 | 0/0/0 | 16,091 |
| 파티 8 | 56/56 평가 | 60.55 ± 7.45 | 9.71 | 1/0/0 | 64,834 |
| 파티 제한 | 8/56 평가 | 8.62 ± 1.28 | 1.97 | 1/0/0 | 31,805 |

큰 사례의 FSI 중앙값 기준으로 루나 7행동 전투 약 13건/초, Seed 32 약 4,822 Seed/초, 역탐색 32 약 1,393후보/초, 장비 4슬롯 약 207후보/초, 파티 8 약 925후보/초였다. 기준 배정 비용은 분모에 포함된다. Exact 6의 약 7,367시도/초는 2개의 선택 노드와 구분해서 읽어야 한다. 파티 평가당 약 170 KiB는 12·56후보에서 유사했으며 호출당 비용은 후보 수에 따라 증가했다. 순서 40→250턴에서 할당은 약 6.0배, 응답은 약 6.1배였다. 루나 접두부는 각 행동의 사건·대상 수가 달라 턴당 비용으로 일반화하기 어렵다. DSL 로딩 이후의 전투·준비 비용은 3.48/11.56/24.60 ms와 1.08/2.95/7.13 MiB, 난수 소비는 0/3/6워드였다. FSI 프로세스 최대 작업 집합은 Runtime 구간 끝 345.5 MiB, 정책 및 Exact 코어 포함 약 349 MiB였다.

속도 역탐색은 두 유닛의 초기 게이지를 0으로 맞춰 속도 ≤99와 ≥100을 구분했다. 세 그리드에서 속도 100이 첫 행동을 만족하는 최솟값으로 모두 증명됐다. 큰 그리드는 약 1,737후보/초였다. 첫 Native 측정과 호스트 실행의 종료 구간이 겹쳤다. 호스트 종료 후 독립 반복에서 큰 루나, Exact 6, 파티 8의 Runtime 중앙값은 각각 72.40, 17.25, 60.30 ms였고 호출당 할당은 일치했다. 장비 제한 등 일부 입력의 시간 편차가 컸으므로 작은 차이는 최적화 근거로 사용하지 않았다.

### 절단과 보존

Exact를 직접 실행한 별도 실험에서는 2/8/64리프에 체크포인트 사건 23/116/1,216개가 보존됐다. 공유 접두부는 리프마다 세므로 고유 할당된 사건 수와 차이가 있다. 리프 미보존 구간에서도 조건 평가를 위한 이력이 만들어진다. 6판정에서 리프 보존/집계 전용 할당은 7,056,296/7,035,688 B, 중앙값은 27.98/20.50 ms였다. 3판정에서는 집계 쪽 중앙값이 더 높았다. 시간 차에는 편차·JIT·측정 순서가 섞여 있으므로 할당 차이로 직접 해석하지 않는다. 재시도에서 생성 후 폐기한 사건 수와 후보 내부 Seed 선택 노드 수는 현재 응답 및 이 계측으로 집계할 수 없다.

- Exact 제한은 리프 9개에 사건 84개, 전체 질량 1, 미탐색 질량 15/16, 성공 범위 1/16–1이다. Seed 제한에는 미실행 Seed 24개와 성공 범위 1/8–7/8이 남았다.
- 장비·파티 제한은 각각 미평가 4/48개를 보존하며 최적성 증명은 미완료다. 미산정 피해와 미탐색은 그대로 제품 결과에 보존된다. 리샤와 전투 케이스의 피해 커버리지 및 진단을 전체 응답 동치 검사에 포함했다.
- 정책 트리는 깊이 1/2/4에서 선택 노드 3/6/30, 실행 시도 6/16/76, 분할 0/1/1, 선택 정책의 사건 12/19/39개였다. 중앙값 0.32/1.04/4.07 ms(표준편차 0.08/2.81/2.25 ms), 할당 124,080/335,288/1,557,376 B였다. 깊이 4의 약 7,376선택 노드/초는 이 합성 트리 기준이다. 4시도 제한에서는 2노드, 미탐색 질량 1, 완료·최적성 모두 미확정이었다. 깊이 2의 확정 AP 60은 R4의 동일 지평선에 해당한다.

## Native·WASM·HTTP

30개 요청의 워밍업/측정 응답을 매번 비교했다. 호스트별 엔진 식별자를 제외한 전체 데이터가 Native JSONL, WASM Worker, Native HTTP에서 같았다. 사건 배열 순서, 공개 상태, 확률 질량과 범위, 미실행 목록 및 완료 플래그가 비교에 포함된다. Native 단독 실행에서는 `Scenario.runDetailed`의 전체 상태, 난수, 사건 순서를 반복 대조하고 Exact의 내부 리프와 정책 트리를 비교했다. [전체 호스트 계측 요약 CSV](../benchmarks/results/r5-host.csv)

첫 Native JSONL `ping` 왕복 288.5 ms, 첫 Worker `ping` 왕복 1,011.1 ms 중 Worker 초기화 877.9 ms, 기동 이후 HTTP 첫 `ping` 왕복 286.8 ms였다. HTTP 서버 프로세스 기동 자체는 계측 밖이다. 첫 루나 1행동의 Runtime은 JSONL/WASM/HTTP에서 474.5/717.2/520.5 ms였다. 초기화와 최초 실행 수치는 각각 한 번의 로컬 관측이다.

| 사례 | Runtime JSONL / WASM / HTTP (ms) | 왕복 JSONL / WASM / HTTP (ms) | WASM Interop / 디코드 (ms) |
| --- | ---: | ---: | ---: |
| 루나 1 | 16.61 / 201.4 / 18.73 | 17.96 / 210.1 / 27.3 | 208.8 / 0.2 |
| 루나 7 | 31.76 / 401.9 / 28.30 | 34.04 / 423.0 / 38.9 | 420.1 / 0.5 |
| 리샤 Exact | 7.30 / 81.2 / 6.39 | 7.86 / 83.5 / 11.6 | 83.0 / 0.1 |
| Exact 6 | 7.05 / 96.0 / 8.03 | 7.39 / 97.1 / 13.2 | 96.6 / 0.1 |
| Seed 32 | 3.34 / 67.7 / 3.42 | 3.88 / 69.3 / 12.8 | 68.8 / 0.1 |
| 순서 250 | 7.95 / 84.2 / 5.48 | 15.64 / 149.9 / 22.5 | 134.3 / 1.9 |
| 역탐색 32 | 5.44 / 70.1 / 5.06 | 6.06 / 75.3 / 10.6 | 74.2 / 0.2 |
| 속도 역탐색 32 | 6.30 / 107.3 / 8.38 | 6.82 / 114.0 / 20.6 | 113.0 / 0.1 |
| 장비 4슬롯 | 10.14 / 150.2 / 9.12 | 11.45 / 156.1 / 18.6 | 153.8 / 0.2 |
| 파티 8 | 18.36 / 230.4 / 15.54 | 19.58 / 247.0 / 21.6 | 245.0 / 0.3 |

Runtime은 응답 JSON 작성 전까지, WASM Interop은 그 작성과 경계를 포함한 중첩 구간이다. 왕복은 Worker 메시지/복제 또는 HTTP 인코딩·대기·본문·디코드를 포함한다. 서로 다른 구간의 독립 중앙값을 합산하거나 차감해 단일 단계의 시간으로 사용하지 않았다. 루나 7행동은 `parseMs/executeMs/projectionMs`가 JSONL 5.50/7.92/17.02, WASM 57.4/101.0/241.8 ms였다. Exact 6의 `analysisMs`는 6.70/93.6 ms, 파티 8은 18.10/227.4 ms로, 각각 평가·집계 및 DTO 작성이 섞인 시간이다. 장비 4슬롯의 파싱은 2.45/42.4 ms, 분석은 6.29/101.5 ms였다. Native HTTP의 순서 250회는 헤더 대기/본문/디코드 중앙값 12.8/4.7/3.6 ms였다. 루나 7행동, 순서 250회의 독립 FSI JSON 직렬화 중앙값은 각각 1.86, 6.78 ms였다. 공용 인터넷 지연, 기기 편차, AOT, WASM 할당과 호출 스택은 미측정이다.

## 프로파일 재현

[EventPipe](https://learn.microsoft.com/en-us/dotnet/core/diagnostics/eventpipe)의 기본 1 ms 관리 스택 샘플과 CLR `GCAllocationTick`을 [TraceEvent 3.1.21](https://www.nuget.org/packages/Microsoft.Diagnostics.Tracing.TraceEvent/3.1.21)로 요약했다. 샘플과 할당 tick은 프로파일 루프 프레임을 포함한 스택만 집계했다. tick의 바이트 가중치는 GC가 보고한 샘플링 값이며, 실제 할당량과 객체 개수는 계측 방식이 다르다. 최내곽 BattleLab 프레임에는 해당 메서드에서 호출한 외부 라이브러리 비용이 포함된다. Inclusive 프레임은 서로 겹친다. 네이티브 코드의 leaf, GC 스레드의 작업, 관리 인라이닝으로 가려진 함수와 스택을 잃은 이벤트는 개별 함수 귀속에서 제외된다. 원본 trace와 변환 파일은 `.local/`에 둔다.

```powershell
$fsi = Join-Path (Split-Path (Get-Command dotnet).Source) "sdk/$(dotnet --version)/FSharp/fsi.dll"
$case = 'engine' # battle-7, exact-6, gear-4-slots, party-8, policy, order-250도 가능
$iterations = 240
dotnet exec $fsi --optimize+ benchmarks/runtime-profile.fsx .local/r5-fixtures.json $case $iterations
$env:DOTNET_EnableEventPipe = '1'
$env:DOTNET_EventPipeOutputPath = (Join-Path (Get-Location) ".local/r5-$case.nettrace")
try {
    dotnet exec $fsi --optimize+ benchmarks/runtime-profile.fsx .local/r5-fixtures.json $case $iterations
} finally {
    Remove-Item Env:DOTNET_EnableEventPipe,Env:DOTNET_EventPipeOutputPath
}
dotnet fsi benchmarks/runtime-profile-trace.fsx ".local/r5-$case.nettrace"
```

10회 워밍업 후 같은 입력을 고정 횟수만큼 실행해 스택을 수집했다. `engine`은 루나 7행동의 `Scenario.runDetailed`이고 `policy`는 깊이 4의 정책 풀이, 나머지는 Runtime 요청 전체다. 첫 `engine` 대조의 240회 총계는 비계측 3.09초, 계측 3.90초였다. 샘플링과 이벤트 기록, 개별 프로세스의 JIT 및 실행 편차가 함께 반영되어 총계의 차이를 고정 보정치로 사용하지 않는다.

| 프로파일 | 반복 | 비계측 / 계측 총계 (초) | 루프 스택 / 할당 tick | 비용이 나타난 프레임 |
| --- | ---: | ---: | ---: | --- |
| 루나 코어 | 240 | 3.09 / 3.90 | 1,790 / 16,365 | 최내곽 제품 프레임에서 효과 대상 선택 334, 상태 Trigger 수집 317, `StatusPolicy.Equals` 274. 후자의 두 프레임은 tick 가중치의 약 55% |
| 루나 Runtime | 100 | 7.99 / 6.26 | 3,075 / 15,580 | `Projection.event` inclusive 1,363, 최내곽 `Projection.label` 1,025, `Syntax.parse` 267. 라벨의 tick 가중치는 약 357 MB |
| Exact 6 | 140 | 2.37 / 5.10 | 1,816 / 9,441 | `Scenario.submitReplay` inclusive 1,554, 최내곽 `ReplayCursor.Take` 600, `ProbabilitySite.Equals` 51. 할당 표본에는 효과 Context, TurnExecution, BattleState, 확률 결정·사건 처리 포함 |
| 장비 4슬롯 | 90 | 2.08 / 2.64 | 1,285 / 4,855 | `RuntimeSession.load` inclusive 383, `GearProtocol.evaluate` 756, 그 안의 `AnalysisProtocol.evaluate` 614. 파싱의 최내곽 tick 가중치는 약 105 MB |
| 파티 8 | 55 | 2.16 / 2.79 | 1,360 / 5,246 | 후보 루프 inclusive 1,280, `AnalysisProtocol.evaluate` 995, 최내곽 `Projection.label` 242, `Search.observeUntil` 185. 조립 쪽 `Dsl.byName`의 tick 가중치는 약 64 MB |
| 정책 깊이 4 | 130 | 0.57 / 0.86 | 403 / 1,903 | `ExactAnalysis.traverse` inclusive 381, `submitReplay` 162, `advanceReplay` 84. 가장 높은 최내곽 제품 프레임은 상태 Trigger 수집 38 |
| 순서 250 | 130 | 2.55 / 3.01 | 1,410 / 8,528 | `TurnSimulator.simulate` inclusive 368, `Projection.array` 607. 최내곽 Rational 생성 181, 비교 59. 투영 객체·분수·배열의 tick 가중치 합계 약 648 MB |

TraceEvent가 보고한 손실 이벤트는 모두 0이었다. Exact의 계측 총계는 비계측의 약 2.2배였고 루나 Runtime에서는 비계측 표본이 더 느렸다. 스택 비중은 병목의 위치를 찾는 데 쓰고 절대 성능 판단은 계측을 끈 표본과 호스트 단계 계측을 사용한다.

전투에서 상태마다 Trigger를 수집할 때 정책 전체를 구조 비교한다. 이 비교와 상태 열거는 상태·발동 처리의 국소 후보이며 [R2](RESEARCH_STATE_REPRESENTATION.md)의 배열·Struct 전환 비용과 별도로 확인할 수 있다. 대상 선택 비용도 관측됐으나 효과 AST의 분기 디스패치만을 분리할 표본은 없다. 피해·자원 정산, 동적 스탯 계산, List·Map 쓰기, 큐 예약·소진, RNG와 사건 기록 코드는 이 스택에 포함된다. 각각을 전용 계측으로 분리한 비율은 없으며, 프로파일 프레임의 상하 관계 때문에 이를 합계로 볼 수 없다. [Battle 상태 Trigger 수집](../src/BattleLab.Engine/Battle.fs)

Exact의 각 분할에서 현재 행동 구간을 기록된 답 목록으로 다시 실행한다. 6판정에서 `ReplayCursor.Take`는 소비 위치와 요청의 동일성을 확인하고 필요한 다음 확률 요청을 발생시키는 경계다. 이 프레임의 샘플은 예외 전파를 포함할 수 있다. 정확 질량 집계와 조건·목적함수 평가만의 독립 비용은 분리하지 않았다. R4의 저장된 트리 풀이에 비해 여기서는 제품의 트리 생성과 실제 전투 방문이 함께 측정된다. [ExactAnalysis](../src/BattleLab.Content/ExactAnalysis.fs) · [ReplayCursor](../src/BattleLab.Engine/BattleRandom.fs)

## 후속 작업과 채택 조건

| 우선순위 | 후보와 근거 | 적용 경계, 검증과 보류 조건 |
| --- | --- | --- |
| 1 | **전투 DTO의 반복 포맷**. 루나 투영 단계와 `Projection.label` 스택, 순서 250회 응답으로 확인 | `Projection`의 닫힌 라벨 집합부터 기존 문자열과 일치하는 값 재사용 또는 직접 매핑을 시험한다. 응답 전체, 사건 순서, 미산정 표시와 오류를 세 호스트에서 비교한다. 절감이 편차 이내이거나 다른 요청에서 비용이 증가하면 보류한다. [T-PERF #402](https://github.com/0xc0deab1e/BattleLab/issues/402) · [후속 연구 #407](https://github.com/0xc0deab1e/BattleLab/issues/407) |
| 1 | **상태 Trigger 수집과 정책 구조 비교**. 루나 코어의 구조 비교·열거 및 다른 실행에서의 같은 호출 재등장 | 동일 참조 단축, Trigger 없는 항목의 빠른 경로를 각각 시험한다. 별개로 만들어진 동등 정책과 같은 ID의 다른 정책을 포함해 기존 동등성 검사를 보존한다. 이후에만 선택적으로 후보 인덱스를 비교한다. 상태·발동·출처·스택·만료·예약과 사건·RNG·Exact 동치 또는 재측정 이득이 재현되지 않으면 보류한다. [T-STATE #401](https://github.com/0xc0deab1e/BattleLab/issues/401) · [후속 연구 #406](https://github.com/0xc0deab1e/BattleLab/issues/406) |
| 2 | **Exact 접두부 비용**. 선택 노드 2개에서 130시도, `Take` 및 `submitReplay` 표본 | 분할 요청 생성·재검증·예외·앞선 효과 재실행을 추가 분리하고, 확률 부하가 큰 공개 전투를 한 건 더 확보한다. 추후 재개 방식은 전체 상태, 사건·절삭, 반응 큐, 확률 커서, 미탐색 질량, 예산을 그대로 검증한다. 비율이 작은 실제 요청이나 저장 상태의 비용이 절감량을 상쇄하는 경우는 보류한다. [T-SEARCH #404](https://github.com/0xc0deab1e/BattleLab/issues/404) |
| 2 | **반복 파싱·스탯 조립**. 장비는 전체 DSL 로딩이 드러났고 파티의 준비 파싱은 작지만 후보 내부 조립 비용이 보인다 | 동일 콘텐츠·문서의 재요청에서 DSL 준비의 재사용, 동일 스탯 조립 입력의 재사용을 따로 계측한다. 준비 상태·버전·조립의 동등한 키와 캐시 수명, 후보 신규 입력의 오류·순서·예산을 확인한다. 히트율과 메모리 측정에 앞서 구현을 확정하지 않는다. [T-PERF #402](https://github.com/0xc0deab1e/BattleLab/issues/402) |
| 3 | **결과 이력과 정밀 수치**. Exact 리프 미보존의 할당 차이는 작다. 순서 계산에서는 Rational 생성·비교와 이력 DTO가 확인됐다 | 요약만 요청한 경우에 한해 이력 생략을 검토한다. 반례·사건 순서·최초 조건·상태 관찰이 필요한 경로에는 기존 이력이 필요하다. 정밀 수치 실험은 스케줄러의 동일 유리수·비교·절삭을 기준으로 측정한다. 전체 엔진 수치 표현 교체나 바이너리 통신은 독립 근거를 확보한 뒤에 검토한다. |

- **R1 / T-IR**. 효과의 대상 선택 비용을 봤지만 AST→IR 변환·상수 접기나 명령 결합이 해당 작업을 줄인다는 근거는 없다. 상수만 접는 동치 조건을 유지한다. 상태·절삭·접촉·RNG 순서가 달라지는 AP/피해 명령 결합은 R1 반례가 그대로 적용된다. 제품 사례에서 번역을 포함한 이득이 있어야 재검토한다. [R1](RESEARCH_EFFECT_IR.md) · [T-IR #400](https://github.com/0xc0deab1e/BattleLab/issues/400)
- **R2 / T-STATE**. Array·Struct·Bitmask와 Record/Map 복제·구조 공유 개선은 실제 상태 갱신만 분리해 재측정해야 한다. List→Deque/Ring Buffer는 이번 스택에서 큐 구현 자체의 독립 병목이 확인되지 않았다. 후보 병렬화는 파티·장비에서 한 후보가 독립인 경우 검토할 수 있다. 동일 후보별 결과와 결정적인 집계·동률 순서, 전 스레드 할당·GC와 Peak를 비교하고, 작은 입력의 스케줄링 비용이나 WASM 실행 제약에서 이득이 사라지면 보류한다. [R2](RESEARCH_STATE_REPRESENTATION.md)
- **R3 / T-REPEAT**. Exact의 반복 실행은 확률 접두부 재생에서 보였다. 일반 전투 상태의 중복률, 해시 키 구성 비용 및 반복 주기는 측정하지 않았다. State Hashing·Memoization·Transposition Table은 구조 동등성을 별도로 검증하고 목표·정책·남은 예산·확률 커서·관측 가능한 이력을 키에 반영해야 한다. 같은 최종 상태만으로 경로를 병합할 수 없다. Fast-forward는 고정 스케줄러에서 주기가 입증되고 관측 요약이 허용될 때만 비교한다. [R3](RESEARCH_REPEAT_STATE.md) · [T-REPEAT #405](https://github.com/0xc0deab1e/BattleLab/issues/405)
- **R4 / T-SEARCH**. 실제 정책 실행에서 깊이 증가에 따라 주로 선택 노드·실행 시도가 늘었다. Branch and Bound는 동일 후보 집합에서 정적 목적 점수 상한이 증명되는 경우와 동률을 보존하는 순서를 먼저 검증한다. 전체 후보를 반환해야 하는 기존 API에서는 조기 종료를 증명 답변의 별도 요구와 함께 검토해야 한다. Beam·MCTS는 명시적인 근사 요청에서만 Exact 기준 오차·완료 표기·예산을 비교하고 풀이를 바꿔도 지연 절감과 품질이 함께 확인될 때 검토한다. [R4](RESEARCH_SEARCH_COMPARISON.md)

두 Issue는 공개 기준 사례에서 확인한 국소 연구다. 실제로 문제가 발생한 사용자 입력과 허용 검증 범위가 정해지면 같은 계측을 적용할 수 있다. 이 외부 조건은 [RUNTIME-COST #366](https://github.com/0xc0deab1e/BattleLab/issues/366)에 남겨 둔다.
