"""Protect the offline translation and independent Canvas checks."""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[1]
WORKFLOWS = ROOT / ".github/workflows"


class WorkflowTests(unittest.TestCase):
    def test_C02_retired_writer_is_absent(self):
        self.assertFalse((WORKFLOWS / "update_translation.yml").exists())

    def test_retired_metadata_action_is_absent(self):
        self.assertFalse((WORKFLOWS / "crawl_only.yml").exists())
        for path in WORKFLOWS.glob("*.y*ml"):
            text = path.read_text(encoding="utf-8")
            for token in ("scripts/crawl_only.py", "snapshot_summary.py", "source_scan", "CRAWL_SOURCE_IDS"):
                self.assertNotIn(token, text, str(path))

    def test_offline_checks_keep_read_only_workflows(self):
        jobs = {"translation_update.yml": ("offline", "python tools/verify_translation_update.py")}
        # The 7.x operating export deliberately excludes the separate Canvas workflow.
        if (ROOT / ".git").exists() or (ROOT / "source/GCCanvas").exists():
            jobs["gccanvas.yml"] = ("canvas", "python tools/canvas/regression.py --portable")
        for filename, (job, command) in jobs.items():
            with self.subTest(workflow=filename):
                text = (WORKFLOWS / filename).read_text(encoding="utf-8")
                for line in ("pull_request:", "push:", "branches: [main]", "workflow_dispatch:",
                             "contents: read", "persist-credentials: false", job + ":", command,
                             "git diff --exit-code"):
                    self.assertIn(line, text)
                for token in ("contents: write", "git push", "upload-artifact", "httpx", "UnityPy"):
                    self.assertNotIn(token, text)


if __name__ == "__main__":
    unittest.main()
