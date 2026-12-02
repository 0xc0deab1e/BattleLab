# 엔진 벤치마크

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
