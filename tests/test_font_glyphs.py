import json
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'tools'))
import check_font_glyphs as cfg


class FontGlyphCheckTests(unittest.TestCase):
    def test_ksx1001_syllable_count_is_2350(self):
        ksx = cfg.ksx1001_syllables()
        self.assertEqual(len(ksx), 2350)
        self.assertIn(ord('륙'), ksx)
        self.assertIn(ord('뜁'), ksx)
        self.assertIn(ord('옭'), ksx)

    def test_scan_detects_missing_hangul_nfd_and_foreign_leaks(self):
        with tempfile.TemporaryDirectory() as tmp:
            pkg = Path(tmp)
            (pkg / 'novels').mkdir()
            (pkg / 'novels/1.json').write_text(json.dumps({'jp': '대륙을 건너뜁니다'}, ensure_ascii=False), encoding='utf-8')
            (pkg / 'master.json').write_text(json.dumps({'t': {'f': {'jp': '성 đêm을 하아нь!؟'}}}, ensure_ascii=False), encoding='utf-8')
            (pkg / 'ui.json').write_text(json.dumps({'jp': '가\u1100나'}, ensure_ascii=False), encoding='utf-8')
            (pkg / 'names.json').write_text(json.dumps({'jp': '이리스'}, ensure_ascii=False), encoding='utf-8')

            counts, by_cat, leaks, nfd, inv = cfg.scan_translations(pkg)
            self.assertIn(ord('륙'), counts)
            self.assertEqual(len(leaks), 1)
            self.assertEqual(len(nfd), 1)
            self.assertEqual(len(inv), 0)

    def test_check_font_coverage_passes_when_all_glyphs_and_metrics_match(self):
        with tempfile.TemporaryDirectory() as tmp:
            pkg = Path(tmp)
            (pkg / 'novels').mkdir()
            (pkg / 'novels/1.json').write_text(json.dumps({'jp': '대륙을 건너뜁니다'}, ensure_ascii=False), encoding='utf-8')
            fake_font = {
                'bundle_path': 'fake.bundle',
                'bundle_sha256': '0' * 64,
                'bundle_bytes': 100,
                'asset_name': cfg.EXPECTED_ASSET_NAME,
                'family_name': 'Resource Han Rounded KR',
                'style_name': 'Medium',
                'atlas_population_mode': 0,
                'source_font_reference': False,
                'embedded_font_objects': 0,
                'point_size': 70.0,
                'padding': 7,
                'atlas_width': 4096,
                'atlas_height': 4096,
                'atlas_count': 1,
                'textures': [],
                'materials': [],
                'character_table_count': 2350,
                'glyph_table_count': 2350,
                'invalid_glyph_count': 0,
                'face_ratios': {
                    'ascent_em': cfg.GAMEFONT_ASCENT_EM,
                    'descent_em': cfg.GAMEFONT_DESCENT_EM,
                    'line_height_em': cfg.GAMEFONT_LINE_HEIGHT_EM,
                    'span_em': 1.0,
                },
                'codepoints': cfg.ksx1001_syllables(),
            }
            with patch.object(cfg, 'read_font_bundle', return_value=fake_font):
                report = cfg.check_font_coverage(pkg, Path('fake.bundle'), require_ksx1001=True, check_foreign_leaks=True)
            self.assertEqual(report['status'], 'PASS', report)


if __name__ == '__main__':
    unittest.main()
