"""Verify TMP font bundle glyph coverage, GFSAFE_ADH metrics, and corpus script integrity."""
import argparse
import hashlib
import json
from collections import Counter
from pathlib import Path

EXPECTED_ASSET_NAME = 'RHR_Medium_GFSAFE_ADH'
GAMEFONT_ASCENT_EM = 25.52 / 29.0
GAMEFONT_DESCENT_EM = -3.48 / 29.0
GAMEFONT_LINE_HEIGHT_EM = 40.0 / 29.0


def ksx1001_syllables():
    result = set()
    for b1 in range(0xB0, 0xC9):
        for b2 in range(0xA1, 0xFF):
            try:
                ch = bytes([b1, b2]).decode('euc-kr')
            except UnicodeDecodeError:
                continue
            if 0xAC00 <= ord(ch) <= 0xD7A3:
                result.add(ord(ch))
    return result


def is_hangul(codepoint):
    return (
        (0xAC00 <= codepoint <= 0xD7A3)
        or (0x3130 <= codepoint <= 0x318F)
        or (0x1100 <= codepoint <= 0x11FF)
    )


def is_suspicious_foreign(codepoint):
    return (
        (0x1E00 <= codepoint <= 0x1EFF)
        or (0x0400 <= codepoint <= 0x04FF)
        or (0x0600 <= codepoint <= 0x06FF)
        or codepoint in (0x0111, 0x01A1, 0x01B0, 0x0169)
    )


def is_invisible_or_replacement(codepoint):
    return codepoint in (0xFEFF, 0x200B, 0x200C, 0x200D, 0x2060, 0x00AD, 0xFFFD)


def read_font_bundle(bundle_path):
    try:
        import UnityPy
    except ImportError as exc:
        raise RuntimeError('UnityPy is required to inspect TMP font bundles') from exc

    path = Path(bundle_path)
    raw_bytes = path.read_bytes()
    env = UnityPy.load(str(path))
    tmp_trees = []
    textures = []
    materials = []
    embedded_fonts = 0
    for obj in env.objects:
        if obj.type.name == 'Font':
            embedded_fonts += 1
        elif obj.type.name == 'Texture2D':
            t = obj.read_typetree()
            textures.append({
                'name': t.get('m_Name'),
                'width': t.get('m_Width'),
                'height': t.get('m_Height'),
                'format': t.get('m_TextureFormat'),
            })
        elif obj.type.name == 'Material':
            t = obj.read_typetree()
            floats = dict(t.get('m_SavedProperties', {}).get('m_Floats', []))
            materials.append({
                'name': t.get('m_Name'),
                'gradient_scale': floats.get('_GradientScale'),
            })
        elif obj.type.name == 'MonoBehaviour':
            try:
                tree = obj.read_typetree()
            except Exception:
                continue
            if 'm_CharacterTable' in tree and 'm_FaceInfo' in tree:
                tmp_trees.append(tree)

    if len(tmp_trees) != 1:
        raise ValueError(f'EXPECTED_SINGLE_TMP_FONT_ASSET:found={len(tmp_trees)}')
    tree = tmp_trees[0]
    face = tree.get('m_FaceInfo', {})
    chars = tree.get('m_CharacterTable', [])
    glyphs = {g['m_Index']: g for g in tree.get('m_GlyphTable', [])}
    atlas_w = tree.get('m_AtlasWidth', 0)
    atlas_h = tree.get('m_AtlasHeight', 0)

    valid_codepoints = set()
    invalid_glyphs = []
    for entry in chars:
        u = entry['m_Unicode']
        gi = entry['m_GlyphIndex']
        g = glyphs.get(gi)
        if g is None:
            invalid_glyphs.append(u)
            continue
        r = g.get('m_GlyphRect', {})
        if (
            gi == 0
            or r.get('m_Width', 0) <= 0
            or r.get('m_Height', 0) <= 0
            or r.get('m_X', -1) < 0
            or r.get('m_Y', -1) < 0
            or r.get('m_X', 0) + r.get('m_Width', 0) > atlas_w
            or r.get('m_Y', 0) + r.get('m_Height', 0) > atlas_h
        ):
            invalid_glyphs.append(u)
            continue
        valid_codepoints.add(u)

    src_ref = tree.get('m_SourceFontFile') or {}
    has_source_ref = bool(src_ref.get('m_PathID'))
    point_size = float(face.get('m_PointSize') or 0.0)
    ascent = float(face.get('m_AscentLine') or 0.0)
    descent = float(face.get('m_DescentLine') or 0.0)
    line_height = float(face.get('m_LineHeight') or 0.0)

    return {
        'bundle_path': str(path),
        'bundle_sha256': hashlib.sha256(raw_bytes).hexdigest(),
        'bundle_bytes': len(raw_bytes),
        'asset_name': tree.get('m_Name'),
        'family_name': face.get('m_FamilyName'),
        'style_name': face.get('m_StyleName'),
        'atlas_population_mode': tree.get('m_AtlasPopulationMode'),
        'source_font_reference': has_source_ref,
        'embedded_font_objects': embedded_fonts,
        'point_size': point_size,
        'padding': tree.get('m_AtlasPadding'),
        'atlas_width': atlas_w,
        'atlas_height': atlas_h,
        'atlas_count': len(tree.get('m_AtlasTextures', [])),
        'textures': textures,
        'materials': materials,
        'character_table_count': len(chars),
        'glyph_table_count': len(glyphs),
        'invalid_glyph_count': len(invalid_glyphs),
        'face_ratios': {
            'ascent_em': ascent / point_size if point_size else None,
            'descent_em': descent / point_size if point_size else None,
            'line_height_em': line_height / point_size if point_size else None,
            'span_em': (ascent - descent) / point_size if point_size else None,
        },
        'codepoints': valid_codepoints,
    }


