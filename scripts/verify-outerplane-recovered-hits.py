#!/usr/bin/env python3
"""Verify D4.1 recovered clip associations without importing raw assets.

Args: current legacy anim-events.json, legacy GV 1.11.801 skills.json,
the directory of the public V2 raw Character*Templet JSONs. See D4.1 audit
for immutable links. Cosmetic animation events do not count as hits.
"""
import argparse
import json
from pathlib import Path


def load(path):
    return json.loads(path.read_text(encoding="utf-8"))


def by_id(rows):
    return {item["ID"]: item for item in rows}


def verify(case, models, dispatch, animations, hits, skills):
    name, character, slot, trigger, skill_id, factors, expected = case
    record = models[character]
    assert record["Skill_" + str(slot)] == skill_id, name
    assert dispatch[skill_id]["RangeType"] == "ALL", name
    anim = animations[record["ModelID"]]
    (clip,) = anim["triggers"][trigger]
    actual = []
    event_ids = []
    for item in anim["clips"][clip]:
        event = item.split(",", 1)[0].strip()
        hit = hits.get(event)
        if not hit or "DamageFactor" not in hit:
            continue
        mapped = set(map(str.strip, hit.get("SkillID", "").split(",")))
        assert skill_id in mapped and hit.get("IsAdditiveAttack") == "False", (name, event, mapped)
        count = int(hit["MaxHitCount"]) if hit.get("MultiHit") == "True" else 1
        actual.append([int(hit["DamageFactor"]), count])
        event_ids.append(event)
    assert actual == expected, (name, actual, expected)
    got = [x["damageFactor"] for x in skills[skill_id]["levels"]]
    assert got == factors, (name, got, factors)
    return dict(name=name, skill_id=skill_id, clip=clip, event_ids=event_ids,
                skill_factors=got, hits=actual)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("anim_events", type=Path)
    parser.add_argument("skills", type=Path)
    parser.add_argument("raw", type=Path)
    args = parser.parse_args()
    models = by_id(load(args.raw / "CharacterTemplet.json"))
    dispatch = by_id(load(args.raw / "CharacterSkillTemplet.json"))
    hits = by_id(load(args.raw / "CharacterDamageTemplet.json"))
    forms = by_id(load(args.raw / "CharacterChangeTemplet.json"))
    assert forms["2000119"]["ChangeCharacterID"] == "2000120"
    cases = [
        ("Demiurge Luna / Polar Night", "2000120", 3, "Skill3", "12003",
         [1790, 1890, 2040, 2190, 2390], [[50, 1]] * 5 + [[50, 15]]),
        ("Demiurge Vlada / Raptor", "2000075", 2, "Skill2", "7502",
         [750, 850, 950, 950, 1100], [[50, 8], [300, 1], [300, 1]]),
    ]
    animations, skills = load(args.anim_events), load(args.skills)
    records = [verify(case, models, dispatch, animations, hits, skills) for case in cases]
    broken = hits["2000005_Skill_2_2"]
    assert set(broken["SkillID"].split(",")) == {"502", "519", "520"}
    assert "2000005_Skill_2" not in animations["2000005"]["clips"]
    print(json.dumps(records, indent=2, ensure_ascii=False))


if __name__ == "__main__":
    main()
