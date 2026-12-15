#!/usr/bin/env python3
"""DB02: measure alternative physical plans against DB01's normalized Runtime rows."""

import argparse
import importlib.util
import json
import os
from pathlib import Path
import platform
import sqlite3
import statistics

# Reuse DB06's schema, loader and canonical result checks without changing its CLI.
spec = importlib.util.spec_from_file_location("db06_storage", Path(__file__).with_name("db06-storage.py"))
archive = importlib.util.module_from_spec(spec)
spec.loader.exec_module(archive)

indexes = {
    "kind": ("create index ev_kind on events(kind)",),
    "kind_battle": ("create index ev_kind_battle on events(kind,battle)",),
    "battle_kind": ("create index ev_battle_kind on events(battle,kind)",),
    "covered": ("create index ev_cover on events(kind,battle,hp_lost)",),
}

# The cohort query retains NULL for an event kind without known HP loss. It is NOT
# total battle damage; 'damage_resolved' counts settled impacts only.
COHORT = """select e.battle,b.won,b.roster,b.policy,count(*),sum(e.hp_lost)
from events e join battles b on b.id=e.battle
where e.kind=? and e.battle<? group by e.battle,b.won,b.roster,b.policy order by e.battle"""
DEATHS = {
    "cte": """with deaths as (select battle,min(seq) seq from events where kind='died' group by battle)
select b.id,d.seq from battles b left join deaths d on b.id=d.battle order by b.id""",
    "correlated": """select b.id,(select min(e.seq) from events e where e.battle=b.id and e.kind='died')
from battles b order by b.id""",
    "window": """with deaths as (
select battle,seq,row_number() over(partition by battle order by seq) rn from events where kind='died')
select b.id,d.seq from battles b left join deaths d on b.id=d.battle and d.rn=1 order by b.id""",
}
EVENTS = "select seq,kind from events where battle=? order by seq"


def version(db, engine):
    return sqlite3.sqlite_version if engine == "sqlite" else db.execute("select version()").fetchone()[0]


def connect(path, engine):
    if engine == "sqlite":
        db = sqlite3.connect(path)
        db.execute("pragma foreign_keys=on")
        return db
    import duckdb
    return duckdb.connect(str(path), config={"threads": 1})


def context(rows, normalized_events, kind, limit):
    grouped = {}
    for battle, _, _, event_kind, _, _, hp, _ in normalized_events:
        if event_kind == kind and battle < limit:
            bucket = grouped.setdefault(battle, [0, None])
            bucket[0] += 1
            if hp is not None:
                bucket[1] = (bucket[1] or 0) + hp
    return [(key, int(rows[key]["won"]), rows[key]["roster"], rows[key]["policy"], *values)
            for key, values in sorted(grouped.items())]


def sample_sql(db, engine, sql, args, expected, repeats):
    prefix = "explain query plan " if engine == "sqlite" else "explain analyze "
    plan = db.execute(prefix + sql, args).fetchall()
    return {"plan": plan, **archive.sample(lambda: db.execute(sql, args).fetchall(),
                                          archive.digest(expected), repeats, True)}


def table_bytes(path):
    # Measure after close/checkpoint. Journal and temporary staging are not persistent.
    return path.stat().st_size


def append_one(db, engine, values):
    for (name, _, length), table in zip(archive.SCHEMA, values, strict=True):
        db.executemany(f"insert into {name} values ({','.join('?' for _ in range(length))})", table)


