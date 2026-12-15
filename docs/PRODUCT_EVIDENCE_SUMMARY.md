# 후보 평가의 Seed 증거 요약

기준 소스는 `21466ffc1e1ea9bc8b136155568edb31cb8e25d1`다. [R7 결과 투영](RESEARCH_PROJECTION_COST.md)과 [목적함수 중심 평가](RESEARCH_EVALUATION_OBJECTIVES.md)의 관찰을 현재 역탐색·장비·편성 Runtime에 적용한다.

## 제품 경로

`evidenceDetail: "summary"`를 지정하면 각 후보의 Seed 증거를 판정별 집계와 대표 Seed로 투영한다. 전체 상세 결과의 JSON을 만든 뒤 버리는 경로를 거치지 않는다. 케이스마다 최대 64개의 표본 행 대신 최대 6개의 판정 그룹을 작성한다. 응답은 실행·미실행 표본 수와 최초 미실행 Seed를 보존한다. 후보별 점수, 목표 관측, 장비 스탯·편성·배정, 미평가 범위, 성공 확률의 상·하한과 최적성 증명은 같은 분석 결과에서 투영한다. 상세 모드에서 오류 메시지와 모든 Seed 행을 조회할 수 있다. Exact는 기존 결과가 이미 확률 질량과 탐색 통계를 보존하므로 같은 증거를 반환한다. [옵션 계약](INVERSE_RUNTIME.md#seed-증거-요약)

기존 후보 평가는 전투 상태와 사건으로 조건·지표를 판정하고 Seed별 분류를 만든다. 엔진의 반응·효과용 사건, 기보 재실행, 조기 종료 경계는 그대로 사용한다. 절감 범위는 후보별 Seed DTO와 그 JSON이다. 제품 백엔드의 기존 Seed 샘플 평가와 Exact 집계는 공통 경로에 남아 있다.

## 검산과 비용

기존 R5 입력 생성기로 같은 요청을 만들고 상세 결과의 각 후보와 기준 배정에서 Seed 표본을 독립적으로 집계해 요약 응답 전체와 대조했다. 예산으로 자른 입력, Exact 제어, 잘못된 옵션도 확인했다. 응답 크기는 Native JSONL 수신 객체를 다시 직렬화한 바이트의 중앙값이다. 별도 FSI 구간에서 동일한 Runtime을 호출해 스레드 할당량을 측정했다. 아래는 Windows x64, .NET 11 Release와 Node 24.12.0에서 두 경로 각 7개 표본이다. [Native JSONL 결과](../benchmarks/results/product-summary-node.json) · [할당·직렬화 결과](../benchmarks/results/product-summary-native.json)

| 입력 | 후보 × 요청 Seed | 상세 → 요약 응답 B | 상세 → 요약 할당 MiB |
| --- | ---: | ---: | ---: |
| 작은 대조군 | 1 × 1 | 1,556 → 1,642 | 0.153 → 0.155 |
| 속도 역탐색 | 32 × 32 | 55,647 → 12,283 | 73.66 → 70.63 |
| 장비 배정 | 6 × 32 | 47,203 → 37,738 | 64.39 → 64.23 |
| 편성 탐색 | 56 × 32 | 145,693 → 68,429 | 128.87 → 127.69 |
| 예산 제한 | 5 × 4 실행 | 4,639 → 3,621 | 1.58 → 1.57 |
| Exact 6회 확률 판정 | 후보 1 | 2,250 → 2,277 | 6.06 → 6.06 |

활성 후보가 많은 편성은 전체 응답이 약 53% 작아졌다. FSI의 기존 응답 재직렬화 중앙값은 1.19 → 0.21 ms, 응답 읽기는 0.75 → 0.30 ms였다. 재직렬화는 이미 만들어진 JSON 객체를 사용하므로 Runtime DTO 생성 시간과 별도의 측정이다. `analysisMs`에는 목적함수·전투·DTO가 함께 포함되고, 전체 할당 차이는 DTO와 응답 작성의 순효과다. 편성 Native JSONL 전체 중앙값은 175 → 176 ms로 코어 실행의 비중이 높았다. 1-Seed 대조에서는 그룹 표기가 기존 단일 행보다 커졌으므로 옵션의 기본값은 상세 응답이다. FSI 프로세스의 최고 작업 집합은 약 334 MiB였다. [측정 코드와 전체 표본](../benchmarks/product-summary.mjs)

## 재현

```sh
dotnet build src/BattleLab.Console -c Release
npm --prefix web ci
mkdir -p .local
node web/scripts/benchmark-analysis.mjs --profiling --export .local/fixtures.json
node benchmarks/product-summary.mjs .local/fixtures.json .local/summary-requests.json
dotnet fsi --optimize+ benchmarks/runtime-profile.fsx .local/summary-requests.json
```
