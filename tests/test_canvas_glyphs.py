import json
from pathlib import Path
import sys
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'tools/canvas'))
import glyph_preflight as gate


class CanvasGlyphTests(unittest.TestCase):
    def test_pins_and_protected_forms(self):
        chars = gate.verified_charset()
        self.assertEqual(2854, len(chars))
        self.assertTrue(set('뾱푱읬륙끕ㄱㅎㅣ') <= chars)
        pc = json.loads((ROOT/'source/GCCanvas/product.json').read_bytes())
        mobile = json.loads((ROOT/'source/GCCanvas.Android/Data/seed-lock.json').read_bytes())
        self.assertEqual(gate.HASHES[pc['font']], pc['fontSha256'])
        self.assertEqual(gate.HASHES['rhr-medium-android'], mobile['fontSha256'])
        self.assertEqual(mobile['fontGlyphCount'], len(chars))

    def test_only_display_values(self):
        files = {'novels/123.json': b'{"key":"OK"}',
                 'names.json': json.dumps({'힣':'륙'}).encode(),
                 'master.json': json.dumps({'T':{'field':{'key':'힣힣'}}}).encode(),
                 'ui.json': json.dumps({'text':'ᄀ'}).encode(),
                 'images/ignored.png': b'\xff'}
        r = gate.audit(files, set('륙'))
        self.assertEqual(4, r['values'])
        self.assertEqual([(m['character'], m['field'], m['count']) for m in r['missing']],
                         [('힣','T.field',2), ('ᄀ','',1)])
        with self.assertRaisesRegex(ValueError, 'MISSING_HANGUL'):
            gate.preflight(files)

    def test_no_implicit_composition(self):
        for path in ('names.json','master.json','ui.json','novels/3.json'):
            for letter in ('힠', '힣', 'ᄀ', 'ᅡ', 'ㄱ', '\ua960', '\ud7b0', '\uffa1'):
                r = gate.audit({path:json.dumps({'key':letter}).encode()}, set())
                self.assertEqual([m['character'] for m in r['missing']], [letter])
