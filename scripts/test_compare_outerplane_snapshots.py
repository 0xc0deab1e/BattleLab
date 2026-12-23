"""Synthetic end-to-end fixtures for snapshot diff and guarded refresh."""
import json
from hashlib import sha256
from pathlib import Path
from shutil import copyfile
import subprocess
import sys
import tempfile
import unittest

from outerplane_static_update import digest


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


def extend_source(source, version="1.11.903"):
    """Synthetic shape of the pinned GV902/903 export, no upstream data copied."""
    for doc in source.values():
        if "resVersion" in doc:
            doc["resVersion"] = version
    dc = source["damage/characters.json"]
    form = json.loads(json.dumps(dc["characters"]["70001"]))
    form.update(id="70009", baseId="70001", changeType="FORM_CHANGE", dailyGiftBuffId="buff")
    form["skills"] = [{"slot": 1, "id": "99"}]
    dc["forms"] = {"70009": form}
    dc["skills"]["99"] = {**dc["skills"]["10"], "id": "99"}
    dc["characters"]["70001"]["dailyGiftBuffId"] = "buff"
    buffs = source["damage/buffs.json"]
    buffs["groups"] = {"1": {"buffIds": ["buff"], "rates": [1000]}}
    buffs["tooltipGroups"] = {"1": [1, 1001]}
    buffs["buffs"]["group"] = [{"level": 1, "type": "BT_GROUP", "value": 1}]
    source["damage/growth.json"]["personalGift"] = [{
        "id": "1001", "groupId": "6", "groupType": "PERSONAL", "nodeType": "ANT_MAIN",
        "applyType": "AAT_NONE", "applyTypeValue": 0, "requireMainNodeId": "0",
        "requireMainNodeLevel": 0, "levels": [{"level": 1, "optionType": "IOT_BUFF",
                                             "value": 0, "buffId": "buff"}],
    }]
    return source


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

    def invoke(self, before=None, after=None, mode=None):
        return subprocess.run([sys.executable, str(SCRIPT), str(before or self.before),
                               str(after or self.after), "--repo", str(self.repo),
                               "--before-ref", "synthetic-1", "--after-ref", "synthetic-2",
                               *([mode] if mode else [])],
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

    def test_extended_profile_preserves_playable_index_and_separates_new_data(self):
        for version in ("1.11.902", "1.11.903"):
            with self.subTest(version=version):
                base = minimal("1.11.802")
                ext = extend_source(minimal("1.11.802"), version)
                # Same playable inputs remain, with one new form skill; no invented playable registration.
                self.save(self.before, base)
                self.save(self.after, ext)
                data = self.success()
                self.assertEqual(data["before"]["sourceProfile"], "base")
                self.assertEqual(data["after"]["sourceProfile"], "extended")
                self.assertEqual(data["after"]["extensionRows"],
                                 {"forms": 1, "groups": 1, "tooltipGroups": 1, "personalGift": 1})
                self.assertEqual(data["registrationCandidates"], [])
                self.assertEqual(data["sourceIdReplacements"], [])
                self.assertEqual(data["updateCandidates"], [])
                form_skill = next(row for row in data["changes"]
                                  if row["table"] == "skills" and row["sourceId"] == "99")
                self.assertEqual(form_skill["formOwnerIds"], ["70009"])
                self.assertIn("not playable registration", form_skill["reviewScope"])
                self.assertEqual({row["table"] for row in data["changes"] if row.get("reviewScope")},
                                 {"forms", "groups", "tooltipGroups", "personalGift", "skills", "characters"})
                self.assertEqual(self.success(self.after, self.after)["changes"], [])

    def test_extended_profile_rejects_mixed_layouts_unknown_fields_and_invalid_references(self):
        mutations = [
            ("incomplete extended source tables", lambda x: x["damage/characters.json"].pop("forms")),
            ("unsupported schema", lambda x: x["damage/buffs.json"].update(unknown={})),
            ("missing referenced base character", lambda x: x["damage/characters.json"]["forms"]["70009"].update(baseId="123")),
            ("form ID overlaps", lambda x: x["damage/characters.json"]["forms"].update(
                {"70001": x["damage/characters.json"]["characters"]["70001"]})),
            ("missing referenced damage skill", lambda x: x["damage/characters.json"]["forms"]["70009"]["skills"][0].update(id="777")),
            ("missing referenced buff", lambda x: x["damage/characters.json"]["characters"]["70001"].update(dailyGiftBuffId="bogus")),
            ("missing referenced buff", lambda x: x["damage/buffs.json"]["groups"]["1"].update(buffIds=["bogus"])),
            ("invalid group rate vector", lambda x: x["damage/buffs.json"]["groups"]["1"].update(rates=[10, 20])),
            ("missing referenced buff group", lambda x: x["damage/buffs.json"]["buffs"]["group"][0].update(value=999)),
            ("expected numeric tooltip IDs", lambda x: x["damage/buffs.json"]["tooltipGroups"].update({"1": ["1"]})),
            ("missing or invalid personal gift prerequisite", lambda x: x["damage/growth.json"]["personalGift"][0].update(requireMainNodeId="999")),
            ("duplicate source row", lambda x: x["damage/growth.json"]["personalGift"].append(x["damage/growth.json"]["personalGift"][0])),
            ("missing referenced buff", lambda x: x["damage/growth.json"]["personalGift"][0]["levels"][0].update(buffId="bogus")),
        ]
        for phrase, mutate in mutations:
            with self.subTest(phrase=phrase):
                ext = extend_source(minimal("9.9.1"))
                mutate(ext)
                self.save(self.after, ext)
                self.error(phrase)

    def test_presentation_only_metadata_and_level_text_are_not_effect_changes(self):
        base, ext = minimal("1.11.802"), extend_source(minimal("1.11.802"))
        ext["skills.json"]["10"]["levels"][0]["desc"] = {"kr": "Synthetic text"}
        ext["damage/buffs.json"]["buffs"]["buff"][0]["noIcon"] = True
        self.save(self.before, base)
        self.save(self.after, ext)
        cases = {(r["table"], r["sourceId"], r["path"]): r["change"] for r in self.success()["changes"]}
        self.assertEqual(cases[("publicSkills", "10", "/levels")], "presentation")
        self.assertEqual(cases[("buffs", "buff", "")], "presentation")
        ext["skills.json"]["10"]["levels"][0]["vars"] = {"effect": {"t": "2"}}
        ext["damage/buffs.json"]["buffs"]["buff"][0]["value"] = 20
        self.save(self.after, ext)
        cases = {(r["table"], r["sourceId"], r["path"]): r["change"] for r in self.success()["changes"]}
        self.assertEqual(cases[("publicSkills", "10", "/levels")], "manual")
        self.assertEqual(cases[("buffs", "buff", "")], "effect")

    def test_extended_group_changes_refuse_an_existing_reviewed_binding(self):
        self.stage_refresh()
        # Base snapshot already had a BT_GROUP row but lacked the group table.
        for root in (self.before, self.after):
            files = {str(file.relative_to(root)): json.loads(file.read_text()) for file in root.rglob("*.json")}
            files["damage/buffs.json"]["buffs"]["buff"][0].update(type="BT_GROUP", value=1)
            if root == self.after:
                extend_source(files)
                files["damage/buffs.json"]["buffs"]["child"] = [{"level": 1, "value": 5}]
                files["damage/buffs.json"]["groups"]["1"]["buffIds"] = ["child"]
                for row in files["damage/characters.json"]["skills"]["10"]["levels"]:
                    row.update(cool=2, wgReduce=1)
            self.save(root, files)
        key = "scripts/outerplane-static-bindings.json"
        data = json.loads((self.repo / key).read_text())
        binding = data["bindings"][0]
        old_skill = json.loads((self.before / "damage/characters.json").read_text())["skills"]["10"]
        old_skill["levels"] = {str(row["level"]): dict(row, damageFactor=None, cool=None, wgReduce=None)
                               for row in old_skill["levels"]}
        old_buff = json.loads((self.before / "damage/buffs.json").read_text())["buffs"]["buff"]
        binding["sourceContextSha256"] = digest([old_skill, {"buff": old_buff}])
        self.save(self.repo, {key: data})
        original = self.dsl.read_bytes()
        result = self.invoke(mode="--plan")
        self.assertEqual(result.returncode, 0, result.stderr)
        report = json.loads(result.stdout)
        self.assertEqual(report["refresh"]["files"], [])
        self.assertIn("source context changed", report["refresh"]["outcomes"][0]["reason"])
        self.assertTrue(next(row for row in report["updateCandidates"]
                             if row["sourceId"] == "10")["relatedGroupChanges"])
        self.assertEqual(self.invoke(mode="--apply").returncode, 0)
        self.assertEqual(original, self.dsl.read_bytes())

    def test_form_shared_skill_is_not_an_isolated_scalar_candidate_or_binding(self):
        self.stage_refresh()
        ext = {str(file.relative_to(self.after)): json.loads(file.read_text())
               for file in self.after.rglob("*.json")}
        extend_source(ext)
        ext["damage/characters.json"]["forms"]["70009"]["skills"][0]["id"] = "10"
        for row in ext["damage/characters.json"]["skills"]["10"]["levels"]:
            row.update(cool=2, wgReduce=1)
        self.save(self.after, ext)
        result = self.invoke(mode="--plan")
        self.assertEqual(result.returncode, 0, result.stderr)
        report = json.loads(result.stdout)
        self.assertEqual(report["updateCandidates"], [])
        self.assertEqual(report["refresh"]["files"], [])
        self.assertIn("ownership or slot", report["refresh"]["outcomes"][0]["reason"])
        self.assertEqual(self.invoke(mode="--apply").returncode, 0)

    def stage_refresh(self):
        base = minimal("9.9.1")
        post = minimal("9.9.1")
        for name, doc in post.items():
            if "resVersion" in doc:
                doc["resVersion"] = "9.9.3"
        post["damage/characters.json"]["skills"]["10"]["levels"][0].update(damageFactor=1200, cool=3, wgReduce=2)
        for collection in (base, post):
            levels = collection["damage/characters.json"]["skills"]["10"]["levels"]
            levels.append(dict(levels[0], level=2))
        self.save(self.before, base)
        self.save(self.after, post)
        self.dsl.write_text("(unit keep-this (skill authored (cooldown 2)"
                            " (effect a (integer_damage 1100 roll)) (effect b (wg_damage 1))))\n")
        before_skill = base["damage/characters.json"]["skills"]["10"]
        levels = {str(level["level"]): dict(level, damageFactor=None, cool=None, wgReduce=None)
                  for level in before_skill["levels"]}
        before_skill["levels"] = levels
        key = lambda field, anchor, minimum: {"sourcePaths": [f"/levels/{i}/{field}" for i in (1, 2)],
                                               "anchor": anchor, "min": minimum}
        self.save(self.repo, {"scripts/outerplane-static-bindings.json": {"schema": 1, "bindings": [{
            "table": "skills", "heroId": "70001", "sourceSlot": 1, "sourceId": "10",
            "contentId": "outerplane/keep-this",
            "sourceContextSha256": digest([before_skill, base["damage/buffs.json"]["buffs"]]),
            "dslSha256": sha256(self.dsl.read_bytes()).hexdigest(),
            "operands": [key("damageFactor", "(integer_damage {value} roll)", 1),
                         key("cool", "(cooldown {value})", 0),
                         key("wgReduce", "(wg_damage {value})", 1)]
        }]}})
        impact = self.repo / "tools/ci/impact.py"
        impact.parent.mkdir(parents=True)
        copyfile(SCRIPT.parents[1] / "tools/ci/impact.py", impact)
        subprocess.run(["git", "init", "-q", str(self.repo)], check=True)

    def test_guarded_cli_plan_and_apply(self):
        self.stage_refresh()
        original = self.dsl.read_bytes()
        plan = self.invoke(mode="--plan")
        self.assertEqual(plan.returncode, 0, plan.stderr)
        self.assertEqual(self.dsl.read_bytes(), original)
        refresh = json.loads(plan.stdout)["refresh"]
        self.assertEqual(refresh["verification"], ["audit", "native", "parity"])
        self.assertEqual(refresh["outcomes"][0]["disposition"], "planned")
        self.assertEqual(refresh["manualReviewCount"], 0)
        result = self.invoke(mode="--apply")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(json.loads(result.stdout)["refresh"]["outcomes"][0]["disposition"], "applied")
        self.assertEqual(self.dsl.read_bytes(), original.replace(b"cooldown 2", b"cooldown 3")
                         .replace(b"integer_damage 1100", b"integer_damage 1200").replace(b"wg_damage 1", b"wg_damage 2"))
        self.assertEqual(json.loads(self.invoke(mode="--apply").stdout)["refresh"]["files"], [])

    def test_guard_rejects_partial_levels_related_effect_and_local_edit(self):
        self.stage_refresh()
        snapshot = self.after / "damage/characters.json"
        post = json.loads(snapshot.read_text())
        post["skills"]["10"]["levels"][1]["wgReduce"] = 1
        self.save(self.after, {"damage/characters.json": post})
        result = json.loads(self.invoke(mode="--apply").stdout)["refresh"]
        self.assertEqual(result["files"], [])
        self.assertIn("all change together", result["outcomes"][0]["reason"])
        post["skills"]["10"]["levels"][1]["wgReduce"] = 2
        self.save(self.after, {"damage/characters.json": post})
        effects = json.loads((self.after / "damage/buffs.json").read_text())
        effects["buffs"]["buff"][0]["value"] = 999
        self.save(self.after, {"damage/buffs.json": effects})
        result = json.loads(self.invoke(mode="--apply").stdout)["refresh"]
        self.assertEqual(result["files"], [])
        self.assertIn("source context changed", result["outcomes"][0]["reason"])
        effects["buffs"]["buff"][0]["value"] = 10
        self.save(self.after, {"damage/buffs.json": effects})
        self.dsl.write_text(self.dsl.read_text() + "; manually reviewed note\n")
        result = json.loads(self.invoke(mode="--apply").stdout)["refresh"]
        self.assertEqual(result["files"], [])
        self.assertIn("manually edited", result["outcomes"][0]["reason"])
        self.assertTrue(self.dsl.read_text().endswith("; manually reviewed note\n"))

    def test_generated_bindings_stay_review_only_then_merge_same_file_edits(self):
        self.stage_refresh()
        source = (
            "; 동일한 숫자를 보존\n"
            "(unit keep-this (stats (speed 1200) (attack 1100))\n"
            " (skill authored (slot 1) (cooldown 2)"
            " (effect attack (targets chosen (integer_damage 1100 roll)))"
            " (effect source-wg (targets (contacts action) (wg_damage 1)))"
            " (burst 1 80 0) (burst 2 120 3) (burst 3 160 5)))\n"
        )
        self.dsl.write_text(source, encoding="utf-8")
        key = "scripts/outerplane-static-bindings.json"
        self.save(self.repo, {key: {"schema": 1, "bindings": []}})
        for root, speed in [(self.before, 1200), (self.after, 1201)]:
            data = json.loads((root / "damage/characters.json").read_text())
            data["characters"]["70001"]["baseStats"]["Speed"] = {"min": speed, "max": speed}
            costs = [80, 120 if root == self.before else 130, 160]
            data["skills"]["10"]["burstAP"] = costs
            public = json.loads((root / "skills.json").read_text())
            public["10"]["burstAP"] = costs
            self.save(root, {"damage/characters.json": data, "skills.json": public})
        result = self.invoke(mode="--suggest-bindings")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout, self.invoke(mode="--suggest-bindings").stdout)
        proposals = json.loads(result.stdout)["bindingProposals"]
        generated = proposals["bindings"]
        self.assertEqual(proposals["status"], "review-required")
        self.assertEqual({row["table"] for row in generated}, {"characters", "skills"})
        self.assertEqual(json.loads(self.invoke(mode="--apply").stdout)["refresh"]["files"], [])
        self.assertEqual(self.dsl.read_text(), source)

        # Simulate explicit maintainer approval of reviewed proposals.
        self.save(self.repo, {key: {"schema": 1, "bindings": generated}})
        result = self.invoke(mode="--apply")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual([row["disposition"] for row in json.loads(result.stdout)["refresh"]["outcomes"]],
                         ["applied", "applied"])
        self.assertEqual(self.dsl.read_text(), source.replace("(speed 1200)", "(speed 1201)")
                         .replace("(integer_damage 1100", "(integer_damage 1200")
                         .replace("(cooldown 2)", "(cooldown 3)").replace("(wg_damage 1)", "(wg_damage 2)")
                         .replace("(burst 2 120 3)", "(burst 2 130 3)"))

    def test_generated_binding_holds_public_semantic_delta_and_ambiguous_target(self):
        self.stage_refresh()
        source = "(unit keep-this (skill authored (slot 1) (cooldown 2) (effect attack (targets chosen (integer_damage 1100 roll)))))"
        self.dsl.write_text(source)
        key = "scripts/outerplane-static-bindings.json"
        self.save(self.repo, {key: {"schema": 1, "bindings": []}})
        generated = json.loads(self.invoke(mode="--suggest-bindings").stdout)["bindingProposals"]["bindings"]
        self.assertEqual(len(generated), 1)
        self.save(self.repo, {key: {"schema": 1, "bindings": generated}})
        public = json.loads((self.after / "skills.json").read_text())
        public["10"]["offensive"] = False
        self.save(self.after, {"skills.json": public})
        plan = json.loads(self.invoke(mode="--apply").stdout)["refresh"]
        self.assertEqual(plan["files"], [])
        self.assertEqual(self.dsl.read_text(), source)
        self.assertIn("source context changed", plan["outcomes"][0]["reason"])

        self.save(self.repo, {key: {"schema": 1, "bindings": []}})
        self.dsl.write_text(source[:-1] + " (skill competing (slot 1) (cooldown 2)))")
        proposals = json.loads(self.invoke(mode="--suggest-bindings").stdout)["bindingProposals"]
        self.assertEqual(proposals["bindings"], [])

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
