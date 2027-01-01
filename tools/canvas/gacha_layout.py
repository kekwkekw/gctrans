"""Advisory check on the final master. No edits, no visibility assumptions."""
import argparse
import hashlib
from collections import Counter
from pathlib import Path
import json
import re
import sys

ROOT = Path(__file__).resolve().parents[2] / 'contracts'
WIDTHS = json.loads((ROOT / 'gacha-title-widths.json').read_bytes())
LIMIT = 340
PLANS = {}
for row in (ROOT / 'gacha-title-breaks.tsv').read_text(encoding='utf8').splitlines():
    group, first, second = row.split('\t')
    key = first + ' ' + second
    if not group.isdecimal() or not first or not second or key in PLANS:
        raise ValueError('Invalid gacha title plan')
    PLANS[key] = (group, [first, second])


def measure(s, platform):
    metrics = WIDTHS[platform]
    return sum(metrics['가' if '가' <= ch <= '힣' else ch] for ch in s) - max(0, len(s)-1) * 2.24


def predict(s, platform, width):
    lines = []
    while s:
        n = 0
        while n < len(s) and (s[n] == ' ' or measure(s[:n+1], platform) <= width):
            n += 1
        if n < len(s):
            while n > 1 and (s[n] in '）！!,:：' or s[n-1] == '（' or
                             re.fullmatch('[A-Za-z0-9]{2}', s[n-1:n+1])):
                n -= 1
            # A leading digit may stay with the following Hangul (3119).
            run = re.search(r' [0-9]+$', s[:n])
            if run and run.start() and '가' <= s[n] <= '힣':
                n = run.start()
        lines.append(s[:n].strip())
        s = s[n:].lstrip()
    return lines


def issue(s, lines, platform):
    if len(lines) > 2:
        return 'many_lines'
    if len(lines) < 2:
        return None
    if measure(lines[-1], platform) < 45:
        return 'short_tail'
    left, right = lines
    if left+right == s and not left.endswith(('～','：','！','!')) and not right.startswith('～'):
        return 'split'
    return None


def inspect_title(title):
    plan, display = PLANS.get(title, (None, None))
    result = dict(title=title, plan=plan, display=display, platforms={})
    if not title.strip() or any(c in title for c in '\r\n<>'):
        return dict(result, status='check_markup')
    status = set()
    for platform in WIDTHS:
        try:
            size = measure(title, platform)
            nominal = predict(title, platform, LIMIT)
            samples = {issue(title, predict(title, platform, w), platform) for w in range(331, 347)}
            risk = issue(title, nominal, platform)
            if display:
                risk = 'plan_overflow' if max(measure(line, platform) for line in display) > 331 else 'planned'
            elif len(samples) > 1 and None in samples:
                risk = 'borderline'
            result['platforms'][platform] = dict(width=round(size, 3), estimated=nominal, risk=risk)
            status.add(risk or 'ok')
        except KeyError as missing:
            result['platforms'][platform] = dict(unknown=missing.args[0])
            status.add('unknown')
    result['status'] = next((r for r in ('unknown', 'plan_overflow', 'short_tail', 'split',
                                        'many_lines', 'borderline', 'planned') if r in status), 'ok')
    return result


def audit(master):
    names = master.get('slim_mGachaGroups', {}).get('ml_name[]', {})
    return [dict(source=key, **inspect_title(title)) for key, title in names.items()]


def check_bindings(master):
    """Detect edits that invalidate display-only rules, even if the new title fits."""
    if 'slim_mGachaGroups' in master:
        active = set(master['slim_mGachaGroups'].get('ml_name[]', {}).values())
        for title, (group, _) in PLANS.items():
            if title not in active:
                yield 'title:' + group
    if 'mActiveSkills' in master:
        pins = json.loads((ROOT / 'gacha-skill-display-v1.json').read_bytes())
        def digest(value):
            return hashlib.sha256(value.encode('utf-8')).hexdigest()
        actual = {digest(jp): ko for jp, ko in master['mActiveSkills'].get('ml_description[]', {}).items()}
        for skill, pin in pins.items():
            if pin['source'] not in actual or digest(actual[pin['source']]) != pin['translation']:
                yield 'skill:' + skill


def warn_titles(files):
    if 'master.json' not in files:
        return
    master = json.loads(files['master.json'])
    changed = list(check_bindings(master))
    if changed:
        print('Recheck display rules after template changes:', ', '.join(changed), file=sys.stderr)
    rows = audit(master)
    warnings = Counter(r['status'] for r in rows if r['status'] not in ('ok', 'planned'))
    if warnings:
        print('Gacha title layout review (estimates):', dict(warnings),
              '— run tools/canvas/gacha_layout.py on exported master.json', file=sys.stderr)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('master', type=Path)
    args = parser.parse_args()
    master = json.loads(args.master.read_bytes())
    for key in check_bindings(master):
        print('Recheck display rule:', key, file=sys.stderr)
    print(json.dumps(audit(master), ensure_ascii=False, indent=2))
