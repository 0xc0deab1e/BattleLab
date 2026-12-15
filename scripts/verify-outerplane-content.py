#!/usr/bin/env python3
"""Offline OUTERPLANE audit. Compares only explicitly bounded DSL facts.

Usage: python scripts/verify-outerplane-content.py --source /path/to/gv-json
       [--public-characters /path/to/characters.json] [--rows /tmp/findings.csv]
Input: game-version.json, characters.json, and the damage/characters.json
export saved as damage_characters.json (or damage/characters.json).
This is read-only; Native + WASM tests remain the execution authority.
"""
from __future__ import annotations

import argparse
from collections import Counter
from itertools import groupby
import csv
import json
from pathlib import Path
import re

from outerplane_dsl_tokens import tokens

MATCH = "match"
OPERANDS = "operand_match"
WITNESS = "structural_witness"
DIFFER = "mismatch"
UNSUPPORTED = "unsupported"
MANUAL = "manual_review"
NO_SOURCE = "insufficient_source"
SLOT_TYPES = ("SKT_FIRST", "SKT_SECOND", "SKT_ULTIMATE")
FIELDS = ("check", "unit", "skill", "source_id", "status", "source", "dsl", "note")


def forms(source):
    root = []
    stack = [root]
    for match in tokens(source):
        value = match.group(0)
        if value == "(":
            current = []
            stack[-1].append(current)
            stack.append(current)
        elif value == ")":
            if len(stack) == 1:
                raise ValueError("Unexpected closing paren")
            stack.pop()
        else:
            stack[-1].append(value)
    if len(stack) != 1:
        raise ValueError("Unclosed DSL form")
    return root


def head(node):
    return node[0] if isinstance(node, list) and node and isinstance(node[0], str) else None


def nodes(node, key):
    return [n for n in node if head(n) == key]


def walk(node):
    if isinstance(node, list):
        yield node
        for child in node:
            yield from walk(child)


def token(node):
    return json.loads(node) if isinstance(node, str) and node.startswith('"') else node


def number(value):
    if isinstance(value, str) and re.fullmatch(r"[+-]?\d+", value):
        return int(value)
    return None


def first(node, key):
    items = nodes(node, key)
    return items[0][1:] if len(items) == 1 else None


def scalar(node, key):
    items = first(node, key)
    return number(items[0]) if items is not None and len(items) == 1 else None


def level_blocks(skill, level):
    # Native requires contiguous authored enhancements. Reject ambiguous shapes
    # instead of filling a missing or malformed level with a default.
    levels = nodes(skill, "level")
    numbers = [number(n[1]) if len(n) > 1 else None for n in levels]
    if len(numbers) != len(set(numbers)) or None in numbers or set(numbers) != set(range(2, len(levels)+2)):
        raise ValueError("ambiguous level sequence")
    return [skill] + sorted([n for n in levels if number(n[1]) <= level], key=lambda n: int(n[1]))


def effects(skill, level):
    values = {}
    for index, parent in enumerate(level_blocks(skill, level)):
        for patch in parent:
            operation = head(patch)
            if operation == "effect":
                if len(patch) != 3 or not isinstance(patch[1], str) or (index == 0 and patch[1] in values):
                    raise ValueError("invalid or duplicate effect")
                values[patch[1]] = patch[2]
            elif operation == "disable":
                if index == 0 or len(patch) != 2 or not isinstance(patch[1], str) or patch[1] not in values:
                    raise ValueError("unresolved effect disable")
                del values[patch[1]]
    return values


def explicit_cooldown(skill, level):
    value = None
    for block in level_blocks(skill, level):
        declared = nodes(block, "cooldown")
        if declared:
            if len(declared) != 1 or len(declared[0]) != 2 or number(declared[0][1]) is None:
                raise ValueError("ambiguous cooldown")
            value = number(declared[0][1])
    return 0 if value is None else value


