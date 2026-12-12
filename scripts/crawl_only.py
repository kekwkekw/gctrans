"""NG03 adapter for the existing crawl_only known WebGL/R18 endpoints.

Default action observes metadata without mass acquisition. Incremental asset
acquisition is explicit --acquire. Existing lanes keep their candidate limit;
the opt-in All lane selects every asset with no default count or byte cap.
PC uses only an explicitly named local asset; no URL substitution or search.
"""
import argparse
import json
import os
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
# Direct workflow entrypoint shares the sibling tools import root with Update CLI.
# Never rely on a previous workspace or caller-owned PYTHONPATH.
sys.path.insert(0, str(ROOT / "tools"))
from tools.update.source_scan import (SourceProfile, UnityTextExtractor, MasterTableExtractor,
    atomic_json, check_private_root, digest, parse_source_ids, scan_inventory, normalize_inventory,
    MAX_ASSET_BYTES, MAX_UI_BUNDLE_BYTES)
from tools.update.source_http import fetch_bytes, MAX_METADATA_BYTES, safe_error
from tools.update.source_catalog import CDN, DEFAULT_RESOURCE, observe
from tools.update.novel_intake import create_intake_references
from tools.update.snapshot_summary import operation_status
from scripts.crypto import get_url_params, decrypt_master_text, private_helper

def existing_novel_ids(package=None):
    root = (package or ROOT / "translations/ko") / "novels"
    return {p.stem for p in root.glob("*.json") if p.stem.isdigit() and p.is_file()}


def parser():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--platform", choices=("WebGL", "PC"), default="WebGL")
    p.add_argument("--lane", choices=("Novel", "Master", "UI", "All"), default="Novel")
    p.add_argument("--state-root", type=Path, default=ROOT / "source-state")
    p.add_argument("--raw-root", type=Path, default=ROOT / "private-source-cache")
    p.add_argument("--output", type=Path, default=ROOT / "source-out/scan.json")
    p.add_argument("--inventory", type=Path, help="Saved known inventory; offline replay")
    p.add_argument("--acquire", action="store_true")
    p.add_argument("--source-ids", default=os.environ.get("CRAWL_SOURCE_IDS", ""))
    p.add_argument("--max-candidates", type=int, default=None, help='All: default 0 (unlimited); existing lanes: default 200')
    p.add_argument('--asset-pattern', action='append', default=[], help='All lane optional glob; omitted selects every asset')
    p.add_argument('--all-master-inventory', type=Path, help='All lane: saved master manifest alongside --inventory')
    p.add_argument('--all-advvoice-inventory', type=Path, help='All lane: saved scenario voice manifest alongside --inventory')
    p.add_argument('--all-max-objects', type=int, default=0, help='All lane per-bundle object cap; 0 is unlimited')
    p.add_argument('--all-workers', type=int, default=1, help='All lane concurrent asset workers (default 1)')
    p.add_argument('--cancel-file', type=Path, help='All lane: stop cooperatively when this file exists; rerun to resume')
    p.add_argument('--retry-extraction-failures', action='store_true', help='All lane: retry partial/unsupported extraction from retained raw')
    p.add_argument("--local-asset", type=Path)
    p.add_argument("--asset-key", help="Exact All-lane asset key or explicit PC cache asset locator")
    p.add_argument("--textasset-name", help="Exact name from an established adapter for multiple TextAssets")
    p.add_argument("--partial", action="store_true")
    p.add_argument('--ui-scope', type=Path, default=ROOT / 'contracts/ui-source-scope-v1.json')
    p.add_argument('--ui-max-objects', type=int, default=250000, help='Per-bundle limit; oversized assets remain explicit failures')
    p.add_argument("--integrity", action="store_true", help="Explicit byte verification; ordinary owned warm scan is metadata-only")
    p.add_argument("--master-field-scope", type=Path, default=ROOT / "contracts/master-source-fields-v1.json",
                   help="Finite table/runtime-field selector, no translation dictionary values")
    p.add_argument("--master-coverage-baseline", type=Path,
                   help="Use only the supplied Master baseline keys for coverage")
    p.add_argument("--master-baseline-ref", default="operator-supplied-master-baseline")
    p.add_argument("--master-package", "--content-root", type=Path, default=ROOT / "translations/ko",
                   help="Read-only Korean content root (novels/, master.json, ui.json)")
    return p


