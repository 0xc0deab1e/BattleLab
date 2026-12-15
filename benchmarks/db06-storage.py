#!/usr/bin/env python3
"""Bounded DB01 storage comparison. Input is the existing deterministic Runtime generator output."""

import argparse
import gzip
import hashlib
import json
import os
import platform
from pathlib import Path
import sqlite3
import statistics
import time


def compact(value):
    return json.dumps(value, separators=(",", ":"), ensure_ascii=False)


def digest(value):
    return hashlib.sha256(
        json.dumps(value, sort_keys=True, separators=(",", ":"), ensure_ascii=False).encode()
    ).hexdigest()


def measure(call):
    start = time.perf_counter_ns()
    value = call()
    return value, (time.perf_counter_ns() - start) / 1e6


def battle_facts(row):
    events = [event for frame in row["frames"] for event in frame["events"]]
    death = next((index for index, event in enumerate(events) if event["kind"] == "died"), -1)
    actions = [event["data"]["action"] for event in events if event["kind"] == "skill_used"]
    modeled = sum(event["data"]["hpLost"] for event in events if event["kind"] == "damage_resolved")
    unknown = sum(event["kind"] == "unquantified_attack_hit" for event in events)
    return {
        "id": row["id"],
        "won": int(row["won"]),
        "modeled": modeled,
        "unknown": unknown,
        "strike": sum(action["skillId"] == "strike" for action in actions),
        "probe": sum(action["skillId"] == "probe" for action in actions),
        "order": ",".join(action["actorId"] for action in actions),
        "firstDeath": death,
        "path": None if death < 0 else ",".join(event["data"]["action"]["actorId"]
                                               for event in events[:death + 1] if event["kind"] == "skill_used"),
        "total": modeled if unknown == 0 else None,
    }


def status_count(row):
    # This dataset has no intentional status effects. Preserve the observed count as a conditional
    # dimension rather than injecting fabricated effects into the measured Runtime data.
    return sum(len(unit["statuses"]) for unit in row["frames"][-1]["state"]["units"])


def contextual(rows, facts):
    grouped = {}
    for row, fact in zip(rows, facts, strict=True):
        statuses = status_count(row)
        bucket = grouped.setdefault((row["roster"], row["policy"], statuses), [0, 0, 0, 0, 0])
        for i, value in enumerate((1, fact["won"], fact["modeled"], fact["probe"], int(fact["total"] is None))):
            bucket[i] += value
    return [(*key, *values) for key, values in sorted(grouped.items())]


def event_order(row):
    return list(enumerate(event["kind"] for frame in row["frames"] for event in frame["events"]))


SCHEMA = (
    ("battles", "id integer primary key, won integer not null, roster integer not null, "
                "policy text not null, statuses integer not null, payload text not null", 6),
    ("frames", "battle integer not null references battles, frame integer not null, payload text not null, "
               "primary key(battle,frame)", 3),
    ("events", "battle integer not null, seq integer not null, frame integer not null, kind text not null, "
               "actor text, skill text, hp_lost integer, payload text not null, primary key(battle,seq), "
               "foreign key(battle,frame) references frames(battle,frame)", 8),
)
INDEXES = ("create index events_by_frame on events(battle,frame,seq)",
           "create index battles_by_context on battles(roster,policy,statuses)")
FACT_KEYS = ("id", "won", "modeled", "unknown", "strike", "probe", "order", "firstDeath", "path", "total")


def flatten(rows):
    battles, frames, events = [], [], []
    for row in rows:
        battles.append((row["id"], int(row["won"]), row["roster"], row["policy"], status_count(row),
                        compact({key: value for key, value in row.items() if key != "frames"})))
        seq = 0
        for index, frame in enumerate(row["frames"]):
            frames.append((row["id"], index, compact({key: value for key, value in frame.items() if key != "events"})))
            for event in frame["events"]:
                action = event["data"]["action"] if event["kind"] == "skill_used" else {}
                hp = event["data"]["hpLost"] if event["kind"] == "damage_resolved" else None
                events.append((row["id"], seq, index, event["kind"], action.get("actorId"),
                               action.get("skillId"), hp, compact(event)))
                seq += 1
    return battles, frames, events