def ordinary(expr):
    """Only fold a demonstrated B0 equality. Do not evaluate other conditions."""
    if not isinstance(expr, list):
        return expr
    if head(expr) == "if" and len(expr) == 4:
        condition = expr[1]
        if (head(condition) == "=" and len(condition) == 3 and condition[1] == "burst_level"
                and number(condition[2]) is not None):
            return ordinary(expr[2 if number(condition[2]) == 0 else 3])
    return [ordinary(item) for item in expr]


def damage_signature(expr):
    """Only a single direct clip; neither nested branches nor modifiers certify gameplay."""
    if head(expr) not in ("targets", "each") or len(expr) != 3:
        return None
    hit = expr[2]
    if head(hit) != "integer_damage" or len(hit) < 4:
        return None
    coeff = number(hit[1])
    hits = []
    for node in nodes(hit[3:], "hit"):
        if len(node) < 3 or number(node[1]) is None or number(node[2]) is None:
            return None
        hits.append((number(node[1]), number(node[2])))
    return (coeff, ordered_runs(hits)) if coeff is not None and hits else None


def ordered_runs(hits):
    # The source may list adjacent identical animation events individually.
    # Group only adjacent identical coefficients; never sort hit order.
    return [(factor, sum(count for _, count in run))
            for factor, run in groupby(hits, key=lambda pair: pair[0])]


def intrinsic_values(field, raw_id):
    for row in re.split(r"[;|]", field):
        ident, _, values = row.partition(":")
        if raw_id == ident:
            return [number(item) for item in values.split(",")]
    return []


def source_clip(raw):
    var = raw.get("variants") or []
    if len(var) != 1 or var[0].get("key") != "base":
        return None
    ev = (var[0].get("clip") or {}).get("events", [])
    if not ev or any(not isinstance(n.get("factor"), int) or not isinstance(n.get("count"), int) for n in ev):
        return None
    return ordered_runs([(node["factor"], node["count"]) for node in ev])


def direct_wg(expr):
    if head(expr) == "when" and len(expr) == 3:
        if expr[1] not in (["action_kind", "selected"],
                           ["and", ["action_kind", "selected"], ["=", "burst_level", "0"]]):
            return None
        expr = expr[2]
    if isinstance(expr, list) and len(expr) == 3 and expr[:2] == ["targets", ["contacts", "action"]]:
        value = first(expr[2:], "wg_damage")
        if value is None or len(value) != 1:
            return None
        delta = value[0]
        if (head(delta) == "+" and len(delta) == 3
                and delta[2] == ["if", ["has_status", "actor", "outerplane-ee-wg-bonus"], "1", "0"]):
            return number(delta[1])
        return number(delta)
    return None


def source_id(field):
    candidates = field.partition(";")[0].split("|")
    return candidates[0].partition(":")[0] if len(candidates) == 1 and candidates[0].partition(":")[0].isdigit() else None


def lookup_closure(registry, root):
    resolved, visiting = set(), set()

    def visit(ref):
        if ref in visiting or ref not in registry:
            raise ValueError(f"dependency cycle or missing definition: {ref}")
        if ref not in resolved:
            visiting.add(ref)
            for child in registry[ref].get("dependencies", []):
                visit(child)
            visiting.remove(ref)
            resolved.add(ref)

    visit(root)
    return resolved


def status_refs(unit):
    command = {"apply", "apply_for", "force_remove", "has_status", "status_stacks",
               "block_status", "has_status_provenance"}
    for node in walk(unit):
        kind = head(node)
        if kind in command:
            index = 2 if kind in {"status_stacks", "has_status", "has_status_provenance"} else 1
            if len(node) > index and isinstance(node[index], str):
                yield token(node[index])


def tables(path):
    with path.open(encoding="utf-8", newline="") as file:
        return list(csv.DictReader(file))


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8"))


