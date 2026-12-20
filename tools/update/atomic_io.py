"""Durable JSON file replacement for local journals. Callers own the writer lock."""
import json
import os
from pathlib import Path
import tempfile
import time


_WINDOWS = os.name == "nt"


def json_bytes(value) -> bytes:
    return (json.dumps(value, ensure_ascii=False, sort_keys=True, indent=2) + "\n").encode("utf-8")


def atomic_json(path: Path, value) -> None:
    raw = json_bytes(value)
    path.parent.mkdir(parents=True, exist_ok=True)
    fd, temporary = tempfile.mkstemp(prefix=".ng03-owned-", dir=path.parent)
    try:
        with os.fdopen(fd, "wb") as stream:
            if stream.write(raw) != len(raw):
                raise OSError("Incomplete journal write")
            stream.flush()
            os.fsync(stream.fileno())
        # Windows readers can temporarily block replacement without FILE_SHARE_DELETE.
        # Keep the old complete journal in place during all six attempts.
        for attempt in range(6):
            try:
                os.replace(temporary, path)
                return
            except OSError as error:
                if not _WINDOWS or getattr(error, "winerror", None) not in (5, 32, 33) or attempt == 5:
                    raise
                time.sleep(0.05 * (attempt + 1))
    except BaseException:
        Path(temporary).unlink(missing_ok=True)
        raise
