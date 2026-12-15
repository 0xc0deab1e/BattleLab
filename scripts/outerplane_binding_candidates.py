"""Propose review-only scalar bindings from registry IDs and the existing DSL.

No proposal grants write permission. The checked-in reviewed binding file remains
the sole authority for --plan and --apply.
"""
from collections import defaultdict
from dataclasses import dataclass, field
from hashlib import sha256
import re

from outerplane_dsl_tokens import tokens
from outerplane_static_update import context


@dataclass
class Form:
    parts: list = field(default_factory=list)


def parse(source):
    stack = [Form()]
    for word in tokens(source):
        if word[0] == "(":
            node = Form()
            stack[-1].parts.append(node)
            stack.append(node)
        elif word[0] == ")":
            if len(stack) == 1:
                raise ValueError("unmatched closing parenthesis")
            stack.pop()
        else:
            stack[-1].parts.append(word)
    if len(stack) != 1:
        raise ValueError("unclosed form")
    return stack[0]


def atom(node, index):
    return node.parts[index][0] if index < len(node.parts) and not isinstance(node.parts[index], Form) else None


def children(node, head):
    return [child for child in node.parts if isinstance(child, Form) and atom(child, 0) == head]


def single(node, head):
    items = children(node, head)
    return items[0] if len(items) == 1 else None


def numeric(node, index, minimum):
    if node is None or not re.fullmatch(r"(?:0|[1-9][0-9]*)", atom(node, index) or ""):
        return None
    token = node.parts[index]
    return token if int(token[0]) >= minimum else None


def damage(effect):
    # Deliberately exclude branching, repeats, variants and custom effect IDs.
    target = single(effect, "targets")
    hit = single(target, "integer_damage") if target else None
    return numeric(hit, 1, 1) if len(effect.parts) == 3 and target and len(target.parts) == 3 else None


def wg(effect):
    target = single(effect, "targets")
    contacts = single(target, "contacts") if target else None
    value = single(target, "wg_damage") if target else None
    if (len(effect.parts) == 3 and target and len(target.parts) == 3 and contacts
            and len(contacts.parts) == 2 and atom(contacts, 1) == "action" and value and len(value.parts) == 2):
        return numeric(value, 1, 1)
    return None


FIELDS = (
    ("damageFactor", "attack", damage, 1),
    ("cool", None, lambda node: numeric(node, 1, 0) if len(node.parts) == 2 else None, 0),
    ("wgReduce", "source-wg", wg, 1),
)


def skill_operands(skill, raw):
    levels = {int(level): row for level, row in raw["levels"].items()}
    if sorted(levels) != list(range(1, len(levels) + 1)) or children(skill, "variant"):
        return []
    overrides = {}
    for block in children(skill, "level"):
        index = numeric(block, 1, 1)
        if not index or int(index[0]) not in levels or int(index[0]) in overrides:
            return []
        overrides[int(index[0])] = block
    operands = []
    for name, effect_id, extract, minimum in FIELDS:
        current = None
        buckets = defaultdict(list)
        for level, row in sorted(levels.items()):
            scopes = ([skill] if level == 1 else []) + ([overrides[level]] if level in overrides else [])
            for scope in scopes:
                matches = (children(scope, "cooldown") if effect_id is None else
                           [effect for effect in children(scope, "effect") if atom(effect, 1) == effect_id])
                if matches:
                    token = extract(matches[0]) if len(matches) == 1 else None
                    current = (token.start(), int(token[0])) if token else None
            if current is not None:
                buckets[current].append((level, row[name]))
        for (offset, value), owners in sorted(buckets.items()):
            if all(source == value for _, source in owners):
                operands.append({"sourcePaths": [f"/levels/{level}/{name}" for level, _ in owners],
                                 "offset": offset, "min": minimum})
    # The source vector is ordered by burst rank, not by skill level. Do not
    # infer grants, unlock requirements or costs from optional effect text.
    costs = raw.get("burstAP")
    bursts = children(skill, "burst")
    if (isinstance(costs, list) and len(costs) == 3 and len(bursts) == 3
            and all(type(cost) is int and cost > 0 for cost in costs)
            and {atom(node, 1) for node in bursts} == {"1", "2", "3"}):
        for node in bursts:
            rank = int(atom(node, 1))
            token = numeric(node, 2, 1)
            if token is not None and int(token[0]) == costs[rank - 1]:
                operands.append({"sourcePaths": [f"/burstAP/{rank - 1}"], "offset": token.start(), "min": 1})
    return operands


