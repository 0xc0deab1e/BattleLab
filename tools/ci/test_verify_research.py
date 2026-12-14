import tempfile
import unittest
from pathlib import Path

from verify_research import verify_result


class ResearchResultTests(unittest.TestCase):
    def test_valid_and_invalid_structures(self):
        cases = [
            (".json", '{"experiment":[{"time":1}]}', True),
            (".json", '{"result":1,"result":2}', False),
            (".json", '{"result":NaN}', False),
            (".json", '{"result":', False),
            (".json", "1", False),
            (".csv", 'label,time\n"a,b",0.1\n', True),
            (".csv", "label,label\n1,2\n", False),
            (".csv", "label,time\n1\n", False),
        ]
        with tempfile.TemporaryDirectory() as directory:
            for suffix, source, valid in cases:
                with self.subTest(source=source):
                    file = Path(directory) / ("result" + suffix)
                    file.write_text(source, encoding="utf-8")
                    if valid:
                        verify_result(file)
                    else:
                        with self.assertRaises(ValueError):
                            verify_result(file)
