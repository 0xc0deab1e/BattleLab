# DB01 전투 분석 데이터 저장 실험

기준은 main의 `b55d6487c81cd8314ca96979ae597ecc184deba9`다. 합성 DSL 입력만 사용한다. [#453](https://github.com/0xc0deab1e/BattleLab/issues/453) · [#454](https://github.com/0xc0deab1e/BattleLab/issues/454) · [#455](https://github.com/0xc0deab1e/BattleLab/issues/455) · [#459](https://github.com/0xc0deab1e/BattleLab/issues/459)

## 재현

PowerShell에서 새 출력 디렉터리를 사용한다. Node 24의 SQLite와 선택적 MIT DuckDB Node 드라이버는 연구 도구 의존성이다. [DuckDB Node Neo](https://github.com/duckdb/duckdb-node-neo)

```powershell
dotnet build src/BattleLab.Console -c Release
npm.cmd install --prefix .local/db01-driver --no-save --ignore-scripts @duckdb/node-api@2.0.1-r.1
$env:DB01_DUCKDB_DRIVER = '.local/db01-driver'
foreach ($distribution in 'uniform','skew') {
    foreach ($count in 32,256,1024) {
        $directory = ".local/db01-$distribution-$count"
        dotnet fsi -I src/BattleLab.Console/bin/Release/net11.0 benchmarks/db01-generate.fsx $directory $count $distribution
        node benchmarks/db01-compare.mjs $directory $count
    }
}
```

각 행에 Seed, DSL 원문, 합성 콘텐츠 식별자, Runtime 모듈 버전, 제출 행동, 종료 상태, 사건과 결정·관측별 상태를 보존한다. Seed는 20261215부터 증가한다. 기본 분포는 3개 편성을 순환하고 편향 분포는 90%를 첫 편성으로 보낸다. 스탯·턴 한도는 결정적 주기로, 두 정책은 편성 주기와 독립된 짝홀 그룹으로 전환한다. 서명과 전체 복원 비교에는 사건 순서, 부모 행동 필드, 관측 체크포인트와 미산정 사건이 포함된다. 정제된 합성 측정만 Git에서 추적한다. [생성기](../benchmarks/db01-generate.fsx) · [질의와 검산기](../benchmarks/db01-compare.mjs)

F#은 프레임 경계별 `events`를 정산 순서로 이어 붙인다. `decisionEvents`는 결정 화면에 제공하는 사본이므로 집계에서는 중복 사용하지 않는다. `damage_resolved`의 HP 손실을 누적하고 미산정 접촉이 있는 전투의 전체 피해는 null로 유지한다. SQL과 함수형 집계를 전투별 승리 플래그, 누적 손실, 스킬별 사용수, 행동 순서, 첫 사망까지의 접두부로 대조한다. 이 행들을 합산해 승률과 probe 사용 조건부 승률의 분자·분모를 낸다. SQL은 조인·정렬 및 전투별 집계를, F#은 Runtime 호출과 해석 기준을 담당했다.

SQLite는 전투–프레임–사건 테이블과 순서 인덱스를 사용한다. 비정규화 대조는 결과를 사건 행에도 복제한다. DuckDB와 Parquet는 같은 스키마와 SQL을 공유한다. 컬럼 JSON은 쿼리 필드의 사전 집계 대조군이다. 상태 전용 실험은 모든 프레임을 저장하는 방식과 8프레임마다 스냅샷을 두고 그 사이의 최상위 필드를 갱신하는 방식을 비교한다. 저장한 상태는 공개 Runtime 프로젝션이며 엔진을 임의 프레임에서 재개하는 직렬화 형식으로는 검증하지 않았다.

## 계측

Windows 10, Ryzen 3 3200G, .NET 11 Release, Node 24.12.0, DuckDB 2.0.1에서 각 행을 단발 측정했다. RSS는 같은 비교 프로세스의 단계별 관측값이며 엔진별 독점 메모리 사용량으로 해석할 수 없다. 로드·조회·복원 경로는 OS 캐시의 영향을 받는다. DuckDB 적재는 NDJSON 스테이징을 포함하며 Parquet 적재는 DuckDB에서 변환하는 비용이다. [원시 계측과 쿼리 계획](../benchmarks/results/db01-battle-storage.json)

| 분포 | 전투 / 사건 | 원본 JSON | SQLite | DuckDB | Parquet | SQLite / DuckDB / Parquet 조회 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 기본 | 32 / 3,336 | 4.52 MB | 5.47 MB | 1.85 MB | 38 KB | 8.5 / 16.8 / 20.4 ms |
| 기본 | 256 / 26,653 | 36.12 MB | 43.67 MB | 8.66 MB | 196 KB | 63.3 / 30.5 / 34.0 ms |
| 기본 | 1,024 / 106,262 | 144.10 MB | 174.56 MB | 31.73 MB | 712 KB | 264.7 / 86.9 / 85.2 ms |
| 편향 | 1,024 / 101,968 | 114.53 MB | 130.99 MB | 25.18 MB | 765 KB | 260.7 / 81.0 / 132.7 ms |

1,024전 기본 입력에서 Delta는 상태를 76.20 MB에서 64.64 MB로 줄였고 전체 복원은 780.3 ms에서 741.3 ms로 줄었다. 32전에서는 복원 비용이 거의 같았다. Parquet 압축률에는 반복되는 합성 상태와 DSL의 영향이 크다. 더 작은 SQLite의 기동비용, 편향 입력에서 Parquet 조회 비용과 상태 복원 비용도 제품 적용 판단에 필요하다. PostgreSQL 서버 운영·동시성, 장기 보관 및 실제 콘텐츠 분포는 이 실행에서 실측하지 않았다. 제품 채택은 별도 결정이다.

## F#에서 SQLite 집계 실행

`db01-compare.mjs`가 출력 디렉터리에 보존한 `db01-facts.sql`을 두 방식에서 공통으로 호출한다. `BattleLab.StorageChecks`는 제품 서버와 같은 Microsoft.Data.Sqlite 11.0.0으로 정규화 DB를 읽기 전용으로 연다. 한 경로에서는 전투별 SQL 결과를 DataReader로 읽고 F#에서 합산한다. 다른 경로에서는 결과의 최종 집계도 SQLite가 수행하고 F#은 한 행을 읽는다. 승리, 정산 피해, 미산정 전투 수, probe 사용 조건부 승리 및 사망 상태 도달 수의 동치를 같은 DB에서 대조했다.

```powershell
$files = Get-ChildItem .local/db01-*/*-normalized.sqlite
dotnet run --project benchmarks/BattleLab.StorageChecks -c Release -- ($files.FullName)
```

동일 연결에서 워밍업한 뒤 두 경로의 실행 순서를 번갈아 5회씩 측정했다. 측정값에는 명령 준비 및 DataReader 접근이 포함된다. 관리 할당량과 원시 시간은 [F# SQLite 측정](../benchmarks/results/db01-fsharp-sqlite.json)에 있다. 전투 단위의 DSL 해석과 기보 의미는 F#에서 유지하고, 기존 SQL 연산자의 조인과 최종 rollup을 적용할 때 전송 행 수가 줄어든다. 행별 후처리를 위해 결과가 필요한 호출에서는 SQLite 결과를 스트리밍하는 F# 집계가 전체 행 배열 저장을 피할 수 있다.

기본 분포 1,024전에서 F# rollup과 SQLite rollup 중앙값은 각각 298.2 ms와 289.8 ms였다. 편향 분포에서는 282.5 ms와 283.5 ms였다. 두 분포에서 1,024전의 호출당 관리 할당량은 각각 약 76.9 KB와 4.4 KB였다. 같은 전투별 SQL 연산이 두 경로의 대부분을 차지하므로 이 차이를 다른 질의 형태나 PostgreSQL에 일반화할 수 없다.
