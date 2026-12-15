# DB06 전투 아카이브·분석 저장 방식 비교

[#459](https://github.com/0xc0deab1e/BattleLab/issues/459) · [DB01](RESEARCH_DB01_BATTLE_STORAGE.md) · [DB04](OUTERPLANE_DB04_TEMPORAL_DATA.md). 제품 SQLite·IndexedDB, Runtime과 WASM은 변경하지 않았다. 비교는 실제 Runtime에서 생성한 **합성 전투**이며 실게임·계정 관측 자료가 아니다.

## 같은 데이터와 같은 질의

DB01 생성기에서 32·256개 전투를 균등 및 편향 편성으로 만든다. Seed는 20261215부터이며, 2개 행동 정책과 3개 합성 편성의 생성식은 DB01 그대로다. 정렬된 전투별 승패·정산 HP 피해·미산정 접촉·스킬별 사용·행동 순서·첫 사망까지의 접두부를 기존 F# 기준과 대조한다. 미산정 접촉이 있으면 완전한 피해 합계는 null이다. 프레임의 `decisionEvents` 복사본을 사건 집계에 중복 포함하지 않는다.

- 편성·정책·최종 상태 개수별 그룹에서 실제 스킬 사용과 승패·피해·미산정 전투 수를 집계한다. 이 생성기는 상태 효과를 의도적으로 넣지 않아 상태 차원의 선택도나 상태 효과의 정확도는 비교할 수 없다.
- 가운데 전투의 사건 순서를 조회한다. 해당 전투 또는 전체 전투의 상태·결정·이벤트를 원래 JSON 구조까지 복원한다.
- 모든 전투의 Seed·엔진/콘텐츠 식별자·DSL 요청·제출 행동을 재분석 입력으로 추출한다. 관계형 경로도 명령 및 사건을 다시 시뮬레이션하지 않는다.
- 독립 JSON 계산과 DB01의 F# 정규화 행이 먼저 일치해야 한다. 이후 모든 준비·측정 실행에서 질의 및 전체·단건 복원 결과의 정렬된 JSON SHA-256을 대조한다. 실패하면 표를 생성하지 않는다. 공개 런타임 프레임의 복원이지 엔진 내부를 중간 턴에서 그대로 재개하는 증거는 아니다.

## 비교 조건

| 경로 | 저장 및 무결성 | 로드/조회 측정 범위 |
| --- | --- | --- |
| JSON Lines / gzip 6 | 원래 DB01 전투 문서. 파일이 스키마나 FK를 강제하지 않는다. | 매 질의에서 파일을 다시 읽고 파싱하며 gzip은 압축 해제를 포함한다. 별도 파싱 완료 Python 및 F# 집계는 상태를 메모리에 둔다. |
| SQLite 파일 / 메모리 | 전투·프레임·사건의 기본키와 외래키, SQLite FK 켜짐. 명시적 프레임 및 편성·정책·상태 인덱스. | 하나의 삽입 트랜잭션, 인덱스 구축은 별도 계측. 파일은 기본 저널 및 synchronous 설정. |
| DuckDB 파일 / 메모리 | 같은 정규화 구조와 기본키·외래키. 추가 보조 인덱스 없음, 1 thread. | NDJSON 임시 스테이징, bulk insert 및 커밋 포함. 디스크 checkpoint 별도. |
| Parquet 비압축 / ZSTD | 동일 관계를 세 Parquet 파일로 저장. 파일 자체는 행 간 키/FK 및 트랜잭션을 강제하지 않으며 DuckDB 뷰로 읽는다. | DuckDB에서 변환하는 단계만 계측. 엔진을 준비한 뒤 같은 SQL을 실행한다. |
| 로컬 PostgreSQL | 선택 실험. 동일 스키마·보조 인덱스, 단일 COPY 트랜잭션, 전투·프레임·사건 관계 크기를 사용한다. | 클라이언트 호출 시간과 서버 EXPLAIN 계획·실행 시간은 별도 표본이며 순수 왕복 시간을 빼기로 추정하지 않는다. 아래 환경에서는 실행하지 못했다. |

크기에는 종료 후 파일 본체(Parquet 세 파일의 합)만 포함한다. 임시 JSON·저널·서버 프로세스 자체는 파일 크기 표에서 제외하며 초기 설치/시작 비용도 로드 비교와 구분한다. 같은 연결로 워밍업한 뒤 3회 측정하며, 새 연결의 단건 순서 질의는 연결·뷰 구성 시간을 포함한다. 새 연결은 **cold OS cache가 아니다**. 캐시를 강제 비우지 않으며 프로세스/공유 호스트의 영향을 받는다. 파일 경로는 단일 ext4 볼륨이고 별도 메모리 DB는 지속성이 없다. Python RSS는 여러 백엔드를 순서대로 수행한 프로세스 high-water mark, F# 메모리는 해당 스레드의 질의당 GC 관리 할당량이다. 서로 빼거나 엔진별 최댓값으로 해석하지 않는다.

## 관측 결과

[반복별 원시 기록과 검산 해시](../benchmarks/results/db06-storage-engines.json). 환경: Linux x86-64 가상 작업 공간, AMD EPYC 9V74, Python 3.12.16, .NET 11.0.0, SQLite 3.55.0, DuckDB 2.0.1. 비교는 저장소 `58f9a7dc72828230c427ced9ffe92f37c06ac86e`의 Native Runtime과 동일 synthetic-v1 생성기 입력을 기준으로 했다.

기본 256전의 정산 집계는 준비된 DuckDB 파일 11.32 ms, SQLite 파일 23.80 ms였으나, 단건 기보 복원은 SQLite 1.24 ms와 DuckDB 3.24 ms로 순서가 반대였다. ZSTD Parquet는 무압축 31.319 MB를 0.197 MB로 줄였지만 단건 복원은 10.09 ms였다. 모든 기보를 Python 객체까지 복원하는 비용은 이 셋에서 약 1.27~1.31초로 비슷했다. 다른 분포와 크기는 아래 표 및 원시 기록을 참고한다. Parquet 압축 결과가 작은 것은 반복되는 합성 DSL·결정·상태에 강하게 의존한다. 단일 전투를 자주 열거나 지속적 쓰기 및 참조 제약이 필요한 제품 저장에는 컬럼 아카이브의 크기만으로 전환 근거가 되지 않는다. 오프라인 대량 집계는 데이터 분포·필터 선택도·복원 비율을 높여 후속 검증할 만하다. DDL/동시 쓰기/운영 비용은 이번 결과로 평가하지 않는다.

## 재현

.NET 11, Python 3.12, SQLite 3.44 이상(순서 집계), 선택 DuckDB Python 드라이버. 아래는 Linux 셸 예시다. 디스크 비교는 tmpfs가 아닌 로컬 파일 볼륨 아래에 새 디렉터리를 생성한다. 원본은 합성 자료이고 저장소에 커밋하지 않는다.

```sh
dotnet build src/BattleLab.Console -c Release
mkdir -p .local
python3 -m venv .local/db06-venv
. .local/db06-venv/bin/activate
python -m pip install duckdb==2.0.1
# 선택: 플랫폼이 지원하고 로컬 소켓을 허용하는 경우만
# python -m pip install pgserver==0.1.4 'psycopg[binary]==3.3.10'
export DB06_OUT="$(mktemp -d "$PWD/.local/db06-run.XXXXXX")"
for dist in uniform skew; do
  for size in 32 256; do
    dir="$DB06_OUT/$dist-$size"
    dotnet fsi -I src/BattleLab.Console/bin/Release/net11.0 benchmarks/db01-generate.fsx "$dir" "$size" "$dist"
    dotnet fsi -I src/BattleLab.Console/bin/Release/net11.0 benchmarks/db06-fsharp.fsx "$dir" 3
    python benchmarks/db06-storage.py "$dir" "$dir-archives" --repetitions 3 > "$dir.json"
    # PostgreSQL을 포함하려면 새 archives 디렉터리와 --postgres-local 플래그를 사용한다.
  done
done
```

PostgreSQL 옵션은 사설 Unix 소켓만 사용한다. 실험 환경에서 Unix 소켓 생성이 `EPERM`으로 거부되어 **PostgreSQL 적재·질의·서버 시간은 미측정**이다. 외부 서버를 사용하지 않았으며 수치를 추정하지 않았다. 선택 환경의 적재·EXPLAIN 경로는 재현용 코드이며 로컬 검증됐다고 주장하지 않는다.

## 측정 요약

| 분포 / 전투 / 사건 | JSON / gzip | SQLite | DuckDB | Parquet 비압축 / ZSTD |
| --- | ---: | ---: | ---: | ---: |
| 기본 / 32 / 3,336 | 4.519 / 0.108 MB | 5.476 MB | 3.158 MB | 4.003 / 0.039 MB |
| 기본 / 256 / 26,653 | 36.123 / 0.866 MB | 43.676 MB | 10.236 MB | 31.319 / 0.197 MB |
| 편향 / 32 / 3,177 | 3.559 / 0.082 MB | 4.076 MB | 2.896 MB | 3.070 / 0.039 MB |
| 편향 / 256 / 25,523 | 28.662 / 0.661 MB | 32.686 MB | 8.663 MB | 24.106 / 0.209 MB |

다음은 전투별 질의, 단건 전체 기보 복원, 전체 기보 복원의 중앙값(ms)이다. 저장 엔진은 준비된 연결, JSON과 F# 기준은 각각 파일 다시 읽기 및 파싱 완료 상태다. 원시 기록에는 조건부 집계·분석 입력 추출·새 연결 순서 조회도 있다.

| 분포 / 전투 | F# 집계 | SQLite 파일 | DuckDB 파일 | Parquet ZSTD |
| --- | ---: | ---: | ---: | ---: |
| 기본 / 32 | 3.38 | 2.53 / 1.37 / 73.54 | 3.60 / 4.05 / 76.14 | 5.44 / 6.14 / 116.62 |
| 기본 / 256 | 81.55 | 23.80 / 1.24 / 1281.53 | 11.31 / 3.24 / 1308.69 | 13.36 / 10.09 / 1271.92 |
| 편향 / 32 | 2.27 | 2.40 / 0.97 / 61.26 | 3.69 / 2.75 / 69.78 | 4.71 / 4.13 / 61.84 |
| 편향 / 256 | 94.62 | 22.93 / 0.61 / 1381.13 | 9.39 / 2.49 / 1210.95 | 14.18 / 8.76 / 1144.56 |
