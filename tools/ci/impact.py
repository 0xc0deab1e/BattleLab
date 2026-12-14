"""Select existing BattleLab CI checks from the *checked-out* Git tree delta."""
from dataclasses import dataclass
import json
import os
from pathlib import Path, PurePosixPath
import posixpath
import re
import subprocess
import sys
from urllib.parse import unquote, urlsplit


PRODUCT = frozenset(("audit", "native", "native_host", "http", "wasm_publish", "parity", "bridge", "web", "ui"))
RESEARCH_CHECKS = {"research_results", "research_js", "research_fsharp"}
ALL = PRODUCT | {"docs", "launcher"} | RESEARCH_CHECKS
OUTPUTS = ALL | {"benchmark_build", "research_repro", "publish", "console", "server", "browser", "dotnet", "npm", "node",
                 "stage_wasm", "stage_native", "ui_smoke"}
SHA = re.compile(r"[0-9a-f]{40}")
UI = re.compile(r"(?:web/src/.+\.(?:ts|tsx|css|svg)|web/index\.html)")
WASM_WEB = ("web/src/wasm/", "web/src/workers/", "web/src/execution/")
CONTENT = re.compile(r"content/packs/(?:outerplane|synthetic)/.+\.(?:battle|json)")
RESEARCH = re.compile(r"benchmarks/(?:[a-z0-9-]+\.(?:fsx|mjs)|results/[a-z0-9-]+\.(?:json|csv))")
DOC = re.compile(r"(?:README\.md|docs/.+\.md)")
LINK = re.compile(r"!?\[[^\]\n]+\]\(<?([^\s>\)]+)>?(?:[ \t]+\"[^\"]*\")?\)")


@dataclass(frozen=True)
class Change:
    path: str
    regular: bool = True


@dataclass(frozen=True)
class Plan:
    checks: frozenset
    areas: tuple
    reason: str


def classify(changes):
    if not changes:
        return Plan(ALL, ("empty",), "Empty delta: full verification")
    scopes = set()
    checks = set()
    for change in changes:
        p = change.path
        if not change.regular:
            scopes.add("non-regular file")
        elif p == "dev.sh":
            scopes.add("launcher")
            checks.add("launcher")
        elif DOC.fullmatch(p):
            scopes.add("documentation")
            checks.add("docs")
            if p.startswith("docs/OUTERPLANE_"):
                scopes.add("content audit")
                checks.add("audit")
        elif RESEARCH.fullmatch(p):
            if p.startswith("benchmarks/results/"):
                scopes.add("research results")
                checks.add("research_results")
            else:
                scopes.add("research code")
                checks.add("research_fsharp" if p.endswith(".fsx") else "research_js")
        elif p.startswith("benchmarks/BattleLab.Benchmarks/") and p.endswith((".fs", ".fsproj")):
            scopes.add("benchmark project")
            checks.add("benchmark_build")
        elif ((p.startswith("src/BattleLab.Server/") and p.endswith(".cs"))
              or p in ("web/scripts/verify-server.mjs", "web/scripts/verify-storage.mjs")):
            scopes.add("HTTP server and storage")
            checks.add("http")
        elif p == "web/scripts/verify-party.mjs":
            scopes.add("Native Console verification")
            checks.add("native_host")
        elif p.startswith("src/BattleLab.Console/") and p.endswith(".fs"):
            scopes.add("Native Console")
            # The console is the reference host; verify against WASM as well.
            checks.update(("native_host", "parity"))
        elif p.startswith("src/BattleLab.Wasm/") and p.endswith((".cs", ".mjs", ".js")):
            scopes.add("WASM host")
            checks.update(("parity", "bridge"))
        elif UI.fullmatch(p) and not p.startswith("web/src/contracts/"):
            if p.startswith(WASM_WEB) or p in ("web/src/simulator/store.ts", "web/src/main.tsx"):
                scopes.add("browser execution boundary")
                checks.update(("web", "parity", "bridge"))
            else:
                scopes.add("Web UI")
                checks.update(("web", "ui"))
        elif CONTENT.fullmatch(p):
            scopes.add("content and DSL")
            checks.update(("audit", "native", "parity"))
        elif p.startswith(("src/BattleLab.Engine/", "src/BattleLab.Dsl/", "src/BattleLab.Content/",
                           "src/BattleLab.Runtime/", "src/BattleLab.Outerplane/", "contracts/",
                           "web/src/contracts/", "examples/", "scripts/", "docs/data/")):
            scopes.add("shared runtime, contracts, Import, or fixture inputs")
            checks.update(PRODUCT)
        else:
            scopes.add("build, CI, or unclassified")
    areas = tuple(sorted(scopes))
    if {"non-regular file", "build, CI, or unclassified"} & scopes:
        return Plan(ALL, areas, "Build, CI, unclassified path or non-regular file: full verification")
    return Plan(frozenset(checks), areas, "Union of affected validation bundles")


