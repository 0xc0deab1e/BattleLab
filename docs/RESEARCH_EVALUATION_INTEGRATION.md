# #441~#443 통합 제품 계측

세 PR이 모두 포함된 `ef6538c0efaab8cf97fb83c7f5feb3aee1ecbc96`의 Runtime을 기준으로 했다. 같은 리비전에서 `SeedAnalysis.fs`의 다중 Seed 준비 공유 호출만 되돌린 대조 빌드를 만들었다. 양쪽 빌드에 같은 공개·합성 입력을 보내고, 각 빌드의 상세·요약 옵션으로 Seed 준비 공유와 DTO 요약을 교차 비교했다. Exact 목표 전용 판정은 같은 제품 바이너리의 상세 응답과 비교했다. [#441](https://github.com/0xc0deab1e/BattleLab/pull/441) · [#442](https://github.com/0xc0deab1e/BattleLab/pull/442) · [#443](https://github.com/0xc0deab1e/BattleLab/pull/443)

역탐색 8/32 스탯점, 장비 2/6 합법 배정, 편성 2/56 합법 조합에서 Seed 수를 8에서 최대 32까지 늘렸다. 장비의 요청에는 기준 배정도 포함되며, 동일한 후보 행에는 기준 평가를 재사용한다. 편성은 기준까지 별도로 평가한다. 목표 전용 Exact는 D16에서 같은 기록 정책을 평가한다. R4의 `analyze_prefix`는 기존 탐색 경로 수와 방문 수가 같은 대조군이다. [입력 생성기](../web/scripts/profiling-fixtures.mjs) · [실험 드라이버](../benchmarks/evaluation-matrix.mjs)

Native JSONL과 Chromium의 .NET WASM에서 각 모드를 2회 준비하고 3회 표본으로 비교했다. WASM은 Worker가 호출하는 동일 `Exports.Handle`을 격리된 브라우저 페이지에서 호출한다. 표의 Runtime 시간은 전송·Worker 메시지 처리를 제외하며 원시 결과에는 별도의 호출 경계 시간과 정확한 JSON 바이트가 있다. WASM 메모리는 런타임의 선형 힙 용량이다. 순차 실행 중 확장된 힙을 포함하며 개별 요청의 라이브 객체 크기는 여기서 식별하지 않는다. Native의 할당 및 최대 작업 집합은 별도 FSI 프로세스에서 7개 표본으로 측정했다.

기준과 각 옵션의 후보, 분류, 목표·제약 결과, 확률 범위, 미탐색 및 최적성 필드를 Native와 WASM에서 비교했다. Seed 상세 표본에서 만든 판정별 독립 집계가 요약 증거와 일치했다. Exact 목표 전용 모드는 목표 질량을 비교하고 상세 반례는 기존 응답의 범위로 보존한다. 추가 행렬에서는 #446까지 포함된 최신 main으로 같은 공개 후보의 단독 전투와 정책 배치의 결과를 대조했다.

## Seed 준비 공유와 요약 응답

시간은 중앙값 ms다. 첫 표는 준비 공유 없음, 요약만, 준비 공유만, 준비 공유와 요약의 순서다.

| 입력 | 실제 Seed 실행 | Native ms | WASM ms | 응답 B, 상세 → 복합 |
| --- | ---: | ---: | ---: | ---: |
| 역탐색 8점 × 8 | 64 | 11.99 / 13.11 / 8.84 / 10.36 | 123.10 / 110.70 / 82.60 / 77.60 | 6,092 → 4,070 |
| 역탐색 32점 × 32 | 1,024 | 150.77 / 115.93 / 144.54 / 107.57 | 966.50 / 949.40 / 637.70 / 617.70 | 55,648 → 12,281 |
| 장비 2배정 × 8 | 16 | 24.41 / 20.06 / 11.84 / 11.68 | 235.70 / 240.20 / 198.40 / 127.50 | 32,586 → 31,843 |
| 장비 6배정 × 16 | 96 | 74.15 / 64.91 / 38.67 / 34.69 | 542.80 / 537.50 / 351.00 / 338.40 | 42,409 → 38,095 |
| 편성 2후보 × 8 | 24 | 4.55 / 3.22 / 1.96 / 1.94 | 30.40 / 30.60 / 21.30 / 21.50 | 5,725 → 4,983 |
| 편성 56후보 × 16 | 912 | 108.60 / 96.38 / 64.93 / 57.17 | 1,026.40 / 930.30 / 627.90 / 724.90 | 103,662 → 68,347 |

큰 편성의 WASM에서는 요약을 추가한 표본이 준비 공유만 사용한 경우보다 느렸다. 작은 역탐색의 Native 대조에서도 유사한 변동이 있었다. 요약은 평가 건수에 영향을 주지 않고 투영·직렬화 크기를 줄인다. 준비 공유는 초기 조립을 줄이며, 큰 편성에서 남은 작업은 912회의 Seed별 전투 평가다. 장비 응답에서 문서와 조립 스탯이 차지하는 비중이 커서 큰 스탯 Sweep에 비해 응답 절감률이 낮았다.

Native 역탐색 큰 입력의 할당은 공유 없음 77,234,568 B, 요약만 76,585,456 B, 준비 공유만 52,373,384 B, 복합 51,721,920 B였다. 큰 편성은 69,646,240 → 48,673,512 B였다. FSI 프로세스 최대 작업 집합은 대조 301 MiB, 요약 단독 334 MiB, 제품 314 MiB였다. 각 WASM 프로세스는 계측 중 약 99.4 MiB까지 선형 힙 용량을 확보했다.

## D16 Exact 개시 판정

같은 바이너리의 D16 기록 정책에서 Native는 상세 12.13 ms에서 목표 전용 7.44 ms, WASM은 114.10 ms에서 59.90 ms였다. 상세 경로의 목표 질량과 일치했고 조기 확정 질량은 1이었다. 기보 반례가 없었던 이 사례에서는 계측 필드 때문에 목표 전용 응답이 약 166 B 커졌다. R4 탐색 대조는 기존 정책 트리의 탐색 결과를 그대로 반환했다.

반례 생성 없이 같은 트리를 완주하도록 설정한 Exact 코어 대조에서 Replay 시도는 19 → 4회, 확률 분할은 3 → 0회, 정산 턴은 7 → 1, 정산 사건은 243 → 57개였다. 사건 발생은 안정적으로 확정되지만 이후 사건이나 최종 전투 상태를 읽는 질의에서는 같은 절감이 보장되지 않는다.

## 모든 경로를 함께 호출한 계측

작은 배치는 후보 평가 104 Seed와 정책 2개, 큰 배치는 2,032 Seed와 정책 32개를 평가했다. 두 배치에 같은 D16 Exact 목표를 포함했다. 행별 시간은 배치의 Runtime 요청 시간을 합산하고 3회 표본의 중앙값을 낸 값이다. 각 호스트의 정규화된 후보 결과, Exact 질량, 계획별 전체 상태·승패·이벤트 배열을 대조했다.

| 배치 | 호스트 | 기준 → 기존 3개 → 접두부 포함 ms | 기준 → 기존 3개 → 접두부 포함 응답 B |
| --- | --- | ---: | ---: |
| 작음 | Native | 75.97 → 44.35 → 52.39 | 97,797 → 94,456 → 94,540 |
| 작음 | WASM | 490.50 → 398.60 → 386.40 | 97,742 → 94,404 → 94,498 |
| 큼 | Native | 650.97 → 398.03 → 371.50 | 557,695 → 474,864 → 471,975 |
| 큼 | WASM | 3,102.30 → 1,991.30 → 1,855.50 | 557,278 → 474,444 → 471,929 |

큰 배치에서 네 최적화를 적용하면 Runtime 호출이 36 → 5개, 정책 선택 제출이 192 → 63회로 줄었다. 공유된 앞 행동의 사건은 엔진에서 다시 생성하지 않고 각 후보의 기보에 포함한다. 작은 Native 배치의 두 정책에서는 접두부 배치를 추가한 표본이 느렸다. 큰 배치에서도 장비·편성·스탯 후보의 Seed 평가 2,032건은 유지됐고, 그 반복 실행과 전체 계획 기보 투영이 남은 비용이다.

큰 혼합 배치의 WASM 선형 힙은 약 99.6 → 119.6 MiB였다. 배치 응답이 모든 계획의 기보 DTO를 한꺼번에 보존하는 경로이므로 처리 시간과 응답 크기 절감이 힙 용량 절감으로 이어지지는 않았다. Native 호스트의 관측 최대 작업 집합은 기준 77,783,040 B, 기존 3개 75,849,728 B, 접두부 포함 77,287,424 B였다. 전체 기보가 필요한 제품 요구를 유지하는 한 개별 결과 DTO의 동시 보존 비용도 고려해야 한다.

## 재현

다른 변경 없이 `SeedAnalysis.fs`에 한정해 #442의 배치 공유 호출만 되돌린다. 원래 `Scenario`의 준비 함수는 같은 소스에 남는다.

```sh
git worktree add --detach ../evaluation-unshared ef6538c0efaab8cf97fb83c7f5feb3aee1ecbc96
git diff d2667de^ d2667de -- src/BattleLab.Content/SeedAnalysis.fs | git -C ../evaluation-unshared apply -R
for root in . ../evaluation-unshared; do
  dotnet build "$root/src/BattleLab.Console" -c Release
  dotnet publish "$root/src/BattleLab.Wasm" -c Release
done
npm --prefix web ci
node web/node_modules/playwright/cli.js install chromium
mkdir -p .local
node web/scripts/benchmark-analysis.mjs --profiling --export .local/fixtures.json
node benchmarks/evaluation-matrix.mjs .local/fixtures.json ../evaluation-unshared ../evaluation-unshared .local/native-fixtures.json
dotnet fsi --optimize+ ../evaluation-unshared/benchmarks/runtime-profile.fsx .local/native-fixtures.json.baseline.json
dotnet fsi --optimize+ ../evaluation-unshared/benchmarks/runtime-profile.fsx .local/native-fixtures.json.summary-alone.json
dotnet fsi --optimize+ benchmarks/runtime-profile.fsx .local/native-fixtures.json
dotnet fsi --optimize+ --lib:src/BattleLab.Console/bin/Release/net11.0 benchmarks/evaluation-matrix-exact.fsx .local/native-fixtures.json
```

병합된 `a7b46e1b7b7167ce3812cbe5fe13f6013f3ab6b7`을 두 번 빌드해 같은 방식으로 혼합 배치를 재현한다. 대조는 준비 공유를 끄고 상세·개별 실행을 사용한다. 기존 최적화 행은 Seed 준비 공유·요약·목표 전용 판정을 켜되 정책은 개별 실행한다. 복합 행은 같은 정책 목록을 `batch_plans`에 제공한다.

```sh
tip=a7b46e1b7b7167ce3812cbe5fe13f6013f3ab6b7
git worktree add --detach ../evaluation-integrated-tip "$tip"
git worktree add --detach ../evaluation-integrated-control "$tip"
git diff d2667de^ d2667de -- src/BattleLab.Content/SeedAnalysis.fs | git -C ../evaluation-integrated-control apply -R
for root in ../evaluation-integrated-tip ../evaluation-integrated-control; do
  dotnet build "$root/src/BattleLab.Console" -c Release
  dotnet publish "$root/src/BattleLab.Wasm" -c Release
done
dotnet fsi --optimize+ --lib:../evaluation-integrated-tip/src/BattleLab.Console/bin/Release/net11.0 ../evaluation-integrated-tip/benchmarks/policy-prefix.fsx .local/policy-requests.json
node benchmarks/evaluation-matrix.mjs .local/fixtures.json ../evaluation-integrated-control ../evaluation-integrated-tip --mixed .local/policy-requests.json
```

측정에 쓴 R5 입력과 행동 계획 입력의 SHA-256은 각각 `96fc788669c19050944094ded86d98949753e370d89cf89dd9b456ebc49ab217`, `4a75d77504b0568142b15a0e7dc7096c544f6e0bb70ae6b72159ecc0fdaf5cab`이다. 체크아웃의 줄바꿈 방식에 따라 원시 파일 해시는 달라질 수 있다.

[혼합 배치 원시 결과](../benchmarks/results/evaluation-matrix-mixed.json) · [Native·WASM 원시 표본](../benchmarks/results/evaluation-matrix.json) · [대조 Native 할당](../benchmarks/results/evaluation-matrix-baseline-alloc.json) · [요약 단독 Native 할당](../benchmarks/results/evaluation-matrix-summary-alone-alloc.json) · [현재 Native 할당](../benchmarks/results/evaluation-matrix-native.json) · [Exact 재실행량 대조](../benchmarks/results/evaluation-matrix-exact.json)
