"""Unit regressions for conservative OUTERPLANE audit classification."""
import importlib.util
from pathlib import Path
import unittest
from copy import deepcopy

path = Path(__file__).with_name("verify-outerplane-content.py")
spec = importlib.util.spec_from_file_location("verify_outerplane_content", path)
audit = importlib.util.module_from_spec(spec)
spec.loader.exec_module(audit)


class Harness(unittest.TestCase):
    def read(self, source):
        return audit.forms(source)[0]

    def test_quoted_semicolon_parens_and_inline_comment(self):
        self.assertEqual(audit.forms('(status "alpha; (beta)" ; )\n (duration 2))'),
                         [["status", '"alpha; (beta)"', ["duration", "2"]]])
        for bad in ("(status alpha", "(status alpha))"):
            with self.assertRaises(ValueError):
                audit.forms(bad)

    def test_level_overlay_replaces_effect_not_entire_skill(self):
        skill = self.read("(skill x (effect a (ap 2)) (effect b (cp 17)) "
                          "(level 2 (effect a (ap 3))) (level 3) (level 4) (level 5 (effect a (ap 8))))")
        self.assertEqual(audit.effects(skill, 1), {"a": ["ap", "2"], "b": ["cp", "17"]})
        self.assertEqual(audit.effects(skill, 3)["a"], ["ap", "3"])
        self.assertEqual(audit.effects(skill, 5)["a"], ["ap", "8"])

    def test_only_numeric_burst_branch_fold_and_hit_order_preserved(self):
        expr = self.read("(if (= burst_level 3) (targets enemies (integer_damage 1 roll (hit 1 1 reuse))) "
                         "(targets chosen (integer_damage 1200 roll (hit 300 1 reuse) (hit 70 4 reuse) (hit 420 1 reuse))))")
        self.assertEqual(audit.damage_signature(audit.ordinary(expr)),
                         (1200, [(300, 1), (70, 4), (420, 1)]))
        conditional = self.read("(if (has_status actor form) (attack_contact) (integer_damage 1050 normal))")
        self.assertEqual(audit.ordinary(conditional), conditional)
        self.assertIsNone(audit.damage_signature(conditional))
        lhs = audit.ordered_runs([(200, 1), (200, 1), (150, 1), (200, 1)])
        self.assertEqual(lhs, [(200, 2), (150, 1), (200, 1)])
        self.assertNotEqual(lhs, audit.ordered_runs([(200, 3), (150, 1)]))

    def test_resources_do_not_cross_action_or_effect_boundaries(self):
        selected = self.read("(when (action_kind selected) (targets (contacts action) "
                             "(wg_damage (+ 2 (if (has_status actor outerplane-ee-wg-bonus) 1 0)))))")
        alt = self.read("(when (action_kind assist) (targets (contacts action) (wg_damage 2)))")
        self.assertEqual(audit.direct_wg(selected), 2)
        self.assertIsNone(audit.direct_wg(alt))
        self.assertIsNone(audit.source_id("11905:1,2|12005:1,2"))
        self.assertEqual(audit.intrinsic_values("11:?,4;12:9,8", "11"), [None, 4])

    def test_dependencies_and_status_operand_positions(self):
        deps = {"a": {"dependencies": ["b"]}, "b": {"dependencies": ["c"]}, "c": {}}
        self.assertEqual(audit.lookup_closure(deps, "a"), {"a", "b", "c"})
        with self.assertRaises(ValueError):
            audit.lookup_closure({"a": {"dependencies": ["a"]}}, "a")
        with self.assertRaises(ValueError):
            audit.lookup_closure({"a": {"dependencies": ["missing"]}}, "a")
        self.assertEqual(set(audit.status_refs(self.read(
            '(when (has_status actor form) (targets self (apply_for buff 2)))'))),
            {"form", "buff"})

    def test_authored_effect_removal_and_reinsertion_has_native_order(self):
        x = self.read("(skill x (effect hit (damage 1)) (effect heal (heal 1)) "
                      "(level 2 (disable hit)) (level 3 (effect hit (damage 2))))")
        self.assertEqual(list(audit.effects(x, 2)), ["heal"])
        self.assertEqual(list(audit.effects(x, 3)), ["heal","hit"])
        for malformed in (
            "(skill x (effect a (ap 1)) (effect a (ap 2)))",
            "(skill x (level 3 (effect a (ap 1))))",
            "(skill x (level 2) (level 2))",
            "(skill x (level 2 (disable invisible)))",
        ):
            with self.subTest(malformed=malformed), self.assertRaises(ValueError):
                audit.effects(self.read(malformed), 5)

    def test_duplicate_cooldown_cannot_match_the_implicit_default(self):
        with self.assertRaises(ValueError):
            audit.explicit_cooldown(self.read("(skill x (cooldown 3) (cooldown 0))"), 1)

    def test_malformed_quoted_token_is_not_silently_skipped(self):
        with self.assertRaises(ValueError):
            audit.forms('(status "not closed)')

    def test_damage_target_and_roll_are_not_claimed_by_numeric_operand_signature(self):
        before = self.read("(targets enemies (integer_damage 1000 roll (hit 500 2 reuse)))")
        mutated = self.read("(targets self (integer_damage 1000 normal (hit 500 2 critical)))")
        incorrect_factor = self.read("(targets enemies (integer_damage 999 roll (hit 500 2 reuse)))")
        self.assertEqual(audit.damage_signature(before), audit.damage_signature(mutated))
        self.assertNotEqual(audit.damage_signature(before), audit.damage_signature(incorrect_factor))
        self.assertNotEqual(audit.OPERANDS, audit.MATCH)


