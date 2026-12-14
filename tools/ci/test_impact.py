import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

import impact
from impact import (ALL, OUTPUTS, PRODUCT, Change, changed_doc_errors, classify, execution_flags,
                    git, git_changes, plan_for_event, verification_level)


class ClassificationTests(unittest.TestCase):
    def test_requested_matrix(self):
        cases = [
            (["docs/UI_GUIDE.md"], {"docs"}),
            (["dev.sh"], {"launcher"}),
            (["web/src/Builder.tsx"], {"web", "ui"}),
            (["web/src/wasm/client.ts"], {"web", "parity", "bridge"}),
            (["web/src/execution/http.ts"], {"web", "parity", "bridge"}),
            (["web/src/simulator/store.ts"], {"web", "parity", "bridge"}),
            (["src/BattleLab.Wasm/boot.mjs"], {"parity", "bridge"}),
            (["src/BattleLab.Server/ArtifactStore.cs"], {"http"}),
            (["src/BattleLab.Server/ArtifactStore.cs", "web/scripts/verify-storage.mjs",
              "docs/SERVER_STORAGE.md"], {"http", "docs"}),
            (["web/scripts/verify-party.mjs"], {"native_host"}),
            (["src/BattleLab.Console/Program.fs"], {"native_host", "parity"}),
            (["content/packs/outerplane/units/delta.battle"], {"audit", "native", "parity"}),
            (["content/packs/outerplane/registrations/outerplane-chain.json"], {"audit", "native", "parity"}),
            (["src/BattleLab.Engine/Combat.fs"], PRODUCT),
            (["src/BattleLab.Runtime/Runtime.fs"], PRODUCT),
            (["src/BattleLab.Dsl/Compile.fs"], PRODUCT),
            (["src/BattleLab.Outerplane/StatAssembly.cs"], PRODUCT),
            (["benchmarks/results/joint-inventory-search.json", "docs/RESEARCH_JOINT_INVENTORY_SEARCH.md"], {"docs", "research_results"}),
            (["benchmarks/joint-inventory-search.mjs"], {"research_js"}),
            (["benchmarks/imperfect-information.fsx"], {"research_fsharp"}),
            (["benchmarks/BattleLab.Benchmarks/Program.fs"], {"benchmark_build"}),
            (["dev.sh", "docs/UI_GUIDE.md", "web/src/Builder.tsx"], {"docs", "launcher", "web", "ui"}),
            (["benchmarks/spec-space-search.mjs", "src/BattleLab.Server/ArtifactStore.cs",
              "web/src/Builder.tsx"], {"http", "research_js", "web", "ui"}),
            (["other/new-file"], ALL),
            (["docs/OUTERPLANE_D7_CONTENT_STATUS.md"], {"docs", "audit"}),
        ]
        for paths, expected in cases:
            with self.subTest(paths=paths):
                self.assertEqual(classify([Change(p) for p in paths]).checks, expected)

    def test_build_inputs_and_unknown_paths_fall_back(self):
        for path in ("web/package-lock.json", "web/scripts/stage.mjs", "web/workspaceProxy.ts",
                     "src/BattleLab.Server/BattleLab.Server.csproj",
                     "docs/repro/case.json", ".github/workflows/ci.yml", "research/not-approved.mjs"):
            with self.subTest(path=path):
                self.assertEqual(classify([Change(path)]).checks, ALL)
        self.assertEqual(classify([Change("contracts/dsl-limits.json")]).checks, PRODUCT)
        self.assertEqual(classify([]).checks, ALL)
        self.assertEqual(classify([Change("docs/file.md", False)]).checks, ALL)

    def test_host_prerequisites_and_independent_publish(self):
        self.assertEqual(execution_flags({"http"}), {"http", "console", "server", "dotnet", "node"})
        self.assertEqual(execution_flags({"wasm_publish"}), {"wasm_publish", "dotnet", "publish"})
        self.assertEqual(execution_flags({"research_results"}), {"research_results"})
        ui = execution_flags({"web", "ui"})
        self.assertTrue({"stage_native", "ui_smoke", "server", "npm", "browser"} <= ui)
        self.assertTrue({"console", "parity", "publish", "bridge", "stage_wasm"}.isdisjoint(ui))
        parity = execution_flags({"parity"})
        self.assertTrue({"stage_wasm", "console", "npm", "browser", "publish"} <= parity)
        self.assertTrue({"stage_native", "server", "bridge", "http", "ui_smoke"}.isdisjoint(parity))
        mixed = execution_flags({"parity", "ui", "web"})
        self.assertIn("ui_smoke", mixed)
        self.assertIn("stage_wasm", mixed)
        self.assertNotIn("stage_native", mixed)
        self.assertNotIn("ui_smoke", execution_flags(ALL))
        for bundle in OUTPUTS:
            self.assertTrue(execution_flags({bundle}) <= OUTPUTS)

    def test_profiles_and_levels(self):
        for profile, expected in (("full", ALL), ("wasm-publish", {"wasm_publish"}),
                                  ("parity", {"parity"}),
                                  ("research", {"research_results", "research_js", "research_fsharp",
                                                "benchmark_build", "research_repro"})):
            self.assertEqual(plan_for_event("workflow_dispatch", {"inputs": {"profile": profile}}, None)[0].checks, expected)
        self.assertEqual(plan_for_event("workflow_dispatch", {}, None)[0].checks, ALL)
        self.assertEqual(plan_for_event("schedule", {}, None)[0].checks, ALL)
        self.assertEqual(plan_for_event("merge_group", {}, None)[0].checks, ALL)
        with self.assertRaises(ValueError):
            plan_for_event("workflow_dispatch", {"inputs": {"profile": "typo"}}, None)
        self.assertEqual(verification_level(ALL), "full integration")
        self.assertEqual(verification_level({"wasm_publish"}), "WASM publish only")
        self.assertEqual(verification_level({"parity"}), "affected product checks")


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

    def test_push_and_merge_group_cover_each_actual_delta(self):
        self.write("src/BattleLab.Server/ArtifactStore.cs", "new server")
        server = self.commit()
        self.write("web/src/Builder.tsx", "UI")
        head = self.commit()
        push, base, _ = plan_for_event("push", {"before": server, "after": head}, head)
        self.assertEqual((push.checks, base), ({"web", "ui"}, server))
        group, base, _ = plan_for_event("merge_group", {
            "merge_group": {"base_sha": self.base, "head_sha": head}
        }, head)
        self.assertEqual((group.checks, base), ({"web", "ui", "http"}, self.base))
        wrong_head = {"merge_group": {"base_sha": self.base, "head_sha": server}}
        self.assertEqual(plan_for_event("merge_group", wrong_head, head)[0].checks, ALL)

    def test_cli_outputs_and_doc_failure(self):
        runner = tempfile.TemporaryDirectory()
        self.addCleanup(runner.cleanup)
        event, summary, outputs = [Path(runner.name) / filename for filename in ("event.json", "summary", "outputs")]
        env = {**os.environ, "GITHUB_EVENT_NAME": "push", "GITHUB_EVENT_PATH": str(event),
               "GITHUB_STEP_SUMMARY": str(summary), "GITHUB_OUTPUT": str(outputs), "EXTENDED_UI": "false"}
        self.write("src/BattleLab.Server/ArtifactStore.cs", "server")
        head = self.commit()
        event.write_text(json.dumps({"before": self.base, "after": head}))
        command = [sys.executable, str(Path(impact.__file__).resolve())]
        subprocess.run(command, env=env, check=True, capture_output=True)
        actual = dict(line.split("=") for line in outputs.read_text().splitlines())
        self.assertEqual(set(actual), OUTPUTS)
        self.assertEqual({flag for flag, enabled in actual.items() if enabled == "true"}, execution_flags({"http"}))
        self.assertIn("affected product checks", summary.read_text())

        outputs.unlink()
        self.write("docs/first.md", "[broken](missing.md)\n")
        direct = self.commit()
        event.write_text(json.dumps({"before": head, "after": direct}))
        failure = subprocess.run(command, env=env, capture_output=True)
        self.assertNotEqual(failure.returncode, 0)
        self.assertFalse(outputs.exists())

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
