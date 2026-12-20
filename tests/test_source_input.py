"""Pure input validation on disposable hand-off files."""
import hashlib
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
from update import source_input


class SourceInputTests(unittest.TestCase):
    def test_eligibility_keeps_legacy_defaults_but_rejects_stale_or_ambiguous_rows(self):
        row = {"status": "MATERIALIZED", "vendor_token": "revision", "raw": {"size": 1},
               "extractor": "fixture"}
        self.assertTrue(source_input.source_item_eligible(row))
        self.assertTrue(source_input.source_item_eligible(dict(row, materialized_token="revision")))
        for changed in ({"status": "FAILED"}, {"current_eligible": False}, {"source_collision": True},
                        {"raw": None}, {"extractor": None}, {"materialized_token": "stale"}):
            with self.subTest(changed=changed):
                self.assertFalse(source_input.source_item_eligible(row | changed))

    def test_unsafe_paths_are_rejected_before_file_access(self):
        for name in ("", None, 7, "/absolute", "//server/share", "C:/drive", "a//b", "a/./b",
                     "a/../b", "a/b.", "a /b", "aux.txt", "path/COM2", "path/lpt1.data",
                     "data:stream", "abc?x=1", "raw#id", "a/%2e%2e/b", "a\\b", "a\x00b"):
            with self.subTest(name=name), self.assertRaisesRegex(ValueError, "SOURCE_ASSET_PATH"):
                source_input.verified_blob(Path("unused"), {"path": name})

    def test_parent_links_are_rejected_even_if_the_target_exists(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            target = root / "linked" / "data"
            target.parent.mkdir()
            target.write_bytes(b"bytes")
            ref = {"path": "linked/data", "size": 5, "sha256": hashlib.sha256(b"bytes").hexdigest()}
            # Exercise both platform predicates without requiring link privileges.
            for predicate in ("is_symlink", "is_junction"):
                with self.subTest(predicate=predicate), patch.object(
                    Path, predicate, new=lambda path: path == target.parent, create=True
                ), self.assertRaisesRegex(ValueError, "SOURCE_REPARSE_PATH"):
                    source_input.verified_blob(root, ref)

    def test_blob_requires_matching_content_size_and_bounded_read(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            body = b"example"
            path = root / "fixture"
            path.write_bytes(body)
            ref = {"path": path.name, "size": len(body), "sha256": hashlib.sha256(body).hexdigest()}
            metrics = {}
            self.assertEqual(source_input.verified_blob(root, ref, metrics), body)
            self.assertEqual(metrics, {"raw_cache_reads": 1, "raw_cache_read_bytes": len(body),
                                       "raw_hash_calls": 1, "raw_hash_bytes": len(body)})
            with patch.object(source_input, "MAX_UI_BUNDLE_BYTES", 3), self.assertRaisesRegex(
                ValueError, "SOURCE_RAW_IDENTITY"
            ):
                source_input.verified_blob(root, ref)
            for corruption in (body[:-1], body + b"!", body.upper()):
                with self.subTest(corruption=corruption), self.assertRaisesRegex(ValueError, "SOURCE_RAW_IDENTITY"):
                    path.write_bytes(corruption)
                    source_input.verified_blob(root, ref)


if __name__ == "__main__":
    unittest.main()
