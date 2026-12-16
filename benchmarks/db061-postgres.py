#!/usr/bin/env python3
"""DB06.1 research: private PostgreSQL versus DB06/DB02/DB07 semantics."""
import argparse
from concurrent.futures import ThreadPoolExecutor
from contextlib import closing, contextmanager
import importlib.util
import json
import hashlib
import os
from pathlib import Path
import platform
import sqlite3
from threading import Event
import time
from uuid import uuid4


def module(name):
    spec = importlib.util.spec_from_file_location(name, Path(__file__).with_name(name + ".py"))
    obj = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(obj)
    return obj


archive = module("db06-storage")
plans = module("db02-query-plans")


def check(condition, message):
    if not condition:
        raise AssertionError(message)


@contextmanager
def isolated_postgres(connect):
    """Keep all destructive DDL inside a newly created research schema."""
    from psycopg import sql

    schema = sql.Identifier("db061_" + uuid4().hex)
    with connect() as admin:
        admin.execute(sql.SQL("create schema {}").format(schema))

        def open_session():
            db = connect()
            try:
                db.execute(sql.SQL("set search_path to {}").format(schema))
                db.execute("set statement_timeout = '60s'")
                return db
            except BaseException:
                db.close()
                raise

        try:
            yield open_session
        finally:
            admin.execute(sql.SQL("drop schema {} cascade").format(schema))


def transfer(db, tables, mode, engine):
    mark = "%s" if engine == "postgres" else "?"
    for (name, _, columns), rows in zip(archive.SCHEMA, tables, strict=True):
        if mode == "copy":
            with db.cursor().copy(f"copy {name} from stdin") as copy:
                for row in rows:
                    copy.write_row(row)
        else:
            with closing(db.cursor()) as cursor:
                cursor.executemany(f"insert into {name} values ({','.join([mark] * columns)})", rows)


def reset(db):
    for name in ("events", "frames", "battles", "battle_facts", "ledger"):
        db.execute(f"drop table if exists {name}")
    for name, definition, _ in archive.SCHEMA:
        db.execute(f"create table {name}({definition})")
    db.execute("create table ledger (id integer primary key, digest text not null)")


def ingest(db, chunks, method, engine):
    times = []
    start = time.perf_counter_ns()
    for batch in chunks:
        db.execute("begin")
        transfer(db, batch, method, engine)
        _, ms = archive.measure(lambda: db.execute("commit"))
        times.append(round(ms, 4))
    return {"ms": round((time.perf_counter_ns() - start) / 1e6, 4), "commitMs": times}


def query_suite(db, rows, facts, tables, engine, repeats):
    f, g = archive.statements(engine)
    probe = len(rows) // 2
    mark = "%s" if engine == "postgres" else "?"
    cohort = plans.COHORT.replace("?", mark)
    expected = [tuple(x[key] for key in archive.FACT_KEYS) for x in facts]
    definitions = {
        "facts": (f, (), expected),
        "context": (g, (), archive.contextual(rows, facts)),
        "firstDeath": (plans.DEATHS["cte"], (), [(x["id"], None if x["firstDeath"] < 0 else x["firstDeath"]) for x in facts]),
        "orderedEvents": (plans.EVENTS.replace("?", mark), (probe,), archive.event_order(rows[probe])),
    }
    for kind, choices in (("damage_resolved", (("broad", len(rows)), ("narrow", 1))),
                          ("unquantified_attack_hit", (("unknown", len(rows)),))):
        for name, limit in choices:
            definitions[name] = (cohort, (kind, limit), plans.context(rows, tables[2], kind, limit))
    checks = {}
    for design in ("keys", "covered"):
        if design == "covered":
            db.execute("create index ev_cover on events(kind,battle) include (hp_lost)"
                       if engine == "postgres" else "create index ev_cover on events(kind,battle,hp_lost)")
            db.execute("create index ev_battle_kind on events(battle,kind)")
        # Use current statistics and warm-page timings; not a cold-cache run.
        db.execute("vacuum analyze" if engine == "postgres" else "analyze")
        checks[design] = {}
        for name, (sql, args, wanted) in definitions.items():
            prefix = "explain (analyze,buffers,format json) " if engine == "postgres" else "explain query plan "
            checks[design][name] = {
                "sha256": archive.digest(wanted),
                "plan": db.execute(prefix + sql, args).fetchall(),
                **archive.sample(lambda: db.execute(sql, args).fetchall(), archive.digest(wanted), repeats, True),
            }
    _, summary_ms = archive.measure(lambda: db.execute("create table battle_facts as " + f))
    _, summary_index_ms = archive.measure(lambda: db.execute("create unique index battle_facts_id on battle_facts(id)"))
    checks["summary"] = {
        "buildMs": summary_ms,
        "indexMs": summary_index_ms,
        **archive.sample(lambda: db.execute("select * from battle_facts order by id").fetchall(),
                         archive.digest(expected), repeats, True),
    }
    for name, target, wanted in (("restoreOne", probe, [rows[probe]]), ("restoreAll", None, rows)):
        checks[name] = archive.sample(lambda: archive.restore(db, target, mark), archive.digest(wanted), repeats, True)
    return checks