D7_SHU = "OPB-shu-s1-ee-wg"
D7_EMBER_CD = "OPB-summer-ember-s3-cooldown"
D7_EMBER_BOSS = "OPB-summer-ember-s3-boss-nonlethal"
WG_MARKER = "outerplane-ee-wg-bonus"


def one_skill(unit, name, slot):
    matched = [s for s in nodes(unit, "skill") if len(s) > 1 and s[1] == name]
    if len(matched) != 1 or scalar(matched[0], "slot") != slot:
        raise ValueError("expected one matching skill in its original slot")
    if len(nodes(matched[0], "level")) != 4:
        raise ValueError("expected five authored levels")
    # Detect duplicates, disable of nonexistent effects, or missing upgrades.
    for rank in range(1, 6):
        effects(matched[0], rank)
    return matched[0]


def references_in_patches(unit, skill, watched):
    """True for variant writes touching a checked effect or scheduling operand."""
    patches = []
    for unlock in nodes(unit, "unlock"):
        if len(unlock) >= 3 and unlock[2] == skill[1]:
            if len(unlock) != 4:
                return True
            patches.extend(unlock[3:])
    for burst in nodes(skill, "burst"):
        if len(burst) < 4:
            return True
        patches.extend(burst[4:])
    return any(
        (head(p) in {"effect", "disable"} and len(p) > 1 and p[1] in watched)
        or any(head(n) in watched for n in walk(p))
        for p in patches
    )


def require_shape(rule, note):
    if not rule:
        raise ValueError(note)


def shu_witness(unit, marker):
    skill = one_skill(unit, "dropping-the-beat", 1)
    require_shape(first(skill,"input_targets") == ["enemies","1"], "S1 input target is not one enemy")
    require_shape(not nodes(skill,"select_when") and first(skill,"selectable") != ["false"],
                  "selected S1 availability not witnessed")
    require_shape(not references_in_patches(unit, skill, {"source-wg","wg_damage","input_targets"}),
                  "burst or unlock changes the witnessed WG or targets")
    require_shape([b[1:4] for b in nodes(skill,"burst")] == [["1","100","0"],["2","150","3"],["3","200","5"]],
                  "burst costs or growth gates differ from the witnessed shape")
    for level, base in enumerate([1,2,2,2,2], 1):
        configured = effects(skill, level)
        expected = ["when",["action_kind","selected"],["targets",["contacts","action"],
                    ["wg_damage",["+",str(base),["if",["has_status","actor",WG_MARKER],"1","0"]]]]]
        produces = [eid for eid,value in configured.items() if any(head(n) == "wg_damage" for n in walk(value))]
        contact = configured.get("contact")
        require_shape(produces == ["source-wg"] and isinstance(contact,list)
                      and contact[:2] == ["targets","chosen"] and len(contact) == 3
                      and head(contact[2]) == "integer_damage"
                      and list(configured).index("contact") < list(configured).index("source-wg"),
                      f"level {level}: expected one WG effect after chosen-target attack")
        require_shape(configured["source-wg"] == expected, f"level {level}: selected contact base/+1 expression changed")
    trigger = ["trigger","equipped-wg-bonus","entered_battle","owner","1",["targets","self",["apply",WG_MARKER]]]
    for alias in ("shu-ee","shu-ee-plus10"):
        require_shape(nodes(unit,"unlock").count(["unlock",["equipment",alias],skill[1],trigger]) == 1,
                      f"missing exact equipment trigger for {alias}")
    writers = [n for n in walk(unit) if head(n) in {"apply","apply_for","remove","force_remove","steal_buff","extend_status"}
               and len(n)>1 and n[1]==WG_MARKER]
    require_shape(writers == [["apply",WG_MARKER]] * 2, "additional or altered local bonus-marker writes")
    require_shape(marker == ["status",WG_MARKER,["category","unique"],["duration","permanent"],["dispellable","false"]],
                  "bonus marker definition changed")


