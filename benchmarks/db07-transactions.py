#!/usr/bin/env python3
"""Research only: transaction/coherence/recovery costs for DB01 Runtime archives."""
import argparse
from concurrent.futures import ThreadPoolExecutor
from contextlib import closing
import importlib.util
import json
import multiprocessing as mp
from pathlib import Path
import platform
import sqlite3
import tempfile
import time

spec = importlib.util.spec_from_file_location("db06", Path(__file__).with_name("db06-storage.py"))
db06 = importlib.util.module_from_spec(spec)
spec.loader.exec_module(db06)

SUMMARY = "select battle,count(*),coalesce(sum(hp_lost),0) from events"
BAT = "select id,count(e.seq),coalesce(sum(e.hp_lost),0) from battles left join events e on e.battle=id"
POINT = BAT + " where id=? group by id"
SCAN = BAT + " group by id order by id"


def ensure(condition, message):
    if not condition:
        raise AssertionError(message)


def now():
    return time.perf_counter()


def elapsed(t):
    return round(1_000 * (now() - t), 5)


def byte_sizes(path):
    sizes = {}
    for suffix in ("", "-wal", "-shm", "-journal", ".wal"):
        try:
            sizes[suffix or "db"] = Path(f"{path}{suffix}").stat().st_size
        except FileNotFoundError:
            # SQLite may remove the rollback journal between reader samples.
            sizes[suffix or "db"] = 0
    return sizes


def connect(path, engine):
    if engine == "duckdb":
        import duckdb
        return duckdb.connect(str(path), config={"threads": "1"})
    db = sqlite3.connect(path, isolation_level=None, timeout=.010)
    db.execute("pragma foreign_keys=on")
    db.execute("pragma synchronous=full")
    db.execute("pragma wal_autocheckpoint=0")
    return db


def init(db, engine, summary):
    if engine != "duckdb":
        ensure(db.execute(f"pragma journal_mode={engine}").fetchone()[0] == engine,
               "requested journal mode unavailable")
    for name, columns, _ in db06.SCHEMA:
        db.execute(f"create table {name} ({columns})")
    db.execute("create table ledger (id text primary key, digest text not null)")
    db.execute("create table account (id text primary key, version integer not null, payload text not null)")
    if summary:
        db.execute("create table summaries (battle integer primary key references battles,"
                   " n integer not null, hp bigint not null)")


def prep(rows, width):
    batches = []
    for start in range(0, len(rows), width):
        chunk = rows[start:start + width]
        batches.append((str(start), db06.digest(chunk), db06.flatten(chunk)))
    return batches


def stage(db, batch, summary):
    key, digest, tables = batch
    old = db.execute("select digest from ledger where id=?", (key,)).fetchone()
    if old:
        if old[0] != digest:
            raise ValueError("request ID already used for different input")
        return False
    db.execute("insert into ledger values (?,?)", (key, digest))
    for (name, _, n), rows in zip(db06.SCHEMA, tables, strict=True):
        db.executemany(f"insert into {name} values ({','.join('?' * n)})", rows)
    if summary:
        ids = [row[0] for row in tables[0]]
        db.execute(f"insert into summaries {SUMMARY} where battle between ? and ? group by battle",
                   (min(ids), max(ids)))
    return True


def locked(exc):
    return (getattr(exc, "sqlite_errorcode", 0) & 255) in (sqlite3.SQLITE_BUSY, sqlite3.SQLITE_LOCKED)


def write(db, engine, batch, summary):
    waits, t, errors = [], now(), 0
    for _ in range(200):
        step = now()
        try:
            db.execute("begin transaction" if engine == "duckdb" else "begin immediate")
            issued = stage(db, batch, summary)
            commit = now()
            db.execute("commit")
            return {"batch": batch[0], "transactionMs": elapsed(t), "commitMs": elapsed(commit),
                    "lockAttemptsMs": waits, "retries": errors, "issued": issued}
        except sqlite3.OperationalError as exc:
            if db.in_transaction:
                db.rollback()
            if not locked(exc):
                raise
            waits.append(elapsed(step))
            errors += 1
            time.sleep(.002)
    raise RuntimeError("SQLite retry budget exhausted")


def lead(db, expected, probe, summary):
    # Explicit snapshot for multi-statement reader. A reader must not observe a battle's
    # ledger/payload earlier than its events or materialized damage.
    db.execute("begin transaction")
    point = db.execute(POINT, (probe,)).fetchone()
    scan = db.execute(SCAN).fetchall()
    materialized = db.execute("select * from summaries order by battle").fetchall() if summary else scan
    db.execute("commit")
    ensure(all(expected[row[0]] == row for row in scan), "visible facts incomplete")
    ensure(point == next((row for row in scan if row[0] == probe), None), "non-repeatable snapshot")
    ensure(scan == materialized, "facts and summary were not committed atomically")
    return len(scan)


