"""Build deterministic core offline starter seed ZIP for GCCanvas.Android from data-stable."""
import argparse
import hashlib
import io
import json
import re
import subprocess
import sys
import zipfile
import zlib
from pathlib import Path

ZIP_TIME = (2026, 1, 1, 0, 0, 0)
COMPRESS_LEVEL = 9
MAX_EDITION_BYTES = 4096
EDITION_KEYS = frozenset({"schema", "locale", "sequence", "sourceCommit", "inventorySha256", "minRuntime"})
INVENTORY_KEYS = frozenset({"schema", "locale", "imageIndex", "files"})
FILE_META_KEYS = frozenset({"bytes", "sha256"})
HEX40_RE = re.compile(r"^[0-9a-f]{40}$")
HEX64_RE = re.compile(r"^[0-9a-f]{64}$")
VERSION_RE = re.compile(r"^[0-9]{1,6}\.[0-9]{1,6}(?:\.[0-9]{1,6}){0,2}$")


def sha256_hex(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def _reject_constant(token: str) -> None:
    raise SystemExit(f"Nonstandard JSON constant rejected: {token}")


def _no_dup_object_pairs(pairs: list[tuple[str, object]]) -> dict[str, object]:
    obj: dict[str, object] = {}
    for k, v in pairs:
        if k in obj:
            raise SystemExit(f"Duplicate JSON property rejected: {k}")
        obj[k] = v
    return obj


def _loads_strict(raw: bytes, label: str) -> dict[str, object]:
    try:
        parsed = json.loads(
            raw.decode("utf-8"),
            object_pairs_hook=_no_dup_object_pairs,
            parse_constant=_reject_constant,
        )
    except (UnicodeDecodeError, json.JSONDecodeError) as exc:
        raise SystemExit(f"Invalid JSON in {label}: {exc}") from exc
    if not isinstance(parsed, dict):
        raise SystemExit(f"Expected JSON object in {label}")
    return parsed


def parse_edition_strict(edition_raw: bytes) -> dict[str, object]:
    if len(edition_raw) == 0 or len(edition_raw) > MAX_EDITION_BYTES:
        raise SystemExit(f"Edition pointer size out of bounds ({len(edition_raw)} bytes, max {MAX_EDITION_BYTES})")
    edition = _loads_strict(edition_raw, "ko/edition.json")
    if set(edition.keys()) != EDITION_KEYS:
        raise SystemExit(
            f"Edition property set mismatch: expected={sorted(EDITION_KEYS)}, actual={sorted(edition.keys())}"
        )
    schema = edition["schema"]
    locale = edition["locale"]
    seq = edition["sequence"]
    commit = edition["sourceCommit"]
    inv_sha = edition["inventorySha256"]
    min_runtime = edition["minRuntime"]
    if type(schema) is not int or schema != 1:
        raise SystemExit(f"Invalid edition schema: {schema!r}")
    if type(locale) is not str or locale != "ko":
        raise SystemExit(f"Invalid edition locale: {locale!r}")
    if type(seq) is not int or seq <= 0:
        raise SystemExit(f"Invalid published edition sequence: {seq!r}")
    if type(commit) is not str or not HEX40_RE.match(commit) or commit == "0" * 40:
        raise SystemExit(f"Invalid edition sourceCommit: {commit!r}")
    if type(inv_sha) is not str or not HEX64_RE.match(inv_sha):
        raise SystemExit(f"Invalid edition inventorySha256: {inv_sha!r}")
    if type(min_runtime) is not str or not VERSION_RE.match(min_runtime):
        raise SystemExit(f"Invalid edition minRuntime: {min_runtime!r}")
    return edition


def parse_inventory_strict(inv_raw: bytes) -> tuple[str, dict[str, dict[str, object]]]:
    inv = _loads_strict(inv_raw, "ko/inventory.json")
    if set(inv.keys()) != INVENTORY_KEYS:
        raise SystemExit(
            f"Inventory property set mismatch: expected={sorted(INVENTORY_KEYS)}, actual={sorted(inv.keys())}"
        )
    if type(inv["schema"]) is not int or inv["schema"] != 1 or type(inv["locale"]) is not str or inv["locale"] != "ko":
        raise SystemExit("Unsupported inventory schema/locale")
    image_index = inv["imageIndex"]
    files_meta = inv["files"]
    if type(image_index) is not str or not image_index.startswith("image-indexes/"):
        raise SystemExit(f"Invalid inventory imageIndex: {image_index!r}")
    if not isinstance(files_meta, dict) or image_index not in files_meta:
        raise SystemExit("Invalid inventory files map")
    for rel, meta in files_meta.items():
        if not isinstance(meta, dict) or set(meta.keys()) != FILE_META_KEYS:
            raise SystemExit(f"Invalid inventory entry metadata for {rel}")
        size = meta["bytes"]
        digest = meta["sha256"]
        if type(size) is not int or not (0 < size <= 32 * 1024 * 1024):
            raise SystemExit(f"Invalid file size in inventory for {rel}: {size!r}")
        if type(digest) is not str or not HEX64_RE.match(digest):
            raise SystemExit(f"Invalid file sha256 in inventory for {rel}: {digest!r}")
    return image_index, files_meta


def git_show(repo: Path, spec: str) -> bytes:
    return subprocess.check_output(["git", "-C", str(repo), "show", spec])


def build_seed(repo: Path, ref: str, output: Path, stamp: Path | None, lock_path: Path | None) -> None:
    edition_raw = git_show(repo, f"{ref}:v1/ko.json")
    edition = parse_edition_strict(edition_raw)

    inv_sha = str(edition["inventorySha256"])
    commit = str(edition["sourceCommit"])
    seq = int(edition["sequence"])
    min_runtime = str(edition["minRuntime"])

    if lock_path is not None:
        lock = json.loads(lock_path.read_text(encoding="utf-8"))
        if (
            seq != lock["sequence"]
            or min_runtime != lock["minRuntime"]
            or commit != lock["sourceCommit"]
            or inv_sha != lock["inventorySha256"]
        ):
            raise SystemExit(
                f"data-stable pointer mismatch against {lock_path}:\n"
                f"  actual: seq={seq} minRuntime={min_runtime} commit={commit} inv={inv_sha}\n"
                f"  locked: seq={lock['sequence']} minRuntime={lock['minRuntime']} "
                f"commit={lock['sourceCommit']} inv={lock['inventorySha256']}"
            )

    inv_raw = git_show(repo, f"{ref}:inventories/{inv_sha}.json")
    if sha256_hex(inv_raw) != inv_sha:
        raise SystemExit("inventorySha256 mismatch against data-stable inventory blob")

    image_index, files_meta = parse_inventory_strict(inv_raw)
    core_rel_paths = ["names.json", "ui.json", "master.json", image_index]

    entries: dict[str, bytes] = {
        "ko/edition.json": edition_raw,
        "ko/inventory.json": inv_raw,
    }
    for rel in core_rel_paths:
        meta = files_meta.get(rel)
        if not meta:
            raise SystemExit(f"Missing core file in inventory: {rel}")
        payload = git_show(repo, f"{commit}:content/ko/{rel}")
        if len(payload) != meta["bytes"] or sha256_hex(payload) != meta["sha256"]:
            raise SystemExit(
                f"Integrity mismatch for {rel}: expected {meta}, got len={len(payload)}, sha={sha256_hex(payload)}"
            )
        entries[f"ko/{rel}"] = payload

    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=COMPRESS_LEVEL) as zf:
        for path in sorted(entries.keys()):
            zi = zipfile.ZipInfo(path, ZIP_TIME)
            zi.create_system = 0
            zi.external_attr = 0o644 << 16
            zi.compress_type = zipfile.ZIP_DEFLATED
            zf.writestr(zi, entries[path], compress_type=zipfile.ZIP_DEFLATED, compresslevel=COMPRESS_LEVEL)

    zip_bytes = buf.getvalue()
    zip_sha = sha256_hex(zip_bytes)
    if lock_path is not None:
        lock = json.loads(lock_path.read_text(encoding="utf-8"))
        locked_zlib = lock.get("zlibVersion")
        if locked_zlib is not None and zlib.ZLIB_VERSION != locked_zlib:
            raise SystemExit(
                f"Compressor zlibVersion mismatch against {lock_path}: "
                f"expected={locked_zlib}, actual={zlib.ZLIB_VERSION}"
            )
        locked_zip_sha = lock.get("zipSha256")
        if locked_zip_sha is not None and zip_sha != locked_zip_sha:
            raise SystemExit(
                f"Generated starter seed zipSha256 mismatch against {lock_path}: "
                f"expected={locked_zip_sha}, actual={zip_sha} (zlib={zlib.ZLIB_VERSION})"
            )
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_bytes(zip_bytes)

    if stamp is not None:
        stamp.parent.mkdir(parents=True, exist_ok=True)
        stamp_doc = {
            "ref": ref,
            "sequence": seq,
            "minRuntime": min_runtime,
            "sourceCommit": commit,
            "inventorySha256": inv_sha,
            "coreFiles": sorted(entries.keys()),
            "compressLevel": COMPRESS_LEVEL,
            "pythonVersion": sys.version.split()[0],
            "zlibVersion": zlib.ZLIB_VERSION,
            "zipBytes": len(zip_bytes),
            "zipSha256": zip_sha,
        }
        stamp.write_text(json.dumps(stamp_doc, indent=2, sort_keys=True) + "\n", encoding="utf-8")

    print(
        f"Starter seed ready: {output} ({len(zip_bytes):,} bytes, seq={seq}, "
        f"files={len(entries)}, level={COMPRESS_LEVEL}, sha256={zip_sha})"
    )


