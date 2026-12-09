"""Unit regressions for conservative OUTERPLANE audit classification."""
import importlib.util
from pathlib import Path
import unittest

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
                          "(level 2 (effect a (ap 3))) (level 5 (effect a (ap 8))))")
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


if __name__ == "__main__":
    unittest.main()