def run_case(path, engine, design, rows, values, facts, queries, probe, repeats):
    db = connect(path, engine)
    result = {"engine": version(db, engine)}
    _, result["baseLoadMs"] = archive.measure(lambda: archive.load_tables(db, engine, values, path.parent))
    _, result["indexBuildMs"] = archive.measure(lambda: build_indexes(db, design))
    expected_facts = archive.digest([tuple(f[key] for key in archive.FACT_KEYS) for f in facts])
    fact_sql, _ = archive.statements(engine)
    db.close()
    result["bytesBeforeAnalyze"] = table_bytes(path)
    db = connect(path, engine)
    _, grouped_sql = archive.statements(engine)
    queries = [*queries, ("conditionalArchive", grouped_sql, (), archive.contextual(rows, facts))]
    result["queries"] = {}
    for name, sql, args, expected in queries:
        result["queries"][name] = sample_sql(db, engine, sql, args, expected, repeats)
    if engine == "sqlite" and design in {"pk", "covered"}:
        # SQLite preserves CROSS JOIN's left-to-right order, unlike ordinary JOIN.
        for name, sql, args, expected in queries[:2]:
            battles_first = sql.replace("events e join battles b on b.id=e.battle",
                                        "battles b cross join events e on b.id=e.battle")
            result["queries"][name + "_battlesFirst"] = sample_sql(
                db, engine, battles_first, args, expected, repeats)
    # ANALYZE can change plan estimates but need not speed up a query. Recheck exact
    # same SQL/results, not a different filter. DuckDB ART is not a SQLite B-tree.
    _, result["analyzeMs"] = archive.measure(lambda: db.execute("analyze"))
    result["postAnalyze"] = {}
    for name, sql, args, expected in queries[:3]:
        result["postAnalyze"][name] = sample_sql(db, engine, sql, args, expected, repeats)

    if design in {"pk", "baseline"}:
        fact_read = lambda: db.execute(fact_sql).fetchall()
        result["directFacts"] = archive.sample(fact_read, expected_facts, repeats, True)
    if design == "baseline":
        db.close()
        result["bytesBeforeSummary"] = table_bytes(path)
        db = connect(path, engine)
        _, result["summaryBuildMs"] = archive.measure(lambda: materialize(db, fact_sql))
        result["summaryFacts"] = archive.sample(lambda: db.execute("select * from battle_facts order by id").fetchall(),
                                                  expected_facts, repeats, True)
        # Selectively maintain one inserted battle, not a full table refresh. Reuse
        # the DB06 query with both relational inputs restricted BEFORE aggregation.
        delta_sql = fact_sql.replace("from events where kind=", "from events where battle=? and kind=").replace(
            "from battles b left join events e on b.id=e.battle left join deaths d on b.id=d.battle",
            "from (select * from battles where id=?) b left join events e on b.id=e.battle left join deaths d on b.id=d.battle")
        if delta_sql.count("?") != 2:
            raise AssertionError("DB06 aggregate changed; review incremental statement")

    db.close()
    result["bytesBeforeAppend"] = table_bytes(path)
    expected_replay = archive.digest([rows[probe]])
    def fresh():
        opened = connect(path, engine)
        try:
            return archive.restore(opened, probe, "?")
        finally:
            opened.close()
    result["newConnectionReplay"] = archive.sample(fresh, expected_replay, repeats, False)
    db = connect(path, engine)
    result["warmReplay"] = archive.sample(lambda: archive.restore(db, probe, "?"), expected_replay, repeats, True)
    appends = []
    appended_rows = []
    for i in range(repeats):
        key = len(rows) + i
        battle = {**rows[probe], "id": key}
        appended_rows.append(battle)
        append = archive.flatten([battle])
        def append_transaction():
            db.execute("begin")
            append_one(db, engine, append)
            if design == "baseline":
                db.execute("insert into battle_facts " + delta_sql, (key, key))
            db.commit()

        _, elapsed = archive.measure(append_transaction)
        appends.append(elapsed)
        if archive.digest(archive.restore(db, key, "?")) != archive.digest([battle]):
            raise AssertionError("Post-write replay changed")
    if design == "baseline":
        canonical = facts + [archive.battle_facts(battle) for battle in appended_rows]
        expected_append = archive.digest([tuple(f[key] for key in archive.FACT_KEYS) for f in canonical])
        for query in (fact_sql, "select * from battle_facts order by id"):
            if archive.digest(db.execute(query).fetchall()) != expected_append:
                raise AssertionError("Incremental summary mismatch")
        result["appendHash"] = expected_append
    result["appendOneBattle"] = {"ms": [round(v, 4) for v in appends],
                                  "medianMs": round(statistics.median(appends), 4)}
    db.close()
    result["bytesAfterAppend"] = table_bytes(path)
    return result


def build_indexes(db, design):
    for sql in indexes.get(design, ()):
        db.execute(sql)
    db.commit()


def materialize(db, sql):
    db.execute("create table battle_facts as " + sql)
    db.execute("create unique index battle_facts_id on battle_facts(id)")
    db.commit()