def proposals(repo, snapshot, mapping, existing):
    """Return deterministic, full-file-pinned proposals, never modifying the worktree."""
    known = {(row["table"], row["sourceId"]) for row in existing}
    candidates, skipped = [], []
    for hero, target in sorted(mapping.items()):
        path = repo / target["file"]
        if hero not in snapshot.slots or not re.fullmatch(
                r"content/packs/outerplane/units/[a-z0-9-]+\.battle", target["file"]):
            continue
        try:
            if path.resolve() != path:
                raise ValueError("noncanonical content path")
            raw = path.read_bytes()
            unit = single(parse(raw.decode("utf8")), "unit")
            if unit is None or target["contentId"] != "outerplane/" + (atom(unit, 1) or ""):
                raise ValueError("registered unit does not match DSL")
        except (OSError, ValueError) as exc:
            skipped.append({"contentId": target["contentId"], "reason": str(exc)})
            continue
        common = {"heroId": hero, "contentId": target["contentId"], "dslSha256": sha256(raw).hexdigest(),
                  "basis": "Review original slot/effect semantics and held levels before approving."}

        document = raw.decode("utf8")

        def add(table, source_id, operands, slot=None):
            if not operands or (table, source_id) in known:
                return
            binding = {**common, "table": table, "sourceId": source_id, "operands": operands}
            if slot is not None:
                binding["sourceSlot"] = slot
                binding["guardPublicSkill"] = True
            try:
                binding["sourceContextSha256"] = context(snapshot, binding)
            except (KeyError, ValueError) as exc:
                skipped.append({"contentId": target["contentId"], "sourceId": source_id, "reason": str(exc)})
                return
            for operand in operands:
                operand["dslLine"] = document.count("\n", 0, operand["offset"]) + 1
            candidates.append(binding)

        stats = single(unit, "stats")
        speed = single(stats, "speed") if stats else None
        number = numeric(speed, 1, 1) if speed and len(speed.parts) == 2 else None
        raw_speed = snapshot.data["characters"][hero].get("baseStats", {}).get("Speed")
        if number is not None and raw_speed == {"min": int(number[0]), "max": int(number[0])}:
            add("characters", hero, [{"sourcePaths": ["/baseStats/Speed/min", "/baseStats/Speed/max"],
                                      "offset": number.start(), "min": 1}])

        for slot, source_id in sorted(snapshot.slots[hero].items()):
            if slot not in (1, 2, 3) or snapshot.owners.get(source_id) != {hero}:
                continue
            skills = [candidate for candidate in children(unit, "skill")
                      if (decl := single(candidate, "slot")) and len(decl.parts) == 2 and atom(decl, 1) == str(slot)]
            if len(skills) != 1:
                continue
            skill = skills[0]
            selectable = children(skill, "selectable")
            skill_id = atom(skill, 1)
            # A slot-changing unlock creates another meaning for the source slot.
            if selectable or not skill_id or any(
                    atom(unlock, 1) == skill_id or (atom(unlock, 2) == skill_id and children(unlock, "slot"))
                    for unlock in children(unit, "unlock")):
                continue
            add("skills", source_id, skill_operands(skill, snapshot.data["skills"][source_id]), slot)
    return {"status": "review-required", "bindings": candidates, "held": skipped,
            "notice": "Proposals are not approved. Inspect source and DSL semantics before checking in."}
