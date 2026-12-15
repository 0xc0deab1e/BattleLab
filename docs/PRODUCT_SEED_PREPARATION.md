# 다중 Seed 평가의 공통 준비 상태

기준 소스는 `21466ffc1e1ea9bc8b136155568edb31cb8e25d1`이다. [#435 재사용 연구](RESEARCH_EVALUATION_REUSE.md)의 공유 범위를 Seed 배치의 공통 준비 구간에 적용했다.

기존에는 같은 후보의 Seed마다 `Scenario.prepare`가 유닛·규칙·트리거·입력 계약을 다시 구성하고 입장 효과를 실행했다. 다중 Seed 배치는 후보별로 불변 상태를 조립하고, 입장 중에 난수 상태가 바뀌지 않은 경우 정산된 입장 상태와 사건을 공유한다. 각 Seed에서 입장 전 상태와 정산 상태에 자기 난수 스트림을 넣어 재개한다. 첫 입장이 난수를 소비하거나 오류를 냈으면 나머지 Seed는 각각 입장을 실행한다. 단일 Seed는 기존 준비 경로를 사용한다.

같은 탐색 중 스킬·대상 분기는 기존에도 `SimulationDecision`을 공유해 동일 선택 경계에서 재개한다. Exact는 `enterReplay`, `advanceReplay`, `submitReplay`를 이용해 완료 체크포인트 뒤 한 구간만 확률 답과 함께 재시도한다. 이번 변경의 공유 범위는 한 후보의 Seed 배치다. 독립 정책의 행동 접두부 검색과 Exact의 행동 내부 확률 재개는 후속 과제다. 스탯·장비·편성이 바뀌면 후보별 새 준비 범위를 사용한다. 구조 키나 접미부를 저장하는 캐시는 도입하지 않았다. [정책 탐색](../src/BattleLab.Content/Search.fs) · [Exact 재개 경계](RESEARCH_EXACT_RESUME.md)

동일 입력의 Seed별 평가를 개별 Seed 실행과 대조했다. 결정적·확률적 입장 효과, 입장 사건을 읽는 정책, 다른 초기 Seed를 포함한 테스트에서 보고된 경로, 최종 상태, RNG와 사건 이력이 일치했다. 성능 재현은 105개 Seed 경로의 상태 관련 관측과 평가 결과를 비교했다. Runtime 속도 역탐색과 장비 배정의 결과 데이터 해시는 빌드별 엔진 식별자를 제외하고 일치했다. 저적중 대조인 확률 입장에서는 입장 공유가 발생하지 않았고, 초기 상태 조립만 공유했다.

## 측정

Windows x64, .NET 11 Release, FSI에서 준비 4회 뒤 7개 표본의 중앙값을 기록했다. 시간은 각 배치 전체, 할당은 호출 스레드 기준이다. 기준과 변경의 프로세스 최대 작업 집합은 약 312 → 293 MiB였다. 준비와 입장 공유는 전투 선택의 수나 RNG 순서를 바꾸지 않는다. R5 Fixture와 D16의 실제 기록 행동을 사용했다. [기준 원시 수치](../benchmarks/results/product-seed-prefix-baseline.json) · [변경 원시 수치](../benchmarks/results/product-seed-prefix-product.json)

| 입력 | 실행 작업 | 전체 ms | 할당 B |
| --- | --- | ---: | ---: |
| 동전 단일 Seed | 1선택 | 0.202 → 0.200 | 64,040 → 63,992 |
| 동전 32 Seed | 32선택 | 6.90 → 5.69 | 2,047,936 → 1,597,640 |
| 확률 입장 32 Seed | 32입장 및 32선택 | 10.53 → 8.55 | 2,815,008 → 2,452,256 |
| D16 개시 8 Seed | 8선택 | 18.11 → 9.53 | 5,734,656 → 2,671,024 |
| D16 7턴 32 Seed | 224선택 | 115.75 → 105.20 | 126,909,800 → 114,737,848 |
| Runtime 속도 역탐색 | 8후보 × 16 Seed | 12.39 → 7.40 | 9,527,792 → 6,626,000 |
| Runtime 장비 배정 | 6합법 배정, 8 Seed | 28.56 → 23.02 | 17,806,520 → 11,403,416 |

D16의 짧은 지평은 후보당 준비의 비중이 커 시간과 할당이 함께 줄었다. 깊이 7에서는 효과 실행이 총비용의 대부분을 차지해 감소율이 작았다. 단일 Seed 대조에서 시간 차이는 작았다. 캐시 크기는 평가 중 한 후보의 조립 결과와 첫 입장 결과를 보존하는 범위이며, 응답 기보와 선택 경로의 보존 범위는 기존과 같다.

## 재현

```sh
dotnet build src/BattleLab.Console -c Release
npm --prefix web ci
mkdir -p .local
node web/scripts/benchmark-analysis.mjs --profiling --export .local/fixtures.json
dotnet fsi --optimize+ --lib:src/BattleLab.Console/bin/Release/net11.0 benchmarks/product-seed-prefix.fsx .local/fixtures.json
```

기준 빌드와 같은 조건으로 비교하려면 동일 스크립트의 `--lib`를 기준 체크아웃의 Console Release 디렉터리로 바꾼다. [재현 코드](../benchmarks/product-seed-prefix.fsx)
