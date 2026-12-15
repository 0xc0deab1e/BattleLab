#!/usr/bin/env python3
"""DB04 offline comparison; public upstream files are local inputs, never output."""
import argparse
import gc
import gzip
import hashlib
import json
import platform
import sqlite3
import statistics
import subprocess
import time
from pathlib import Path

PINS = (
    ("702", "907a22819d1e7e78942e856a1564f94d0be93db7"),
    ("801", "f22523849a0265ed747401053f75a92e983b9aa3"),
    ("802", "a7143c1f85c3c0032a07f34e13ef245a4f821bd9"),
)
FILES = ("game-version.json", "damage/characters.json", "damage/equipment.json", "damage/buffs.json")
PATHS = (
    "content/packs/outerplane/units/core-fusion-notia.battle",
    "content/packs/outerplane/units/santa-sweetheart-luna.battle",
    "content/packs/outerplane/equipment/santa-sweetheart-luna-ee.battle",
    "content/packs/outerplane/registrations/d16-lineup-analysis.json",
    "content/packs/outerplane/pack.json",
)
PROBE = "validation/synthetic-correction"
QUERIES = {
    "past_character": (0, "character/2000056", 0),
    "past_skill": (0, "skill/5651", 0),
    "past_equipment": (0, "equipment/1", 0),
    "before_correction": (0, PROBE, 2),
    "after_correction": (0, PROBE, 3),
    "source_not_forward_filled": (0, "character/2000125", 4),
    "git_definition": (1, "dsl/" + PATHS[1], 4),
    "gap": (2, "equipment/no-such-id", 4),
}


def encode(value):
    return json.dumps(value, ensure_ascii=False, sort_keys=True, separators=(",", ":")).encode()


def digest(data):
    return hashlib.sha256(data).hexdigest()


def git(repo, *args):
    return subprocess.check_output(["git", "-C", str(repo), *args],
                                   stderr=subprocess.PIPE, env={"PATH": "/usr/bin:/bin", "GIT_NO_LAZY_FETCH": "1"})


def inputs(root, git_specs):
    frames, metadata, links = [], [], []
    for n, ((version, source_pin), spec) in enumerate(zip(PINS, git_specs, strict=True)):
        repo, rev = spec.rsplit("@", 1)
        revision = git(repo, "rev-parse", rev + "^{commit}").decode().strip()
        engine_trees = {p: git(repo, "rev-parse", revision + ":" + p).decode().strip()
                        for p in ("src/BattleLab.Engine", "src/BattleLab.Runtime")}
        data = {name: (root / version / name).read_bytes() for name in FILES}
        v, c, e, b = (json.loads(data[name]) for name in FILES)
        expected = "1.11." + version
        if any(x.get("resVersion") != expected for x in (v, c, e, b)):
            raise ValueError("mixed source version " + version)
        rows = {}
        for kind, table in (("character", c["characters"]), ("skill", c["skills"]),
                            ("equipment", e["pieces"]), ("buff", b["buffs"])):
            rows.update((kind + "/" + key, encode(value).decode()) for key, value in table.items())
        # A deliberately incomplete source (older rows and mismatched versions are not fallbacks).
        actual_links = []
        for key, row in c["skills"].items():
            for level in row["levels"]:
                actual_links.extend(("skill/" + key, "buff/" + ref) for ref in level.get("buffIds", []))
        rows[PROBE] = encode({"kind": "synthetic", "revision": "initial", "link": "buff/1"}).decode()
        actual_links.append((PROBE, "buff/1"))
        for path in PATHS:
            available = git(repo, "ls-tree", "-r", revision, "--", path)
            if available:
                rows["dsl/" + path] = encode(git(repo, "show", revision + ":" + path).decode()).decode()
        frames.append((n, n, rows))
        links.append(sorted(set(actual_links)))
        metadata.append({"gameVersion": expected, "sourceCommitLabel": source_pin,
                         "sha256": {k: digest(content) for k, content in data.items()},
                         "contentCommit": revision, "engineSourceTrees": engine_trees,
                         "observationTime": None, "executionTime": None,
                         "recordedSequence": n})
    old = dict(frames[0][2])
    old[PROBE] = encode({"kind": "synthetic", "revision": "corrected", "link": "buff/missing"}).decode()
    frames.append((0, 3, old))
    absent = dict(old)
    del absent[PROBE]
    frames.append((0, 4, absent))
    return frames, metadata, links


