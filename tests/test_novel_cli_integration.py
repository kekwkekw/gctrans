"""Offline translation commands run against saved inputs without a private environment."""
from pathlib import Path
import subprocess
import sys
import unittest

ROOT = Path(__file__).resolve().parents[1]


class NovelCliTests(unittest.TestCase):
    def command(self, *arguments):
        return subprocess.run([sys.executable, "-I", "-B", "-S", "-X", "utf8", str(ROOT / "tools/update/cli.py"),
                               *arguments], cwd=ROOT, capture_output=True, encoding="utf-8")

    def test_current_help_keeps_authoring_and_review_operations(self):
        result = self.command("--help")
        self.assertEqual(result.returncode, 0, result.stderr)
        for command in ("novel", "diff", "status", "import", "preflight", "plan-ui-edit", "plan-master-key", "apply-review"):
            self.assertIn(command, result.stdout)

    def test_novel_help_dispatches_without_private_or_network_dependencies(self):
        for arguments in (("novel", "--help"), ("novel", "--", "--help")):
            result = self.command(*arguments)
            self.assertEqual(result.returncode, 0, result.stderr)
            for command in ("prepare", "review", "check", "apply"):
                self.assertIn(command, result.stdout)

    def test_state_root_is_for_authoring_only(self):
        result = self.command("novel", "prepare", "--help")
        self.assertEqual(result.returncode, 0, result.stderr)
        for option in ("--source-manifest", "--source-snapshot", "--source-current-jp-keys", "--raw-root"):
            self.assertIn(option, result.stdout)
        self.assertNotIn("--state-root", result.stdout)
        result = self.command("novel", "prepare", "--source-snapshot", "input.json",
                              "--batch", "batch", "--state-root", "old")
        self.assertEqual(result.returncode, 2)
        self.assertIn("unrecognized arguments: --state-root", result.stderr)
        for command in ("import", "status", "apply-review"):
            result = self.command(command, "--help")
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertIn("--state-root", result.stdout)

    def test_static_plan_keeps_saved_inputs_and_optional_runtime_probe(self):
        result = subprocess.run([sys.executable, "-I", "-B", "-S", "-X", "utf8",
                                 str(ROOT / "tools/update/translation_update.py"), "plan", "--help"],
                                cwd=ROOT, capture_output=True, encoding="utf-8")
        self.assertEqual(result.returncode, 0, result.stderr)
        for option in ("--scan", "--observations", "--baseline", "--baseline-ref", "--probe-runtime"):
            self.assertIn(option, result.stdout)

    def test_retired_commands_are_rejected_by_cli_contract(self):
        for command in ("scan", "bind-intake-wb", "intake-failed", "resume-intake-completion"):
            with self.subTest(command=command):
                result = self.command(command)
                self.assertEqual(result.returncode, 2)
                self.assertIn("invalid choice", result.stderr)


if __name__ == "__main__":
    unittest.main()