def ember_cd_witness(unit):
    skill = one_skill(unit, "sudden-strike", 3)
    require_shape(not references_in_patches(unit, skill, {"cooldown"}),
                  "a burst or unlock redefines cooldown")
    require_shape([explicit_cooldown(skill, rank) for rank in range(1,6)] == [5,5,5,4,4],
                  "authored S3 cooldown is not 5/5/5/4/4")


def ember_boss_witness(unit):
    skill = one_skill(unit, "sudden-strike", 3)
    watched = {"boss-after","contact","spend","profile_damage","input_targets"}
    require_shape(first(skill,"input_targets") == ["none"]
                  and not any(nodes(lb,"input_targets") for lb in level_blocks(skill,5)[1:])
                  and not references_in_patches(unit,skill,watched),
                  "S3 targets or checked effects are patched by an unverified variant")
    stack = [">=",["status_stacks","actor","summer-ember-azure-will"],"5"]
    expected = ["targets",["where","enemies",["and",["combat_tag","target","boss"],[">",["stat","target","hp"],"0"]]],
                ["profile_damage","additional","false","false","false",
                 ["*",["stat","target","max_hp"],["if",stack,"16%","8%"]]]]
    spend = ["when",stack,["targets","self",["force_remove","summer-ember-azure-will"]]]
    for rank in range(1,6):
        configured = effects(skill,rank)
        ordered = list(configured)
        require_shape(all(key in configured for key in ("contact","boss-after","spend")),
                      f"level {rank}: required effect removed")
        contact = configured["contact"]
        require_shape(ordered.index("contact") < ordered.index("boss-after") < ordered.index("spend")
                      and len(contact) == 3 and contact[:2] == ["targets","enemies"]
                      and head(contact[2]) == "integer_damage" and configured["spend"] == spend,
                      f"level {rank}: must follow enemy attack and precede own stack spend")
        profiles = [n for value in configured.values() for n in walk(value) if head(n) == "profile_damage"]
        require_shape(configured["boss-after"] == expected and profiles == [expected[2]],
                      f"level {rank}: boss-only nonlethal target-max-HP 8%/16% shape changed")


def d7_witnesses(parsed_units, marker_form):
    """Compare exact local authored shapes, not dynamic battle equivalence."""
    candidates = ((D7_SHU, lambda: shu_witness(parsed_units.get("shu", []), marker_form)),
        (D7_EMBER_CD, lambda: ember_cd_witness(parsed_units.get("summer-knights-dream-ember", []))),
        (D7_EMBER_BOSS, lambda: ember_boss_witness(parsed_units.get("summer-knights-dream-ember", []))))
    result = {}
    for ident, check in candidates:
        try:
            check()
            result[ident] = (WITNESS, "local shape verified; actual execution is tested separately")
        except ValueError as error:
            result[ident] = (DIFFER, str(error))
    return result


def check_d7_witnesses(repo):
    pack = repo / "content/packs/outerplane"
    units = {}
    for slug in ("shu","summer-knights-dream-ember"):
        definition, = forms((pack/"units"/f"{slug}.battle").read_text(encoding="utf-8"))
        require_shape(definition[:2] == ["unit",slug], f"unexpected unit identity: {slug}")
        units[slug] = definition
    marker, = forms((pack/"statuses"/f"{WG_MARKER}.battle").read_text(encoding="utf-8"))
    return d7_witnesses(units,marker)