class D7ContentMutations(unittest.TestCase):
    def setUp(self):
        self.repo = path.resolve().parents[1]
        pack = self.repo / "content/packs/outerplane"
        self.source = {u:(pack/"units"/(u+".battle")).read_text(encoding="utf-8")
                       for u in ("shu","summer-knights-dream-ember")}
        self.units = {u:audit.forms(src)[0] for u,src in self.source.items()}
        self.marker = audit.forms((pack/"statuses"/(audit.WG_MARKER+".battle")).read_text(encoding="utf-8"))[0]

    def verdict(self, units=None, marker=None):
        return audit.d7_witnesses(self.units if units is None else units,
                                  self.marker if marker is None else marker)

    def replace_under_test(self, slug, old, new, proof):
        src = self.source[slug]
        self.assertIn(old, src)
        units = dict(self.units)
        units[slug] = audit.forms(src.replace(old,new,1))[0]
        self.assertEqual(self.verdict(units)[proof][0], audit.DIFFER)

    def test_actual_repository_has_three_local_witnesses_without_game_data(self):
        report = audit.check_d7_witnesses(self.repo)
        self.assertEqual(len(report),3)
        self.assertTrue(all(result[0] == audit.WITNESS for result in report.values()))

    def test_shu_action_target_amount_tiers_and_equipment_mutations(self):
        for old,new in [
            ("(action_kind selected) (targets (contacts action)","(action_kind assist) (targets (contacts action)"),
            ("(action_kind selected) (targets (contacts action)","(action_kind selected) (targets self"),
            ("(has_status actor outerplane-ee-wg-bonus) 1 0","(has_status target outerplane-ee-wg-bonus) 1 0"),
            ("(has_status actor outerplane-ee-wg-bonus) 1 0","(has_status actor outerplane-ee-wg-bonus) 2 0"),
            ("(wg_damage (+ 2","(wg_damage (+ 1"),
            ("(level 4 (effect contact", "(level 4 (disable source-wg) (effect contact"),
            ("(burst 3 200 5)", "(burst 3 200 4)"),
            ("(burst 3 200 5)", "(burst 3 200 5 (disable source-wg))"),
            ("(equipment shu-ee) dropping-the-beat","(growth 3) dropping-the-beat"),
            ("(equipment shu-ee) dropping-the-beat","(equipment shu-ee-plus10) dropping-the-beat"),
            ("equipped-wg-bonus entered_battle owner 1","gear-wg-other entered_battle owner 1"),
            ("(targets self (apply outerplane-ee-wg-bonus))","(targets allies (apply outerplane-ee-wg-bonus))"),
        ]:
            with self.subTest(old=old, new=new):
                self.replace_under_test("shu", old,new,audit.D7_SHU)

    def test_shu_changed_marker_lifetime_is_not_proof(self):
        marker = deepcopy(self.marker)
        marker[3] = ["duration","1"]
        self.assertEqual(self.verdict(marker=marker)[audit.D7_SHU][0],audit.DIFFER)

    def test_ember_boss_percent_conditions_order_and_variant_mutations(self):
        for old,new in [
            (" 16% 8%", " 15% 8%"),
            (" 16% 8%", " 8% 16%"),
            (" 16% 8%", " 16% 7%"),
            ("(combat_tag target boss)", "(combat_tag target irregular)"),
            ("(combat_tag target boss)", "(combat_tag actor boss)"),
            ("> (stat target hp)", "> (stat actor hp)"),
            ("(where enemies (and (combat_tag", "(where allies (and (combat_tag"),
            ("(profile_damage additional false false false", "(profile_damage additional false false true"),
            ("(profile_damage additional false false false", "(profile_damage additional true false false"),
            ("(* (stat target max_hp) (if (>= (status_stacks", "(* (stat actor max_hp) (if (>= (status_stacks"),
            (" 5) 16% 8%", " 4) 16% 8%"),
            ("(level 4 (cooldown 4)", "(level 4 (disable boss-after) (cooldown 4)"),
            ("(level 4 (cooldown 4)", "(level 4 (input_targets enemies 1) (cooldown 4)"),
            ("(level 4 (cooldown 4)", "(level 4 (effect boss-after (targets enemies (damage 2))) (cooldown 4)"),
            ("(unlock (growth 4 manual) dolphin-charge", "(unlock (growth 6) sudden-strike (disable boss-after))\n (unlock (growth 4 manual) dolphin-charge"),
        ]:
            with self.subTest(old=old, new=new):
                self.replace_under_test("summer-knights-dream-ember",old,new,audit.D7_EMBER_BOSS)
        units = deepcopy(self.units)
        skill = audit.one_skill(units["summer-knights-dream-ember"],"sudden-strike",3)
        idx = next(i for i,n in enumerate(skill) if audit.head(n)=="effect" and n[1]=="boss-after")
        effect = skill.pop(idx)
        skill.insert(3,effect)
        self.assertEqual(self.verdict(units)[audit.D7_EMBER_BOSS][0],audit.DIFFER)

    def test_ember_cooldown_redefinition(self):
        self.replace_under_test("summer-knights-dream-ember","(level 4 (cooldown 4)",
                                "(level 4 (cooldown 5)",audit.D7_EMBER_CD)


if __name__ == "__main__":
    unittest.main()