def delta(before, after):
    return {k: after.get(k) for k in before.keys() | after.keys() if before.get(k) != after.get(k)}


def apply(state, updates):
    state.update((k, v) for k, v in updates.items() if v is not None)
    for k, v in updates.items():
        if v is None:
            state.pop(k, None)


class JSONArchive:
    def __init__(self, mode):
        self.mode, self.meta, self.entries, self.previous, self.blobs = mode, {}, [], {}, {}
        self.payload = self.pack()

    def pack(self):
        return encode([self.meta, self.entries, self.blobs])

    def ingest(self, game, seq, rows):
        if self.mode == "snapshot":
            stored = rows
        elif self.mode == "delta":
            parent, baseline = self.previous.get(game, self.previous.get(game - 1, (None, {})))
            stored = [parent, delta(baseline, rows)]
            self.previous[game] = (seq, rows)
        else:
            stored = {key: digest(body.encode()) for key, body in rows.items()}
            self.blobs.update((address, rows[key]) for key, address in stored.items())
        self.entries.append((game, seq, stored))
        self.payload = self.pack()

    def get(self, game, cutoff, key=None):
        _, entries, objects = json.loads(self.payload)
        eligible = [(s, row) for g, s, row in entries if g == game and s <= cutoff]
        if not eligible:
            return None
        if self.mode == "snapshot":
            rows = eligible[-1][1]
        elif self.mode == "delta":
            rows = {}
            by_seq = {s: row for _, s, row in entries}
            revisions, tip = [], eligible[-1][0]
            while tip is not None:
                tip, updates = by_seq[tip]
                revisions.append(updates)
            for updates in reversed(revisions):
                apply(rows, updates)
        elif key is not None:
            address = eligible[-1][1].get(key)
            return objects[address] if address is not None else None
        else:
            rows = {k: objects[address] for k, address in eligible[-1][1].items()}
        return rows if key is None else rows.get(key)

    def size(self):
        return self.payload


class Temporal:
    def __init__(self):
        self.db = sqlite3.connect(":memory:")
        self.db.executescript("""
            PRAGMA foreign_keys=ON;
            CREATE TABLE archive_meta (id INTEGER PRIMARY KEY CHECK(id=1), body TEXT);
            CREATE TABLE frame(game INTEGER, seq INTEGER, PRIMARY KEY(game,seq)) WITHOUT ROWID;
            CREATE TABLE history(game INTEGER, key TEXT, seq INTEGER, body TEXT,
              PRIMARY KEY(game,key,seq), FOREIGN KEY(game,seq) REFERENCES frame(game,seq)) WITHOUT ROWID;
        """)
        self.previous = {}
        self.meta = {}

    def ingest(self, game, seq, rows):
        with self.db:
            self.db.execute("INSERT INTO frame VALUES(?,?)", (game, seq))
            self.db.execute("INSERT OR REPLACE INTO archive_meta VALUES(1,?)", (encode(self.meta).decode(),))
            self.db.executemany("INSERT INTO history VALUES(?,?,?,?)",
                                ((game, k, seq, v) for k, v in delta(self.previous.get(game, {}), rows).items()))
        self.previous[game] = rows

    def get(self, game, cutoff, key=None):
        if key is not None:
            row = self.db.execute(
                "SELECT body FROM history WHERE game=? AND key=? AND seq<=? ORDER BY seq DESC LIMIT 1",
                (game, key, cutoff)).fetchone()
            return row[0] if row else None
        if not self.db.execute("SELECT 1 FROM frame WHERE game=? AND seq<=? LIMIT 1", (game, cutoff)).fetchone():
            return None
        return dict(self.db.execute(
            """SELECT h.key,h.body FROM history h JOIN
               (SELECT key,MAX(seq) AS latest FROM history WHERE game=? AND seq<=? GROUP BY key) m
               ON h.game=? AND h.key=m.key AND h.seq=m.latest WHERE h.body IS NOT NULL""",
            (game, cutoff, game)))

    def size(self):
        return self.db.serialize()


