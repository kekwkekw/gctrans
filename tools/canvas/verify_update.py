"""Check same-version repair, refusal and rollback without a live installation."""
import argparse
import tempfile
from pathlib import Path
import zipfile

from verify_archive import validate
from verify_setup import CFG, NEW, STORE, require, run, snapshot


def test(full, update):
    for package in (full, update):
        [archive] = package.glob('GCCanvas-*.zip')
        validate(archive)
    with tempfile.TemporaryDirectory(prefix='canvas-update-') as tmp:
        game = Path(tmp)
        (game/'GC.exe').touch()
        setup = update/'Setup.exe'
        run(game, setup, 'plan', expected=1)
        with zipfile.ZipFile(full/'payload.zip') as bundle:
            require(all((game/k).resolve().is_relative_to(game) for k in bundle.namelist()),
                    'Unexpected full path')
            bundle.extractall(game)
        with (game/CFG).open('ab') as stream:
            stream.write(b'\n# preserved\n')
        binary = game/NEW
        original = binary.read_bytes()
        binary.write_bytes(original + b'changed')
        run(game, setup, 'plan', expected=1)
        binary.write_bytes(original)
        expected = snapshot(game)
        data = binary.parent/'data/ko'
        (data/'names.json').write_bytes(b'changed')
        (data/'ui.json').unlink()
        before = snapshot(game)
        run(game, setup, 'plan')
        require(snapshot(game) == before and not (game/STORE).exists(), 'Plan mutated files')
        run(game, setup, 'apply')
        require(snapshot(game) == expected, 'Repair or config mismatch')
        run(game, setup, 'apply')
        require(len(list((game/STORE).glob('*/journal'))) == 1, 'Non-idempotent update')
        run(game, setup, 'restore')
        run(game, setup, 'restore')
        require(snapshot(game) == before, 'Update rollback mismatch')
        print('PASS update refusal, changed and missing data, config, repeat and restore')

        repair = full/'Setup.exe'
        cache = game/'BepInEx/cache/GCCanvas/v1/ko/user.cache'
        cache.parent.mkdir(parents=True, exist_ok=True)
        cache.write_bytes(b'preserved')
        binary.write_bytes(original + b'changed')
        (game/'winhttp.dll').write_bytes(b'changed loader')
        damaged = snapshot(game)
        run(game, repair, 'apply', expected=1)
        require(snapshot(game) == damaged, 'Refused full repair changed files')
        run(game, repair, 'apply', '--force')
        expected[cache.relative_to(game).as_posix()] = damaged[cache.relative_to(game).as_posix()]
        require(snapshot(game) == expected, 'Full repair or preserved config/cache mismatch')
        run(game, repair, 'restore')
        require(snapshot(game) == damaged, 'Full repair rollback mismatch')
        print('PASS full repair refusal, --force, config, cache and restore')


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('full', type=Path)
    parser.add_argument('update', type=Path)
    args = parser.parse_args()
    test(args.full, args.update)
