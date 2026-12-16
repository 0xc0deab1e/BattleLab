# DB06.1 PostgreSQL 저장·질의·동시성 실측

[#459](https://github.com/0xc0deab1e/BattleLab/issues/459) · [DB01](RESEARCH_DB01_BATTLE_STORAGE.md) · [DB02](RESEARCH_DB02_QUERY_PLANS.md) · [DB06](RESEARCH_DB06_STORAGE_ENGINES.md) · [DB07](RESEARCH_DB07_TRANSACTIONS.md) · [실험 코드](../benchmarks/db061-postgres.py)

## 결론과 한계

사설 Unix 소켓 방식은 첫 실행에서 `EPERM`으로 막혔다. 후속 실험에서는 기존 서버가 없음을 확인하고, `pgserver==0.1.4`에 포함된 PostgreSQL **16.2** 바이너리를 별도 임시 클러스터로 직접 실행했다. 서버는 **127.0.0.1 TCP만** 수신하고 SCRAM 인증을 사용했다. CI 환경이나 서비스 권한을 바꾸지 않았으며 외부 서버는 사용하지 않았다.

PostgreSQL 및 SQLite WAL을 동일 호스트에서 같은 DB01 합성 전투 네 입력으로 비교했다. PostgreSQL의 적재·질의·저장·격리 검증을 실제 실행했다. DuckDB·Parquet·메모리의 DB06 결과는 재측정하지 않아 참고용이다. 제품 SQLite와 작업공간 저장 계약은 변경하지 않았다.

## 입력과 검증 계약

- DB06에 사용된 Runtime 커밋 `58f9a7dc72828230c427ced9ffe92f37c06ac86e`, `db01-synthetic-v1`, 시작 Seed 20261215의 원본을 재사용했다. 전투 수 32/256, 균등/편향, 실제 엔진이 내보낸 합성 로그다. 입력 파일 SHA-256, 엔진·콘텐츠 식별자는 각 원시 결과에 기록했다.
- DB06의 전투·프레임·사건 PK/FK, 정규화, F# 예상 사실 대조, 순서 있는 전체 복원을 재사용했다. 별도 호환 데이터 모델을 만들지 않았다. 미산정 피해의 NULL 의미를 보존하고 정산 HP 손실과 총 피해를 섞지 않았다.
- 단일 전투/8전/전량 단위로 커밋하고 총 적재 시간과 커밋 시간의 원시 표본을 별도로 기록한다. PostgreSQL INSERT는 psycopg `executemany`이며 COPY는 행 단위 COPY 스트림이다. 한 번 호출할 때의 네트워크 성능으로 해석하지 않는다.
- SQLite PK와 추가 커버링 인덱스, PostgreSQL B-tree 키와 INCLUDE 인덱스의 계획을 따로 남긴다. 통계 수집 후 준비된 결과를 세 번 측정하며, OS 캐시는 비우지 않았다. 대표 질의는 전투별 피해·행동·최초 사망, 조건별 집계, 넓고 좁은 사건 범위 조인, 미산정 피해 및 전체/단건 복원이다. 결과는 입력과 별도 산출한 행의 해시와 일치해야 한다. DB01 데이터에는 의도적으로 적용한 상태 효과가 없어 상태 수 차원의 다양성은 검증하지 않는다.
- 별도 세션의 `REPEATABLE READ`는 다른 쓰기 세션이 커밋한 뒤에도 이전 스냅샷을 유지했다. 읽기 트랜잭션을 끝낸 뒤에만 새 데이터를 관측했다. 같은 배치의 두 번째 작성자가 첫 작성자의 잠금을 기다리는 것까지 확인했고, 커밋 후 원본을 다시 적용하지 않았다. 명시적 롤백과 `pg_terminate_backend` 모두 미커밋 원본 변경과 원장 행을 남기지 않음을 데이터 복원으로 검증했다. 종료된 연결은 컨텍스트 종료 시 커밋을 시도하지 않고 닫는다. 백엔드 종료는 서버 재기동이나 정전 내구성 검증이 아니다. PostgreSQL 관계와 SQLite 체크포인트 뒤 DB 전체 파일의 크기는 측정 경계가 다르다. 장기 VACUUM, 서버 메모리 및 운영 비용은 계측하지 않았다.

## PostgreSQL 16.2와 SQLite 3.55.0 동시 비교

Linux x86-64 공유 VM(논리 CPU 9개), Python 3.12.16, psycopg 3.3.10. PostgreSQL은 `fsync=on`, `synchronous_commit=on`, `full_page_writes=on`, `wal_level=replica`, 공유 버퍼 128MB, `work_mem=4MB`, C 정렬, UTF-8이었다. SQLite는 WAL 및 `synchronous=FULL`이었다. 두 엔진을 같은 호스트에서 **순차** 실행했고, 각 구성의 적재·질의 중앙값은 3회 표본으로 구했다. OS 캐시를 지우지 않았다. 질의 시간은 Python이 결과 행을 가져오는 비용을 포함하며 PostgreSQL은 로컬 TCP 비용이 추가된다.

균등 256전에서는 전량 단일 트랜잭션 기준 PostgreSQL COPY가 INSERT보다 빨랐다(444.09ms 대 1,090.39ms). 단건 커밋의 COPY는 787.68ms였다. 같은 호스트의 SQLite 전량 적재는 154.31ms였다. 작은 전투의 연결·호출 오버헤드와 적재 방식이 다른 만큼, 이 결과를 다중 사용자 환경의 처리량 우열로 해석하지 않는다.

적재 중앙값(ms), 커밋당 **1전 / 8전 / 전량**:

| 입력 | SQLite INSERT | PostgreSQL INSERT | PostgreSQL COPY |
|---|---:|---:|---:|
| [균등 32전](../benchmarks/results/db061-postgres-uniform-32.json) | 34.71 / 18.90 / 16.80 | 145.61 / 115.48 / 118.01 | 91.52 / 60.37 / 55.20 |
| [균등 256전](../benchmarks/results/db061-postgres-uniform-256.json) | 409.75 / 218.85 / 154.31 | 1,378.51 / 1,298.48 / 1,090.39 | 787.68 / 510.45 / 444.09 |
| [편향 32전](../benchmarks/results/db061-postgres-skew-32.json) | 28.12 / 18.03 / 14.77 | 143.15 / 105.56 / 105.09 | 77.37 / 48.04 / 42.65 |
| [편향 256전](../benchmarks/results/db061-postgres-skew-256.json) | 273.27 / 179.51 / 110.11 | 1,320.20 / 996.25 / 878.31 | 631.64 / 432.37 / 388.16 |

링크의 원시 JSON은 3회 표본, 실제 실행 계획, 관계 크기, 입력 해시 및 트랜잭션 검산을 포함한다. `python -m json.tool`로 펼쳐 볼 수 있다.

- **질의:** 균등 256전의 PostgreSQL 넓은 피해 필터·조인은 PK만 있을 때 2.585ms, 추가 인덱스를 둘 때 0.954ms였다. 실제 계획에서 `ev_cover` Index Only Scan과 Merge Join을 확인했다. 좁은 질의는 Nested Loop, 순서 있는 단건 사건 조회는 `events_pkey` Index Scan을 사용했다. 추가 인덱스 적용 후 문맥별 집계는 PostgreSQL 13.401ms, SQLite 21.737ms였지만, 전투별 직접 집계는 PostgreSQL 26.369ms, SQLite 20.735ms였다. 같은 PostgreSQL 전투별 집계를 사전 계산했을 때 0.303ms였고 생성·인덱스에 29.33ms·2.37ms가 들었다. 전체 기보 복원 중앙값은 PostgreSQL 929ms, SQLite 1,192ms였다.
- **저장량:** 균등 256전의 PostgreSQL 실험 테이블 합계는 14,598,144바이트(그중 인덱스 2,334,720바이트), 체크포인트 뒤 SQLite 파일은 44,593,152바이트였다. PostgreSQL 관계 합계는 TOAST를 포함하지만 클러스터 전체, WAL 및 시스템 카탈로그는 포함하지 않는다. SQLite 전체 파일과 운영 저장 비용을 등치하지 않는다.
- **정합성:** 매 적재 후 순서 있는 전체 재생을 원본과 대조했다. 양쪽 DB의 집계·필터·조인·정렬 결과는 F# 기준 사실 및 원본 기반 기대값과 일치했다. 미산정 피해는 NULL로 유지했다. 중복 쓰기 잠금 대기, 스냅샷 유지, 명시적 롤백, 백엔드 종료 후 복원은 각 입력에서 검증했다. 실제 계획에는 `EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)` 실행 수치와 버퍼 사용량을 보존했다.

## 기존 SQLite 단독 결과

Linux x86-64 공유 VM, Python 3.12.16, SQLite 3.55.0, WAL / `synchronous=FULL`, 각 입력·설정 3회 중앙값. 적재 시간에는 DDL·재생 검산을 포함하지 않는다. 사전 집계는 적재 시간에 포함하지 않으며 원시 출력에 집계 생성과 인덱스 비용을 기록했다.

| 입력 | 사건 수 | 적재 1전 / 8전 / 전량 커밋 (ms) | 전투별 직접 집계 / 사전 집계 (ms) |
|---|---:|---:|---:|
| 균등 32전 | 3,336 | 34.69 / 22.66 / 17.24 | 2.504 / 0.030 |
| 균등 256전 | 26,653 | 305.14 / 188.41 / 146.78 | 20.980 / 0.286 |
| 편향 32전 | 3,177 | 61.47 / 28.16 / 18.84 | 2.270 / 0.029 |
| 편향 256전 | 25,523 | 379.92 / 207.02 / 138.89 | 32.704 / 0.341 |

원시 결과: [균등 32전](../benchmarks/results/db061-uniform-32.json), [균등 256전](../benchmarks/results/db061-uniform-256.json), [편향 32전](../benchmarks/results/db061-skew-32.json), [편향 256전](../benchmarks/results/db061-skew-256.json). 첫 파일에 PostgreSQL 시작 실패 상태를 기록했다. SQLite 결과는 PostgreSQL의 우열을 뜻하지 않는다.

## 같은 호스트에서 재현

로컬 TCP가 허용되는 Linux 환경에서 별도의 임시 SQLite 파일과 **폐기 전용 PostgreSQL DB**를 사용한다. 아래 명령은 Linux x86-64의 Python 3.12 환경 예시다. 기존 PostgreSQL 16 서버가 있더라도 제품 DB를 사용하지 않는다. 벤치마크는 작업마다 별도 스키마를 만들고 해당 스키마만 초기화·정리한다. 기존 DB01 데이터가 있으면 생성 단계를 건너뛸 수 있다. 입력 재생성 시 기존 원시 결과와 동일한 엔진을 사용하려면 위 Runtime SHA에서 생성한 뒤 입력 해시를 확인한다.

```sh
dotnet build src/BattleLab.Console -c Release
mkdir -p .local
python3 -m venv .local/db061-venv
. .local/db061-venv/bin/activate
python -m pip install pgserver==0.1.4 'psycopg[binary]==3.3.10'
OUT="$(mktemp -d "$PWD/.local/db061.XXXXXX")"
BIN="$(python -c 'import pathlib, pgserver; print(pathlib.Path(pgserver.__file__).parent / "pginstall/bin")')"
export PATH="$BIN:$PATH"
PORT=55498
umask 077
python -c 'import secrets; print(secrets.token_urlsafe(32))' > "$OUT/pg-password"
initdb -D "$OUT/cluster" --username=db061_runner --auth-host=scram-sha-256 \
  --auth-local=reject --pwfile="$OUT/pg-password" --no-locale --encoding=UTF8
export PGPASSWORD="$(cat "$OUT/pg-password")"
rm "$OUT/pg-password"
pg_ctl -D "$OUT/cluster" -o "-c listen_addresses=127.0.0.1 -c unix_socket_directories='' -p $PORT" \
  -l "$OUT/postgres.log" -w start
trap 'pg_ctl -D "$OUT/cluster" -w -m fast stop; unset PGPASSWORD' EXIT
createdb -h 127.0.0.1 -p "$PORT" -U db061_runner --template=template0 battlelab_db061
for dist in uniform skew; do
  for size in 32 256; do
    dir="$OUT/$dist-$size"
    dotnet fsi -I src/BattleLab.Console/bin/Release/net11.0 benchmarks/db01-generate.fsx "$dir" "$size" "$dist"
    python benchmarks/db061-postgres.py "$dir" "$dir-archives" --repeats 3 \
      --postgres-local-tcp-port "$PORT" --postgres-db battlelab_db061 --postgres-user db061_runner > "$dir.json"
  done
done
```

TCP 옵션을 생략하면 기존 사설 Unix 소켓 경로를 사용한다. 시작이 차단되면 SQLite 결과와 시작 오류를 출력하고 2로 종료한다. 대조군만 실행하려면 새 아카이브 디렉터리에 `--sqlite-only`를 지정한다. DuckDB와 Parquet는 [DB06 명령](RESEARCH_DB06_STORAGE_ENGINES.md#재현)으로 추가 재측정할 수 있다.
