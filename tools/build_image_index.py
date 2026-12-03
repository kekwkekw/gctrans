"""Merge reviewed image entries into the active v2 index and update metadata.

Payload files must already exist under the translation root. Existing v1 and v2
entries are carried forward; a conflicting exact key requires an explicit
--replace-key. Superseded payloads are removed only when they belonged to the
previous verified index and no active v1/v2 entry still references them.
"""
import argparse
import hashlib
import json
import re
from pathlib import Path

from build_manifests import build
from image_data import validate_image_index


def key(entry):
    return f"{entry['kind']}:{entry['name']}:{entry['width']}x{entry['height']}"


def merge(root, entries, prefetch=None, replace_keys=()):
    root = Path(root)
    manifest = json.loads((root / 'manifest.json').read_bytes())
    legacy = json.loads((root / 'images.json').read_bytes())
    previous_hash = manifest.get('image_index')
    previous = None
    if previous_hash:
        if not isinstance(previous_hash, str) or not re.fullmatch('[0-9a-f]{64}', previous_hash):
            raise ValueError('Invalid previous index identity')
        previous_raw = (root / 'image-indexes' / (previous_hash + '.json')).read_bytes()
        if hashlib.sha256(previous_raw).hexdigest() != previous_hash:
            raise ValueError('Previous index hash mismatch')
        validate_image_index(previous_raw, lambda path: (root / path).read_bytes())
        previous = json.loads(previous_raw)
    merged = {key(e): e for e in (previous or legacy)['entries']}
    legacy_entries = {key(e): e for e in legacy['entries']}
    for k, e in legacy_entries.items():
        if k in merged and merged[k] != e:
            raise ValueError('Active v2 conflicts with v1: ' + k)
        merged[k] = e
    seen = set()
    for entry in entries:
        k = key(entry)
        if k in seen:
            raise ValueError('Duplicate input key: ' + k)
        seen.add(k)
        if k in merged and merged[k] != entry:
            if k in legacy_entries or k not in replace_keys:
                raise ValueError('Conflicting image key: ' + k)
        merged[k] = entry
    index = {'schema': 'gc-images-v2', 'entries': [merged[k] for k in sorted(merged)],
             'prefetch': prefetch if prefetch is not None else (previous or {}).get('prefetch', [])}
    raw = (json.dumps(index, ensure_ascii=False, indent=2, sort_keys=True) + '\n').encode('utf8')
    # Validate the complete index and all referenced payloads before changing it.
    validate_image_index(raw, lambda path: (root / path).read_bytes())
    digest = hashlib.sha256(raw).hexdigest()
    path = 'image-indexes/' + digest + '.json'
    release = json.loads((root / 'release-manifest.json').read_bytes())
    registered = {e['path'] for e in release['files']}
    add = sorted({e['file'] for e in index['entries']} - registered)
    if path not in registered:
        add.append(path)
    target = root / path
    target.parent.mkdir(exist_ok=True)
    if target.exists() and target.read_bytes() != raw:
        raise ValueError('Immutable index path collision')
    remove = []
    saved = {}
    if previous_hash and previous_hash != digest:
        old_path = 'image-indexes/' + previous_hash + '.json'
        remove.append(old_path)
    if previous:
        stale = {e['file'] for e in previous['entries']} - {e['file'] for e in index['entries']}
        if not stale.issubset(registered):
            raise ValueError('Previous image payload missing from release inventory')
        remove.extend(sorted(stale))
    saved = {old_path: (root / old_path).read_bytes() for old_path in remove}
    try:
        target.write_bytes(raw)
        for old_path in remove:
            (root / old_path).unlink()
        result = build(root, added=add, removed=remove, image_index=digest)
    except Exception:
        for old_path, old_raw in saved.items():
            (root / old_path).write_bytes(old_raw)
        if path not in registered:
            target.unlink(missing_ok=True)
        raise
    return {'image_index': digest, 'entries': len(index['entries']),
            'unique_payloads': len({e['file'] for e in index['entries']}),
            'prefetch': len(index['prefetch']), 'revision': result['revision']}


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('root', type=Path)
    p.add_argument('--entries', required=True, type=Path, help='JSON array of exact reviewed entries')
    p.add_argument('--prefetch', type=Path, help='JSON array of exact priority keys')
    p.add_argument('--replace-key', action='append', default=[])
    a = p.parse_args()
    print(json.dumps(merge(a.root, json.loads(a.entries.read_bytes()),
          json.loads(a.prefetch.read_bytes()) if a.prefetch else None, a.replace_key)))