def verify(model, frames, links):
    for game, seq, expected in frames:
        actual = model.get(game, seq)
        if actual != expected:
            raise AssertionError((game, seq, "restore mismatch"))
    for game, cutoff in ((0, 1), (0, 2), (1, 4), (2, 4)):
        expected = [rows for g, s, rows in frames if g == game and s <= cutoff][-1]
        if model.get(game, cutoff) != expected:
            raise AssertionError("wrong as-of snapshot")
    expect = [frames[0][2][PROBE], frames[3][2][PROBE], None]
    if [model.get(0, cutoff, PROBE) for cutoff in (2, 3, 4)] != expect:
        raise AssertionError("valid/recorded axis separation or missing tombstone")
    if model.get(0, 2, "character/2000125") is not None or model.get(2, 4, "character/2000125") is None:
        raise AssertionError("cross-version reference substitution")
    if model.get(2, 1) is not None:
        raise AssertionError("record not yet observed")
    for game, seq, expected in frames[:3]:
        got = model.get(game, seq)
        if [edge for edge in links[game] if edge[1] not in got] != [
                edge for edge in links[game] if edge[1] not in expected]:
            raise AssertionError("reference diagnostics mismatch")
    synthetic = json.loads(model.get(0, 3, PROBE))
    if model.get(0, 3, synthetic["link"]) is not None:
        raise AssertionError("missing link was hidden")
    if isinstance(model, Temporal) and model.db.execute("PRAGMA foreign_key_check").fetchall():
        raise AssertionError("SQLite reference violation")


def elapsed(action):
    start = time.perf_counter_ns()
    value = action()
    return round((time.perf_counter_ns() - start) / 1_000, 1), value


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("source", type=Path, help="directory with 702, 801 and 802 locally pinned source directories")
    ap.add_argument("--git", required=True, nargs=3, metavar="REPO@REV", help="three independent Git content pins in record order")
    ap.add_argument("--trials", type=int, default=3)
    args = ap.parse_args()
    if not 1 <= args.trials <= 30:
        ap.error("--trials must be 1..30")
    frames, meta, links = inputs(args.source, args.git)
    result = {"platform": platform.platform(), "python": platform.python_version(),
              "sqlite": sqlite3.sqlite_version, "trials": args.trials, "source": meta,
              "rows": [len(frame[2]) for frame in frames],
              "gitFileVersions": [[digest(rows["dsl/" + p].encode()) if "dsl/" + p in rows else None
                                   for p in PATHS] for _, _, rows in frames[:3]],
              "linkCounts": [{"references": len(edges),
                              "missing": sum(to not in frames[i][2] for _, to in edges)}
                             for i, edges in enumerate(links)], "models": {}}
    for kind, factory in ((name, lambda name=name: JSONArchive(name))
                          for name in ("snapshot", "delta", "cas")):
        result["models"][kind] = measure(factory, args.trials, frames, meta, links)
    result["models"]["sqlite_bitemporal"] = measure(Temporal, args.trials, frames, meta, links)
    result["gitReadUs"] = [elapsed(lambda: git(spec.rsplit("@", 1)[0], "show",
                                             meta[i]["contentCommit"] + ":" + PATHS[1]))[0]
                           for i, spec in enumerate(args.git)]
    print(json.dumps(result, indent=2, ensure_ascii=False))


def measure(factory, trials, frames, meta, links):
    raw = []
    for _ in range(trials):
        gc.collect()
        model = factory()
        model.meta = {"source": meta, "syntheticRecords": [3, 4]}
        write = [elapsed(lambda: model.ingest(*frame))[0] for frame in frames]
        verify(model, frames, links)
        query = {name: elapsed(lambda: model.get(game, cut, key))[0]
                 for name, (game, key, cut) in QUERIES.items()}
        query["history"] = elapsed(lambda: [model.get(game, game, "skill/5651") for game in (0, 1, 2)])[0]
        query["restore"] = elapsed(lambda: model.get(0, 3))[0]
        payload = model.size()
        raw.append({"writeUs": write, "queryUs": query, "bytes": len(payload),
                    "gzipBytes": len(gzip.compress(payload, compresslevel=6, mtime=0))})
        if isinstance(model, Temporal):
            model.db.close()
    return {"runs": raw,
            "medianWriteUs": [statistics.median(row["writeUs"][i] for row in raw) for i in range(5)],
            "medianQueryUs": {key: statistics.median(row["queryUs"][key] for row in raw)
                              for key in raw[0]["queryUs"]}}


if __name__ == "__main__":
    main()
