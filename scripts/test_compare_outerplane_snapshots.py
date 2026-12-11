"""Synthetic end-to-end fixtures for the read-only D35 CLI."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


SCRIPT = Path(__file__).with_name("compare-outerplane-snapshots.py").resolve()


def minimal(version):
    def actor(hero, skill, hp=200):
        return {"id": hero, "skills": [{"slot": 1, "id": skill}],
                "baseStats": {"HP": {"min": 100, "max": hp}}, "evolution": []}

    def skill(ident, damage, buff="buff"):
        return {"id": ident, "type": "SKT_FIRST", "hits": [1], "levels": [
            {"level": 1, "damageFactor": damage, "wgReduce": 1,
             "buffIds": [buff], "cool": 2, "startCool": 0}
        ]}

    def visible(ident, name):
        return {"id": ident, "type": "first", "name": {"en": name}, "levels": [{"level": 1}]}

    def piece(ident):
        return {"id": ident, "subType": "ITS_EQUIP_EXCLUSIVE", "basicStar": 5, "mainOptionGroups": ["1"],
                "subOptionGroups": [], "uniqueOptionGroups": ["2"], "setOptionGroups": []}

    chars = {"70001": actor("70001", "10"),
             "70002": actor("70002", "30")}
    skills = {"10": skill("10", 1100), "30": skill("30", 1300)}
    visible_chars = {key: {"id": key, "name": {"en": "Synthetic " + key},
                           "skills": [r["id"] for r in row["skills"]]} for key, row in chars.items()}
    visible_skills = {key: visible(key, "Synthetic " + key) for key in skills}
    pieces = {"100": {**piece("100"), "characterLimit": "70001"}}
    buffs = {"buff": [{"level": 1, "value": 10}]}
    if version == "9.9.2":
        chars["70001"]["baseStats"]["HP"]["max"] = 210
        skills["10"]["levels"][0]["damageFactor"] = 1200
        buffs["buff"][0]["value"] = 12
        visible_skills["10"]["name"]["en"] = "Different synthetic display name"
        chars["70002"]["skills"][0]["id"] = "31"
        visible_chars["70002"]["skills"] = ["31"]
        del skills["30"]
        del visible_skills["30"]
        skills["31"] = skill("31", 1400)
        visible_skills["31"] = visible("31", "Remap candidate")
        chars["70003"] = actor("70003", "32")
        visible_chars["70003"] = {"id": "70003", "skills": ["32"], "name": {"en": "New synthetic character"}}
        skills["32"] = skill("32", 1420)
        visible_skills["32"] = visible("32", "Another move")
        pieces["101"] = {**piece("101"), "characterLimit": "70001"}
    return {
        "game-version.json": {"resVersion": version},
        "damage/characters.json": {"resVersion": version, "characters": chars, "skills": skills},
        "damage/buffs.json": {"resVersion": version, "buffs": buffs, "trust": [], "unresolved": []},
        "damage/equipment.json": {"resVersion": version, "pieces": pieces,
                                  "optionGroups": {"1": [{"id": "1", "stat": "ST_ATK"}]},
                                  "specialGroups": {"2": [{"level": 1}]}, "enchant": [],
                                  "breakLimits": [], "singularity": [], "artifacts": []},
        "damage/growth.json": {"resVersion": version, "transcend": [], "archive": [], "maxLevelSteps": [],
                               "awakening": [], "monad": [], "guildMaxHp": [], "titleMaxHp": []},
        "characters.json": visible_chars, "skills.json": visible_skills,
    }


class SnapshotCli(unittest.TestCase):
    def setUp(self):
        task = tempfile.TemporaryDirectory()
        self.addCleanup(task.cleanup)
        self.root = Path(task.name)
        self.before, self.after, self.repo = [self.root / name for name in ("before", "after", "repo")]
        self.save(self.before, minimal("9.9.1"))
        self.save(self.after, minimal("9.9.2"))
        pack = self.repo / "content/packs/outerplane"
        self.dsl = pack / "units/keep-this.battle"
        self.dsl.parent.mkdir(parents=True)
        self.dsl.write_text("(unit keep-this (skill authored (effect local (status proof 3))))\n", encoding="utf-8")
        self.save(pack, {"registrations/units.json": {"entries": [
            {"id": "keep-this", "kind": "unit", "file": "units/keep-this.battle"}
        ]}})
        mapping = pack / "observations/resource-audit-gv1.11.801.csv"
        mapping.parent.mkdir()
        mapping.write_text("unit,hero_id\nkeep-this,70001\n", encoding="utf-8")

    def save(self, base, files):
        for file, obj in files.items():
            path = base / file
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(json.dumps(obj), encoding="utf-8")

    def invoke(self, before=None, after=None):
        return subprocess.run([sys.executable, str(SCRIPT), str(before or self.before),
                               str(after or self.after), "--repo", str(self.repo),
                               "--before-ref", "synthetic-1", "--after-ref", "synthetic-2"],
                              check=False, capture_output=True, text=True)

    def success(self, before=None, after=None):
        result = self.invoke(before, after)
        self.assertEqual(result.returncode, 0, result.stderr)
        return json.loads(result.stdout)

    def error(self, phrase):
        result = self.invoke()
        self.assertEqual(result.returncode, 2, result.stderr)
        self.assertIn(phrase, result.stderr)
        self.assertEqual(result.stdout, "")

    def test_equal_version_with_identical_content_has_no_changes(self):
        report = self.success(self.before, self.before)
        self.assertEqual(report["changes"], [])
        self.assertEqual(report["updateCandidates"], [])
        self.assertEqual(report["registrationCandidates"], [])
        self.assertEqual(report["before"]["sha256"], report["after"]["sha256"])

    def test_diff_separates_candidate_scalar_presentation_reference_and_new_objects(self):
        data = self.success()
        self.assertEqual({(row["rowKind"], row["sourceId"]) for row in data["registrationCandidates"]},
                         {("skill", "31"), ("skill", "32"), ("character", "70003"), ("equipment", "101")})
        repl, = data["sourceIdReplacements"]
        self.assertEqual((repl["characterId"], repl["slot"], repl["beforeId"], repl["afterId"]),
                         ("70002", 1, "30", "31"))
        self.assertIn("manual", repl["disposition"])
        gear = next(row for row in data["registrationCandidates"] if row["rowKind"] == "equipment")
        self.assertIn("registered owner", gear["disposition"])
        self.assertEqual(gear["relatedContent"][0]["contentId"], "outerplane/keep-this")
        self.assertGreater(data["counts"]["references"], 0)
        self.assertEqual(data["counts"]["presentation"], 1)
        self.assertEqual(data["counts"]["removed"], 2)  # raw and public link to the removed old skill
        candidates = {item["change"]: item for item in data["updateCandidates"]}
        self.assertEqual(candidates["skill-coefficient"]["before"], 1100)
        self.assertEqual(candidates["skill-coefficient"]["after"], 1200)
        self.assertEqual(candidates["skill-coefficient"]["relatedBuffChanges"], ["buff"])
        self.assertEqual(candidates["stats-growth"]["content"][0]["contentId"], "outerplane/keep-this")

    def test_candidate_held_when_targeting_clip_or_effect_links_also_change(self):
        path = self.after / "damage/characters.json"
        data = json.loads(path.read_text())
        data["skills"]["10"]["hits"] = [2, 1]
        self.save(self.after, {"damage/characters.json": data})
        report = self.success()
        self.assertNotIn("skill-coefficient", {row["change"] for row in report["updateCandidates"]})
        self.assertIn("skill-coefficient", report["counts"])

    def test_determinism_and_no_writes_to_source_content_or_fixtures(self):
        fixture = self.repo / "regression.json"
        fixture.write_text("manual witness", encoding="utf-8")
        prior = {x: x.read_bytes() for x in self.root.rglob("*") if x.is_file()}
        first = self.invoke()
        self.assertEqual(first.returncode, 0, first.stderr)
        self.assertEqual(first.stdout, self.invoke().stdout)
        self.assertEqual(prior, {x: x.read_bytes() for x in self.root.rglob("*") if x.is_file()})

    def test_missing_skill_and_buff_rejected_without_output(self):
        path = self.after / "damage/characters.json"
        data = json.loads(path.read_text())
        del data["skills"]["10"]
        self.save(self.after, {"damage/characters.json": data})
        self.error("missing referenced damage skill")

        data = minimal("9.9.2")["damage/characters.json"]
        data["skills"]["10"]["levels"][0]["buffIds"] = ["bogus"]
        self.save(self.after, {"damage/characters.json": data})
        self.error("missing referenced buff")

    def test_invalid_equipment_option_reference_fails_on_new_missing_group(self):
        equipment = minimal("9.9.2")["damage/equipment.json"]
        equipment["pieces"]["101"]["mainOptionGroups"].append("333")
        self.save(self.after, {"damage/equipment.json": equipment})
        self.error("new unresolved equipment option groups")
        baseline = minimal("9.9.1")["damage/equipment.json"]
        baseline["pieces"]["100"]["mainOptionGroups"].append("333")
        self.save(self.before, {"damage/equipment.json": baseline})
        self.assertEqual(self.success()["after"]["unresolvedOptionGroups"], [["mainOptionGroups", "333"]])

    def test_invalid_schema_mixed_version_type_and_duplicate_rows(self):
        updated = minimal("9.9.2")
        source = updated["damage/characters.json"]
        source["resVersion"] = "9.9.9"
        self.save(self.after, {"damage/characters.json": source})
        self.error("resVersion must be")
        source.pop("characters")
        self.save(self.after, {"damage/characters.json": source})
        self.error("unsupported schema")

        source = minimal("9.9.2")["damage/characters.json"]
        source["skills"]["10"]["levels"][0]["damageFactor"] = True
        self.save(self.after, {"damage/characters.json": source})
        self.error("expected integer")
        source["skills"]["10"]["levels"][0]["damageFactor"] = 1000
        source["skills"]["10"]["levels"] *= 2
        self.save(self.after, {"damage/characters.json": source})
        self.error("duplicate level")
        (self.after / "game-version.json").write_text(
            '{"resVersion":"9.9.2","resVersion":"9.9.3"}', encoding="utf-8")
        self.error("duplicate key")

    def test_real_candidate_only_for_manifest_mapped_unchanged_identity(self):
        rows = self.success()["registrationCandidates"]
        santa = next(row for row in rows if row["rowKind"] == "character")
        self.assertIsNone(santa["content"])
        path = self.repo / "content/packs/outerplane/observations/resource-audit-gv1.11.801.csv"
        path.write_text("unit,hero_id\nkeep-this,70003\n", encoding="utf-8")
        rows = self.success()["registrationCandidates"]
        mapped = next(row for row in rows if row["rowKind"] == "character")
        self.assertEqual(mapped["content"]["contentId"], "outerplane/keep-this")
        self.assertIn("mapped source ID", mapped["disposition"])


if __name__ == "__main__":
    unittest.main()