def statements(engine):
    concat = "group_concat" if engine == "sqlite" else "string_agg"
    per_battle = f"""
    with deaths as (
      select battle, min(seq) as first_death from events where kind='died' group by battle
    ), facts as (
      select b.id, b.won, coalesce(sum(e.hp_lost),0) as modeled,
        sum(case when e.kind='unquantified_attack_hit' then 1 else 0 end) as unknown,
        sum(case when e.skill='strike' then 1 else 0 end) as strike,
        sum(case when e.skill='probe' then 1 else 0 end) as probe,
        coalesce({concat}(e.actor,',' order by e.seq),'') as action_order,
        coalesce(d.first_death,-1) as first_death,
        case when d.first_death is not null then
          coalesce({concat}(case when e.seq<=d.first_death then e.actor end,',' order by e.seq),'')
        end as path
      from battles b left join events e on b.id=e.battle left join deaths d on b.id=d.battle
      group by b.id,b.won,d.first_death
    ) select *,case when unknown=0 then modeled end as total from facts order by id
    """
    # PostgreSQL SUM(bigint) yields NUMERIC; our bounded fixtures fit signed bigint.
    grouped_sums = ("cast(sum(f.modeled) as bigint),cast(sum(f.probe) as bigint)"
                    if engine == "postgres" else "sum(f.modeled),sum(f.probe)")
    grouped = f"""
    with f as ({per_battle})
    select b.roster,b.policy,b.statuses,count(*),sum(f.won),{grouped_sums},
      sum(case when f.total is null then 1 else 0 end)
    from f join battles b on b.id=f.id group by b.roster,b.policy,b.statuses order by b.roster,b.policy,b.statuses
    """
    return per_battle, grouped


def restore(db, key, binding):
    clause = lambda column: "" if key is None else f" where {column}={binding}"
    args = () if key is None else (key,)
    read = lambda prefix, column, order: db.execute(prefix + clause(column) + " order by " + order, args).fetchall()
    out = {i: {**json.loads(payload), "frames": []}
           for i, payload in read("select id,payload from battles", "id", "id")}
    for i, _, payload in read("select battle,frame,payload from frames", "battle", "battle,frame"):
        out[i]["frames"].append({**json.loads(payload), "events": []})
    for i, frame, payload in read("select battle,frame,payload from events", "battle", "battle,seq"):
        out[i]["frames"][frame]["events"].append(json.loads(payload))
    return list(out.values())


def analysis_inputs(rows):
    return [{key: row[key] for key in ("id", "seed", "engine", "content", "input", "actions")} for row in rows]


def sql_suite(db, engine, probe_id):
    binding = "%s" if engine == "postgres" else "?"
    f, g = statements(engine)
    return {
        "perBattle": lambda: [dict(zip(FACT_KEYS, row, strict=True)) for row in db.execute(f).fetchall()],
        "conditional": lambda: db.execute(g).fetchall(),
        "orderedEvents": lambda: db.execute(f"select seq,kind from events where battle={binding} order by seq",
                                            (probe_id,)).fetchall(),
        "analysisInputs": lambda: analysis_inputs(json.loads(row[0]) for row in
                     db.execute("select payload from battles order by id").fetchall()),
        "restoreOne": lambda: restore(db, probe_id, binding),
        "restoreAll": lambda: restore(db, None, binding),
    }


def sample(query, expected, repetitions, warmup):
    millis = []
    for index in range(repetitions + int(warmup)):
        result, elapsed = measure(query)
        if digest(result) != expected:
            raise AssertionError(f"Mismatched result: expected {expected}, got {digest(result)}")
        if index >= int(warmup):
            millis.append(round(elapsed, 4))
    return {"ms": millis, "medianMs": round(statistics.median(millis), 4)}