def run(args):
    if args.master_coverage_baseline and args.lane != "Master":
        raise ValueError("MASTER_COVERAGE_REQUIRES_MASTER_LANE")
    if args.lane != "All" and (args.all_master_inventory or args.all_advvoice_inventory or args.asset_pattern):
        raise ValueError("SOURCE_ALL_MANIFEST_OPTIONS")
    inputs = (args.inventory, args.all_master_inventory, args.all_advvoice_inventory, args.local_asset,
              args.master_coverage_baseline, args.ui_scope, args.master_field_scope)
    sidecars = {"Novel": ("novel-intake.json", "actionable-intake.json"),
                "Master": ("master-coverage.json",) if args.master_coverage_baseline else (),
                "UI": (), "All": ("coverage.json", "progress.json", "coverage-candidates.jsonl")}
    destinations = {args.output.resolve(), *(args.output.with_name(n).resolve() for n in sidecars[args.lane])}
    if any(path and path.resolve() in destinations for path in inputs):
        raise ValueError("SOURCE_OUTPUT_COLLISION")
    if args.output.name.lower() in {name for names in sidecars.values() for name in names}:
        raise ValueError("SOURCE_OUTPUT_COLLISION")
    for directory in (args.output.parent, args.raw_root, args.state_root):
        if directory.resolve().is_relative_to(args.master_package.resolve()):
            raise ValueError("SOURCE_STATE_IN_DEPLOYMENT_TREE")
        check_private_root(directory)
    if args.max_candidates is None:
        args.max_candidates = int(os.environ.get('CRAWL_MAX_CANDIDATES', '0' if args.lane == 'All' else '200'))
    if args.lane == 'All':
        from tools.update.asset_source import run as run_all
        return run_all(args)
    external_metrics = {"external_source_reads": 0, "external_source_read_bytes": 0,
                        "external_source_hash_calls": 0, "external_source_hash_bytes": 0}
    forced = parse_source_ids(args.source_ids)
    existing = existing_novel_ids(args.master_package) if args.lane == "Novel" else set()
    limit = MAX_UI_BUNDLE_BYTES if args.lane == "UI" else MAX_ASSET_BYTES
    profile = SourceProfile(args.platform, "R18", args.lane,
                            "vendor-d-n-h-s-v1" if args.platform == "WebGL" else "pc-explicit-local-cache-v1")
    if args.platform == "PC" and (not args.local_asset or not args.asset_key):
        result = scan_inventory(profile, None, state_root=args.state_root, raw_root=args.raw_root,
                                observation_error="PC_SOURCE_LOCATOR_REQUIRED")
        publish_intake(result,args)
        atomic_json(args.output, result)
        return result
    extractor = None
    if args.acquire:
        if args.lane == "Master":
            helper = private_helper()
            scope = json.loads(args.master_field_scope.read_text(encoding="utf-8-sig"))
            if scope.get("schema") != "gc-master-source-field-selectors-v1" or not isinstance(scope.get("fields"), list):
                raise ValueError("MASTER_FIELD_SELECTOR")
            tables = {}
            for selector in scope["fields"]:
                if not isinstance(selector, dict) or set(selector) != {"table", "runtime_field"}:
                    raise ValueError("MASTER_FIELD_SELECTOR")
                tables.setdefault(selector["table"], []).append(selector["runtime_field"])
            # Combine baseline and Korean Master fields with the selector list.
            for path in (args.master_package / 'master.json', args.master_coverage_baseline):
                if path and path.exists():
                    for table, fields in json.loads(path.read_text(encoding='utf-8-sig')).items():
                        tables[table] = sorted(set(tables.get(table, [])) | set(fields))
            extractor = MasterTableExtractor(decrypt_master_text, helper.ng03_helper_sha256, tables=tables)
        elif args.lane == "UI":
            from tools.update.ui_source import UiPrefabExtractor
            extractor = UiPrefabExtractor(args.ui_max_objects)
        else:
            selections = {args.asset_key: args.textasset_name} if args.asset_key and args.textasset_name else None
            extractor = UnityTextExtractor(selections)
    if args.platform == "PC":
        path = args.local_asset.absolute()
        if args.lane == "Master" and args.asset_key != "master.dmm":
            raise ValueError("PC_SOURCE_LOCATOR_REQUIRED")
        # A saved inventory replay is explicit and does not claim a fresh external
        # PC observation. A newly observed external file is always read/hashed.
        if args.inventory:
            if args.inventory.stat().st_size > MAX_METADATA_BYTES:
                raise ValueError("SOURCE_METADATA_SIZE")
            inventory = json.loads(args.inventory.read_bytes())
            if not isinstance(inventory, dict) or not isinstance(inventory.get("d"), list):
                raise ValueError("PC_SOURCE_LOCATOR_REQUIRED")
            selected = [r for r in inventory["d"] if isinstance(r, dict) and r.get("n") == args.asset_key]
            if len(selected) != 1:
                raise ValueError("PC_SOURCE_LOCATOR_REQUIRED")
            inventory = {"d": selected}
        else:
            if not path.is_file() or path.is_symlink():
                raise ValueError("PC_SOURCE_LOCATOR_REQUIRED")
            if path.stat().st_size > limit:
                raise ValueError("SOURCE_RAW_SIZE")
            raw = path.read_bytes()
            external_metrics["external_source_reads"] += 1
            external_metrics["external_source_read_bytes"] += len(raw)
            external_metrics["external_source_hash_calls"] += 1
            external_metrics["external_source_hash_bytes"] += len(raw)
            inventory = {"d": [{"n": args.asset_key, "h": digest(raw), "s": len(raw)}]}
        def fetch(item):
            if item["asset_key"] != args.asset_key or not path.is_file() or path.is_symlink():
                raise ValueError("PC_SOURCE_LOCATOR_REQUIRED")
            with path.open("rb") as stream:
                acquired = stream.read(limit + 1)
            external_metrics["external_source_reads"] += 1
            external_metrics["external_source_read_bytes"] += len(acquired)
            external_metrics["external_source_hash_calls"] += 1
            external_metrics["external_source_hash_bytes"] += len(acquired)
            if len(acquired) > limit or digest(acquired) != item["vendor_token"]:
                raise ValueError("PC_SOURCE_IDENTITY_CHANGED")
            return acquired
        result = scan_inventory(profile, inventory, state_root=args.state_root, raw_root=args.raw_root,
                                fetch_asset=fetch if args.acquire else None, extractor=extractor, existing_ids=existing,
                                forced_ids=forced, complete=False, max_candidates=args.max_candidates,
                                integrity_scan=args.integrity, verify_vendor_size=True)
    else:
        import httpx
        with httpx.Client(timeout=httpx.Timeout(90.0, connect=30.0), follow_redirects=False,
                          headers={"User-Agent": "gctrans-crawl-only/2.0-ng03"}) as client:
            try:
                deployment = None
                if args.inventory:
                    if args.inventory.stat().st_size > MAX_METADATA_BYTES:
                        raise ValueError("SOURCE_METADATA_SIZE")
                    inventory = json.loads(args.inventory.read_bytes())
                else:
                    name = "master" if args.lane == "Master" else "assetbundle"
                    deployment, catalogs = observe(client, (name,))
                    inventory = catalogs[name]
                if args.lane == "UI":
                    from tools.update.ui_source import select_inventory
                    inventory = select_inventory(inventory, json.loads(args.ui_scope.read_text(encoding='utf-8-sig')), args.asset_key)
                parsed = normalize_inventory(inventory, args.lane)
                if not parsed["items"]:
                    raise ValueError("SOURCE_CATALOG_EMPTY_OR_INVALID")
            except (ValueError, OSError, httpx.HTTPError) as error:
                result = scan_inventory(profile, None, state_root=args.state_root, raw_root=args.raw_root,
                                        observation_error=safe_error(error, "SOURCE_METADATA_OBSERVATION_FAILED"))
                publish_intake(result,args)
                atomic_json(args.output, result)
                return result
            # A metadata-only checkout may have no authoring tree at all.
            # Preserve its observation baseline without treating it as proof
            # of a translation when acquisition is later requested.
            if not args.acquire and (args.lane != "Novel" or not (args.master_package / "novels").is_dir()):
                existing = {i["source_id"] for i in parsed["items"]}
            def fetch(item):
                asset_path = (deployment.resource_path if deployment else DEFAULT_RESOURCE) + item["asset_key"]
                if (item["vendor_size"] or 0) > limit:
                    raise ValueError("SOURCE_RAW_SIZE")
                return fetch_bytes(client, CDN + asset_path, params=get_url_params(asset_path, item["vendor_token"]),
                                   max_bytes=limit)
            result = scan_inventory(profile, inventory, state_root=args.state_root, raw_root=args.raw_root,
                                    fetch_asset=fetch if args.acquire else None, extractor=extractor,
                                    existing_ids=existing, forced_ids=forced, complete=not args.partial and args.lane != "UI",
                                    max_candidates=args.max_candidates, integrity_scan=args.integrity, verify_vendor_size=True)
            result["deployment"] = deployment.report() if deployment else {"source": "SAVED_INVENTORY"}
    result["external_observation_metrics"] = external_metrics
    publish_intake(result,args)
    if "lane_diff" in result:
        result["lane_diff"]["novel_intake_refs"] = [r["bridge_ref"] for r in result["sourceSnapshot"]["novel"] if r["bridge_ref"]]
    atomic_json(args.output, result)
    return result


