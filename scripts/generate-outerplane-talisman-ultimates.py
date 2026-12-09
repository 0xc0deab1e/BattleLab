#!/usr/bin/env python3
"""Render/verify only the marked D3 event_skill predicates, not gear or game data.

C3.1 exposes event_skill, but not an event's ultimate slot. Use the reviewed
GV 1.11.801 roster's (ultimate ...) declarations; do not infer a slot from an
arbitrary chosen or automated skill. The predicate appears in each passive
rank because the DSL has no reusable predicate or runtime equipment-rank
variable. A known ID must never refer to a non-ultimate in the same pack.

Optional --raw-dir checks the same character/skill source used for D2:
https://github.com/Sevih/outerpedia/tree/44ddcafa295d97314524c1616aa380a490c68da6/data/generated
The directory needs characters.json, skills.json and characters-slug-to-id.json.
"""
import argparse
import json
import re
from pathlib import Path

ROSTER_SIZE = 132
EQUIPMENT = {
    "talisman-assassins-charm": 4,
    "talisman-gladiators-charm": 3,
    "talisman-powerful-adventurers-talisman": 1,
}
BEGIN = "      ; BEGIN GV801 ULTIMATE FILTER\n"
END = "\n      ; END GV801 ULTIMATE FILTER"
BLOCK = re.compile(f"({re.escape(BEGIN)}).*?({re.escape(END)})", re.DOTALL)
ULTIMATE = re.compile(r"\(ultimate ([a-z0-9-]+)\)")
SKILL = re.compile(r"\(skill ([a-z0-9-]+)(?=[\s)])")


def predicate(values, depth=0):
    if len(values) == 1:
        return f"(event_skill {values[0]})"
    middle = len(values) // 2
    left = predicate(values[:middle], depth + 1)
    right = predicate(values[middle:], depth + 1)
    if depth >= 4:
        return f"(or {left} {right})"
    indent = " " * (16 + depth * 2)
    return f"(or\n{indent}{left}\n{indent}{right})"


def known_ultimates(units, raw_dir):
    if raw_dir:
        characters, skills, raw_ids = [
            json.loads((raw_dir / name).read_text(encoding="utf-8"))
            for name in ("characters.json", "skills.json", "characters-slug-to-id.json")
        ]
    ultimate_owners = {}
    non_ultimates = set()
    paths = sorted(units.glob("*.battle"))
    if len(paths) != ROSTER_SIZE:
        raise ValueError(f"GV801 D3 roster changed ({len(paths)} != {ROSTER_SIZE}); re-audit it")
    for path in paths:
        source = path.read_text(encoding="utf-8")
        ultimates = ULTIMATE.findall(source)
        all_skills = set(SKILL.findall(source))
        if len(ultimates) != 1 or ultimates[0] not in all_skills:
            raise ValueError(f"Unresolved ultimate declaration: {path.name}")
        ultimate = ultimates[0]
        if ultimate in ultimate_owners:
            raise ValueError(f"Duplicate ultimate ID {ultimate!r}: {path.name}, {ultimate_owners[ultimate]}")
        if raw_dir:
            raw = characters[raw_ids[path.stem]]
            if not any(skills.get(i, {}).get("type") == "ultimate" for i in raw["skills"]):
                raise ValueError(f"No raw ultimate skill: {path.name}")
        ultimate_owners[ultimate] = path.name
        non_ultimates.update(all_skills - {ultimate})
    if overlaps := non_ultimates.intersection(ultimate_owners):
        raise ValueError(f"Ultimate/non-ultimate ID overlaps: {', '.join(sorted(overlaps))}")
    return sorted(ultimate_owners)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--raw-dir", type=Path)
    parser.add_argument("--check", action="store_true", help="fail rather than rewrite drifted predicates")
    args = parser.parse_args()
    pack = Path(__file__).resolve().parents[1] / "content/packs/outerplane"
    ids = known_ultimates(pack / "units", args.raw_dir)
    condition = (
        "      (when (and (event_action_kind selected) (and (= event_burst_level 0)\n"
        f"              {predicate(ids)})))"
    )
    for item_id, expected in EQUIPMENT.items():
        path = pack / "equipment" / f"{item_id}.battle"
        current = path.read_text(encoding="utf-8")
        generated, count = BLOCK.subn(lambda match: match[1] + condition + match[2], current)
        if count != expected:
            raise ValueError(f"Incorrect generated block count in {path.name}: {count} != {expected}")
        if generated != current:
            if args.check:
                raise ValueError(f"Generated predicate differs in {path.name}")
            path.write_text(generated, encoding="utf-8")
    print(f"Verified {len(ids)} unique known ultimate IDs and {sum(EQUIPMENT.values())} predicates.")


if __name__ == "__main__":
    main()
