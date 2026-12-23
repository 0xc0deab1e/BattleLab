"""Bounded source-to-DSL scalar refresh; authority is a checked-in reviewed binding."""
from collections import defaultdict
from copy import deepcopy
import difflib
from hashlib import sha256
import json
import re
import subprocess


def digest(value):
    return sha256(json.dumps(value, sort_keys=True, separators=(",", ":")).encode()).hexdigest()


def reachable_buff_groups(snapshot, refs):
    """Preserve ordered group/child semantics when the source exports them.

    The base export lacked group members. Keep old context digests unchanged
    for ordinary buffs; the appearance of a linked group forces re-review.
    """
    groups, children = {}, {}
    pending = list(refs)
    visited = set()
    while pending:
        ident = pending.pop()
        if ident in visited:
            continue
        visited.add(ident)
        for level in snapshot.data["buffs"][ident]:
            if level.get("type") != "BT_GROUP":
                continue
            group_id = str(level.get("value"))
            group = snapshot.data["groups"].get(group_id)
            if group is None:
                # Legacy exports provide no group table; cannot infer members.
                continue
            groups[group_id] = group
            for child in group["buffIds"]:
                children[child] = snapshot.data["buffs"][child]
                pending.append(child)
    return {"groups": groups, "buffs": children} if groups else None


def context(snapshot, binding):
    """Capture the entire source row except for its explicitly writable operands."""
    source_id = binding["sourceId"]
    row = deepcopy(snapshot.data[binding["table"]][source_id])
    for operand in binding["operands"]:
        for pointer in operand["sourcePaths"]:
            *parents, field = pointer.strip("/").split("/")
            target = row
            for parent in parents:
                target = target[parent]
            if isinstance(target, list):
                field = int(field)
            if type(target[field]) is not int:
                raise ValueError("Non-integer operand")
            target[field] = None
    if binding["table"] == "characters":
        return digest(row)
    hero, slot = binding["heroId"], binding["sourceSlot"]
    if (snapshot.owners[source_id] != {hero} or snapshot.slots[hero][slot] != source_id
            or snapshot.formOwners.get(source_id)):
        raise ValueError("Changed source skill ownership or slot")
    refs = {buff for level in row["levels"].values() for buff in level["buffIds"]}
    semantics = [row, {ref: snapshot.data["buffs"][ref] for ref in refs}]
    groups = reachable_buff_groups(snapshot, refs)
    if groups is not None:
        semantics.append(groups)
    if binding.get("guardPublicSkill"):
        # Public skill metadata may contain semantics omitted from the narrow
        # combat extract. Keep its effect/variant links and non-display fields
        # pinned, and mask a counterpart scalar only if both exports agree.
        visible = deepcopy(snapshot.data["publicSkills"][source_id])
        for display in ("name", "desc", "icon", "description"):
            visible.pop(display, None)
        visible_levels = {str(level["level"]): level for level in visible["levels"]}
        for operand in binding["operands"]:
            for pointer in operand["sourcePaths"]:
                parts = pointer.strip("/").split("/")
                raw_skill = snapshot.data["skills"][source_id]
                if parts[0] == "burstAP":
                    if "burstAP" not in visible:
                        continue
                    parent, field = visible["burstAP"], int(parts[1])
                    raw_value = raw_skill["burstAP"][field]
                    if not isinstance(parent, list) or len(parent) != 3:
                        raise ValueError("unexpected public burst cost vector")
                else:
                    _, level, field = parts
                    parent = visible_levels.get(level, {})
                    if field not in parent:
                        continue
                    raw_value = raw_skill["levels"][level][field]
                if type(parent[field]) is not int or parent[field] != raw_value:
                    raise ValueError("public and combat source operands disagree")
                parent[field] = None
        semantics.append(visible)
    return digest(semantics)


def _impact(repo, files):
    # Use the current CI policy, not a parallel hand-maintained classification.
    from importlib.util import module_from_spec, spec_from_file_location
    import sys

    spec = spec_from_file_location("_battlelab_refresh_impact", repo / "tools/ci/impact.py")
    module = module_from_spec(spec)
    sys.modules[spec.name] = module
    spec.loader.exec_module(module)
    return sorted(module.classify([module.Change(file) for file in files]).checks) if files else []


def literal_start(document, operand, expected):
    if "offset" not in operand:
        anchor = operand["anchor"]
        old_text = anchor.replace("{value}", expected)
        if anchor.count("{value}") != 1 or document.count(old_text) != 1:
            raise ValueError("DSL literal is absent or ambiguous")
        return document.index(old_text) + anchor.index("{value}")

    # Offsets are meaningful only after the complete, reviewed DSL SHA was checked.
    from outerplane_dsl_tokens import tokens
    start = operand["offset"]
    if "anchor" in operand or type(start) is not int or not any(
            token.start() == start and token[0] == expected for token in tokens(document)):
        raise ValueError("reviewed DSL operand is not an exact numeric token")
    return start


