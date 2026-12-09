"""Focused regression for the author's opt-in opener DSL composition."""

import importlib.util
from pathlib import Path
import unittest

SCRIPTPATH = Path(__file__).with_name('prepare-outerplane-chain.py')
SPEC = importlib.util.spec_from_file_location('prepare_chain', SCRIPTPATH)
CHAIN = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(CHAIN)

STRIKE = '(skill chain-strike (selectable false) (input_targets none))'
UNIT = f'(unit u {STRIKE})'
LINEUP = '(act a chain-open b a d c)'


class PrepareChainTest(unittest.TestCase):
    def test_wraps_only_explicitly_enabled_opener(self):
        u = f'; arbitrary (( comment\n(unit u (display_name "First Hero")\n  {STRIKE}\n) ; trailing )\n'
        spectator = f'(unit spectator {STRIKE})'
        scenario = f'(scenario {LINEUP})'
        document = CHAIN.prepare([u, spectator, scenario], ['u'], 83)
        forms = list(CHAIN.inspect(document))
        self.assertEqual([row[0] for row in forms],
                         [['status', CHAIN.MARKER], ['unit', 'u'], ['unit', 'spectator'],
                          ['scenario']])
        self.assertIn(('skill', 'chain-open'), forms[1][2])
        self.assertNotIn(('skill', 'chain-open'), forms[2][2])
        self.assertIn(spectator, document)
        self.assertIn(scenario, document)
        self.assertIn('; arbitrary (( comment\n(unit u (display_name "First Hero")', document)
        self.assertIn(') ; trailing )', document)
        self.assertIn('(chain_cost 83)', document)
        self.assertIn('(targets chosen (chain_member chain-strike))', document)
        self.assertIn('(input_targets allies 4)', document)
        self.assertNotIn('(skill_class ', document)

    def test_supports_multiple_opt_in_documents_with_one_marker(self):
        one = f'(unit u{STRIKE})'
        two = f'(unit v{STRIKE})'
        document = CHAIN.prepare([one, two], ['v', 'u'], 1)
        self.assertEqual(document.count(f'(status {CHAIN.MARKER}'), 1)
        self.assertEqual(document.count('(skill chain-open'), 2)
        self.assertEqual(document.count('(event_turn_source normal)'), 2)
        self.assertEqual(document.count('(event_turn_source extra)'), 2)

    def test_bad_inputs_fail_closed(self):
        invalid = [
            ([UNIT], ['missing'], 1),
            ([UNIT], ['u', 'u'], 1),
            ([UNIT, UNIT], ['u'], 1),
            ([UNIT], ['u'], 0),
            ([UNIT], ['u'], CHAIN.MAX_COST + 1),
            ([UNIT[:-1]], ['u'], 1),
            (['(unit u (skill wait))'], ['u'], 1),
            ([CHAIN.prepare([UNIT], ['u'], 5)], ['u'], 1),
        ]
        for sources, openers, cost in invalid:
            with self.subTest(sources=sources, openers=openers, cost=cost):
                with self.assertRaises(ValueError):
                    CHAIN.prepare(sources, openers, cost)


if __name__ == '__main__':
    unittest.main()