def execution_flags(checks):
    # Bridge owns the browser/SQLite integration; parity alone has no HTTP build.
    browser = bool(checks & {"parity", "bridge", "ui"})
    wasm = bool(checks & {"parity", "bridge", "wasm_publish"})
    console = bool(checks & {"native_host", "http", "parity", "bridge"})
    server = bool(checks & {"http", "bridge", "ui"})
    npm = browser or "web" in checks
    return checks | {name for name, enabled in {
        "publish": wasm, "console": console, "server": server, "browser": browser,
        "dotnet": wasm or console or server or bool(checks & {"native", "benchmark_build", "research_repro", "research_fsharp"}),
        "npm": npm, "node": npm or console or bool(checks & {"research_js", "research_repro"}),
        "stage_wasm": browser and wasm, "stage_native": browser and not wasm,
        # Full/bridge already runs these two real Native-backed UI flows.
        "ui_smoke": "ui" in checks and "bridge" not in checks,
    }.items() if enabled}


def verification_level(checks):
    if PRODUCT <= checks:
        return "full integration"
    if checks == {"wasm_publish"}:
        return "WASM publish only"
    if checks & PRODUCT:
        return "affected product checks"
    return "non-product checks"

def git(*args):
    return subprocess.run(["git", *args], check=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE).stdout


def oid(value):
    return isinstance(value, str) and bool(SHA.fullmatch(value)) and value != "0" * 40


def verified_base(event, payload, head):
    if event == "pull_request":
        pull = payload.get("pull_request", {})
        before, source = pull.get("base", {}).get("sha"), pull.get("head", {}).get("sha")
        if not oid(before) or not oid(source):
            return None
        parents = git("rev-list", "--parents", "-n", "1", head).decode().split()[1:]
        return before if parents == [before, source] else None
    if event == "merge_group":
        group = payload.get("merge_group", {})
        before = group.get("base_sha")
        if group.get("head_sha") == head and oid(before):
            git("merge-base", "--is-ancestor", before, head)
            return before
    if event == "push":
        before = payload.get("before")
        if payload.get("after") == head and oid(before):
            git("merge-base", "--is-ancestor", before, head)
            return before
    return None


def git_changes(base, head):
    # --no-renames represents a move as delete + add, preserving both paths.
    raw = git("diff", "--raw", "-z", "--no-renames", base, head, "--")
    if not raw:
        return []
    fields = raw[:-1].split(b"\0")
    if not raw.endswith(b"\0") or len(fields) % 2:
        raise ValueError("Invalid Git diff record")
    changes = []
    allowed = {b":100644", b":100755", b":000000"}
    for meta, path in zip(fields[::2], fields[1::2]):
        old, new, _, _, status = meta.split()
        if not old.startswith(b":") or not path or status not in (b"A", b"M", b"D", b"T"):
            raise ValueError("Unsupported Git diff record")
        changes.append(Change(path.decode(), old in allowed and b":" + new in allowed))
    return changes