def compare_content(snapshot, lane, package):
    """Only exact authoring keys. Dynamic templates and runtime fallback are outside this count."""
    rows = snapshot[lane.lower()]
    path = package / (lane.lower() + ".json")
    if not rows or not path.is_file():
        return {"status": "NOT_MEASURED"}
    raw = path.read_bytes()
    content = json.loads(raw)
    if not isinstance(content, dict):
        raise ValueError("SOURCE_CONTENT_SCHEMA")
    if lane == "Master":
        if any(not isinstance(fields, dict) or any(not isinstance(values, dict) for values in fields.values())
               for fields in content.values()):
            raise ValueError("SOURCE_CONTENT_SCHEMA")
        keys = {(r["translation_target"]["table"], r["translation_target"]["field"], r["jp"])
                for r in rows if r.get("translation_target")}
        matches = [(jp, content.get(table, {}).get(field, {}).get(jp)) for table, field, jp in keys]
    else:
        matches = [(jp, content.get(jp)) for jp in {r["jp"] for r in rows}]
    return {"status": "EXACT_KEYS_ONLY", "content_sha256": digest(raw), "distinct": len(matches),
            "missing_or_empty": sum(not value for _, value in matches),
            "source_equal": sum(jp == value for jp, value in matches), "semantic_approval": False}


