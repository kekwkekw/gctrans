"""Validate handed-off translation inputs using only the supplied files.

The caller owns the input directory. No discovery, acquisition, or queue
updates take place during verification.
"""
import hashlib
from pathlib import Path
import re

MAX_UI_BUNDLE_BYTES = 64 * 1024 * 1024


def digest(raw: bytes) -> str:
    return hashlib.sha256(raw).hexdigest()


def safe_key(value: str) -> str:
    if not isinstance(value, str) or not value or re.search(r'[\\:?#%\x00-\x1f\x7f]', value):
        raise ValueError("SOURCE_ASSET_PATH")
    parts = value.split("/")
    if any(p in ("", ".", "..") or p != p.rstrip(" .") for p in parts):
        raise ValueError("SOURCE_ASSET_PATH")
    if any(re.match(r"(?i)^(con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)", p) for p in parts):
        raise ValueError("SOURCE_ASSET_PATH")
    return value


def _count_hash(metrics, raw):
    if metrics is not None:
        metrics["raw_hash_calls"] = metrics.get("raw_hash_calls", 0) + 1
        metrics["raw_hash_bytes"] = metrics.get("raw_hash_bytes", 0) + len(raw)
    return digest(raw)


def _cache_read(path, metrics):
    with path.open("rb") as stream:
        raw = stream.read(MAX_UI_BUNDLE_BYTES + 1)
    if metrics is not None:
        metrics["raw_cache_reads"] = metrics.get("raw_cache_reads", 0) + 1
        metrics["raw_cache_read_bytes"] = metrics.get("raw_cache_read_bytes", 0) + len(raw)
    return raw


def verified_blob(raw_root: Path, ref: dict, metrics=None) -> bytes:
    path = raw_root / safe_key(ref["path"])
    if any(p.is_symlink() or (hasattr(p, "is_junction") and p.is_junction()) for p in (path, *path.parents)):
        raise ValueError("SOURCE_REPARSE_PATH")
    if not path.resolve().is_relative_to(raw_root.resolve()) or path.stat().st_size != ref["size"]:
        raise ValueError("SOURCE_RAW_IDENTITY")
    raw = _cache_read(path, metrics)
    if len(raw) != ref["size"] or _count_hash(metrics, raw) != ref["sha256"]:
        raise ValueError("SOURCE_RAW_IDENTITY")
    return raw


def source_item_eligible(item):
    """Fail closed for ambiguity/token mismatch, including older snapshots."""
    return (item.get("status") == "MATERIALIZED" and item.get("current_eligible", True)
            and not item.get("source_collision", False)
            and item.get("raw") is not None and item.get("extractor") is not None
            and item.get("materialized_token", item.get("vendor_token")) == item.get("vendor_token"))
