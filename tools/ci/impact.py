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


PRODUCT = frozenset(("audit", "native", "web", "http"))
ALL = PRODUCT | {"docs", "launcher"}
SHA = re.compile(r"[0-9a-f]{40}")
# Keep narrow: web/scripts, entry/build config, and shared inputs are not UI-only.
UI = re.compile(r"(?:web/src/.+\.(?:ts|tsx|css|svg)|web/index\.html)")
UNIT = re.compile(r"content/packs/outerplane/units/[a-z0-9-]+\.battle")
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


def classify(changes, event):
    if not changes:
        return Plan(ALL, ("empty",), "Empty delta: full verification")
    scopes = set()
    checks = set()
    for change in changes:
        p = change.path
        if not change.regular:
            scopes.add("file type")
        elif p == "dev.sh":
            scopes.add("launcher")
            checks.add("launcher")
        elif DOC.fullmatch(p):
            scopes.add("documentation")
            checks.add("docs")
            # These audit documents may be inputs/links in generated witnesses.
            if p.startswith("docs/OUTERPLANE_"):
                scopes.add("content audit")
                checks.add("audit")
        elif UI.fullmatch(p) and not p.startswith("web/src/contracts/"):
            scopes.add("Web UI")
            checks.add("web")
        elif UNIT.fullmatch(p):
            scopes.add("character DSL")
            checks.update(("audit", "native", "web"))
        else:
            scopes.add("shared, build, or unclassified")
    areas = tuple(sorted(scopes))
    if {"file type", "shared, build, or unclassified"} & scopes:
        return Plan(ALL, areas, "Shared, new/unclassified path or non-regular file: full verification")
    if event == "push" and checks & {"web", "native"}:
        return Plan(ALL, areas, "Product changes integrated on main: full verification")
    return Plan(frozenset(checks), areas, "Union of checks for changed paths")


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
    if event not in ("push", "pull_request"):
        return Plan(ALL, (event,), "Manual or integration event: full verification"), None, []
    try:
        base = verified_base(event, payload, head)
        if base:
            changes = git_changes(base, head)
            return classify(changes, event), base, changes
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
    summary = (f"CI impact: {plan.reason}; areas: {', '.join(plan.areas)}.\n"
               f"Run: {', '.join(sorted(plan.checks))}; "
               f"skip: {', '.join(sorted(ALL - plan.checks)) or 'none'}")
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
    flags = plan.checks | ({"runtime"} if "web" in plan.checks or "http" in plan.checks else set())
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as out:
        for check in sorted(ALL | {"runtime"}):
            out.write(f"{check}={'true' if check in flags else 'false'}\n")
    return 0


if __name__ == "__main__":
    sys.exit(main())