def scan_translations(package_dir):
    root = Path(package_dir)
    hangul_counts = Counter()
    hangul_by_category = {'novels': Counter(), 'master': Counter(), 'ui': Counter(), 'names': Counter()}
    foreign_leaks = []
    nfd_jamo = []
    invisible = []

    def walk(cat, rel, obj):
        if isinstance(obj, dict):
            for v in obj.values():
                walk(cat, rel, v)
        elif isinstance(obj, list):
            for v in obj:
                walk(cat, rel, v)
        elif isinstance(obj, str):
            bad_foreign = []
            for ch in obj:
                o = ord(ch)
                if is_hangul(o):
                    hangul_counts[o] += 1
                    hangul_by_category[cat][o] += 1
                    if 0x1100 <= o <= 0x11FF and len(nfd_jamo) < 50:
                        nfd_jamo.append({'category': cat, 'file': rel, 'codepoint': f'U+{o:04X}'})
                elif is_suspicious_foreign(o):
                    bad_foreign.append(ch)
                elif is_invisible_or_replacement(o) and len(invisible) < 50:
                    invisible.append({'category': cat, 'file': rel, 'codepoint': f'U+{o:04X}'})
            if bad_foreign and len(foreign_leaks) < 100:
                foreign_leaks.append({
                    'category': cat,
                    'file': rel,
                    'chars': ''.join(sorted(set(bad_foreign))),
                    'preview': obj[:100],
                })

    novels_dir = root / 'novels'
    if novels_dir.is_dir():
        for fp in sorted(novels_dir.glob('*.json')):
            walk('novels', f'novels/{fp.name}', json.loads(fp.read_text(encoding='utf-8')))
    for cat, fn in (('master', 'master.json'), ('ui', 'ui.json'), ('names', 'names.json')):
        fp = root / fn
        if fp.is_file():
            walk(cat, fn, json.loads(fp.read_text(encoding='utf-8')))

    return hangul_counts, hangul_by_category, foreign_leaks, nfd_jamo, invisible