def facts(rows):
    out = {}
    for row in rows:
        count = sum(len(frame["events"]) for frame in row["frames"])
        out[row["id"]] = (row["id"], count, db06.battle_facts(row)["modeled"])
    return out


def data_check(db, rows, expected, summary):
    scan = db.execute(SCAN).fetchall()
    ensure(scan == list(expected.values()), "wrong final counts or grouping")
    ensure(not summary or scan == db.execute("select * from summaries order by battle").fetchall(),
           "materialized summary mismatch")
    restored = db06.restore(db, None, "?")
    actual = db06.digest(restored)
    ensure(actual == db06.digest(rows), "full trace digest mismatch")
    return {"battles": len(scan), "events": sum(r[1] for r in scan), "sha256": actual}


def writer(path, engine, batches, summary, ready, go, result):
    try:
        with closing(connect(path, engine)) as db:
            ready.put(True)
            if not go.wait(30):
                raise TimeoutError("writer start timed out")
            measurements = [write(db, engine, batch, summary) for batch in batches]
            result.put((measurements, now(), None))
    except Exception as exc:
        result.put((None, None, repr(exc)))


def concurrent_run(path, engine, batches, rows, topology, num_writers, summary):
    ctx = mp.get_context("spawn")
    if topology == "process":
        ensure(engine != "duckdb", "DuckDB multiple processes writing one database is not supported")
        from contextlib import nullcontext
        manager = nullcontext()
        ready, go, result = ctx.Queue(), ctx.Event(), ctx.Queue()
    else:
        from queue import Queue
        from threading import Event
        ready, go, result = Queue(), Event(), Queue()
        manager = ThreadPoolExecutor(max_workers=num_writers)

    expected = facts(rows)
    commits, reads, finishes = [], [], []
    with manager as pool, closing(connect(path, engine)) as db:
        init(db, engine, summary)
        participants = []
        for index in range(num_writers):
            args = (path, engine, batches[index::num_writers], summary, ready, go, result)
            if topology == "process":
                p = ctx.Process(target=writer, args=args, daemon=True)
                p.start()
                participants.append(p)
            else:
                participants.append(pool.submit(writer, *args))
        try:
            for _ in participants:
                ready.get(timeout=30)
            start = now()
            go.set()
            peak = byte_sizes(path)
            while len(commits) < num_writers:
                t = now()
                try:
                    visible = lead(db, expected, rows[0]["id"], summary)
                    reads.append({"ms": elapsed(t), "visible": visible})
                except sqlite3.OperationalError as exc:
                    if db.in_transaction:
                        db.rollback()
                    if not locked(exc):
                        raise
                    reads.append({"ms": elapsed(t), "busy": True})
                for mode, size in byte_sizes(path).items():
                    peak[mode] = max(peak[mode], size)
                while len(commits) < num_writers:
                    from queue import Empty
                    try:
                        measurements, finished, error = result.get_nowait()
                    except Empty:
                        break
                    ensure(error is None, error)
                    commits.append(measurements)
                    finishes.append(finished)
                if elapsed(start) > 120_000:
                    raise TimeoutError("concurrency benchmark exceeded 120 seconds")
                time.sleep(.001)
            wall_ms = round(1_000 * (max(finishes) - start), 5)
            verified = data_check(db, rows, expected, summary)
        finally:
            go.set()
            if topology == "process":
                for p in participants:
                    p.join(5)
                    if p.is_alive():
                        p.kill()
                        p.join()
    return {"engine": engine, "topology": topology, "writers": num_writers,
            "materialized": summary, "width": len(batches[0][2][0]), "wallMs": wall_ms,
            "battlesPerSecond": round(1_000 * len(rows) / wall_ms, 3),
            "commits": [item for worker in commits for item in worker], "reads": reads,
            "peakObservedBytes": peak, "closedBytes": byte_sizes(path), "verified": verified}


def crash_child(path, engine, batch, phase, ready):
    with closing(connect(path, engine)) as db:
        db.execute("pragma cache_size=8")
        db.execute("begin immediate")
        stage(db, batch, True)
        if phase == "committed":
            db.execute("commit")
        ready.set()
        time.sleep(60)  # Parent explicitly kills instead of a cooperative close.


