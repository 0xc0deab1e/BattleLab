import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

from impact import ALL, Change, changed_doc_errors, classify, git, git_changes, plan_for_event


class ClassificationTests(unittest.TestCase):
    def test_requested_matrix(self):
        cases = [
            (["docs/UI_GUIDE.md"], {"docs"}),
            (["dev.sh"], {"launcher"}),
            (["web/src/Builder.tsx"], {"web"}),
            (["content/packs/outerplane/units/delta.battle"], {"audit", "native", "web"}),
            (["src/BattleLab.Engine/Combat.fs"], ALL),
            (["dev.sh", "docs/UI_GUIDE.md", "web/src/Builder.tsx"], {"docs", "launcher", "web"}),
            (["other/new-file"], ALL),
            (["docs/OUTERPLANE_D7_CONTENT_STATUS.md"], {"docs", "audit"}),
        ]
        for paths, expected in cases:
            with self.subTest(paths=paths):
                self.assertEqual(classify([Change(p) for p in paths], "pull_request").checks, expected)

    def test_conservative_edges(self):
        for path in ("src/BattleLab.Outerplane/Import.fs", "src/BattleLab.Runtime/Protocol.fs",
                     "web/src/contracts/protocol.ts", "web/package-lock.json", "web/scripts/stage.mjs",
                     "contracts/dsl-limits.json", "docs/repro/case.json", ".github/workflows/ci.yml"):
            with self.subTest(path=path):
                self.assertEqual(classify([Change(path)], "pull_request").checks, ALL)
        self.assertEqual(classify([], "pull_request").checks, ALL)
        self.assertEqual(classify([Change("docs/file.md", False)], "pull_request").checks, ALL)
        self.assertEqual(classify([Change("web/src/Builder.tsx")], "push").checks, ALL)
        self.assertEqual(classify([Change("dev.sh")], "push").checks, {"launcher"})
        self.assertEqual(plan_for_event("workflow_dispatch", {}, None)[0].checks, ALL)
        self.assertEqual(plan_for_event("merge_group", {}, None)[0].checks, ALL)


class GitRangeTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        previous = Path.cwd()
        os.chdir(self.tmp.name)
        self.addCleanup(os.chdir, previous)
        git("init", "-q", "-b", "main")
        git("config", "user.name", "Test")
        git("config", "user.email", "test@example.invalid")
        self.write("docs/first.md", "text\n")
        self.write("src/x.fs", "engine\n")
        self.base = self.commit()

    def write(self, name, content):
        file = Path(name)
        file.parent.mkdir(parents=True, exist_ok=True)
        file.write_text(content, encoding="utf-8")

    def commit(self):
        git("add", "-A")
        git("commit", "-qm", "fixture")
        return git("rev-parse", "HEAD").decode().strip()

    def test_multiple_commits_rename_and_delete(self):
        self.write("dev.sh", "echo x\n")
        self.commit()
        git("mv", "src/x.fs", "docs/x.md")
        Path("docs/first.md").unlink()
        head = self.commit()
        changed = {c.path for c in git_changes(self.base, head)}
        self.assertEqual(changed, {"docs/first.md", "docs/x.md", "src/x.fs", "dev.sh"})
        result, _, _ = plan_for_event("push", {"before": self.base, "after": head}, head)
        self.assertEqual(result.checks, ALL)

    def test_pr_with_advanced_base_and_untrusted_event(self):
        git("switch", "-qc", "topic")
        self.write("dev.sh", "echo x\n")
        source = self.commit()
        git("switch", "-q", "main")
        self.write("src/base.fs", "updated main\n")
        newer = self.commit()
        git("merge", "-q", "--no-ff", "-m", "test merge", "topic")
        head = git("rev-parse", "HEAD").decode().strip()
        payload = {"pull_request": {"base": {"sha": newer}, "head": {"sha": source}}}
        plan, base, changes = plan_for_event("pull_request", payload, head)
        self.assertEqual((plan.checks, base, changes), ({"launcher"}, newer, [Change("dev.sh")]))
        payload["pull_request"]["base"]["sha"] = self.base
        self.assertEqual(plan_for_event("pull_request", payload, head)[0].checks, ALL)
        self.assertEqual(plan_for_event("push", {"before": "1" * 40, "after": head}, head)[0].checks, ALL)
        self.assertEqual(plan_for_event("push", {"before": newer, "after": source}, head)[0].checks, ALL)
        with patch("impact.git", side_effect=subprocess.CalledProcessError(1, "git")):
            self.assertEqual(plan_for_event("pull_request", payload, head)[0].checks, ALL)

    def test_only_new_simple_repo_relative_links(self):
        Path("docs/first.md").write_text("[old](missing.md)\n")
        parent = self.commit()
        self.write("docs/first.md", "[old](missing.md)\n[good](../src/x.fs#L2)\n[web](https://example.invalid)\n"
                   "[bad](missing2.md)\n[escape](../../../outside.md)\n")
        head = self.commit()
        errors = changed_doc_errors(parent, head, git_changes(parent, head))
        self.assertEqual(len(errors), 2)
        self.assertIn("missing2.md", errors[0])
        self.assertIn("outside.md", errors[1])

    @unittest.skipUnless(hasattr(os, "symlink") and os.name != "nt", "symlink support")
    def test_non_regular_file_is_not_documentation_only(self):
        os.symlink("first.md", "docs/new.md")
        head = self.commit()
        self.assertEqual(git_changes(self.base, head), [Change("docs/new.md", False)])


if __name__ == "__main__":
    unittest.main()