def refresh(repo, before, after, report, mapping, bindings, apply=False):
    """Plan the patch against reviewed source and DSL preimages; never rewrite unbound text."""
    source_ids = [(binding["table"], binding["sourceId"]) for binding in bindings]
    if len(source_ids) != len(set(source_ids)):
        raise ValueError("multiple bindings for the same source row")
    changes = defaultdict(dict)
    for item in report["changes"]:
        changes[item["table"], item["sourceId"]][item["path"]] = item
    handled, outcomes, planned = set(), [], defaultdict(list)
    for binding in bindings:
        table, source_id = binding["table"], binding["sourceId"]
        entries = changes.get((table, source_id), {})
        requested = set(entries).intersection(p for operand in binding["operands"] for p in operand["sourcePaths"])
        if not requested:
            continue
        result = {"table": table, "sourceId": source_id, "contentId": binding["contentId"]}
        outcomes.append(result)
        try:
            target = mapping[binding["heroId"]]
            path = target["file"]
            absolute = repo / path
            if (target["contentId"] != binding["contentId"] or not
                    re.fullmatch(r"content/packs/outerplane/units/[a-z0-9-]+\.battle", path)
                    or absolute.resolve() != absolute):
                raise ValueError("BattleLab registration or path changed")
            if any(context(s, binding) != binding["sourceContextSha256"] for s in (before, after)):
                raise ValueError("source context changed (effects, references, variant, or unmapped fields)")
            original = absolute.read_bytes()
            if sha256(original).hexdigest() != binding["dslSha256"]:
                raise ValueError("BattleLab definition not at reviewed preimage (updated or manually edited)")
            document = original.decode("utf-8")
            edits = []
            for operand in binding["operands"]:
                pointers = operand["sourcePaths"]
                if not requested.intersection(pointers):
                    continue
                if not set(pointers) <= requested:
                    raise ValueError("levels/interval sharing one literal must all change together")
                old_values = {entries[p]["before"] for p in pointers}
                new_values = {entries[p]["after"] for p in pointers}
                if len(old_values) != 1 or len(new_values) != 1:
                    raise ValueError("levels/interval sharing one literal disagree")
                old, new = old_values.pop(), new_values.pop()
                if type(old) is not int or type(new) is not int or not all(
                        operand["min"] <= value <= 2_147_483_647 for value in (old, new)):
                    raise ValueError("invalid scalar for the declared DSL operand")
                start = literal_start(document, operand, str(old))
                edits.append((start, start + len(str(old)), str(new)))
            planned[path].append((document, edits, result))
            handled.update((table, source_id, key) for key in requested)
            result.update(file=path, disposition="planned", operands=sorted(requested))
        except (KeyError, OSError, TypeError, ValueError) as exc:
            result.update(disposition="manual-review", reason=str(exc))
    patches = {}
    for path, batches in planned.items():
        document = batches[0][0]
        if any(original != document for original, _, _ in batches):
            raise ValueError("worktree changed between bindings")
        patched = document
        higher = len(document)
        for start, end, replacement in sorted(
                (edit for _, edits, _ in batches for edit in edits), reverse=True):
            if end > higher:
                raise ValueError("overlapping DSL bindings")
            patched = patched[:start] + replacement + patched[end:]
            higher = start
        patches[path] = (document, patched)
        for _, _, result in batches:
            result["nextDslSha256"] = sha256(patched.encode()).hexdigest()
    patch = "".join("".join(difflib.unified_diff(a.splitlines(keepends=True), b.splitlines(keepends=True),
                                                fromfile=f"a/{path}", tofile=f"b/{path}"))
                    for path, (a, b) in sorted(patches.items()))
    checks = _impact(repo, patches)
    if apply and patch:
        # Git applies a single preimage-checked patch to the worktree. No index, commit or push.
        # Disable fuzzy whitespace matching; require the exact checked file bytes again.
        if any((repo / path).read_bytes() != a.encode() for path, (a, _) in patches.items()):
            raise ValueError("worktree changed since planning")
        subprocess.run(["git", "-c", "apply.ignoreWhitespace=no", "apply", "--check", "--whitespace=nowarn", "-"], cwd=repo,
                       input=patch.encode(), check=True, capture_output=True)
        subprocess.run(["git", "-c", "apply.ignoreWhitespace=no", "apply", "--whitespace=nowarn", "-"], cwd=repo,
                       input=patch.encode(), check=True, capture_output=True)
        for entry in outcomes:
            if entry["disposition"] == "planned":
                entry["disposition"] = "applied"
    for (table, source_id), entries in changes.items():
        for pointer, entry in entries.items():
            entry["refreshDisposition"] = (("applied" if apply else "planned") if (table, source_id, pointer) in handled
                                            else "presentation" if entry["change"] == "presentation" else "manual-review")
    return {"mode": "apply" if apply else "plan", "outcomes": outcomes,
            "manualReviewCount": sum((table, source_id, pointer) not in handled
                                     for (table, source_id), entries in changes.items()
                                     for pointer, entry in entries.items() if entry["change"] != "presentation"),
            "files": sorted(patches), "verification": checks, "patch": patch}