def load_tables(db, engine, values, workdir):
    binding = "%s" if engine == "postgres" else "?"
    if engine != "postgres":
        db.execute("begin")
    for name, schema, _ in SCHEMA:
        db.execute(f"create table {name}({schema})")
    for (name, _, fields), table in zip(SCHEMA, values, strict=True):
        sql = f"insert into {name} values ({','.join([binding] * fields)})"
        if engine == "postgres":
            with db.cursor() as cursor:
                with cursor.copy(f"copy {name} from stdin") as copy:
                    for row in table:
                        copy.write_row(row)
        elif engine == "duckdb":
            # The DB01 bulk staging route, but into tables with explicit PK/FK constraints.
            fields = {"battles": ("id", "won", "roster", "policy", "statuses", "payload"),
                      "frames": ("battle", "frame", "payload"),
                      "events": ("battle", "seq", "frame", "kind", "actor", "skill", "hp_lost", "payload")}[name]
            text_fields = {"policy", "payload", "kind", "actor", "skill"}
            staging = workdir / f"{name}.jsonl"
            with staging.open("w", encoding="utf-8") as writer:
                for row in table:
                    writer.write(compact(dict(zip(fields, row, strict=True))) + "\n")
            columns = "{" + ",".join(f"'{key}':'{'VARCHAR' if key in text_fields else 'INTEGER'}'" for key in fields) + "}"
            try:
                db.execute(f"insert into {name} select * from read_ndjson({sql_literal(staging)},columns={columns})")
            finally:
                staging.unlink()
        else:
            db.executemany(sql, table)
    db.commit()


def sql_literal(path):
    return "'" + str(path.resolve()).replace("'", "''") + "'"