def publish_intake(result, args):
    metrics = result["metrics"]
    result["raw_acquisition_status"] = (
        "PARTIAL_FAILED" if metrics["failed"] else
        "ACQUIRED_OR_REEXTRACTED" if metrics["materialized"] else
        "OWNED_INTEGRITY_VERIFIED" if metrics["integrity_verified_assets"] else
        "OWNED_METADATA_REUSE_NOT_BYTE_VERIFIED_THIS_SCAN" if metrics["metadata_only_reuse"] else
        "NOT_ACQUIRED")
    if args.master_coverage_baseline:
        from tools.update.master_coverage import plan
        coverage = plan(args.master_coverage_baseline, args.master_package, result['sourceSnapshot'], args.master_baseline_ref)
        target = args.output.with_name('master-coverage.json')
        atomic_json(target, coverage)
        result['master_coverage'] = {k: coverage[k] for k in ('status', 'baseline_keys', 'missing_count', 'observed_missing_count', 'baseline_only_missing_count')}
        result['master_coverage']['path'] = target.name
    if args.lane != "Novel":
        result["content_comparison"] = compare_content(result["sourceSnapshot"], args.lane, args.master_package)
        return
    intake = create_intake_references(result["sourceSnapshot"], args.output.with_name("novel-intake.json"))
    from tools.update.source_work import reconcile
    actionable=reconcile(result["sourceSnapshot"],intake,args.state_root)
    atomic_json(args.output.with_name("actionable-intake.json"),actionable)
    result["actionable_intake"]={"path":"actionable-intake.json","new_work":actionable["new_work"],"actionable":len(actionable["actionable"]),"held":actionable["held"],"completed":actionable["completed"]}
    result["novel_intake"] = {"path": "novel-intake.json", "references": len(intake["references"]),
                              "kind":"ELIGIBLE_REFERENCE_CATALOG_NOT_WORK_QUEUE", "status": "READY_FOR_NOVEL_PREPARE" if intake["references"] else "NO_MATERIALIZED_NOVEL"}

def main(arguments=None):
    try:
        result = run(parser().parse_args(arguments))
        if result.get('profile', {}).get('partition') == 'All':
            print(json.dumps({k: result[k] for k in ('status', 'inventory', 'raw_assets', 'raw_bytes', 'attempted_this_run', 'coverage', 'manifest_results', 'full_extraction_complete')}))
            return 2 if result['status'] in ('PARTIAL', 'CANCELLED') else 0
        observation=result["state"]["observation"]
        unavailable=observation.get("status")=="UNKNOWN"
        print(json.dumps({"operation_status":operation_status(observation["status"], result["metrics"]),
                          "reason":observation.get("reason"),"metadata":observation["status"],
                          "raw_acquisition_status":result['raw_acquisition_status'],
                          "metrics": result["metrics"], "deletion_candidates": result["deletion_candidates"],
                          "coverage": result["sourceSnapshot"]["coverage"], "automatic_translation_deletes": 0}))
        return 2 if unavailable or result["metrics"]["failed"] else 0
    except ImportError as error:
        name = (error.name or "").split(".")[0]
        code = "SOURCE_UNITY_DECODER_REQUIRED" if name == "UnityPy" else "SOURCE_HTTP_CLIENT_REQUIRED" if name == "httpx" else "SOURCE_OPTIONAL_DEPENDENCY_REQUIRED"
        print(json.dumps({"status": "UNAVAILABLE", "code": code, "raw_acquisition_status": "NOT_ACQUIRED"}))
        return 2
    except (ValueError, OSError) as error:
        code = str(error)
        print(json.dumps({"status": "REJECTED", "code": code if code.startswith(("SOURCE_", "PC_", "MASTER_", "FORCED_", "UI_")) else "SOURCE_SCAN_FAILED"}))
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
