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

MATCH = "match"
DIFFER = "mismatch"
UNSUPPORTED = "unsupported"
MANUAL = "manual_review"
NO_SOURCE = "insufficient_source"
SLOT_TYPES = ("SKT_FIRST", "SKT_SECOND", "SKT_ULTIMATE")
TOKEN = re.compile(r';[^\n]*|"(?:[^"\\]|\\.)*"|[()]|[^\s();"]+')
FIELDS = ("check", "unit", "skill", "source_id", "status", "source", "dsl", "note")


def forms(source):
    root = []
    stack = [root]
    for match in TOKEN.finditer(source):
        value = match.group(0)
        if value.startswith(";"):
            continue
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
    return [skill] + sorted([n for n in nodes(skill, "level")
        if number(n[1]) is not None and number(n[1]) <= level], key=lambda n: int(n[1]))


def effects(skill, level):
    values = {}
    for parent in level_blocks(skill, level):
        values.update((atom[1], atom[2]) for atom in nodes(parent, "effect") if len(atom) == 3)
    return values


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
            if (len(doc) != 1 or not isinstance(doc[0], list) or len(doc[0]) < 2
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
                state = (MATCH if quantitative else DIFFER) if documented else (MANUAL if quantitative else UNSUPPORTED)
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
            if not key or key not in owner_raw or src.get("type") != SLOT_TYPES[slot - 1] or not levels:
                for field in ("cooldown", "coefficient_clip", "wg", "burst_cost", "intrinsic_apcp"):
                    emit(field, slug, skill[1], key, NO_SOURCE, note="base action mapping, raw owner, or exact rows unavailable")
                continue
            sid = skill[1]
            overlays = [u for u in upgrades if u[2] == sid]
            detail = "base/B0 fields only; alternative roles and global transforms not included"
            raw_cd = [r.get("cool") for r in levels]
            dsl_cd = [next((scalar(q, "cooldown") for q in reversed(level_blocks(skill, i))
                            if first(q, "cooldown") is not None), 0) for i in range(1, len(levels) + 1)]
            if None in raw_cd:
                cooldown = NO_SOURCE
            elif None in dsl_cd or any(list(nodes(u[3:], "cooldown")) for u in overlays):
                cooldown = MANUAL
            else:
                cooldown = MATCH if raw_cd == dsl_cd else DIFFER
            emit("cooldown", slug, sid, key, cooldown, raw_cd, dsl_cd, detail)
            expected_hits = source_clip(src)
            expected_damage = [r.get("damageFactor") for r in levels]
            ordinary_levels = [[ordinary(x) for x in effects(skill, i).values()] for i in range(1, len(levels) + 1)]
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
                clip_state = UNSUPPORTED if "attack_contact" in impl and "integer_damage" not in impl else MANUAL
            elif any(any(head(n) == "integer_damage" for n in walk(u[3:])) for u in overlays):
                clip_state = MANUAL
            else:
                clip_state = MATCH if clips == [(d, expected_hits) for d in expected_damage] else DIFFER
            emit("coefficient_clip",slug,sid,key,clip_state,(expected_damage,expected_hits),clips,
                 "sequence/conditional/alternate clips not equated; operand comparison does not certify damage math")
            expected_wg = [r.get("wgReduce") for r in levels]
            wgs = []
            for exprs in ordinary_levels:
                groups = [direct_wg(x) for x in exprs if any(head(n) == "wg_damage" for n in walk(x))]
                wgs.append(groups[0] if len(groups) == 1 else None)
            if None in expected_wg:
                wg_state = NO_SOURCE
            elif None in wgs or any(head(n) == "wg_damage" for u in overlays for n in walk(u[3:])):
                wg_state = MANUAL
            else:
                wg_state = MATCH if expected_wg == wgs else DIFFER
            emit("wg",slug,sid,key,wg_state,expected_wg,wgs,"literal contact amounts only, before modifiers")
            costs = src.get("burstAP")
            burst = nodes(skill, "burst")
            existing = [number(b[2]) for b in sorted(burst,key=lambda b: number(b[1]) or -1)]
            old_ranks = [r[1] for r in burst]
            if not costs:
                cost_status = NO_SOURCE
            elif not burst:
                cost_status = UNSUPPORTED
            elif len(costs) != len(burst) or None in existing or len(set(old_ranks)) != len(burst) or any(nodes(u[3:], "burst") for u in overlays):
                cost_status = MANUAL
            else:
                cost_status = MATCH if costs == existing else DIFFER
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
        structural_findings = {(r["unit"],r["check"],r["source_id"]): r["status"] for r in rows}
        ember = next((s for s in nodes(parsed_units.get("summer-knights-dream-ember", []), "skill")
                      if s[1] == "sudden-strike"), [])
        boss = effects(ember, 5).get("boss-after", [])
        witnesses = {
            "OPB-shu-s1-ee-wg": structural_findings.get(("shu","wg","3801")) == MATCH,
            "OPB-summer-ember-s3-cooldown": structural_findings.get(("summer-knights-dream-ember","cooldown","10603")) == MATCH,
            "OPB-summer-ember-s3-boss-nonlethal": (
                any(n == ["combat_tag","target","boss"] for n in walk(boss))
                and any(n[:4] == ["profile_damage","additional","false","false"] and len(n) == 6 and n[4] == "false"
                        for n in walk(boss))),
        }
        for ident, pass_ in witnesses.items():
            item = refs.get(ident)
            verified = bool(item and item["status"] == "resolved" and pass_)
            emit("blocker_registry",item["target"] if item else "", "", ident, MATCH if verified else DIFFER,
                 "resolved with bounded structural witness", note="runtime tests still required for these fixes")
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
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--public-characters", type=Path)
    parser.add_argument("--rows", type=Path)
    parser.add_argument("--strict-structure", action="store_true",
                        help="Fail for proved broken identity, definitions, literal refs or chain registration.")
    args = parser.parse_args()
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