def emit(result):
    # Process lifetime high-water mark, not an engine-specific allocation or server metric.
    try:
        import resource
    except ImportError:
        result["processPeakRssBytes"] = None
    else:
        scale = 1 if platform.system() == "Darwin" else 1024
        result["processPeakRssBytes"] = resource.getrusage(resource.RUSAGE_SELF).ru_maxrss * scale
    print(json.dumps(result, ensure_ascii=False, indent=2))

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("dataset", type=Path, help="existing DB01 generator output directory")
    parser.add_argument("scratch", type=Path, help="new directory for ephemeral benchmark archives")
    parser.add_argument("--repetitions", type=int, default=3)
    parser.add_argument("--postgres-local", action="store_true", help="start bundled pgserver in scratch")
    args = parser.parse_args()
    if not 2 <= args.repetitions <= 20:
        parser.error("repetitions must be 2..20")
    args.scratch.mkdir(parents=True)
    source = args.dataset / "battles.jsonl"
    read_json = lambda: [json.loads(line) for line in source.read_bytes().splitlines()]
    rows, parse_ms = measure(read_json)
    if not rows:
        raise ValueError("empty DB01 dataset")
    if [row["id"] for row in rows] != list(range(len(rows))):
        raise ValueError("expected contiguous DB01 battle IDs")
    known = [json.loads(line) for line in (args.dataset / "expected.jsonl").read_bytes().splitlines()]
    target = len(rows) // 2
    facts = [battle_facts(row) for row in rows]
    grouped, events = contextual(rows, facts), event_order(rows[target])
    if facts != known:
        raise AssertionError("DB01 F# facts mismatch")
    expected = {key: digest(value) for key, value in zip(
        ("perBattle", "conditional", "orderedEvents", "analysisInputs", "restoreOne", "restoreAll"),
        (facts, grouped, events, analysis_inputs(rows), [rows[target]], rows), strict=True)}
    values, encode_ms = measure(lambda: flatten(rows))
    result = {"battles": len(rows), "frames": len(values[1]), "events": len(values[2]),
              "rosters": {key: sum(row["roster"] == key for row in rows) for key in sorted({r["roster"] for r in rows})},
              "engine": rows[0]["engine"], "content": rows[0]["content"], "probeBattle": target,
              "hashes": expected, "inputParseMs": parse_ms, "rowEncodingMs": encode_ms,
              "environment": {"python": platform.python_version(), "system": platform.system(),
                              "release": platform.release(), "machine": platform.machine(),
                              "sqlite": sqlite3.sqlite_version, "logicalCpus": os.cpu_count()},
              "methods": {}, "unavailable": {}}
    rounds = args.repetitions
    methods = result["methods"]

    def check(name, opener, engine, bytes_, ingestion=None):
        db = opener()
        try:
            samples = {key: sample(query, expected[key], rounds, True)
                       for key, query in sql_suite(db, engine, target).items()}
        finally:
            db.close()
        methods[name] = {"bytes": bytes_, "ingestion": ingestion, "warmConnection": samples}
        # A new connection is not a cold OS page cache. Include connection/attach overhead.
        if name not in ("sqlite-memory", "duckdb-memory"):
            def fresh():
                db = opener()
                try:
                    return sql_suite(db, engine, target)["orderedEvents"]()
                finally:
                    db.close()
            methods[name]["newConnectionOrderedEvents"] = sample(fresh, expected["orderedEvents"], rounds, False)

    json_paths = {"json": source, "json-gzip": args.scratch / "battles.jsonl.gz"}
    _, zip_ms = measure(lambda: json_paths["json-gzip"].write_bytes(gzip.compress(source.read_bytes(), compresslevel=6, mtime=0)))
    for name, path in json_paths.items():
        read = (lambda: [json.loads(line) for line in gzip.decompress(path.read_bytes()).splitlines()]
                ) if name == "json-gzip" else read_json

        def grouped_query():
            parsed = read()
            return contextual(parsed, [battle_facts(row) for row in parsed])

        queries = {"perBattle": lambda: [battle_facts(row) for row in read()],
                   "conditional": grouped_query, "orderedEvents": lambda: event_order(read()[target]),
                   "analysisInputs": lambda: analysis_inputs(read())}

        methods[name] = {
            "bytes": path.stat().st_size, "ingestion": {"compressMs": zip_ms} if name == "json-gzip" else None,
            "readAndQuery": {key: sample(fn, expected[key], rounds, True) for key, fn in queries.items()},
            "readAndRestore": {key: sample(fn, expected[key], rounds, True)
                               for key, fn in (("restoreAll", read), ("restoreOne", lambda: [read()[target]]))},
        }

    methods["json-parsed-memory"] = {
        "bytes": None, "inputParseMs": parse_ms,
        "warmInput": {"perBattle": sample(lambda: [battle_facts(row) for row in rows], expected["perBattle"], rounds, True),
                      "orderedEvents": sample(lambda: event_order(rows[target]), expected["orderedEvents"], rounds, True)},
    }

    def sqlite(path):
        db = sqlite3.connect(path)
        db.execute("pragma foreign_keys=on")
        return db

    def ingest(name, opener, engine, path, index):
        loads = []
        indexes = []
        checkpoints = []
        for i in range(rounds):
            if path and path.exists():
                path.unlink()
            db = opener()
            try:
                # Load transaction and index build are measured separately.
                _, ms = measure(lambda: load_tables(db, engine, values, args.scratch))
                loads.append(round(ms, 4))
                if index:
                    def build_indexes():
                        for ddl in INDEXES:
                            db.execute(ddl)
                        db.commit()
                    _, ms = measure(build_indexes)
                    indexes.append(round(ms, 4))
                if engine == "duckdb" and path:
                    _, ms = measure(lambda: db.execute("checkpoint"))
                    checkpoints.append(round(ms, 4))
                if i == rounds - 1 and path is None:
                    # Retain the last in-memory database for the same query suite.
                    check(name, lambda: db, engine, None, {"loadMs": loads, "indexMs": indexes})
                    db = None
            finally:
                if db is not None:
                    db.close()
        if path:
            check(name, opener, engine, path.stat().st_size,
                  {"loadMs": loads, "indexMs": indexes, "checkpointMs": checkpoints})

    sqlite_path = args.scratch / "battle.sqlite"
    ingest("sqlite-disk", lambda: sqlite(sqlite_path), "sqlite", sqlite_path, True)
    ingest("sqlite-memory", lambda: sqlite(":memory:"), "sqlite", None, True)

    try:
        import duckdb
    except ImportError:
        result["unavailable"]["duckdb/parquet"] = "DuckDB Python package not installed"
    else:
        result["environment"]["duckdb"] = duckdb.__version__
        duck_path = args.scratch / "battle.duckdb"
        duck = lambda path: duckdb.connect(str(path), config={"threads": 1})
        ingest("duckdb-disk", lambda: duck(duck_path), "duckdb", duck_path, False)
        ingest("duckdb-memory", lambda: duck(":memory:"), "duckdb", None, False)
        for codec in ("uncompressed", "zstd"):
            source_db = duck(duck_path)
            files = {name: args.scratch / f"{codec}-{name}.parquet" for name, _, _ in SCHEMA}
            export_ms = []
            try:
                for _ in range(rounds):
                    def export():
                        for name, path in files.items():
                            source_db.execute(f"copy {name} to {sql_literal(path)} (format parquet, compression {codec})")
                    _, ms = measure(export)
                    export_ms.append(round(ms, 4))
            finally:
                source_db.close()

            def parquet():
                db = duck(":memory:")
                for name, path in files.items():
                    db.execute(f"create view {name} as select * from read_parquet({sql_literal(path)})")
                return db

            check("parquet-" + codec, parquet, "duckdb", sum(file.stat().st_size for file in files.values()),
                  {"exportFromDuckdbMs": export_ms})

    if args.postgres_local and platform.system() == "Windows":
        result["unavailable"]["postgres"] = "DB06 permits only Unix-socket PostgreSQL; Windows pgserver uses TCP"
    elif args.postgres_local:
        try:
            import pgserver
            import psycopg
        except ImportError:
            result["unavailable"]["postgres"] = "pgserver/psycopg not installed"
        else:
            # Only a local Unix socket, private scratch cluster, no external DSN or real account data.
            try:
                server = pgserver.get_server(args.scratch.resolve() / "postgres")
            except (PermissionError, OSError) as error:
                result["unavailable"]["postgres"] = {
                    "stage": "local server startup", "error": type(error).__name__, "errno": error.errno}
                emit(result)
                return
            try:
                uri = server.get_uri()
                params = psycopg.conninfo.conninfo_to_dict(uri)
                if not Path(params.get("host", "")).is_absolute():
                    raise RuntimeError("expected private PostgreSQL Unix socket")
                opener = lambda: psycopg.connect(uri, autocommit=True)
                db = opener()
                db.autocommit = False
                try:
                    result["environment"]["postgres"] = db.info.server_version
                    loads, indexes = [], []
                    for _ in range(rounds):
                        db.execute("drop table if exists events,frames,battles")
                        db.commit()
                        _, ms = measure(lambda: load_tables(db, "postgres", values, args.scratch))
                        loads.append(round(ms, 4))

                        def build_indexes():
                            for ddl in INDEXES:
                                db.execute(ddl)
                            db.commit()

                        _, ms = measure(build_indexes)
                        indexes.append(round(ms, 4))
                    size = sum(db.execute(f"select pg_total_relation_size('{name}')").fetchone()[0]
                               for name, _, _ in SCHEMA)
                    check("postgres-local", opener, "postgres", size,
                          {"loadMs": loads, "indexMs": indexes})
                    f, _ = statements("postgres")
                    server_times = [db.execute("explain (analyze,format json) " + f).fetchone()[0][0]
                                    for _ in range(rounds)]
                    methods["postgres-local"]["serverExplain"] = [
                        {"planningMs": row["Planning Time"], "executionMs": row["Execution Time"]}
                        for row in server_times]
                finally:
                    db.close()
            finally:
                server.cleanup()
    else:
        result["unavailable"]["postgres"] = "not requested; use --postgres-local with pgserver and psycopg"
    emit(result)


if __name__ == "__main__":
    main()
