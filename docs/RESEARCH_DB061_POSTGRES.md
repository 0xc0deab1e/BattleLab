# DB06.1 PostgreSQL 비교 재현 경로

[#459](https://github.com/0xc0deab1e/BattleLab/issues/459) · [DB01](RESEARCH_DB01_BATTLE_STORAGE.md) · [DB02](RESEARCH_DB02_QUERY_PLANS.md) · [DB06](RESEARCH_DB06_STORAGE_ENGINES.md) · [DB07](RESEARCH_DB07_TRANSACTIONS.md) · [실험 코드](../benchmarks/db061-postgres.py)

## 결론과 한계

**PostgreSQL 비교는 아직 미완료다.** 이번 세션에서 Python 3.12용 `pgserver==0.1.4`와 `psycopg[binary]==3.3.10`을 별도 디렉터리에 설치하고, 폐기 가능한 클러스터를 초기화한 뒤 사설 Unix 소켓으로 시작을 요청했다. `pgserver`의 소켓 검사 단계에서 `socket(AF_UNIX, SOCK_STREAM)` 호출이 `EPERM`으로 거부됐다. 이 오류는 PostgreSQL의 성능·호환성 문제를 뜻하지 않는다. TCP나 외부 서버로 대체하지 않았다.

같은 DB01 합성 전투 네 입력에서 SQLite 대조군을 직접 검증했다. PostgreSQL의 INSERT·COPY, 실행 계획, 스토리지 및 트랜잭션 경로는 아래 재현 명령에 포함되지만 **실행 결과나 성능 추정치는 없다**. DuckDB·Parquet·메모리의 기존 DB06 결과는 기준 자료로만 연결한다. 별도 시점·호스트 부하의 숫자를 이 라운드와 직접 비교하지 않는다. 제품 SQLite와 작업공간 저장 계약은 변경하지 않았다.

## 입력과 검증 계약

- DB06에 사용된 Runtime 커밋 `58f9a7dc72828230c427ced9ffe92f37c06ac86e`, `db01-synthetic-v1`, 시작 Seed 20261215의 원본을 재사용했다. 전투 수 32/256, 균등/편향, 실제 엔진이 내보낸 합성 로그다. 입력 파일 SHA-256, 엔진·콘텐츠 식별자는 각 원시 결과에 기록했다.
- DB06의 전투·프레임·사건 PK/FK, 정규화, F# 예상 사실 대조, 순서 있는 전체 복원을 재사용했다. 별도 호환 데이터 모델을 만들지 않았다. 미산정 피해의 NULL 의미를 보존하고 정산 HP 손실과 총 피해를 섞지 않았다.
- 단일 전투/8전/전량 단위로 커밋하고 총 적재 시간과 커밋 시간의 원시 표본을 별도로 기록한다. PostgreSQL INSERT는 psycopg `executemany`이며 COPY는 행 단위 COPY 스트림이다. 한 번 호출할 때의 네트워크 성능으로 해석하지 않는다.
- SQLite PK와 추가 커버링 인덱스, PostgreSQL B-tree 키와 INCLUDE 인덱스의 계획을 따로 남긴다. 통계 수집 후 준비된 결과를 세 번 측정하며, OS 캐시는 비우지 않았다. 대표 질의는 전투별 피해·행동·최초 사망, 조건별 집계, 넓고 좁은 사건 범위 조인, 미산정 피해 및 전체/단건 복원이다. 결과는 입력과 별도 산출한 행의 해시와 일치해야 한다. DB01 데이터에는 의도적으로 적용한 상태 효과가 없어 상태 수 차원의 다양성은 검증하지 않는다.
- 준비한 PostgreSQL 검증은 별도 세션의 `REPEATABLE READ` 스냅샷, 중복 배치의 단일 적용, `pg_wal_lsn_diff`로 본 삽입량, 미커밋 연구용 백엔드 종료와 원본 복원이다. 백엔드 종료는 서버 재기동이나 정전 내구성 검증이 아니다. 인덱스 포함 관계 크기와 SQLite 체크포인트 뒤 전체 파일 크기도 측정 경계가 다르다. 다중 작성자 전체 부하, 장기 VACUUM, 서버 메모리 및 운영 비용은 계측하지 않았다.

## 로컬 SQLite 결과

Linux x86-64 공유 VM, Python 3.12.16, SQLite 3.55.0, WAL / `synchronous=FULL`, 각 입력·설정 3회 중앙값. 적재 시간에는 DDL·재생 검산을 포함하지 않는다. 사전 집계는 적재 시간에 포함하지 않으며 원시 출력에 집계 생성과 인덱스 비용을 기록했다.

| 입력 | 사건 수 | 적재 1전 / 8전 / 전량 커밋 (ms) | 전투별 직접 집계 / 사전 집계 (ms) |
|---|---:|---:|---:|
| 균등 32전 | 3,336 | 34.69 / 22.66 / 17.24 | 2.504 / 0.030 |
| 균등 256전 | 26,653 | 305.14 / 188.41 / 146.78 | 20.980 / 0.286 |
| 편향 32전 | 3,177 | 61.47 / 28.16 / 18.84 | 2.270 / 0.029 |
| 편향 256전 | 25,523 | 379.92 / 207.02 / 138.89 | 32.704 / 0.341 |

원시 결과: [균등 32전](../benchmarks/results/db061-uniform-32.json), [균등 256전](../benchmarks/results/db061-uniform-256.json), [편향 32전](../benchmarks/results/db061-skew-32.json), [편향 256전](../benchmarks/results/db061-skew-256.json). 첫 파일에 PostgreSQL 시작 실패 상태를 기록했다. SQLite 결과는 PostgreSQL의 우열을 뜻하지 않는다.

## 재현

로컬 Unix 소켓 생성이 허용되는 Linux 환경에서 실행한다. 권한이나 제품 설정은 바꾸지 않는다. 기존 DB01 데이터가 있으면 생성 단계 대신 그 디렉터리를 지정한다. 기존 원시 수치와 비교하려면 위에 기록한 입력 SHA가 일치해야 한다.

```sh
dotnet build src/BattleLab.Console -c Release
mkdir -p .local
python3 -m venv .local/db061-venv
. .local/db061-venv/bin/activate
python -m pip install pgserver==0.1.4 'psycopg[binary]==3.3.10'
OUT="$(mktemp -d "$PWD/.local/db061.XXXXXX")"
for dist in uniform skew; do
  for size in 32 256; do
    dir="$OUT/$dist-$size"
    dotnet fsi -I src/BattleLab.Console/bin/Release/net11.0 benchmarks/db01-generate.fsx "$dir" "$size" "$dist"
    python benchmarks/db061-postgres.py "$dir" "$dir-archives" --repeats 3 > "$dir.json"
  done
done
```

소켓을 사용할 수 없는 환경에서는 스크립트가 SQLite 결과와 PostgreSQL 시작 오류를 출력하고 2로 종료한다. 그 환경에서 대조군만 의도적으로 다시 실행하려면 새 아카이브 디렉터리에 `--sqlite-only`를 지정한다. DuckDB와 Parquet의 동일 환경 재측정은 [DB06 명령](RESEARCH_DB06_STORAGE_ENGINES.md#재현)을 따라 같은 입력을 사용한다.