def run(repo, source, public):
    pack = repo / "content/packs/outerplane"
    obs = pack / "observations"
    version = read_json(source / "game-version.json")["resVersion"]
    og = read_json(source / "characters.json")
    live = read_json(public) if public else og
    raw_path = source / "damage_characters.json"
    if not raw_path.exists():
        raw_path = source / "damage/characters.json"
    raw = read_json(raw_path)
    if raw.get("resVersion") != version:
        raise ValueError("Mismatched original data versions")
    rows = []
    metrics = Counter()
    roster_refs = {}

    def emit(check, unit, skill, rawid, status, expected="", actual="", note=""):
        rows.append(dict(zip(FIELDS, (check, unit, skill, rawid, status, expected, actual, note))))

    regs = []
    for file in sorted((pack / "registrations").glob("*.json")):
        regs += read_json(file).get("entries", [])
    registry = {}
    for entry in regs:
        ident = "outerplane/" + entry["id"]
        if ident in registry:
            emit("definition", entry["id"], "", "", DIFFER, note="duplicate registration")
        registry[ident] = entry
    units = {item["id"]: item for item in regs if item["kind"] == "unit"}
    id_map = tables(obs / "resource-audit-gv1.11.801.csv")
    d1_by_unit = {row["unit"]: row for row in id_map}
    for row in id_map:
        if row["unit"] in roster_refs or row["hero_id"] in roster_refs.values():
            emit("roster_id", row["unit"], "", row["hero_id"], DIFFER, note="duplicate mapping")
        roster_refs[row["unit"]] = row["hero_id"]
    roles = {row["unit"]: row for row in tables(obs / "chain-audit-gv1.11.801.csv")}
    tf = tables(obs / "talisman-audit-gv1.11.801.csv")
    equipment = {row["equipment_id"] for row in tf}
    tally_families = {x: {r["completeness"] for r in tf if r["equipment_id"] == x} for x in equipment}

    parsed_units = {}
    for ident, entry in registry.items():
        slug = entry["id"]
        try:
            path = (pack / entry["file"]).resolve()
            path.relative_to(pack.resolve())
            doc = forms(path.read_text(encoding="utf-8"))
            if entry["kind"] == "rules":
                if not doc or any(head(form) != "rule" or len(form) < 2 for form in doc):
                    raise ValueError("rule document must contain only rules")
            elif (len(doc) != 1 or not isinstance(doc[0], list) or len(doc[0]) < 2
                    or (head(doc[0]), token(doc[0][1])) != (entry["kind"], slug)):
                raise ValueError("manifest kind/ID does not match file")
            if entry["kind"] == "unit":
                parsed_units[slug] = doc[0]
            closures = lookup_closure(registry, ident)
            statuses = {registry[ref]["id"] for ref in closures if registry[ref]["kind"] == "status"}
            missing = sorted(set(status_refs(doc)) - statuses)
            if missing:
                emit("status_refs", slug, "", "", DIFFER, actual=missing, note="outside registration closure")
            else:
                emit("status_refs", slug, "", "", MATCH, note="literal supported status-reference forms only")
            emit("definition", slug, "", "", MATCH)
        except (ValueError, OSError, IndexError) as error:
            emit("definition", slug, "", "", DIFFER, note=str(error))

    # Registered PvE opponents belong to the DSL registry, not to the
    # playable hero source roster. Keep all definition/closure checks above.
    # An existing hero mapping or a Hero profile always stays audited.
    pve_bosses = {
        slug for slug, entry in units.items()
        if slug in parsed_units and slug not in roster_refs and not entry.get("profile")
        and "boss" in (first(parsed_units[slug], "combat_tags") or [])
    }
    units = {slug: entry for slug, entry in units.items() if slug not in pve_bosses}
    metrics["registered_pve_bosses"] = len(pve_bosses)

    for slug in sorted(set(roster_refs) | set(units)):
        hero = roster_refs.get(slug)
        mapped = slug in units and hero in live
        emit("roster_id", slug, "", hero, MATCH if mapped else DIFFER, note="D1 ID join vs public snapshot")
        if not mapped or slug not in parsed_units:
            continue
        entry = units[slug]
        unit = parsed_units[slug]
        skills = nodes(unit, "skill")
        slot_nodes = {i: [s for s in skills if scalar(s, "slot") == i] for i in (1, 2, 3)}
        if all(len(group) == 1 for group in slot_nodes.values()):
            metrics["three_regular_slots"] += 1
        if any(head(n) == "integer_damage" for s in skills if s[1] != "chain-strike" for n in walk(s)):
            metrics["any_nonchain_quantified"] += 1
        if any(nodes(s, "burst") for s in skills):
            metrics["any_declared_burst"] += 1
        upgrades = [n for n in nodes(unit, "unlock") if len(n) >= 4]
        growth = [u for u in upgrades if head(u[1]) == "growth" and u[2] != "chain-strike"]
        if growth:
            metrics["any_character_growth_unlock"] += 1
        if any(isinstance(n, list) and (head(n) in {"equipment", "equipment_attack", "equipment_defense", "equipment_speed"})
               and any(isinstance(a, str) and ("-ee" in a or a.startswith("ee-")) for a in walk_atoms(n))
               for n in walk(unit)):
            metrics["any_character_ee_authoring"] += 1
        if any(s[1] == "chain-strike" for s in skills):
            metrics["chain_registered"] += 1
        row = roles.get(slug)
        if row:
            chain = next((s for s in skills if s[1] == row["registered skill"]), None)
            emit("chain_registry", slug, "chain-strike", hero, MATCH if chain else DIFFER,
                 note="registration only; D6 execution state is not inferred")
            if chain:
                quantitative = any(head(n) == "integer_damage" for n in walk(chain))
                documented = row.get("ordinary quantified") == "True" or row.get("last finisher quantified") == "True"
                state = (WITNESS if quantitative else DIFFER) if documented else (MANUAL if quantitative else UNSUPPORTED)
                emit("chain_audit_shape", slug, "chain-strike", hero, state,
                     documented,quantitative,"scope is quantitative branch only, not chain registration or runtime equivalence")
        metrics["manifest_" + entry["implementation"].lower()] += 1
        for slot, group in slot_nodes.items():
            if len(group) != 1:
                emit("regular_slot", slug, f"S{slot}", hero, DIFFER, actual=len(group))
                continue
            skill, = group
            audit = d1_by_unit[slug]
            key = source_id(audit[f"s{slot}_wgReduce"])
            src = raw["skills"].get(key, {})
            levels = sorted(src.get("levels", []), key=lambda row: row["level"])
            owner_raw = set(og.get(hero, {}).get("skills", []))
            if (not key or key not in owner_raw or src.get("type") != SLOT_TYPES[slot - 1] or not levels
                    or [r["level"] for r in levels] != list(range(1, len(levels)+1))):
                for field in ("cooldown", "coefficient_clip", "wg", "burst_cost", "intrinsic_apcp"):
                    emit(field, slug, skill[1], key, NO_SOURCE, note="base action mapping, raw owner, or exact rows unavailable")
                continue
            sid = skill[1]
            overlays = [u for u in upgrades if u[2] == sid]
            detail = "authored cooldown operand only; no assertion about action availability or turn settlement"
            raw_cd = [r.get("cool") for r in levels]
            try:
                level_effects = [effects(skill, i) for i in range(1, len(levels)+1)]
                dsl_cd = [explicit_cooldown(skill, i) for i in range(1, len(levels)+1)]
            except ValueError as error:
                for field in ("cooldown", "coefficient_clip", "wg", "burst_cost", "intrinsic_apcp"):
                    emit(field, slug, sid, key, MANUAL, note=str(error))
                continue
            sized_overlays = [u for u in overlays if len(u) != 4]
            disabled = any(nodes(u[3:], "disable") for u in overlays)
            if None in raw_cd:
                cooldown = NO_SOURCE
            elif sized_overlays or any(nodes(u[3:], "cooldown") for u in overlays):
                cooldown = MANUAL
            else:
                cooldown = OPERANDS if raw_cd == dsl_cd else DIFFER
            emit("cooldown", slug, sid, key, cooldown, raw_cd, dsl_cd, detail)
            expected_hits = source_clip(src)
            expected_damage = [r.get("damageFactor") for r in levels]
            ordinary_levels = [[ordinary(x) for x in row.values()] for row in level_effects]
            clips = []
            for exprs in ordinary_levels:
                found = [damage_signature(x) for x in exprs if any(head(n) == "integer_damage" for n in walk(x))]
                clips.append(found[0] if len(found) == 1 else None)
            if None in expected_damage or (any(expected_damage) and not expected_hits):
                clip_state = NO_SOURCE
            elif not any(expected_damage):
                clip_state = MANUAL
            elif any(c is None for c in clips):
                impl = [head(n) for exprs in ordinary_levels for n in walk(exprs)]
                clip_state = UNSUPPORTED if ("attack_contact" in impl and not
                    {"integer_damage","scaled_damage","attack_damage","damage","profile_damage","additional_damage"}.intersection(impl)) else MANUAL
            elif disabled or sized_overlays or any(any(head(n) == "integer_damage" for n in walk(u[3:])) for u in overlays):
                clip_state = MANUAL
            else:
                clip_state = OPERANDS if clips == [(d, expected_hits) for d in expected_damage] else DIFFER
            emit("coefficient_clip",slug,sid,key,clip_state,(expected_damage,expected_hits),clips,
                 "sequence/conditional/alternate clips not equated; target, per-hit outcome, modifiers and damage math not checked")
            expected_wg = [r.get("wgReduce") for r in levels]
            wgs = []
            for exprs in ordinary_levels:
                groups = [direct_wg(x) for x in exprs if any(head(n) == "wg_damage" for n in walk(x))]
                wgs.append(groups[0] if len(groups) == 1 else None)
            if None in expected_wg:
                wg_state = NO_SOURCE
            elif disabled or sized_overlays or None in wgs or any(head(n) == "wg_damage" for u in overlays for n in walk(u[3:])):
                wg_state = MANUAL
            else:
                wg_state = OPERANDS if expected_wg == wgs else DIFFER
            emit("wg",slug,sid,key,wg_state,expected_wg,wgs,"literal contact amounts only, before modifiers")
            costs = src.get("burstAP")
            burst = nodes(skill, "burst")
            existing = [number(b[2]) for b in sorted(burst,key=lambda b: number(b[1]) or -1)]
            old_ranks = [r[1] for r in burst]
            if not costs:
                cost_status = NO_SOURCE
            elif not burst:
                cost_status = UNSUPPORTED
            elif len(costs) != len(burst) or None in existing or set(old_ranks) != {str(i) for i in range(1, len(costs)+1)} or sized_overlays or any(nodes(u[3:], "burst") for u in overlays):
                cost_status = MANUAL
            else:
                cost_status = OPERANDS if costs == existing else DIFFER
            emit("burst_cost",slug,sid,key,cost_status,costs,existing,"base AP price only; not unlock/qualifying event semantics")
            for res in ("AP", "CP"):
                intrinsic = intrinsic_values(audit[f"s{slot}_gain{res}"], key)
                declared = sorted({head(n) for exprs in ordinary_levels for n in walk(exprs)
                    if head(n) in {"ap", "cp"}})
                emit("intrinsic_apcp",slug,sid,key, MANUAL if any(x is not None for x in intrinsic) else NO_SOURCE,
                     intrinsic,declared,note=f"{res}: D1 base raw values are not equivalent to explicit or shared gains")
        declared = [s[1] for s in skills if nodes(s, "burst")]
        emit("unlocks",slug,"growth/EE/burst",hero,MANUAL,actual=[len(growth),declared],
             note="authoring evidence only; no inferred rank, bonus, item activation, or completeness")
    for hero in sorted(set(live) - set(roster_refs.values())):
        emit("roster_id", "", "", hero, UNSUPPORTED, note="public character absent from ID map")
    for tid in sorted(equipment):
        found = registry.get("outerplane/" + tid, {}).get("kind") == "equipment"
        emit("talisman_registration",tid,"","",MATCH if found else DIFFER)
    for label in ["Partial","Complete","미지원"]:
        value = Counter(r.get("D6 support", "") for r in roles.values())[label]
        if value:
            metrics["d6_chain_scope_" + label.lower()] = value
    registry_path = obs / "d7-blocker-registry.csv"
    if registry_path.exists():
        ledger = tables(registry_path)
        refs = {r["blocker_id"]: r for r in ledger}
        seen = set()
        for item in ledger:
            ident = item["blocker_id"]
            if (not re.fullmatch(r"OPB-[a-z0-9-]+", ident) or ident in seen
                    or item["status"] not in {"open", "partial", "resolved"}
                    or not item["audit_sources"] or not item["verification"]
                    or (item["status"] == "resolved") != (item["cause"] == "none")):
                emit("blocker_registry",item["target"],"",ident,DIFFER,note="invalid or duplicate registry row")
            seen.add(ident)
            missing = sorted(set(re.findall(r"OPB-[a-z0-9-]+",item["dependencies"])) - refs.keys())
            if missing:
                emit("blocker_registry",item["target"],"",ident,DIFFER,actual=missing,note="dangling OPB dependency")
        marker_path = pack / "statuses" / f"{WG_MARKER}.battle"
        try:
            marker, = forms(marker_path.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            marker = None
        for ident, (state, note) in d7_witnesses(parsed_units, marker).items():
            item = refs.get(ident)
            registered = bool(item and item["status"] == "resolved")
            emit("blocker_registry",item["target"] if item else "", "", ident,
                 state if registered else DIFFER, "resolved with bounded structural witness",
                 note=note if registered else "missing resolved OPB row")
    by_field = {key: dict(Counter(x["status"] for x in rows if x["check"] == key))
                 for key in sorted({x["check"] for x in rows})}
    summary = dict(source_version=version, public_characters=len(live),
        registered=len(units), known_public_id_matches=sum(r["check"] == "roster_id" and r["status"] == MATCH for r in rows),
        talisman_families=len(equipment), talisman_raw_ids=len({r["raw_id"] for r in tf}),
        talisman_effectful_families=sum(any(x in vals for x in ("partial","implemented","complete")) for vals in tally_families.values()),
        measures=dict(metrics), results=dict(Counter(x["status"] for x in rows)), by_field=by_field)
    return summary, rows


def walk_atoms(node):
    if isinstance(node, list):
        for item in node:
            yield from walk_atoms(item)
    elif isinstance(node, str):
        yield node


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repo", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--source", type=Path)
    parser.add_argument("--witnesses-only", action="store_true", help="Check known D7 authored shapes without external sources.")
    parser.add_argument("--public-characters", type=Path)
    parser.add_argument("--rows", type=Path)
    parser.add_argument("--strict-structure", action="store_true",
                        help="Fail for proved broken identity, definitions, literal refs or chain registration.")
    args = parser.parse_args()
    if args.witnesses_only:
        try:
            report = check_d7_witnesses(args.repo)
        except (OSError, ValueError) as error:
            parser.exit(1, f"{error}\n")
        print(json.dumps(report, ensure_ascii=False, sort_keys=True, indent=2))
        return int(any(state != WITNESS for state, _ in report.values()))
    if not args.source:
        parser.error("--source is required for the offline audit; use --witnesses-only for source-free checks")
    summary, rows = run(args.repo, args.source, args.public_characters)
    if args.rows:
        with args.rows.open("w", encoding="utf-8", newline="") as f:
            out = csv.DictWriter(f, fieldnames=FIELDS, lineterminator="\n")
            out.writeheader()
            out.writerows(rows)
    print(json.dumps(summary, ensure_ascii=False, sort_keys=True, indent=2))
    structural = {"roster_id","definition","status_refs","chain_registry","talisman_registration","regular_slot","blocker_registry"}
    return int(args.strict_structure and any(r["check"] in structural and r["status"] == DIFFER for r in rows))


if __name__ == "__main__":
    raise SystemExit(main())