def verify_seed(output: Path, lock_path: Path, stamp: Path | None, ref: str | None) -> None:
    if not output.is_file():
        raise SystemExit(f"Starter seed not found: {output}")
    if not lock_path.is_file():
        raise SystemExit(f"Seed lock not found: {lock_path}")

    lock = json.loads(lock_path.read_text(encoding="utf-8"))
    zip_bytes = output.read_bytes()
    actual_zip_sha = sha256_hex(zip_bytes)
    locked_zip_sha = lock.get("zipSha256")
    if locked_zip_sha is not None and actual_zip_sha != locked_zip_sha:
        raise SystemExit(
            f"Starter seed zipSha256 mismatch against {lock_path}: "
            f"expected={locked_zip_sha}, actual={actual_zip_sha}"
        )

    with zipfile.ZipFile(io.BytesIO(zip_bytes), "r") as zf:
        names = zf.namelist()
        if len(names) != len(set(names)):
            raise SystemExit(f"Duplicate entries detected in starter seed: {output}")

        try:
            edition_raw = zf.read("ko/edition.json")
            inv_raw = zf.read("ko/inventory.json")
        except KeyError as exc:
            raise SystemExit(f"Missing required metadata in starter seed: {exc}")

        edition = parse_edition_strict(edition_raw)

        if (
            edition["sequence"] != lock["sequence"]
            or edition["minRuntime"] != lock["minRuntime"]
            or edition["sourceCommit"] != lock["sourceCommit"]
            or edition["inventorySha256"] != lock["inventorySha256"]
        ):
            raise SystemExit(
                f"Starter seed internal edition mismatch against {lock_path}:\n"
                f"  actual: seq={edition['sequence']} minRuntime={edition['minRuntime']} "
                f"commit={edition['sourceCommit']} inv={edition['inventorySha256']}\n"
                f"  locked: seq={lock['sequence']} minRuntime={lock['minRuntime']} "
                f"commit={lock['sourceCommit']} inv={lock['inventorySha256']}"
            )

        if sha256_hex(inv_raw) != lock["inventorySha256"]:
            raise SystemExit("Starter seed ko/inventory.json SHA-256 mismatch against seed-lock.json")

        image_index, files_meta = parse_inventory_strict(inv_raw)
        core_rel_paths = ["names.json", "ui.json", "master.json", image_index]
        expected_entries = sorted(["ko/edition.json", "ko/inventory.json", *(f"ko/{p}" for p in core_rel_paths)])
        if sorted(names) != expected_entries:
            raise SystemExit(
                f"Starter seed entry list mismatch: expected={expected_entries}, actual={sorted(names)}"
            )

        for rel in core_rel_paths:
            meta = files_meta.get(rel)
            if not meta:
                raise SystemExit(f"Missing core file metadata in inventory: {rel}")
            payload = zf.read(f"ko/{rel}")
            if len(payload) != meta["bytes"] or sha256_hex(payload) != meta["sha256"]:
                raise SystemExit(
                    f"Starter seed payload mismatch for ko/{rel}: expected {meta}, "
                    f"got len={len(payload)}, sha={sha256_hex(payload)}"
                )

    if stamp is not None:
        if not stamp.is_file():
            raise SystemExit(f"Starter seed stamp not found: {stamp}")
        stamp_doc = json.loads(stamp.read_text(encoding="utf-8"))
        if (
            stamp_doc.get("zipSha256") != actual_zip_sha
            or stamp_doc.get("zipBytes") != len(zip_bytes)
            or stamp_doc.get("sequence") != lock["sequence"]
            or stamp_doc.get("minRuntime") != lock["minRuntime"]
            or stamp_doc.get("sourceCommit") != lock["sourceCommit"]
            or stamp_doc.get("inventorySha256") != lock["inventorySha256"]
            or (ref is not None and stamp_doc.get("ref") != ref)
        ):
            raise SystemExit(f"Starter seed stamp mismatch against ZIP/lock: {stamp}")

    print(
        f"Starter seed verified: {output} ({len(zip_bytes):,} bytes, seq={lock['sequence']}, "
        f"files={len(expected_entries)}, sha256={actual_zip_sha})"
    )


def main() -> None:
    default_repo = Path(__file__).resolve().parents[2]
    parser = argparse.ArgumentParser(description="Build GCCanvas.Android core offline starter seed ZIP")
    parser.add_argument("--repo", type=Path, default=default_repo, help="Git repository containing data-stable ref")
    parser.add_argument("--ref", default="github/data-stable", help="Git ref for data-stable")
    parser.add_argument("--lock", type=Path, default=None, help="Optional seed-lock.json pinning exact snapshot")
    parser.add_argument("--output", type=Path, required=True, help="Output starter.zip path")
    parser.add_argument("--stamp", type=Path, default=None, help="Optional JSON stamp output path")
    parser.add_argument("--verify-only", action="store_true", help="Verify existing starter ZIP directly against --lock")
    args = parser.parse_args()
    if args.verify_only:
        if args.lock is None:
            raise SystemExit("--verify-only requires --lock")
        verify_seed(args.output, args.lock, args.stamp, args.ref)
    else:
        build_seed(args.repo, args.ref, args.output, args.stamp, args.lock)


if __name__ == "__main__":
    main()
