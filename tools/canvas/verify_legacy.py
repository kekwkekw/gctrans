"""Run the community client's original cache code against an isolated 7.3.2 installation."""
import argparse
import io
from pathlib import Path
import shutil
import subprocess
import tempfile
import zipfile

from edition import ROOT, need, sha
from package import BASE


def verify(archive, source, live):
    ref = BASE['community']
    need(sha(archive.read_bytes()) == ref['archive'], 'Use the 7.3.2 community full ZIP')
    dll = 'candidate/GCMod.dll'
    project = 'tests/TranslationCache'
    tag = 'v' + ref['version']
    git = ['git', '-C', str(ROOT), '--no-replace-objects']
    commit = subprocess.check_output(git + ['rev-parse', tag + '^{commit}']).decode().strip()
    need(commit == ref['commit'], 'Unexpected community tag revision')
    tree = subprocess.check_output(git + ['archive', '--format=zip', commit, project, dll,
                                         'source/GCMod.Candidate'])
    with tempfile.TemporaryDirectory(prefix='canvas-probe-') as tmp:
        root = Path(tmp)
        with zipfile.ZipFile(io.BytesIO(tree)) as snapshot:
            need(sha(snapshot.read(dll)) == BASE['legacy'][ref['version']], 'Community DLL mismatch')
            snapshot.extractall(root)
        shutil.copyfile(ROOT / 'NuGet.Config', root / 'NuGet.Config')
        # Only replace the console entry point. The project links the original cache sources.
        shutil.copyfile(ROOT / 'tests/CanvasLegacy732/Program.cs', root / project / 'Program.cs')
        command = ['dotnet', 'run', '--project', project, '-p:NuGetAudit=false', '--',
                   str(archive.resolve()), str(source.resolve())]
        if live:
            command.append('--live')
        subprocess.run(command, cwd=root, check=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('archive', type=Path)
    parser.add_argument('--source', type=Path, default=ROOT / 'translations/ko')
    parser.add_argument('--live', action='store_true', help='Use the community CDN instead of local responses')
    args = parser.parse_args()
    verify(args.archive, args.source, args.live)