def snapshot_and_retry(open_pg, rows):
    first, second = rows[:2]
    fact_sql = archive.statements("postgres")[0]
    with open_pg() as main:
        reset(main)
        main.execute("begin")
        transfer(main, archive.flatten([first]), "copy", "postgres")
        main.execute("commit")
        check(main.execute(fact_sql).fetchall(), "read fixture missing")
        with open_pg() as reader:
            reader.execute("begin isolation level repeatable read")
            old = reader.execute(fact_sql).fetchall()
            digest = archive.digest([second])

            def stage(db):
                new = db.execute("insert into ledger values (1,%s) on conflict do nothing returning id",
                                 (digest,)).fetchone()
                if new:
                    transfer(db, archive.flatten([second]), "copy", "postgres")
                else:
                    check(db.execute("select digest from ledger where id=1").fetchone()[0] == digest,
                          "conflicting batch hash")
                return bool(new)

            staged = main.execute("select pg_current_wal_insert_lsn()").fetchone()[0]
            main.execute("begin")
            check(stage(main), "new batch must stage")
            observed, overlapping_read = archive.measure(lambda: reader.execute(fact_sql).fetchall())
            check(observed == old, "reader saw uncommitted facts")

            retry_ready = Event()
            retry_pid = []

            def retry():
                with open_pg() as other:
                    other.execute("begin")
                    retry_pid.append(other.info.backend_pid)
                    retry_ready.set()
                    result, duration = archive.measure(lambda: stage(other))
                    other.execute("commit")
                    return result, duration

            with ThreadPoolExecutor(max_workers=1) as pool:
                future = pool.submit(retry)
                try:
                    check(retry_ready.wait(5), "duplicate attempt did not start")
                    deadline = time.monotonic() + 5
                    while True:
                        blockers = main.execute("select pg_blocking_pids(%s)", (retry_pid[0],)).fetchone()[0]
                        if main.info.backend_pid in blockers:
                            break
                        check(time.monotonic() < deadline and not future.done(), "duplicate did not wait for winner")
                        time.sleep(0.002)
                finally:
                    main.execute("commit")
                repeated, retry_ms = future.result()
            check(not repeated, "retry inserted twice")
            check(reader.execute(fact_sql).fetchall() == old, "snapshot changed before commit")
            reader.execute("commit")
            check(len(reader.execute(fact_sql).fetchall()) == 2, "new snapshot missed committed batch")
            after = main.execute("select pg_current_wal_insert_lsn()").fetchone()[0]
            wal = int(main.execute("select pg_wal_lsn_diff(%s,%s)", (after, staged)).fetchone()[0])

        main.execute("begin")
        main.execute("insert into ledger values (2,'rolled back')")
        main.execute("update battles set payload='{}' where id=0")
        main.execute("rollback")
        check(main.execute("select id from ledger order by id").fetchall() == [(1,)], "ROLLBACK leaked ledger")
        check(archive.restore(main, 0, "%s") == [first], "ROLLBACK leaked trace changes")
        # Terminate a private research backend with an uncommitted write. This is not a
        # postmaster/power failure and must not be presented as a durability measurement.
        # A terminated session cannot perform psycopg's context-exit COMMIT.
        with closing(open_pg()) as victim:
            pid = victim.info.backend_pid
            victim.execute("begin")
            victim.execute("insert into ledger values (2,'uncommitted')")
            victim.execute("update battles set payload='{}' where id=0")
            check(main.execute("select pg_terminate_backend(%s,5000)", (pid,)).fetchone()[0],
                  "backend did not terminate")
        restored, ms = archive.measure(lambda: archive.restore(main, None, "%s"))
        check(restored == [first, second], "trace mismatch after abort")
        check(main.execute("select id from ledger order by id").fetchall() == [(1,)], "abort leaked ledger")
        return {"overlappingReadMs": overlapping_read, "duplicateAttemptMs": retry_ms,
                "walInsertBytes": wal, "readSnapshotHeld": True, "duplicateApplied": False,
                "duplicateWaitVerified": True, "rollbackVerified": True,
                "backendAbortVerified": True, "postAbortRestoreMs": ms,
                "postAbortTraceSha256": archive.digest(restored)}