def plan_for_event(event, payload, head):
    if event == "workflow_dispatch":
        profile = payload.get("inputs", {}).get("profile") or "full"
        profiles = {
            "full": ALL,
            "wasm-publish": frozenset({"wasm_publish"}),
            "parity": frozenset({"parity"}),
            "research": frozenset(RESEARCH_CHECKS | {"benchmark_build", "research_repro"}),
        }
        if profile not in profiles:
            raise ValueError(f"Unknown manual CI profile: {profile!r}")
        return Plan(profiles[profile], (event,), f"Manual profile: {profile}"), None, []
    if event not in ("push", "pull_request", "merge_group"):
        return Plan(ALL, (event,), "Scheduled or unknown event: full verification"), None, []
    try:
        base = verified_base(event, payload, head)
        if base:
            changes = git_changes(base, head)
            return classify(changes), base, changes
    except (subprocess.CalledProcessError, ValueError, TypeError, AttributeError):
        pass
    return Plan(ALL, ("unverified delta",), "Could not establish event range or read delta: full verification"), None, []


def changed_doc_errors(base, head, changes):
    """Validate new simple inline repo-relative targets (not URLs or anchors)."""
    errors = []
    for change in changes:
        name = change.path
        if not change.regular or not DOC.fullmatch(name):
            continue
        diff = git("diff", "--no-ext-diff", "--no-textconv", "--no-renames",
                   "--unified=0", base, head, "--", f":(literal){name}").decode()
        for line in diff.splitlines():
            if not line.startswith("+") or line.startswith("+++ "):
                continue
            for target in LINK.findall(line[1:]):
                link = urlsplit(target)
                if link.scheme or link.netloc or not link.path or link.path.startswith("/"):
                    continue
                path = posixpath.normpath(str(PurePosixPath(name).parent / unquote(link.path)))
                try:
                    if path == ".." or path.startswith("../"):
                        raise ValueError("outside repository")
                    if path != ".":
                        git("cat-file", "-e", f"{head}:{path}")
                except (ValueError, subprocess.CalledProcessError):
                    errors.append(f"{name}: missing relative link target {target}")
    return errors


def main():
    head = git("rev-parse", "HEAD").decode().strip()
    if not oid(head):
        raise ValueError("Could not determine checked-out HEAD")
    event = os.environ["GITHUB_EVENT_NAME"]
    payload = json.loads(Path(os.environ["GITHUB_EVENT_PATH"]).read_text())
    plan, base, changes = plan_for_event(event, payload, head)
    flags = execution_flags(plan.checks)
    # Extended UI depends on a full Vite build and both runtime hosts.
    if os.environ.get("EXTENDED_UI") == "true" and not PRODUCT <= plan.checks:
        raise ValueError("Extended UI regression requires the full verification profile")
    summary = (f"Verification level: {verification_level(plan.checks)}.\n"
               f"CI impact: {plan.reason}; areas: {', '.join(plan.areas)}.\n"
               f"Run: {', '.join(sorted(plan.checks))}; "
               f"skip: {', '.join(sorted((ALL | {'benchmark_build', 'research_repro'}) - plan.checks)) or 'none'}.\n"
               f"Build and test prerequisites: {', '.join(sorted(flags - plan.checks)) or 'none'}.")
    print(summary)
    with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as out:
        out.write(f"### Change impact\n\n{summary}\n")
    if "docs" in plan.checks and base:
        errors = changed_doc_errors(base, head, changes)
        if errors:
            # repr prevents embedded path characters from becoming workflow commands.
            for error in errors:
                print(repr(error), file=sys.stderr)
            return 1
    elif "docs" in plan.checks:
        print("Changed-link check unavailable without a trusted delta; full build verifies product paths.")
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as out:
        for check in sorted(OUTPUTS):
            out.write(f"{check}={'true' if check in flags else 'false'}\n")
    return 0


if __name__ == "__main__":
    sys.exit(main())
