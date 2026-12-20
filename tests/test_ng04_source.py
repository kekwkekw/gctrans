"""Process lock regressions shared by release and translation writers."""
import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
from tools.update.process_lock import ProcessFileLock


class ProcessLockTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)

    def test_C05_actual_subprocess_live_and_terminated_writer(self):
        lock = self.root / "writer.lock"
        lock.touch()
        with ProcessFileLock(lock):
            self.assertTrue(lock.exists())
        # A Windows venv launcher can exit before its Python child releases
        # the lock. Terminate and wait for the actual owner, verified by PID.
        executable = getattr(sys, "_base_executable", None) if os.name == "nt" else None
        code = """from pathlib import Path
import os, sys
from tools.update.process_lock import ProcessFileLock
with ProcessFileLock(Path(sys.argv[1])):
    print('LOCKED', os.getpid(), flush=True)
    sys.stdin.read()
"""
        child = subprocess.Popen([executable or sys.executable, "-B", "-S", "-X", "utf8", "-c", code, str(lock)], cwd=ROOT,
                                 stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        try:
            self.assertEqual(child.stdout.readline().strip(), f"LOCKED {child.pid}")
            with self.assertRaisesRegex(ValueError, "SOURCE_STATE_WRITER_BUSY"):
                with ProcessFileLock(lock):
                    self.fail("A live owner must exclude a second writer")
            self.assertIsNone(child.poll())
            child.terminate()  # This test's own child only; simulate writer termination.
            child.wait(timeout=15)
            with ProcessFileLock(lock):
                self.assertTrue(lock.exists())
        finally:
            if child.poll() is None:
                child.terminate()
                child.wait(timeout=15)
            for stream in (child.stdin, child.stdout, child.stderr):
                stream.close()

    def test_C05_metadata_write_failure_releases_acquired_os_lock(self):
        path = self.root / "writer.lock"
        with patch("tools.update.process_lock.json.dumps", side_effect=OSError("CPU injected owner metadata failure")):
            with self.assertRaises(OSError):
                with ProcessFileLock(path):
                    self.fail("owner metadata failure must propagate")
        with ProcessFileLock(path):
            self.assertTrue(path.exists())


if __name__ == "__main__":
    unittest.main()
