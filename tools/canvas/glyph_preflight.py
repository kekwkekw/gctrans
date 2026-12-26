"""Offline Hangul coverage gate for the final GCCanvas display dictionaries."""
from collections import Counter
from hashlib import sha256
import json
from pathlib import Path
import re

FONT_ROOT = Path(__file__).resolve().parents[2] / 'source/GCCanvas.Fonts'
# The manifest binds this exact character table to the two inspected TMP bundles.
HASHES = {
    'hangul.txt': '0f66661423cf7ae81aaa13ba0fc77a004d05bd69472709b388f0d2055c150452',
    'RHR_Medium_GFSAFE_ADH.bundle': '12430593b98fffd8febef36609a7b304ff4c40f5e4ea2f652e778ae9d4afeaec',
    'rhr-medium-android': '0ea5d28e9749ce4497480747e6822bc887e1a0ce5473f77eef087b36483ae246',
}
TEXT = re.compile(r'(?:names|master|ui|novels/[0-9]+)\.json')
HANGUL = re.compile(r'[\u1100-\u11ff\u3130-\u318f\ua960-\ua97f\uac00-\ud7a3\ud7b0-\ud7ff\uffa0-\uffdc]')


def verified_charset(root=FONT_ROOT):
    for name, expected in HASHES.items():
        raw = (root / name).read_bytes()
        if sha256(raw).hexdigest() != expected:
            raise ValueError('FONT_INPUT_CHANGED ' + name)
        if name == 'hangul.txt':
            chars = frozenset(raw.decode('utf-8'))
    return chars


def entries(doc, parents=()):
    for key, value in doc.items():
        if isinstance(value, dict):
            yield from entries(value, parents + (key,))
        elif isinstance(value, str):
            yield parents, key, value
        else:
            raise ValueError('Invalid translation leaf')


def audit(files, chars):
    counts = Counter()
    missing = []
    total = 0
    for path, raw in files.items():
        if not TEXT.fullmatch(path):
            continue
        for fields, key, value in entries(json.loads(raw)):
            total += 1
            letters = HANGUL.findall(value)
            counts.update(letters)
            for ch in sorted(set(letters).difference(chars)):
                missing.append(dict(file=path, field='.'.join(fields), key_sha256=sha256(key.encode()).hexdigest(),
                                    character=ch, code=f'U+{ord(ch):04X}', count=value.count(ch)))
    return dict(values=total, distinct=len(counts), occurrences=counts.total(), missing=missing)


def preflight(files):
    report = audit(files, verified_charset())
    if report['missing']:
        raise ValueError('MISSING_HANGUL ' + json.dumps(report['missing'][:10], ensure_ascii=False))
    return report


if __name__ == '__main__':
    import edition
    files, _ = edition.canvas_data(*edition.source(edition.ROOT/'translations/ko'))
    result = audit(files, verified_charset())
    print(json.dumps(result, ensure_ascii=False, indent=2))
    raise SystemExit(2 if result['missing'] else 0)