def check_font_coverage(package_dir, bundle_path, require_ksx1001=True, check_foreign_leaks=False):
    font = read_font_bundle(bundle_path)
    codepoints = font.pop('codepoints')
    hangul_counts, by_cat, foreign_leaks, nfd_jamo, invisible = scan_translations(package_dir)

    missing_corpus = sorted(u for u in hangul_counts if u not in codepoints)
    ksx = ksx1001_syllables()
    missing_ksx = sorted(u for u in ksx if u not in codepoints)

    ratios = font['face_ratios']
    metric_ok = (
        ratios['ascent_em'] is not None
        and abs(ratios['ascent_em'] - GAMEFONT_ASCENT_EM) <= 0.005
        and abs(ratios['descent_em'] - GAMEFONT_DESCENT_EM) <= 0.005
        and abs(ratios['line_height_em'] - GAMEFONT_LINE_HEIGHT_EM) <= 0.005
    )

    failures = []
    if font['asset_name'] != EXPECTED_ASSET_NAME:
        failures.append(f'ASSET_NAME_MISMATCH:{font["asset_name"]}')
    if font['atlas_population_mode'] != 0:
        failures.append(f'NOT_STATIC_ATLAS:{font["atlas_population_mode"]}')
    if font['source_font_reference'] or font['embedded_font_objects'] != 0:
        failures.append('SOURCE_FONT_EMBEDDED_OR_REFERENCED')
    if font['atlas_count'] != 1:
        failures.append(f'NOT_SINGLE_ATLAS:{font["atlas_count"]}')
    if font['invalid_glyph_count'] != 0:
        failures.append(f'INVALID_GLYPHS:{font["invalid_glyph_count"]}')
    if not metric_ok:
        failures.append('GFSAFE_ADH_METRICS_MISMATCH')
    if missing_corpus:
        failures.append(f'MISSING_CORPUS_HANGUL:{len(missing_corpus)}')
    if require_ksx1001 and missing_ksx:
        failures.append(f'MISSING_KSX1001:{len(missing_ksx)}')
    if nfd_jamo:
        failures.append(f'NFD_HANGUL_JAMO:{len(nfd_jamo)}')
    if invisible:
        failures.append(f'INVISIBLE_OR_REPLACEMENT_CHARS:{len(invisible)}')
    if check_foreign_leaks and foreign_leaks:
        failures.append(f'FOREIGN_SCRIPT_LEAKS:{len(foreign_leaks)}')

    return {
        'status': 'PASS' if not failures else 'FAIL',
        'failures': failures,
        'font': font,
        'corpus': {
            'unique_hangul_used': len(hangul_counts),
            'total_hangul_occurrences': sum(hangul_counts.values()),
            'missing_corpus_count': len(missing_corpus),
            'missing_corpus_chars': ''.join(chr(u) for u in missing_corpus),
            'missing_by_category': {
                cat: {
                    'unique_missing': sum(1 for u in counts if u not in codepoints),
                    'missing_occurrences': sum(cnt for u, cnt in counts.items() if u not in codepoints),
                }
                for cat, counts in by_cat.items()
            },
            'ksx1001_covered': len(ksx) - len(missing_ksx),
            'ksx1001_total': len(ksx),
            'missing_ksx1001_count': len(missing_ksx),
            'nfd_jamo_count': len(nfd_jamo),
            'invisible_char_count': len(invisible),
            'foreign_leak_count': len(foreign_leaks),
            'foreign_leaks': foreign_leaks,
        },
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--package', type=Path, default=Path(__file__).resolve().parents[1] / 'translations/ko')
    parser.add_argument('--font', type=Path, required=True)
    parser.add_argument('--no-require-ksx1001', action='store_true')
    parser.add_argument('--check-foreign-leaks', action='store_true')
    parser.add_argument('--output', type=Path)
    args = parser.parse_args()

    report = check_font_coverage(
        args.package,
        args.font,
        require_ksx1001=not args.no_require_ksx1001,
        check_foreign_leaks=args.check_foreign_leaks,
    )
    rendered = json.dumps(report, ensure_ascii=False, indent=2)
    if args.output:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(rendered + '\n', encoding='utf-8')
    print(rendered)
    return 0 if report['status'] == 'PASS' else 2


if __name__ == '__main__':
    raise SystemExit(main())
