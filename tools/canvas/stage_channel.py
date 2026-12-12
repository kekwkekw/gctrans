"""Prepare immutable content and channel commits locally. Never push from this tool."""
import argparse
import os
import subprocess
import tempfile
from edition import ROOT, canvas_data, export_tree, generate, need, sha, source, verify_commit


def git(*args, data=None, env=None):
    return subprocess.check_output(['git', '-C', str(ROOT), *args], input=data, env=env).decode().strip()


def commit(files, message, parent=None, retain=False):
    with tempfile.TemporaryDirectory() as temp:
        env = dict(os.environ, GIT_INDEX_FILE=os.path.join(temp, 'index'))
        if retain and parent:
            git('read-tree', parent, env=env)
        rows = []
        for key, oid in sorted(files.items()):
            rows.append(f'100644 {oid}\t{key}\0')
        git('update-index', '-z', '--index-info', data=''.join(rows).encode(), env=env)
        tree = git('write-tree', env=env)
        return git('commit-tree', tree, *(['-p', parent] if parent else []), '-m', message)


def blob(raw):
    return git('hash-object', '-w', '--stdin', data=raw)


def stage(out, sequence, content_parent=None, channel_parent=None):
    import json
    need(sequence > 0 and not out.exists(), 'Use a fresh output and positive sequence')
    if sequence == 1:
        need(not content_parent and not channel_parent, 'First publication requires empty branches')
    else:
        need(content_parent and channel_parent, 'Specify both previous commit IDs')
        prior = json.loads(git('show', channel_parent + ':v1/ko.json'))
        need(prior['sourceCommit'] == content_parent and prior['sequence'] + 1 == sequence,
             'Unexpected channel parents or sequence')
    root = ROOT/'translations/ko'
    data, index = source(root)
    files, listing, _ = generate(*canvas_data(data, index))
    tracked = {}
    for row in git('ls-tree', '-r', 'HEAD:translations/ko').splitlines():
        meta, path = row.split('\t', 1)
        tracked[path] = meta.split()[-1]
    ids = {'content/ko/' + key: tracked[key] if key in tracked and raw == data.get(key) else blob(raw)
           for key, raw in files.items()}
    content = commit(ids, f'GCCanvas ko data {sequence} ({sha(listing)})', content_parent)
    verify_commit(ROOT, content, files)
    export_tree(root, out, None, 'closed', content, sequence)
    channel = out/'channel'
    ids = {f.relative_to(channel).as_posix(): blob(f.read_bytes()) for f in channel.rglob('*') if f.is_file()}
    pointer = commit(ids, f'Publish GCCanvas ko edition {sequence}', channel_parent, retain=True)
    (out/'commits.json').write_text(json.dumps({'content': content, 'channel': pointer}, indent=2),
                                    encoding='utf-8')
    print(content, pointer)


if __name__ == '__main__':
    from pathlib import Path
    args = argparse.ArgumentParser()
    args.add_argument('out', type=Path)
    args.add_argument('sequence', type=int)
    args.add_argument('--content-parent')
    args.add_argument('--channel-parent')
    stage(**vars(args.parse_args()))
