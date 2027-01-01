"""Run static test projects linked directly to GCCanvas production code."""
import argparse
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import zipfile

from edition import ROOT, ZERO, export_tree, need, sha
from package import BASE, CONFIG, PLUGIN, compile_setup, check_runtime
from verify_setup import test
from product import verify_build

TESTS = ROOT / 'tests'


def run(project, *args):
    print('Testing', project.name, flush=True)
    cmd = ['dotnet', 'run', '--project', str(project), '-p:NuGetAudit=false']
    if args:
        cmd.extend(['--', *map(str, args)])
    subprocess.run(cmd, cwd=ROOT, check=True)


def legacy_recovery(tmp, package, binary):
    from verify_setup import OLD, NEW, run, snapshot
    game = tmp / 'legacy-recovery'
    game.mkdir()
    (game / 'GC.exe').touch()
    legacy = game / OLD
    legacy.parent.mkdir(parents=True)
    legacy.write_bytes(b'fixture legacy')
    full = package / 'Setup.exe'
    before = snapshot(game)
    run(game, full, 'plan', expected=1)
    run(game, full, 'apply', '--force')
    need(not legacy.exists() and (game / NEW).read_bytes() == binary, 'Full recovery with legacy')
    run(game, full, 'restore')
    need(snapshot(game) == before, 'Full recovery restore changed original files')

    # Synthetic loader is unregistered. Even explicit consent cannot skip missing files.
    folder = tmp / 'migrate'
    folder.mkdir()
    payload = (package / 'payload.zip').read_bytes()
    (folder / 'payload.zip').write_bytes(payload)
    compile_setup(folder, 'migrate', sha(binary), sha(payload))
    migrate = folder / 'Setup.exe'
    run(game, migrate, 'plan', '--force', expected=1)
    for name in ('BepInEx/core/BepInEx.Core.dll', 'winhttp.dll', 'doorstop_config.ini'):
        file = game / name
        file.parent.mkdir(parents=True, exist_ok=True)
        file.write_bytes(b'fixture loader')
    (game / 'dotnet').mkdir()
    leftover = game / PLUGIN / 'data/ko/edition.json'
    leftover.parent.mkdir(parents=True, exist_ok=True)
    leftover.write_bytes(b'old data')
    personal = leftover.with_name('user.json')
    personal.write_bytes(b'keep')
    before = snapshot(game)
    run(game, migrate, 'apply', '--force')
    need(not legacy.exists() and personal.read_bytes() == b'keep', 'Migration scope')
    with zipfile.ZipFile(folder / 'payload.zip') as archive:
        need(leftover.read_bytes() == archive.read(PLUGIN + 'data/ko/edition.json'), 'Leftover not replaced')
    run(game, migrate, 'restore')
    need(snapshot(game) == before, 'Migration restore changed original files')
    (game / NEW).write_bytes(binary)
    run(game, migrate, 'plan', '--force', expected=1)
    run(game, full, 'plan', '--force', expected=1)
    print('PASS legacy recovery, scoped leftover migration, restore and duplicate guards', flush=True)


def installer_smoke(tmp, data):
    # Compile the real Windows setup without distributing the game or its loader.
    # This minimal fixture is disposable and never passed to the package publisher.
    game = tmp / 'empty'
    game.mkdir()
    (game / 'GC.exe').touch()
    package = tmp / 'installer'
    package.mkdir()
    binary = (ROOT / 'candidate/GCCanvas.dll').read_bytes()
    payload = package / 'payload.zip'
    with zipfile.ZipFile(payload, 'w') as archive:
        archive.writestr(PLUGIN + 'GCCanvas.dll', binary)
        archive.write(ROOT / 'candidate/GCCanvas.cfg', CONFIG)
        archive.write(data / 'ko/edition.json', PLUGIN + 'data/ko/edition.json')
    compile_setup(package, 'full', sha(binary), sha(payload.read_bytes()))
    test(game, package, fixture=True)
    legacy_recovery(tmp, package, binary)
    # Verify >260-char MAX_PATH resilience and completed recovery pruning (retain newest 2).
    deep = tmp / ('a' * 45) / ('b' * 45) / ('c' * 45) / 'deep_game'
    deep.mkdir(parents=True)
    (deep / 'GC.exe').touch()
    need(len(str(deep.resolve())) + 125 > 260, 'Deep path fixture must exceed MAX_PATH')
    test(deep, package, fixture=True)
    # Verify PruneCompleted keeps at most 2 completed transactions across 4 installs.
    prune_game = tmp / 'prune_game'
    prune_game.mkdir()
    (prune_game / 'GC.exe').touch()
    setup = package / 'Setup.exe'
    import os
    from verify_setup import run, STORE
    faults = tmp/'faults'
    faults.mkdir()
    (faults/'payload.zip').write_bytes(payload.read_bytes())
    compile_setup(faults, 'full', sha(binary), sha(payload.read_bytes()), faults=True)
    run(prune_game, faults/'Setup.exe', 'apply', expected=1,
        env=dict(os.environ, CANVAS_TEST_PREJOURNAL='1'))
    need(not list((prune_game/STORE).glob('*/new')), 'Failed staging left orphan files')
    future = prune_game/STORE/'0900000000000000000-aaaaaaaa'
    future.mkdir()
    (future/'journal').touch()
    (future/'installed').touch()
    run(prune_game, setup, 'apply')
    newest = max(p.parent.name for p in (prune_game/STORE).glob('*/journal'))
    need(newest > future.name, 'Clock regression hid newest transaction')
    run(prune_game, setup, 'restore')
    need((prune_game/STORE/newest/'restored').is_file(), 'Wrong transaction restored')
    for i in range(4):
        run(prune_game, setup, 'apply')
        run(prune_game, setup, 'restore')
    run(prune_game, setup, 'apply')
    txns = list((prune_game / STORE).glob('*/journal'))
    need(len(txns) == 2, f'Expected at most 2 retained completed transactions, got {len(txns)}')
    run(prune_game, setup, 'restore')
    print('PASS Setup.exe MAX_PATH (>260 chars) and completed recovery pruning (<=2)', flush=True)