def recovery(path, engine, rows, phase):
    chunks = prep(rows, 1)
    with closing(connect(path, engine)) as db:
        init(db, engine, True)
        write(db, engine, chunks[0], True)
    ctx = mp.get_context("spawn")
    ready = ctx.Event()
    proc = ctx.Process(target=crash_child, args=(path, engine, chunks[1], phase, ready))
    proc.start()
    try:
        ensure(ready.wait(15), "child did not reach crash barrier")
        before = byte_sizes(path)
    finally:
        proc.kill()
        proc.join(10)
    start = now()
    with closing(connect(path, engine)) as db:
        pre = rows[:(2 if phase == "committed" else 1)]
        verified_before = data_check(db, pre, facts(pre), True)
        reopen_ms = elapsed(start)
        replay = write(db, engine, chunks[1], True)
        ensure(replay["issued"] == (phase != "committed"), "wrong retry disposition after kill")
        verified_after = data_check(db, rows[:2], facts(rows[:2]), True)
    return {"engine": engine, "phase": phase, "beforeKillBytes": before,
            "killExitCode": proc.exitcode, "openAndVerifyMs": reopen_ms,
            "beforeRetry": verified_before, "afterRetry": verified_after, "retry": replay}


def synthetic_account(db, request, player, old, new, payload):
    key = f"account:{request}"
    request_digest = db06.digest((player, old, new, payload))
    known = db.execute("select digest from ledger where id=?", (key,)).fetchone()
    if known:
        if known[0] != request_digest:
            raise ValueError("account request ID already used")
        return "duplicate"
    if new != old + 1:
        raise ValueError("non-consecutive version")
    actual = db.execute("select version from account where id=?", (player,)).fetchone()
    if actual is None or actual[0] != old:
        raise ValueError("current version conflict or missing base")
    db.execute("update account set version=?,payload=? where id=? and version=?",
               (new, db06.compact(payload), player, old))
    db.execute("insert into ledger values (?,?)", (key, request_digest))
    return "applied"


def faults(path, rows):
    batches = prep(rows[:2], 1)
    with closing(connect(path, "wal")) as db:
        init(db, "wal", True)
        write(db, "wal", batches[0], True)
        ensure(not write(db, "wal", batches[0], True)["issued"], "duplicate inserted")
        try:
            write(db, "wal", (batches[0][0], batches[1][1], batches[1][2]), True)
        except ValueError:
            db.rollback()
        else:
            raise AssertionError("mismatched duplicate accepted")
        db.execute("begin immediate")
        stage(db, batches[1], True)
        # Inject a PK violation after both facts and summary were staged.
        try:
            db.execute("insert into ledger values (?,?)", batches[0][:2])
        except sqlite3.IntegrityError:
            db.rollback()
        else:
            raise AssertionError("expected injected failure")
        rolled_back = data_check(db, rows[:1], facts(rows[:1]), True)
        ensure(write(db, "wal", batches[1], True)["issued"], "retry not applied")
        ensure(not write(db, "wal", batches[1], True)["issued"], "repeated retry not ignored")
        replayed = data_check(db, rows[:2], facts(rows[:2]), True)

        db.execute("insert into account values ('synthetic',0,'{}')")
        account_attempts = []
        for request, old, new, payload, expected in (
            ("a", 0, 1, {"attack": 101}, "applied"),
            ("a", 0, 1, {"attack": 101}, "duplicate"),
            ("a", 0, 1, {"attack": 999}, "rejected"),
            ("b", 0, 1, {"attack": 102}, "rejected"),
            ("c", 1, 3, {"attack": 103}, "rejected"),
            ("d", 2, 3, {"attack": 103}, "rejected"),
            ("b", 1, 2, {"attack": 102}, "applied"),
        ):
            db.execute("begin immediate")
            try:
                actual = synthetic_account(db, request, "synthetic", old, new, payload)
                db.commit()
            except ValueError:
                db.rollback()
                actual = "rejected"
            ensure(actual == expected, f"account update: wanted {expected}, got {actual}")
            account_attempts.append((request, old, new, actual))
        account = db.execute("select * from account").fetchall()
        ensure(account == [("synthetic", 2, '{"attack":102}')], "wrong final account")
        ensure(db.execute("select count(*) from ledger where id like 'account:%'").fetchone()[0] == 2,
               "wrong account ledger count")
        return {"rollback": rolled_back, "retried": replayed, "accountAttempts": account_attempts,
                "accountRows": len(account), "accountSha256": db06.digest(account)}



