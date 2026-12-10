#!/usr/bin/env python3
"""Report scoped OUTERPLANE coverage using only repository-owned evidence."""
from __future__ import annotations

import argparse
from collections import Counter
import csv
import importlib.util
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET


ROLE_COLUMN = "raw strikes (id/type/target/range/damageFactor/clip/WG/GainAP/GainCP/buffs)"
ROLE_ID = re.compile(r"[0-9]+_chain_[a-z0-9_]+", re.IGNORECASE)
TEST_ROOT = Path("tests/BattleLab.Dsl.Tests")
TEST_PROJECT = TEST_ROOT / "BattleLab.Dsl.Tests.fsproj"
TEST_DECLARATION = re.compile(
    r"(?m)^(?:\[<Test(?:Case\([^\n]*\))?>\][ \t]*\n)+let ([A-Za-z][A-Za-z0-9_]*)\b"
)
# Exact historical review links, not inferred from F# test names or a manifest's Tested flag.
D7_WITNESSES = {
    "OPB-shu-s1-ee-wg": ("shu", "OuterplaneResourceTests.fs", (
        "shuSelectedBasicAndBurstsUseOneWgSettlement", "shuFallbackAssistDoesNotInheritSelectedOrGearWg",
    )),
    "OPB-summer-ember-s3-cooldown": ("summer-knights-dream-ember", "SummerEmberTests.fs", (
        "normalUltimateUsesLevelValues",
    )),
    "OPB-summer-ember-s3-boss-nonlethal": ("summer-knights-dream-ember", "SummerEmberTests.fs", (
        "ultimateBossFixedDamageFollowsOrdinaryDamageAndCannotDefeat", "fullResourceDoublesAndIsConsumed",
    )),
}
# Explicit reviewed observation sample, intentionally not an inventory inferred from prose or Confirmed labels.
GAME_WITNESSES = {
    "demiurge-luna": {
        "observation": "content/packs/outerplane/observations/demiurge-luna.md#극야-s3-사용자-관측",
        "scope": "극야 S3: 처치 수가 아니라 공격한 대상 수를 집계",
        "normalized_game_trace_compared": False,
        "limit": "게임 버전·대상과 처치 수별 상세 재현 입력 미제공",
    },
}


def verifier():
    path = Path(__file__).with_name("verify-outerplane-content.py")
    spec = importlib.util.spec_from_file_location("outerplane_d7_verifier", path)
    result = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(result)
    return result


def json_file(path):
    return json.loads(path.read_text(encoding="utf-8"))


def indexed_rows(path, key):
    with path.open(encoding="utf-8", newline="") as stream:
        result = {}
        for row in csv.DictReader(stream):
            name = row[key]
            if not name or name in result:
                raise ValueError(f"{path}: missing/duplicate {key}: {name!r}")
            result[name] = row
    return result


def declaration(parser, pack, slug, entries):
    checks = {"unique_manifest_unit": len(entries) == 1, "local_unit_declared": False,
              "regular_slots_1_2_3": False, "chain_skill_declared": False}
    if len(entries) != 1:
        return checks
    path = (pack / entries[0]["file"]).resolve()
    if not path.is_relative_to(pack.resolve()) or not path.is_file():
        return checks
    try:
        root = parser.forms(path.read_text(encoding="utf-8"))
        if (len(root) != 1 or not isinstance(root[0], list) or len(root[0]) < 2
                or parser.head(root[0]) != "unit" or parser.token(root[0][1]) != slug):
            return checks
        checks["local_unit_declared"] = True
        skills = [node for node in parser.nodes(root[0], "skill") if len(node) >= 2]
        slots = Counter(parser.scalar(skill, "slot") for skill in skills)
        checks["regular_slots_1_2_3"] = all(slots[n] == 1 for n in (1, 2, 3))
        checks["chain_skill_declared"] = sum(skill[1] == "chain-strike" for skill in skills) == 1
    except (ValueError, OSError):
        pass
    return checks


def role_ids(row):
    if not row:
        return None
    strikes = json.loads(row[ROLE_COLUMN])
    raw = {effect for strike in strikes for effect in strike["buffs"] if ROLE_ID.fullmatch(effect)}
    mapped = {part.strip() for part in row["D6 role effect IDs implemented"].split(";") if part.strip()}
    return {
        "raw_effect_ids": sorted(raw),
        "audit_mapped_raw_ids": sorted(raw & mapped),
        "not_mapped_raw_ids": sorted(raw - mapped),
        "additional_evidence_labels": sorted(mapped - raw),
        "audit_role_scope": row["D6 role runtime verification"],
    }


def runtime_links(root, ledger):
    result = {}
    project = ET.parse(root / TEST_PROJECT)
    included = {node.attrib.get("Include") for node in project.iter("Compile")}
    for blocker, (slug, file, tests) in D7_WITNESSES.items():
        if blocker not in ledger:
            raise ValueError(f"Missing blocker witness {blocker}")
        row = ledger[blocker]
        if row["target"] != slug:
            raise ValueError(f"Wrong character for blocker witness {blocker}")
        path = TEST_ROOT / file
        declared = set(TEST_DECLARATION.findall((root / path).read_text(encoding="utf-8"))) \
            if (root / path).is_file() else set()
        result.setdefault(slug, []).append({
            "blocker_id": blocker, "test_file": path.as_posix(), "test_names": list(tests),
            "test_declarations_present": file in included and set(tests) <= declared,
        })
    return result