def check_published_edition():
    from product import PRODUCT
    def pointer(version):
        return json.dumps(dict(minRuntime=version, sequence=14)).encode()
    old = pointer('1.0.9')
    check_runtime(pointer(PRODUCT['version']))
    if PRODUCT['version'] in ('1.0.14', '1.0.15'):
        published = json.dumps(dict(sequence=18, minRuntime='1.0.13',
            inventorySha256='3d0839efe5129721c9522652381439b319b6d043ecc82567ce4d9344fbb114b6',
            sourceCommit='6cf00825e224d616eab8971fd7229e13fdc20515')).encode()
        check_runtime(published, published)
        for altered in (None, published+b'\n'):
            try: check_runtime(published, altered)
            except ValueError: continue
            raise AssertionError('Unpinned edition 18 accepted')
    if PRODUCT['version']=='1.0.13':
        compat = dict(sequence=17, minRuntime='1.0.12',
                      inventorySha256='5881fb3d5e061ea060bd1a7cbf840a76e2500589a1e02180fc6cc4af4b3081b3')
        check_runtime(json.dumps(compat).encode())
        for override in (dict(sequence=18),dict(inventorySha256='0'*64)):
            try: check_runtime(json.dumps(compat | override).encode())
            except ValueError: continue
            raise AssertionError('Compatibility exception outside verified edition 17')
    if not PRODUCT['phase']:
        check_runtime(old, old)
    for raw, published in [(old, None), (old, old+b'\n'), (pointer('99.0.0'), pointer('99.0.0')),
                           (pointer('1.0'), pointer('1.0')), (pointer('1.0.0-rc'), pointer('1.0.0-rc'))]:
        try:
            check_runtime(raw, published)
        except ValueError:
            continue
        raise AssertionError('Unexpected runtime/pointer acceptance')


def check(out, portable):
    verify_build()
    subprocess.run([sys.executable, '-B', '-S', '-X', 'utf8', 'tools/verify_translation_update.py',
                    '--suite', 'test_gacha_layout.py', '--output', str(out.parent / 'gacha-tests.json')],
                   cwd=ROOT, check=True)
    check_published_edition()
    legacy = ROOT / 'candidate/GCMod.dll'
    need(sha(legacy.read_bytes()) == BASE['legacy']['7.4.1'], 'Review changes to the 7.x baseline separately')
    # The internal main DLL and the community client intentionally have different versions.
    need(sha((ROOT/'translations/ko/images.json').read_bytes()) == BASE['community']['images'],
         'Verify a changed legacy image catalog with the community client')
    export_tree(ROOT / 'translations/ko', out, None, 'closed', ZERO, 0)
    need({p.name for p in out.iterdir()} == {'data'}, 'Preview produced public output')
    data = out / 'data'
    run(TESTS / 'CanvasEdition', data)
    run(TESTS / 'CanvasPreferences')
    installer_smoke(out.parent, data)
    projects = sorted((TESTS / 'CanvasRuntime').glob('*/*.csproj'))
    need(projects, 'Missing runtime tests')
    for csproj in projects:
        name = csproj.parent.name
        if portable and name == 'DialogueSettingsTests':
            print('SKIP DialogueSettingsTests requires the local BepInEx.Core.dll')
            continue
        args = [data / 'ko/ui.json'] if name.startswith('UiText') else []
        run(csproj.parent, *args)
    print('PASS GCCanvas portable checks' if portable else 'PASS GCCanvas local checks')


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--portable', action='store_true', help='Omit the local BepInEx integration test')
    with tempfile.TemporaryDirectory(prefix='canvas-') as tmp:
        check(Path(tmp) / 'preview', parser.parse_args().portable)