def parquet_case(path, values, queries, repeats):
    """Logical event-kind partitions, compared with the same event projection in one file."""
    # Use DB06's load path (including lossless event JSON) for BOTH physical variants.
    db = connect(path / "parquet-staging.duckdb", "duckdb")
    archive.load_tables(db, "duckdb", values, path)
    outcomes = {}
    for name, layout in (("single", ""), ("byKind", ", partition_by (kind)")):
        target = path / ("events.parquet" if not layout else "by-kind")
        _, build_ms = archive.measure(lambda: db.execute(
            f"copy events to {archive.sql_literal(target)} (format parquet, compression zstd{layout})"))
        source = target if not layout else target / "*" / "*.parquet"
        db.execute("create or replace view event_store as select * from read_parquet("
                   + archive.sql_literal(source) + (", hive_partitioning=true" if layout else "") + ")")
        outcomes[name] = {"buildMs": build_ms,
                          "bytes": target.stat().st_size if target.is_file()
                          else sum(p.stat().st_size for p in target.rglob("*.parquet")),
                          "queries": {key: sample_sql(db, "duckdb",
                              sql.replace("from events ", "from event_store "), args, expected, repeats)
                              for key, sql, args, expected in queries}}
    db.close()
    return outcomes


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("dataset", type=Path, help="DB01 generator output directory")
    parser.add_argument("scratch", type=Path, help="new, empty location for benchmark databases")
    parser.add_argument("--repetitions", type=int, default=7)
    parser.add_argument("--sqlite-only", action="store_true")
    args = parser.parse_args()
    if not 3 <= args.repetitions <= 20:
        parser.error("--repetitions must be 3..20")
    read_rows = lambda filename: [json.loads(line) for line in (args.dataset / filename).read_bytes().splitlines()]
    rows, facts = read_rows("battles.jsonl"), read_rows("expected.jsonl")
    if not rows or [r["id"] for r in rows] != list(range(len(rows))):
        raise ValueError("Expected contiguous DB01 battle IDs")
    if [archive.battle_facts(row) for row in rows] != facts:
        raise AssertionError("F# reference disagreement")
    values = archive.flatten(rows)
    probe = len(rows) // 2
    death_expected = [(fact["id"], None if fact["firstDeath"] < 0 else fact["firstDeath"]) for fact in facts]
    cohorts = (("damageAll", "damage_resolved", len(rows)), ("damagePoint", "damage_resolved", 1),
               ("rareUnknown", "unquantified_attack_hit", len(rows)))
    queries = [(name, COHORT, (kind, limit), context(rows, values[2], kind, limit)) for name, kind, limit in cohorts]
    queries += [(f"death_{name}", query, (), death_expected) for name, query in DEATHS.items()]
    queries.append(("orderedEvents", EVENTS, (probe,), archive.event_order(rows[probe])))
    args.scratch.mkdir(parents=True)
    out = {"environment": {"python": platform.python_version(), "system": platform.system(),
                           "release": platform.release(), "machine": platform.machine(),
                           "sqlite": sqlite3.sqlite_version, "logicalCpus": os.cpu_count()},
           "data": {"battles": len(rows), "frames": len(values[1]), "events": len(values[2]),
                    "rosters": {key: sum(row["roster"] == key for row in rows)
                                for key in sorted({row["roster"] for row in rows})},
                    "engine": rows[0]["engine"], "content": rows[0]["content"], "rowsSha256": archive.digest(rows)},
           "expected": {name: {"sha256": archive.digest(expected), "resultRows": len(expected)}
                        for name, _, _, expected in queries},
           "repetitions": args.repetitions, "methods": {}}
    for engine, designs in (("sqlite", ("pk", "baseline", *indexes)), ("duckdb", ("pk", "baseline", "kind", "kind_battle"))):
        if args.sqlite_only and engine == "duckdb":
            continue
        for design in designs:
            label = f"{engine}-{design}"
            out["methods"][label] = run_case(args.scratch / f"{label}.db", engine, design, rows, values,
                                            facts, queries, probe, args.repetitions)
    if not args.sqlite_only:
        out["parquet"] = parquet_case(args.scratch, values,
                                      queries[:3] + queries[-1:], args.repetitions)
    print(json.dumps(out, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