def snapshot(path, engine, rows):
    base, addition = prep(rows[:2], 1)
    with closing(connect(path, engine)) as reader, closing(connect(path, engine)) as writer_db:
        init(reader, engine, True)
        write(writer_db, engine, base, True)
        reader.execute("begin transaction")
        before = reader.execute(SCAN).fetchall()
        writer_db.execute("begin transaction" if engine == "duckdb" else "begin immediate")
        stage(writer_db, addition, True)
        t = now()
        try:
            writer_db.execute("commit")
            blocked = False
        except sqlite3.OperationalError as exc:
            if not locked(exc):
                raise
            blocked = True
        ms = elapsed(t)
        ensure(blocked == (engine == "delete"), "unexpected write isolation")
        ensure(reader.execute(SCAN).fetchall() == before, "reader lost the original snapshot")
        reader.execute("commit")
        if blocked:
            writer_db.execute("commit")
        after = data_check(reader, rows[:2], facts(rows[:2]), True)
        conflict = None
        if engine == "duckdb":
            reader.execute("insert into account values ('synthetic',0,'{}')")
            reader.execute("begin transaction")
            writer_db.execute("begin transaction")
            reader.execute("update account set version=1 where id='synthetic'")
            import duckdb
            try:
                writer_db.execute("update account set version=2 where id='synthetic'")
            except duckdb.TransactionException:
                conflict = True
                writer_db.execute("rollback")
            else:
                raise AssertionError("same-row write conflict unexpectedly succeeded")
            reader.execute("commit")
            ensure(writer_db.execute("select version from account").fetchone()[0] == 1,
                   "wrong winning row after conflict")
        return {"engine": engine, "commitWithReaderBlocked": blocked, "firstCommitAttemptMs": ms,
                "readerSnapshotBattles": len(before), "newSnapshot": after, "sameRowConflict": conflict}


def run():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("dataset", type=Path)
    p.add_argument("--trials", type=int, default=3)
    p.add_argument("--duckdb", action="store_true", help="Measure same-process DuckDB writers (32 battles max)")
    p.add_argument("--output", type=Path, required=True, help="New JSON path")
    args = p.parse_args()
    ensure(args.trials >= 1, "at least one trial is required")
    rows = sorted((json.loads(line) for line in (args.dataset / "battles.jsonl").read_text().splitlines()),
                  key=lambda row: row["id"])
    original = {x["id"]: x for x in map(json.loads, (args.dataset / "expected.jsonl").read_text().splitlines())}
    ensure(len(rows) >= 2 and len(rows) == len(original), "need two unique DB01 input rows or more")
    for row in rows:
        ensure(db06.battle_facts(row) == original[row["id"]], "F# expected facts and Python disagree")
    ensure(len({row["id"] for row in rows}) == len(rows), "duplicate battle IDs")
    out = {"environment": {"os": platform.platform(), "python": platform.python_version(),
                           "sqlite": sqlite3.sqlite_version, "duckdb": None},
           "battles": len(rows), "rowsSha256": db06.digest(rows),
           "cases": [], "crash": [], "snapshots": [], "faultChecks": None}
    if args.duckdb:
        import duckdb
        out["environment"]["duckdb"] = duckdb.__version__
    with tempfile.TemporaryDirectory(prefix="battlelab-db07-", dir=args.output.parent) as folder:
        folder = Path(folder)
        for trial in range(args.trials):
            modes = [(engine, topology, writers, summary, width, rows)
                     for engine in ("delete", "wal") for topology, writers, summary, width in (
                         ("thread", 1, False, 1), ("thread", 1, False, 8),
                         ("thread", 1, False, len(rows)), ("thread", 1, True, 8),
                         ("thread", 2, True, 8), ("process", 2, True, 8))]
            if args.duckdb:
                modes.extend(("duckdb", "thread", writers, True, 8, rows[:32]) for writers in (1, 2))
            # Reverse every other trial, to avoid consistently granting first-run cache state to one mode.
            if trial % 2:
                modes.reverse()
            for idx, (engine, topology, writers, summary, width, sample) in enumerate(modes):
                item = concurrent_run(folder / f"{trial}-{idx}.db", engine, prep(sample, width), sample,
                                      topology, writers, summary)
                item["trial"] = trial
                out["cases"].append(item)
                (folder / f"{trial}-{idx}.db").unlink()
        for engine in ("delete", "wal"):
            for phase in ("pending", "committed"):
                out["crash"].append(recovery(folder / f"crash-{engine}-{phase}.db", engine, rows, phase))
        for engine in ("delete", "wal") + (("duckdb",) if args.duckdb else ()):
            out["snapshots"].append(snapshot(folder / f"snapshot-{engine}.db", engine, rows))
        out["faultChecks"] = faults(folder / "faults.db", rows)
    with args.output.open("x") as stream:
        # Line boundaries preserve reviewable per-case raw samples without huge Git blobs.
        stream.write("{\n")
        for key, value in out.items():
            text = ("[\n" + ",\n".join(db06.compact(run) for run in value) + "\n]") if isinstance(value, list) else db06.compact(value)
            stream.write(f"{json.dumps(key)}:{text}" + (",\n" if key != "faultChecks" else "\n"))
        stream.write("}")
        stream.write("\n")


if __name__ == "__main__":
    run()
