#!/usr/bin/env python3
"""P01: summarize a fixed public BattleLab PR cohort, or recollect its evidence."""
import argparse
from collections import Counter
from datetime import datetime
from itertools import combinations
import json
import os
from pathlib import Path
from statistics import median
import sys
from urllib.parse import urlencode
from urllib.request import Request, urlopen


def pages(repo, path, key=None, **params):
    headers = {"Accept": "application/vnd.github+json", "User-Agent": "BattleLab-P01"}
    if token := os.getenv("GH_TOKEN"):
        headers["Authorization"] = "Bearer " + token
    for page in range(1, 11):
        query = urlencode(dict(params, per_page=100, page=page))
        req = Request(f"https://api.github.com/repos/{repo}/{path}?{query}", headers=headers)
        with urlopen(req, timeout=15) as res:
            body = json.load(res)
        if key:
            body = body[key]
        if not isinstance(body, list):
            raise ValueError(f"Expected list: {path}")
        yield from body
        if len(body) < 100:
            return
    raise ValueError(f"Pagination limit: {path}")


def fetch(repo, path):
    headers = {"Accept": "application/vnd.github+json", "User-Agent": "BattleLab-P01"}
    if token := os.getenv("GH_TOKEN"):
        headers["Authorization"] = "Bearer " + token
    with urlopen(Request(f"https://api.github.com/repos/{repo}/{path}", headers=headers), timeout=15) as res:
        return json.load(res)


def recollect(snapshot):
    repo = snapshot["repository"]
    if repo != "0xc0deab1e/BattleLab":
        raise ValueError("P01 only recollects the public BattleLab sample")
    cutoff = snapshot["cutoff"]
    wf = snapshot["workflowId"]

    def collect_ci(sha):
        return [
            {"id": run["id"], "outcome": run["conclusion"], "jobs": [
                {"id": job["id"], "outcome": job["conclusion"],
                 "executed": [s["name"] for s in job["steps"]
                              if s["conclusion"] in {"success", "failure", "cancelled"}],
                 "failed": [s["name"] for s in job["steps"] if s["conclusion"] == "failure"]}
                for job in pages(repo, f"actions/runs/{run['id']}/jobs", "jobs")
            ]}
            for run in sorted(pages(repo, f"actions/workflows/{wf}/runs", "workflow_runs",
                                    event="pull_request", head_sha=sha), key=lambda r: r["id"])
            if run["created_at"] < cutoff and run["head_sha"] == sha
        ]

    observed = []
    for old in snapshot["prs"]:
        num = old["number"]
        p = fetch(repo, f"pulls/{num}")
        if (p["head"]["sha"] != old["head"] or p["base"]["sha"] != old["base"] or
                p["merged_at"] != old["merged"] or p["merge_commit_sha"] != old["merge"]):
            raise ValueError(f"#{num}: fixed snapshot head/base or merge evidence changed")
        comp = fetch(repo, f"compare/{old['base']}...{old['head']}")
        paths = sorted(f["filename"] for f in comp["files"])
        if len(paths) != p["changed_files"]:
            raise ValueError(f"#{num}: incomplete changed paths")
        observed.append(dict(old, opened=p["created_at"], commits=p["commits"], additions=p["additions"],
                             deletions=p["deletions"], mergeBase=comp["merge_base_commit"]["sha"],
                             paths=paths, ci=collect_ci(old["head"])))
    prior = [dict(row, ci=collect_ci(row["head"])) for row in snapshot["priorHeads"]]
    return dict(snapshot, prs=observed, priorHeads=prior)


def summarize(snapshot):
    rows = snapshot["prs"]
    numbers = {row["number"] for row in rows}
    if len(numbers) != len(rows) or any(x["pr"] not in numbers for x in snapshot["priorHeads"]):
        raise ValueError("Duplicate PR or orphan historical head")
    if any(not r["opened"] < r["merged"] <= snapshot["cutoff"]
           or sorted(set(r["paths"])) != r["paths"] for r in rows):
        raise ValueError("Invalid cohort timestamps or paths")
    groups = {}
    for key in sorted({row["group"] for row in rows}):
        group = [row for row in rows if row["group"] == key]
        def age(row):
            return (datetime.fromisoformat(row["merged"]) - datetime.fromisoformat(row["opened"])).total_seconds() / 60
        groups[key] = dict(n=len(group), openMinutesMedian=round(median(map(age, group)), 2),
                           changedPathsMedian=median(len(x["paths"]) for x in group),
                           lineTouchesMedian=median(x["additions"] + x["deletions"] for x in group),
                           commitsMedian=median(x["commits"] for x in group))
    concurrent = 0
    pairs = []
    for a, b in combinations(sorted(rows, key=lambda r: r["number"]), 2):
        if max(a["opened"], b["opened"]) >= min(a["merged"], b["merged"]):
            continue
        concurrent += 1
        common = sorted(set(a["paths"]) & set(b["paths"]))
        if common:
            pairs.append(dict(prs=[a["number"], b["number"]], paths=common))
    def counts(rows):
        return dict(sorted(Counter(run["outcome"] or "unknown" for row in rows for run in row["ci"]).items()))
    parity = "Verify Native/WASM and content library"
    return dict(groups=groups, simultaneousPairs=concurrent, sharingPairs=len(pairs), overlaps=pairs,
                pathPairCounts=dict(sorted(Counter(p for pair in pairs for p in pair["paths"]).items())),
                finalHeadRuns=counts(rows), sampledPriorHeadRuns=counts(snapshot["priorHeads"]),
                finalHeadParityRuns=sum(any(parity in job["executed"] for job in run["jobs"])
                                        for row in rows for run in row["ci"]))


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("snapshot", nargs="?", default=str(
        Path(__file__).with_name("results") / "p01-integration-snapshot.json"))
    p.add_argument("--collect", action="store_true", help="read fixed historical PRs and Actions from GitHub")
    args = p.parse_args()
    data = json.load(sys.stdin) if args.snapshot == "-" else json.loads(Path(args.snapshot).read_text(encoding="utf-8"))
    if data["schema"] != 1:
        raise ValueError("Unrecognized snapshot schema")
    result = recollect(data) if args.collect else summarize(data)
    print(json.dumps(result, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