def report(root):
    parser = verifier()
    pack = root / "content/packs/outerplane"
    observation = pack / "observations"
    roster = indexed_rows(observation / "resource-audit-gv1.11.801.csv", "unit")
    if len({row["hero_id"] for row in roster.values()}) != len(roster):
        raise ValueError("Duplicate raw character ID in the D1 roster")
    roles = indexed_rows(observation / "chain-audit-gv1.11.801.csv", "unit")
    ledger = indexed_rows(observation / "d7-blocker-registry.csv", "blocker_id")
    runtime = runtime_links(root, ledger)
    entries = {}
    fixture_refs = Counter()
    for path in sorted((pack / "registrations").glob("*.json")):
        fragments = json_file(path)
        for entry in fragments.get("entries", []):
            if entry["kind"] == "unit":
                entries.setdefault(entry["id"], []).append(entry)
        for scenario in fragments.get("scenarios", []):
            expected = (pack / scenario["file"]).with_suffix(".expected.json")
            if expected.is_file() and (pack / scenario["file"]).is_file():
                fixture_refs.update(set(scenario.get("definitions", [])))
    characters = []
    for slug in sorted(set(roster) | set(entries)):
        candidates = entries.get(slug, [])
        unit = candidates[0] if len(candidates) == 1 else {}
        game = GAME_WITNESSES.get(slug)
        if game and not (root / game["observation"].split("#", 1)[0]).is_file():
            raise ValueError(f"Missing observation reference for {slug}")
        characters.append({
            "unit": slug,
            "hero_id": roster.get(slug, {}).get("hero_id"),
            "declaration": declaration(parser, pack, slug, candidates),
            "known_original_effects": {
                "chain_role_audit": role_ids(roles.get(slug)),
                "d7_scope_audit": [
                    {"blocker_id": blocker, "status": ledger[blocker]["status"],
                     "source_ids_text": ledger[blocker]["source_effect_ids"]}
                    for blocker, (actor, _, _) in D7_WITNESSES.items() if actor == slug
                ],
                "overall_character_completion": None,
            },
            "runtime_evidence": {
                "manifest_label": unit.get("verification"),
                "registered_scenarios_with_expected_results": fixture_refs[f"outerplane/{slug}"],
                "d7_effect_witnesses": runtime.get(slug, []),
                "overall_effect_execution_completion": None,
            },
            "real_game_evidence": {
                "reviewed_scoped_observation": game,
                "overall_game_parity_completion": None,
            },
        })
    only_roster = [c for c in characters if c["hero_id"] is not None]
    role_rows = [row for c in only_roster if (row := c["known_original_effects"]["chain_role_audit"]) is not None]
    d7_rows = [w for c in only_roster for w in c["runtime_evidence"]["d7_effect_witnesses"]]
    d7_audit = [w for c in only_roster for w in c["known_original_effects"]["d7_scope_audit"]]
    games = [g for c in only_roster if (g := c["real_game_evidence"]["reviewed_scoped_observation"]) is not None]
    orphan_roles = sorted(set(roles) - set(roster))
    unpaired_witnesses = sorted((set(runtime) | set(GAME_WITNESSES)) - set(roster))
    if unpaired_witnesses:
        raise ValueError(f"Witness references character absent from roster: {unpaired_witnesses}")
    legacy = json_file(observation / "d7-content-coverage-gv1.11.801.json")
    aggregate = {
        "reference_roster_characters": len(only_roster),
        "extra_manifest_unit_ids": sorted(set(entries) - set(roster)),
        "chain_audit_ids_outside_roster": orphan_roles,
        "declaration": {
            "characters_with_all_four_static_checks": sum(all(c["declaration"].values()) for c in only_roster),
        },
        "known_original_effects": {
            "characters_with_chain_role_audit": len(role_rows),
            "mapped_source_role_id_pairs": sum(len(x["audit_mapped_raw_ids"]) for x in role_rows),
            "source_role_id_pairs_in_existing_audit": sum(len(x["raw_effect_ids"]) for x in role_rows),
            "characters_with_all_ids_mapped_and_role_marked_applied_by_audit": sum(
                bool(x["raw_effect_ids"]) and not x["not_mapped_raw_ids"] and x["audit_role_scope"] == "적용"
                for x in role_rows
            ),
            "d7_resolved_scope_ids": sum(w["status"] == "resolved" for w in d7_audit),
            "d7_scope_ids_reviewed": len(d7_audit),
            "overall_character_completion": None,
        },
        "runtime_evidence": {
            "manifest_labels": dict(Counter(c["runtime_evidence"]["manifest_label"] or "Unknown" for c in only_roster)),
            "characters_referenced_by_registered_fixture": sum(
                c["runtime_evidence"]["registered_scenarios_with_expected_results"] > 0 for c in only_roster
            ),
            "characters_with_scoped_d7_test_links": sum(
                any(w["test_declarations_present"] for w in c["runtime_evidence"]["d7_effect_witnesses"])
                for c in only_roster
            ),
            "d7_scope_ids_with_linked_tests": sum(w["test_declarations_present"] for w in d7_rows),
            "d7_scope_ids_reviewed": len(d7_rows),
            "overall_effect_execution_completion": None,
        },
        "real_game_evidence": {
            "characters_with_observation_in_reviewed_sample": len(games),
            "observations_with_normalized_game_trace_compared": sum(g["normalized_game_trace_compared"] for g in games),
            "observation_sample_size": len(games),
            "overall_game_parity_completion": None,
        },
    }
    return {"summary": aggregate, "characters": characters,
            "legacy_d7_snapshot": legacy}


def main():
    arg = argparse.ArgumentParser(description=__doc__)
    arg.add_argument("--repo", type=Path, default=Path(__file__).resolve().parents[1])
    arg.add_argument("--summary", action="store_true", help="Show only aggregate and legacy values.")
    args = arg.parse_args()
    result = report(args.repo)
    if args.summary:
        result.pop("characters")
    print(json.dumps(result, ensure_ascii=False, sort_keys=True, indent=2))


if __name__ == "__main__":
    main()
