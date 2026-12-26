"""Export the selected commit's operating paths and public staging evidence exactly.
Output must be a NEW folder outside the game. The commit/tree are provenance,
not runtime conditions, and no commit SHA is embedded into translation manifests.
"""
from pathlib import Path, PurePosixPath
import argparse, hashlib, io, json, subprocess, tarfile

PREFIXES=('source/','tools/','tests/','contracts/','THIRD_PARTY_LICENSES/','staging/','translations/ko/','translation/','candidate/','docs/')
ROOT_FILES={'.gitattributes','LICENSE','NuGet.Config',
 'README.md','.gitignore','.github/workflows/translation_update.yml'}
# This exporter feeds only GCMod 7.x. Keep the one-DLL rule below intact.
CANVAS_DIRS = ('source/GCCanvas/', 'source/GCCanvas.Fonts/', 'tools/canvas/', 'tests/CanvasEdition/',
               'tests/CanvasPreferences/', 'tests/CanvasRuntime/', 'tests/CanvasLegacy732/')
CANVAS_FILES = ('candidate/GCCanvas.dll', 'candidate/GCCanvas.cfg',
                'tests/test_canvas_glyphs.py',
                'docs/GCCANVAS_RC_KO.md', 'docs/GCCANVAS_MASTER_KO.md')
# Only the three public references linked by the operating manuals.
REFERENCE_FILES = {
    'knowledge-layer/README.md',
    'knowledge-layer/provenance/corpus-changes/2c6a1bc233ad62b36e4f101b0ba73459cc53083f229ed7ae512a73f38d8db6b9.json',
    'knowledge-layer/provenance/corpus-policy-resolutions/20261031_volcan.json',
}
REQUIRED_FILES = {
    'tools/update/cli.py', 'tools/update/translation_update.py', 'tools/update/source_input.py',
    'tools/update/atomic_io.py', 'tools/update/process_lock.py', 'tools/novel_workflow.py',
    'tools/gcmod_release.py', 'tools/build_manifests.py', 'source/GCMod.Candidate/GCMod.Candidate.csproj',
    'candidate/GCMod.dll', 'candidate/GCMod.cfg', 'translations/ko/manifest.json',
}
RETIRED_FILES = {
    '.github/workflows/crawl_only.yml', 'scripts/crawl_only.py', 'scripts/crypto.py',
    'tools/audit_text_sources.py', 'tools/collect_ui_literals.py',
    'tools/update/asset_source.py', 'tools/update/novel_intake.py', 'tools/update/snapshot_summary.py',
    'tools/update/source_catalog.py', 'tools/update/source_http.py', 'tools/update/source_scan.py',
    'tools/update/source_work.py', 'tools/update/text_census.py', 'tools/update/ui_source.py',
    'tools/update/unity_schema_text.py',
}


def run(repo, *args):
    return subprocess.check_output(['git', '-C', str(repo), *args])


def select_paths(paths):
    selected = {x for x in paths if (x.startswith(PREFIXES) or x in ROOT_FILES or x in REFERENCE_FILES)
                and not x.startswith(CANVAS_DIRS) and x not in CANVAS_FILES}
    if not (REQUIRED_FILES | REFERENCE_FILES) <= selected or RETIRED_FILES.intersection(paths):
        raise ValueError('INCOMPATIBLE_EXPORT_LAYOUT: use the exporter from the selected commit')
    forbidden = {'audit', 'private_backup', 'bin', 'obj', '__pycache__', '.git',
                 'source-state', 'source-out', 'private-source-cache', 'local-handoff'}
    suffixes = {'.bundle', '.raw', '.assetbundle', '.dmm', '.zip', '.exe', '.key', '.pem', '.pdb'}
    for name in selected:
        path = PurePosixPath(name)
        if ('\\' in name or ':' in name or '..' in path.parts or path.is_absolute()
                or any(part.lower() in forbidden for part in path.parts)
                or path.suffix.lower() in suffixes
                or (name.lower().endswith('.dll') and name != 'candidate/GCMod.dll')):
            raise ValueError('FORBIDDEN_EXPORT_PATH')
    return selected


def extract_operating_files(repo, out, revision):
    """Extract the selected Git objects. Only the CLI records commit provenance."""
    if out.exists() or out.is_symlink():
        raise ValueError('NEW_EXPORT_REQUIRED')
    out = out.resolve()
    if any(p.name.casefold() == 'bepinex' or (p/'GC.exe').is_file() for p in (out, *out.parents)):
        raise ValueError('OUTSIDE_GAME_EXPORT_REQUIRED')
    paths = set(run(repo, 'ls-tree', '-r', '--name-only', '-z', revision).decode().split('\0')) - {''}
    selected = select_paths(paths)
    # Directory pathspecs keep the Windows command short. Check all archived leaves
    # against the selection before creating any output, including under python -O.
    selectors = [prefix.rstrip('/') for prefix in PREFIXES if any(x.startswith(prefix) for x in selected)]
    selectors += sorted(selected & (ROOT_FILES | REFERENCE_FILES))
    selectors += [':(exclude)' + key.rstrip('/') for key in CANVAS_DIRS + CANVAS_FILES]
    raw = run(repo, 'archive', '--format=tar', revision, '--', *selectors)
    members = []
    with tarfile.open(fileobj=io.BytesIO(raw), mode='r:') as archive:
        files = [m for m in archive.getmembers() if not m.isdir()]
        if any(not m.isfile() or m.name not in selected for m in files):
            raise ValueError('UNEXPECTED_ARCHIVE_MEMBER')
        if len(files) != len(selected) or {m.name for m in files} != selected:
            raise ValueError('EXPORT_MEMBERSHIP_MISMATCH')
        out.mkdir(parents=True)
        for m in files:
            target = out/m.name
            target.parent.mkdir(parents=True, exist_ok=True)
            payload = archive.extractfile(m).read()
            with target.open('xb') as stream:
                stream.write(payload)
            members.append({'path': m.name, 'size': len(payload), 'sha256': hashlib.sha256(payload).hexdigest()})
    return members, len(paths) - len(selected)


def main():
 p=argparse.ArgumentParser(description=__doc__);p.add_argument('--repo',type=Path,required=True);p.add_argument('--output',type=Path,required=True);p.add_argument('--ref',default='HEAD');a=p.parse_args()
 repo=a.repo.resolve();out=a.output.absolute()
 commit=run(repo,'rev-parse','--verify','--end-of-options',a.ref+'^{commit}').decode().strip()
 tree=run(repo,'rev-parse',commit+'^{tree}').decode().strip()
 members,excluded=extract_operating_files(repo,out,commit)
 result={'schema':'ng11-exact-Git-operating-export-v1','commit':commit,'tree':tree,'files':members,
  'exported_files':len(members),'excluded_tracked_paths':excluded,
  'rules':'Operating paths, translation policy/knowledge and public follow-up evidence from the selected commit. Completed campaign material is available in Git history.',
  'publication':'NOT_PERFORMED','working_tree_bytes_used':False}
 (out/'GIT_EXPORT.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),'utf-8')
 print(json.dumps({'status':'PASS','commit':commit,'tree':tree,'files':len(members),'export':str(out)},ensure_ascii=False))
if __name__=='__main__':main()
