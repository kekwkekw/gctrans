"""Master authoring has a schema, while the edition and starter have byte budgets."""
import io
from pathlib import Path
import tempfile
import unittest
import zipfile

from translation_update_fixture import fixture
from build_manifests import build, master_size_report
from contract_validation import (ContractError, MAX_JSON_BYTES, decode_master_json,
                                 read_json, read_component_json, read_master_json, write_master_json)
from edition_limits import (MIB, MAX_SEED, build_seed_zip, check_edition, check_file,
                            check_seed_sizes, require_size)
from legacy_semantic import compute
from update.translation_update import make_plan, apply_review, review_template


class MasterCapacityTests(unittest.TestCase):
    def test_explicit_role_and_literal_boundary(self):
        with tempfile.TemporaryDirectory() as tmp:
            p = Path(tmp) / 'master.json'
            p.write_bytes(b'{}' + b' ' * (MAX_JSON_BYTES - 2))
            self.assertEqual({}, read_json(p))
            with p.open('ab') as out:
                out.write(b'\n')
            with self.assertRaisesRegex(ContractError, 'JSON_BYTE_LIMIT'):
                read_json(p)
            with self.assertRaisesRegex(ContractError, 'JSON_BYTE_LIMIT'):
                read_component_json(p, 'nested/master.json')
            self.assertEqual({}, read_component_json(p, 'master.json'))

    def test_schema_and_scalar_guards(self):
        for raw, code in [(b'{"a":{},"a":{}}', 'DUPLICATE_JSON_PROPERTY'),
                          (b'{"a":{"b":{"c":NaN}}}', 'NONFINITE_NUMBER'),
                          (b'{"a":{"b":{"c":1e999}}}', 'NONFINITE_NUMBER'),
                          (b'{"a":{"b":{"c":"\\u0000"}}}', 'STRING_BYTE_LIMIT_OR_NUL'),
                          (b'[]', 'MASTER_OBJECT_REQUIRED'), (b'{"a":[]}', 'MASTER_TABLE_CONTRACT'),
                          (b'{"a":{"b":[]}}', 'MASTER_FIELD_CONTRACT'),
                          (b'{"a":{"b":{"c":null}}}', 'MASTER_LEAF_CONTRACT')]:
            with self.subTest(raw=raw), self.assertRaisesRegex(ContractError, code):
                decode_master_json(raw)
        with tempfile.TemporaryDirectory() as tmp:
            p = Path(tmp) / 'accepted.json'
            value = {'m': {'field': {'jp': '가' * 21845 + 'x'}}}
            write_master_json(p, value)
            raw = p.read_bytes()
            self.assertEqual(value, read_master_json(p))
            value['m']['field']['jp'] += 'x'
            with self.assertRaisesRegex(ContractError, 'STRING_BYTE_LIMIT_OR_NUL'):
                write_master_json(p, value)
            self.assertEqual(raw, p.read_bytes())

    def test_real_review_and_manifest_over_generic_limit(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            package = fixture(root)
            path = package / 'master.json'
            master = read_master_json(path)
            master['mLarge'] = {'field': {str(i): '가' * 21845 for i in range(128)}}
            write_master_json(path, master)
            self.assertGreater(path.stat().st_size, MAX_JSON_BYTES)
            with self.assertWarnsRegex(RuntimeWarning, 'MASTER_SIZE_GROWTH'):
                build(package, modified=['master.json'])
            baseline = root / 'baseline.json'
            master['mTextConfig']['ml_value[]']['追加'] = '추가'
            write_master_json(baseline, master)
            plan = make_plan(package, baseline, 'fixture')
            self.assertEqual(plan['missing_master'], 1)
            review = review_template(plan)
            review['knowledge_review'] = 'Synthetic fixture.'
            review['rows'][0].update(action='translate', ko='추가', reviewer='test', evidence='fixture')
            result = apply_review(package, plan, review)
            self.assertEqual(result['master_size']['after_bytes'], path.stat().st_size)
            self.assertIsNone(result['master_size']['warning'])
            self.assertEqual(master, read_master_json(path))
            self.assertNotIn(b'\r', path.read_bytes())
            self.assertEqual(compute(master), read_json(package / 'manifest.json')['master'])
            self.assertFalse(make_plan(package, baseline, 'fixture')['rows'])

    def test_growth_warning_is_not_a_quota(self):
        self.assertIsNone(master_size_report(32*MIB, 32*MIB+1)['warning'])
        self.assertEqual(master_size_report(32*MIB, 33*MIB)['warning'], 'MASTER_SIZE_GROWTH')
        self.assertEqual(master_size_report(MIB, MIB+MIB//4)['warning'], 'MASTER_SIZE_GROWTH')
        self.assertIsNone(master_size_report(MIB, 1)['warning'])

    def test_runtime_and_seed_limits(self):
        for name, limit in [('master.json', 32*MIB), ('images/a.png', 8*MIB),
                            ('image-indexes/index.json', 2*MIB)]:
            check_file(name, limit)
            with self.assertRaisesRegex(ValueError, 'EDITION_BYTE_LIMIT'):
                check_file(name, limit + 1)
        sizes = dict.fromkeys(('ko/edition.json', 'ko/inventory.json', 'ko/master.json',
                               'ko/ui.json', 'ko/names.json', 'ko/image-indexes/index.json'), 1)
        sizes['ko/master.json'] = MAX_SEED - 5
        check_seed_sizes(sizes)
        with self.assertRaisesRegex(ValueError, 'uncompressed'):
            check_seed_sizes({**sizes, 'ko/ui.json': 2})
        for name, limit in [('ko/inventory.json', 8*MIB), ('ko/edition.json', 4096)]:
            with self.assertRaisesRegex(ValueError, name):
                check_seed_sizes({**sizes, name: limit + 1})
        with self.assertRaisesRegex(ValueError, 'ZIP'):
            require_size('Android starter ZIP', MAX_SEED + 1, MAX_SEED)
        entries = dict.fromkeys(sizes, b'{}')
        with zipfile.ZipFile(io.BytesIO(build_seed_zip(entries))) as archive:
            self.assertEqual(set(archive.namelist()), set(entries))
            self.assertIsNone(archive.testzip())
        files = {k[3:]: v for k, v in entries.items() if k not in ('ko/edition.json', 'ko/inventory.json')}
        with self.assertRaisesRegex(ValueError, 'inventory.json'):
            check_edition(files, 'image-indexes/index.json', b' ' * (8*MIB+1), b'{}')
