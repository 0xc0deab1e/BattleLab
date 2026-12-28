#!/usr/bin/env python3
"""Audit caller-supplied, versioned Outerpedia exports. No source downloads or redistribution."""
import argparse
import collections
import json
from pathlib import Path


def audit(source: Path):
    def read(path):
        return json.loads((source / path).read_text(encoding="utf-8"))

    version = read("game-version.json")["resVersion"]
    character_data = read("damage/characters.json")
    buff_data = read("damage/buffs.json")
    growth = read("hero-growth.json")
    solver = read("solver/characters.json")
    curve = read("solver/trust-character.json")
    trust = read("solver/trust-buffs.json")
    assert character_data["resVersion"] == buff_data["resVersion"] == version
    assert curve[1:] == growth["affinityCurve"]
    assert len(curve) == 101 and curve[:2] == [0, 0]
    assert all(b > a for a, b in zip(curve[1:], curve[2:]))
    levels = growth["affinityStatLevels"]
    assert levels == [20, 40, 60, 80, 100]

    stat_names = {"ST_ATK": "atk", "ST_DEF": "def", "ST_HP": "hp"}
    stat_amounts = {"ST_ATK": 60, "ST_DEF": 40, "ST_HP": 300}
    buffs = buff_data["buffs"]
    assert len(trust) == len({row["buffId"] for row in trust}) == 15
    for row in trust:
        b, = buffs[row["buffId"]]
        assert b["type"] == "BT_STAT" and b["targetType"] == "ME"
        assert b["createType"] == "PASSIVE" and b["turnDuration"] == -1
        assert b["applyingType"] == row["apply"] == "OAT_ADD"
        assert b["stat"] == row["stat"] and b["value"] == row["value"] == stat_amounts[b["stat"]]

    rows = []
    characters = character_data["characters"]
    assert set(characters) == set(solver)
    for identifier, char in characters.items():
        links = char.get("trust", [])
        compact = solver[identifier].get("trust")
        gift = char.get("dailyGiftBuffId")
        expected = None
        if links:
            assert [link["level"] for link in links] == levels
            effects = [buffs[link["buffId"]][0] for link in links]
            axis, = {b["stat"] for b in effects}
            assert all(b["type"] == "BT_STAT" and b["applyingType"] == "OAT_ADD" for b in effects)
            expected = {"stat": stat_names[axis],
                        "steps": [[level, b["value"]] for level, b in zip(levels, effects)]}
        gift_value = None
        if gift:
            b, = buffs[gift]
            assert b["type"] == "BT_STAT_PREMIUM" and b["stat"] == "ST_DMG_BOOST"
            assert b["applyingType"] == "OAT_ADD" and b["targetType"] == "ME"
            gift_value = b["value"]
        if compact is not None:
            assert compact == expected, f"compact trust mismatch: {identifier}"
        if solver[identifier].get("giftInfusion") is not None:
            assert solver[identifier]["giftInfusion"] == gift_value
        rows.append({"id": identifier, "stat": expected["stat"] if expected else None,
                     "steps": expected["steps"] if expected else [],
                     "compactMappingPresent": compact is not None,
                     "dailyGiftInfusionPermille": gift_value})
    if version == "1.11.903":
        assert all(row["compactMappingPresent"] == bool(row["steps"]) for row in rows)
        assert all(solver[row["id"]].get("giftInfusion") == row["dailyGiftInfusionPermille"] for row in rows)
    forms = character_data.get("forms", {})
    for form in forms.values():
        original = characters[form["baseId"]]
        assert form.get("trust") == original.get("trust")
        assert form.get("dailyGiftBuffId") == original.get("dailyGiftBuffId")
    return {
        "resource": version, "characters": len(rows), "forms": len(forms),
        "trustThresholdExp": {str(level): curve[level] for level in levels},
        "rewardAxes": dict(collections.Counter(row["stat"] or "no-link" for row in rows)),
        "compactMappings": sum(row["compactMappingPresent"] for row in rows),
        "dailyGift": dict(collections.Counter(str(row["dailyGiftInfusionPermille"] or "no-link") for row in rows)),
        "rows": rows,
    }


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--rows", action="store_true", help="Include character mapping evidence in local output")
    args = parser.parse_args()
    result = audit(args.source)
    if not args.rows:
        del result["rows"]
    print(json.dumps(result, ensure_ascii=False, indent=2))