def main():
    options = argparse.ArgumentParser(description=__doc__)
    options.add_argument("dataset", type=Path)
    options.add_argument("scratch", type=Path, help="new directory for disposable archives")
    options.add_argument("--repeats", type=int, default=3, choices=range(2, 11))
    server_mode = options.add_mutually_exclusive_group()
    server_mode.add_argument("--sqlite-only", action="store_true", help="run comparand without starting PostgreSQL")
    server_mode.add_argument("--postgres-local-tcp-port", type=int, help="port of a disposable 127.0.0.1 cluster")
    options.add_argument("--postgres-db", help="dedicated research database for TCP")
    options.add_argument("--postgres-user", help="database role for TCP (password from libpq, not the command line)")
    args = options.parse_args()
    if args.postgres_local_tcp_port is not None:
        if not (1 <= args.postgres_local_tcp_port <= 65535 and args.postgres_db and args.postgres_user):
            options.error("TCP requires a valid port, --postgres-db and --postgres-user")
    elif args.postgres_db or args.postgres_user:
        options.error("--postgres-db and --postgres-user require --postgres-local-tcp-port")
    args.scratch.mkdir(parents=True)
    raw = (args.dataset / "battles.jsonl").read_bytes()
    rows = [json.loads(line) for line in raw.splitlines()]
    facts = [archive.battle_facts(row) for row in rows]
    check(len(rows) >= 2 and [x["id"] for x in rows] == list(range(len(rows))), "invalid DB01 IDs")
    check(facts == [json.loads(line) for line in (args.dataset / "expected.jsonl").read_bytes().splitlines()],
          "DB01 F# expected facts mismatch")
    tables = archive.flatten(rows)
    widths = list(dict.fromkeys((1, 8, len(rows))))
    chunks = {str(width): [archive.flatten(rows[i:i + width]) for i in range(0, len(rows), width)]
              for width in widths}
    result = {"environment": {"python": platform.python_version(), "os": platform.platform(),
                              "logicalCpus": os.cpu_count(), "sqlite": sqlite3.sqlite_version},
              "dataset": {"sha256": hashlib.sha256(raw).hexdigest(), "battles": len(rows),
                          "events": len(tables[2]), "engine": rows[0]["engine"], "content": rows[0]["content"]},
              "repeats": args.repeats, "engines": {}}

    def run(db, name, modes):
        case = {"load": {}}
        for mode in modes:
            case["load"][mode] = {}
            for width, dataset in chunks.items():
                trials = []
                for _ in range(args.repeats):
                    reset(db)
                    trials.append(ingest(db, dataset, mode, name))
                    check(archive.restore(db, None, "%s" if name == "postgres" else "?") == rows,
                          "load replay mismatch")
                case["load"][mode][width] = trials
        case["queries"] = query_suite(db, rows, facts, tables, name, args.repeats)
        return case

    with closing(sqlite3.connect(args.scratch / "sqlite.db", isolation_level=None)) as db:
        db.execute("pragma foreign_keys=on")
        check(db.execute("pragma journal_mode=wal").fetchone()[0] == "wal", "WAL unavailable")
        db.execute("pragma synchronous=full")
        result["engines"]["sqlite"] = run(db, "sqlite", ("insert",))
        db.execute("pragma wal_checkpoint(truncate)")
    result["engines"]["sqlite"]["fileBytes"] = (args.scratch / "sqlite.db").stat().st_size

    if not args.sqlite_only:
        import psycopg

        server = None
        try:
            defaults = {"autocommit": True, "prepare_threshold": None, "connect_timeout": 5}
            if args.postgres_local_tcp_port is not None:
                connect = lambda: psycopg.connect(
                    host="127.0.0.1", hostaddr="127.0.0.1", port=args.postgres_local_tcp_port,
                    dbname=args.postgres_db, user=args.postgres_user, **defaults)
                result["environment"]["postgresTransport"] = "loopback-tcp"
            else:
                import pgserver

                try:
                    server = pgserver.get_server(args.scratch.resolve() / "postgres")
                except OSError as error:
                    result["postgresUnavailable"] = {"stage": "local server startup",
                                                     "reason": type(error).__name__, "errno": error.errno}
                    print(json.dumps(result, ensure_ascii=False, indent=2))
                    return 2
                uri = server.get_uri()
                if not Path(psycopg.conninfo.conninfo_to_dict(uri).get("host", "")).is_absolute():
                    raise ValueError("expected a private local Unix socket")
                connect = lambda: psycopg.connect(uri, **defaults)
                result["environment"]["postgresTransport"] = "private-unix"
            with isolated_postgres(connect) as opener:
                with opener() as db:
                    result["environment"]["postgres"] = db.execute("select version()").fetchone()[0]
                    result["environment"]["postgresSettings"] = {
                        key: db.execute("show " + key).fetchone()[0]
                        for key in ("fsync", "synchronous_commit", "shared_buffers", "full_page_writes",
                                    "wal_level", "max_wal_size", "work_mem", "jit",
                                    "server_encoding", "default_transaction_isolation")
                    }
                    result["environment"]["postgresSettings"]["collation"] = db.execute(
                        "select datcollate from pg_database where datname=current_database()").fetchone()[0]
                    pg = run(db, "postgres", ("insert", "copy"))
                    pg["relations"] = {name: db.execute(
                        "select pg_relation_size(%s::regclass),pg_indexes_size(%s::regclass),"
                        "pg_total_relation_size(%s::regclass)", (name, name, name)).fetchone()
                        for name in ("battles", "frames", "events", "battle_facts")}
                    result["engines"]["postgres"] = pg
                pg["transactions"] = snapshot_and_retry(opener, rows)
        finally:
            if server is not None:
                server.cleanup()
    print(json.dumps(result, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    raise SystemExit(main())
