"""Source-free tests for the separation of OUTERPLANE support evidence axes."""
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest


HERE = Path(__file__).resolve().parent
SPEC = importlib.util.spec_from_file_location("report_outerplane_support", HERE / "report-outerplane-support.py")
coverage = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(coverage)


class CoverageTests(unittest.TestCase):
    def test_missing_duplicate_and_wrong_local_declarations_do_not_pass(self):
        parser = coverage.verifier()
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            pack = root / "pack"
            pack.mkdir()
            path = pack / "a.battle"
            entry = {"file": "a.battle"}
            good = "(unit a (skill one (slot 1)) (skill two (slot 2)) (skill three (slot 3)) (skill chain-strike))"
            path.write_text(good, encoding="utf-8")
            self.assertTrue(all(coverage.declaration(parser, pack, "a", [entry]).values()))
            self.assertFalse(coverage.declaration(parser, pack, "a", [entry, entry])["unique_manifest_unit"])
            self.assertFalse(coverage.declaration(parser, pack, "z", [entry])["local_unit_declared"])
            path.write_text(good.replace("(slot 2)", "(slot 1)"), encoding="utf-8")
            self.assertFalse(coverage.declaration(parser, pack, "a", [entry])["regular_slots_1_2_3"])
            path.write_text(good.replace("chain-strike", "chain-typo"), encoding="utf-8")
            self.assertFalse(coverage.declaration(parser, pack, "a", [entry])["chain_skill_declared"])
            (root / "escape.battle").write_text(good, encoding="utf-8")
            self.assertFalse(coverage.declaration(parser, pack, "a", [{"file": "../escape.battle"}])["local_unit_declared"])

    def test_chain_labels_duplicate_hit_variants_and_non_role_effects_do_not_inflate_counts(self):
        result = coverage.role_ids({
            coverage.ROLE_COLUMN: json.dumps([
                {"buffs": ["100_chain_1", "100_chain_2", "100_not_role"]}, {"buffs": ["100_chain_1"]},
            ]),
            "D6 role effect IDs implemented": "100_chain_1; official public wording",
            "D6 role runtime verification": "부분 작동",
        })
        self.assertEqual(result, {
            "raw_effect_ids": ["100_chain_1", "100_chain_2"],
            "audit_mapped_raw_ids": ["100_chain_1"], "not_mapped_raw_ids": ["100_chain_2"],
            "additional_evidence_labels": ["official public wording"], "audit_role_scope": "부분 작동",
        })
        self.assertIsNone(coverage.role_ids(None))

    def test_runtime_link_does_not_prove_resolution(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / coverage.TEST_ROOT).mkdir(parents=True)
            (root / coverage.TEST_PROJECT).write_text(
                '<Project><ItemGroup><Compile Include="OuterplaneResourceTests.fs" />'
                '<Compile Include="SummerEmberTests.fs" /></ItemGroup></Project>', encoding="utf-8"
            )
            ledger = {}
            for blocker, (slug, file, names) in coverage.D7_WITNESSES.items():
                ledger[blocker] = {"target": slug, "status": "open"}
                path = root / coverage.TEST_ROOT / file
                with path.open("a", encoding="utf-8") as stream:
                    stream.write("\n".join(f"[<Test>]\nlet {name} () = ()" for name in names) + "\n")
            values = coverage.runtime_links(root, ledger)
            self.assertTrue(values["shu"][0]["test_declarations_present"])
            self.assertNotIn("resolved", values["shu"][0])
            source = root / coverage.TEST_ROOT / "OuterplaneResourceTests.fs"
            source.write_text(source.read_text(encoding="utf-8").replace("[<Test>]\n", ""), encoding="utf-8")
            self.assertFalse(coverage.runtime_links(root, ledger)["shu"][0]["test_declarations_present"])
            (root / coverage.TEST_PROJECT).write_text("<Project />", encoding="utf-8")
            self.assertFalse(coverage.runtime_links(root, ledger)["summer-knights-dream-ember"][0]["test_declarations_present"])

    def test_full_report_retains_other_axes_and_leaves_game_parity_unmeasured(self):
        actual = coverage.report(HERE.parent)
        s = actual["summary"]
        ids = [row["unit"] for row in actual["characters"]]
        self.assertEqual(len(ids), len(set(ids)))
        self.assertEqual(sum(row["hero_id"] is not None for row in actual["characters"]), s["reference_roster_characters"])
        self.assertLessEqual(s["declaration"]["characters_with_all_four_static_checks"], s["reference_roster_characters"])
        self.assertEqual(s["known_original_effects"]["d7_scope_ids_reviewed"], len(coverage.D7_WITNESSES))
        self.assertEqual(s["runtime_evidence"]["d7_scope_ids_with_linked_tests"], len(coverage.D7_WITNESSES))
        self.assertIsNone(s["known_original_effects"]["overall_character_completion"])
        self.assertIsNone(s["runtime_evidence"]["overall_effect_execution_completion"])
        unmeasured = {"overall_game_parity_completion": None}
        self.assertEqual(s["real_game_evidence"], unmeasured)
        for row in actual["characters"]:
            with self.subTest(unit=row["unit"]):
                self.assertEqual(row["real_game_evidence"], unmeasured)
        self.assertEqual(actual["legacy_d7_snapshot"]["measures"]["manifest_partial"], 132)


if __name__ == "__main__":
    unittest.main()
