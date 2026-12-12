"""Offline regressions for the crawler entrypoints and the WebGL deployment contract."""
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import httpx

from scripts import crawl_only
from tools.update.asset_source import catalog_diff, manifest_coverage, reusable
from tools.update.source_catalog import CDN, DEFAULT_MANIFEST, DEFAULT_RESOURCE, observe, validate_catalog
from tools.update.source_http import fetch_bytes
from tools.update.source_scan import (SourceProfile, atomic_json, digest, immutable_blob, scan_inventory,
                                      verified_blob, MAX_ASSET_BYTES, MAX_UI_BUNDLE_BYTES)
from tools.update.ui_source import select_inventory


KEY = 'notinit/novel_script/sts_98765432.dmm'
BATTLE = 'notinit/novel_script/btl_12345678_11.dmm'


def row(key=KEY, token='a', size=3):
    return {'n': key, 'h': token, 's': size}


class Synthetic:
    version = 'synthetic'

    def __call__(self, raw, item):
        return {'textassets': [{'name': 'fixture', 'bytes': raw, 'path_id': 1, 'container': 'fixture'}],
                'selected': 0, 'master': [], 'ui': []}


class DeploymentTests(unittest.TestCase):
    def test_custom_manifest_and_signer_resource_follow_validated_config(self):
        requests = []

        def handler(request):
            requests.append(request)
            if request.url.path == '/manifest/webgl/r18':
                return httpx.Response(200, json={'timestamp': len(requests), 'contents': {
                    'path': DEFAULT_MANIFEST.replace('r18/', 'r18/release/')}})
            if request.url.path.endswith('/manifest.json'):
                return httpx.Response(200, json={'url': {'resource': CDN + DEFAULT_RESOURCE.replace(
                    'webgl/', 'webgl/release/')}, 'resource': {'version': 1, 'notinit_version': 23}})
            return httpx.Response(200, json={'d': [row()]})

        with httpx.Client(transport=httpx.MockTransport(handler)) as client:
            deploy, catalogs = observe(client, ('assetbundle',))
        self.assertTrue(deploy.report()['resource_path_changed'])
        self.assertTrue(deploy.report()['manifest_path_changed'])
        self.assertEqual(requests[2].url.path, '/files/manifest/webgl/r18/release/assetbundle.json')
        self.assertEqual(requests[2].url.params['v'], '123')
        self.assertNotIn('?', json.dumps(deploy.report()))
        self.assertEqual(catalogs['assetbundle']['d'], [row()])

    def test_version_change_rejects_mixed_catalogs(self):
        revisions = iter([1, 2])

        def handler(request):
            if request.url.path == '/manifest/webgl/r18':
                return httpx.Response(200, json={'timestamp': 100, 'contents': {'path': DEFAULT_MANIFEST}})
            if request.url.path.endswith('/manifest.json'):
                return httpx.Response(200, json={'url': {'resource': CDN + DEFAULT_RESOURCE},
                    'resource': {'version': next(revisions), 'notinit_version': 0}})
            return httpx.Response(200, json={'d': [row()]})

        with httpx.Client(transport=httpx.MockTransport(handler)) as client:
            with self.assertRaisesRegex(ValueError, 'SOURCE_DEPLOYMENT_CHANGED'):
                observe(client, ('assetbundle',))

    def test_untrusted_paths_are_never_requested(self):
        for path in ('https://example.org/manifest.json', DEFAULT_MANIFEST + '?private=value',
                     DEFAULT_MANIFEST.replace('/r18/', '/r18/../'), DEFAULT_MANIFEST.replace('r18/', 'r18/%2e/')):
            with self.subTest(path=path):
                calls = []

                def handler(request):
                    calls.append(request)
                    return httpx.Response(200, json={'timestamp': 1, 'contents': {'path': path}})

                with httpx.Client(transport=httpx.MockTransport(handler)) as client:
                    with self.assertRaises(ValueError):
                        observe(client, ('assetbundle',))
                self.assertEqual(len(calls), 1)

    def test_length_mismatch_retries_but_never_accepts_a_short_body(self):
        calls = []

        def handler(request):
            calls.append(request)
            return httpx.Response(200, content=b'x', headers={'Content-Length': '3'})

        with httpx.Client(transport=httpx.MockTransport(handler)) as client:
            with self.assertRaisesRegex(ValueError, 'TRUNCATED'):
                fetch_bytes(client, CDN + '/data', sleeper=lambda _: None)
        self.assertEqual(len(calls), 3)

    def test_catalogs_must_be_distinct_and_dependency_closed(self):
        for name, entries in [('master', [row()]), ('advvoice', []), ('advvoice', [row()]),
                              ('assetbundle', [row('master.dmm')])]:
            with self.subTest(name=name), self.assertRaises(ValueError):
                validate_catalog(name, {'d': entries})
        data = {'master': {'d': [row('master.dmm')]}, 'assetbundle': {'d': [{**row(), 'd': ['absent.dmm']}]},
                'advvoice': {'d': [row('story_voice.dmm')]}}
        report = manifest_coverage(data, 'WebGL')
        self.assertFalse(report['complete'])
        self.assertEqual(report['unresolved_dependencies'], ['absent.dmm'])


class ScannerTests(unittest.TestCase):
    def setUp(self):
        scratch = tempfile.TemporaryDirectory()
        self.addCleanup(scratch.cleanup)
        self.root = Path(scratch.name)
        self.raw = self.root / 'raw'
        self.state = self.root / 'state'
        self.inventory = self.root / 'inventory.json'
        self.content = self.root / 'content/ko'
        (self.content / 'novels').mkdir(parents=True)
        self.options = dict(state_root=self.state, raw_root=self.raw)
        self.profile = SourceProfile('WebGL', 'R18', 'Novel', 'vendor-d-n-h-s-v1')

    def run_lane(self, lane, *options):
        args = crawl_only.parser().parse_args(['--lane', lane, '--output', str(self.root / (lane + '.json')),
            '--inventory', str(self.inventory), '--content-root', str(self.content), '--raw-root', str(self.raw),
            '--state-root', str(self.state), *options])
        return crawl_only.run(args)

    def test_metadata_plan_tracks_untranslated_id_and_uses_selected_content(self):
        translated = 'notinit/novel_script/abc_12345678.dmm'
        atomic_json(self.content / 'novels/12345678.json', {})
        atomic_json(self.inventory, {'d': [row(), row(translated)]})
        first = self.run_lane('Novel')
        self.assertEqual([p['source_id'] for p in first['plan']], ['98765432'])
        self.assertEqual(first['metrics']['baseline_only'], 1)
        with patch.object(crawl_only, 'UnityTextExtractor', return_value=Synthetic()), \
             patch.object(crawl_only, 'get_url_params', return_value={}), \
             patch.object(crawl_only, 'fetch_bytes', return_value=b'abc') as fetch:
            second = self.run_lane('Novel', '--acquire')
        fetch.assert_called_once()
        self.assertEqual(second['novel_intake']['references'], 1)

    def test_metadata_limit_preserves_the_last_complete_observation(self):
        atomic_json(self.inventory, {'d': [row()]})
        before = self.run_lane('Novel')
        atomic_json(self.inventory, {'d': [row(), row('notinit/novel_script/abc_12345678.dmm')]})
        with self.assertRaisesRegex(ValueError, 'SOURCE_CANDIDATE_LIMIT'):
            self.run_lane('Novel', '--max-candidates', '1')
        retained = json.loads((self.state / (self.profile.key + '.json')).read_bytes())
        self.assertEqual(retained['last_complete_inventory'], before['state']['last_complete_inventory'])
        self.assertEqual(len(self.run_lane('Novel', '--max-candidates', '0')['plan']), 2)

    def test_upgrade_old_baseline_and_skip_cached_raw_when_only_planning(self):
        inv = {'d': [row()]}
        scan_inventory(self.profile, inv, existing_ids=['98765432'], **self.options)
        failed = scan_inventory(self.profile, inv, fetch_asset=lambda _: b'abc', **self.options)
        self.assertEqual(failed['metrics']['failed'], 1)
        plan = scan_inventory(self.profile, inv, **self.options)
        self.assertEqual(plan['metrics']['raw_cache_reads'], 0)
        self.assertEqual(plan['metrics']['failed'], 0)
        result = scan_inventory(self.profile, inv, fetch_asset=lambda _: self.fail('unexpected fetch'),
                                extractor=Synthetic(), **self.options)
        self.assertEqual(result['metrics']['materialized'], 1)

    def test_master_ui_and_failed_observation_leave_novel_queue_intact(self):
        for name in ('novel-intake.json', 'actionable-intake.json'):
            atomic_json(self.root / name, {'marker': 1})
        for lane, key in [('Master', 'master.dmm'), ('UI', 'scene/example.dmm')]:
            atomic_json(self.inventory, {'d': [row(key)]})
            self.run_lane(lane)
            atomic_json(self.inventory, {'d': []})
            result = self.run_lane(lane)
            self.assertEqual(result['state']['observation']['status'], 'UNKNOWN')
            self.assertEqual(result['deletion_candidates'], [])
        for name in ('novel-intake.json', 'actionable-intake.json'):
            self.assertEqual(json.loads((self.root / name).read_bytes()), {'marker': 1})

    def test_nonstandard_scripts_are_observed_without_becoming_intake(self):
        for token, expected in [('v1', []), ('v2', [BATTLE])]:
            atomic_json(self.inventory, {'d': [row(), row(BATTLE, token), row('notinit/novel_script/test_image.dmm')]})
            result = self.run_lane('Novel')
            scripts = result['lane_diff']['unmapped_scripts']
            self.assertEqual(scripts['diff']['changed'], expected)
            self.assertEqual(list(scripts['assets']), [BATTLE])
            self.assertEqual([p['asset_key'] for p in result['plan']], [KEY])
            self.assertFalse(scripts['automatic_intake'])

    def test_ui_scope_and_bounded_large_raw_replay(self):
        scope = json.loads((crawl_only.ROOT / 'contracts/ui-source-scope-v1.json').read_bytes())
        slide = row('notinit/gacha/prefab_gacha_slide/example.dmm')
        display = [slide, row('quest.dmm'), row('tutorial.dmm')]
        self.assertEqual(select_inventory({'d': display + [row('notinit/gacha/video.dmm')]}, scope)['d'], display)
        body = b'X' * (MAX_ASSET_BYTES + 1)
        with self.assertRaisesRegex(ValueError, 'SOURCE_RAW_SIZE'):
            immutable_blob(self.raw, body, 'bundles')
        ref = immutable_blob(self.raw, body, 'bundles', limit=MAX_UI_BUNDLE_BYTES)
        self.assertEqual(verified_blob(self.raw, ref), body)

    def test_size_mismatch_cannot_be_promoted_or_reused(self):
        atomic_json(self.inventory, {'d': [row()]})
        with patch.object(crawl_only, 'UnityTextExtractor', return_value=Synthetic()), \
             patch.object(crawl_only, 'get_url_params', return_value={}), \
             patch.object(crawl_only, 'fetch_bytes', side_effect=[b'x', b'abc', b'abcd']) as fetch:
            failed = self.run_lane('Novel', '--acquire')
            self.assertEqual(failed['state']['assets'][KEY]['error_code'], 'SOURCE_VENDOR_SIZE_MISMATCH')
            self.assertEqual(failed['novel_intake']['references'], 0)
            self.run_lane('Novel', '--acquire')
            atomic_json(self.inventory, {'d': [row(size=4)]})
            repaired = self.run_lane('Novel', '--acquire')
            self.assertEqual(fetch.call_count, 3)
            self.assertEqual(repaired['state']['assets'][KEY]['materialization']['raw']['size'], 4)
        from tools.update.snapshot_summary import project
        verified = project(self.run_lane('Novel', '--integrity'))
        self.assertEqual(verified['operation_status'], 'RAW_INTEGRITY_VERIFIED')
        self.assertEqual(verified['raw_acquisition_status'], 'OWNED_INTEGRITY_VERIFIED')

    def test_empty_inventory_does_not_advance_baseline_or_suggest_deletion(self):
        before = scan_inventory(self.profile, {'d': [row()]}, **self.options)
        after = scan_inventory(self.profile, {'d': []}, **self.options)
        self.assertEqual(after['state']['observation']['status'], 'UNKNOWN')
        self.assertEqual(after['deletion_candidates'], [])
        self.assertEqual(after['state']['last_complete_inventory'], before['state']['last_complete_inventory'])

    def test_live_and_replay_baselines_are_independent_and_corruption_fails(self):
        original = {'d': [row()]}
        self.assertEqual(catalog_diff(self.root, 'LIVE', original, True)['status'], 'BASELINE')
        self.assertEqual(catalog_diff(self.root, 'SAVED', {'d': [row('other')]}, True)['status'], 'BASELINE')
        catalog_diff(self.root, 'LIVE', {'d': [row('other')]}, False)
        updated = catalog_diff(self.root, 'LIVE', {'d': [row(token='b')]}, True)
        self.assertEqual(updated['changed'], [KEY])
        self.assertEqual(updated['missing'], [])
        atomic_json(self.root / 'live.baseline.json', {})
        with self.assertRaisesRegex(ValueError, 'SOURCE_CATALOG_BASELINE_IDENTITY'):
            catalog_diff(self.root, 'LIVE', original, True)

    def test_content_comparison_respects_target_and_keeps_empty_and_source_equal_separate(self):
        atomic_json(self.content / 'master.json', {'table': {'ml_name[]': {'a': 'ko', 'b': '', 'c': 'c'}}})
        rows = [{'translation_target': {'table': 'table', 'field': 'ml_name[]'}, 'jp': k}
                for k in ('a', 'a', 'b', 'c')]
        rows.append({'translation_target': {'table': 'other', 'field': 'ml_name[]'}, 'jp': 'a'})
        counts = crawl_only.compare_content({'master': rows}, 'Master', self.content)
        self.assertEqual((counts['distinct'], counts['missing_or_empty'], counts['source_equal']), (4, 2, 1))
        self.assertFalse(counts['semantic_approval'])

    def test_refuse_output_collisions_and_deployment_writes_before_scan(self):
        original = {'d': [row()]}
        atomic_json(self.inventory, original)
        for output in (self.inventory, self.root / 'novel-intake.json', self.content / 'test.json'):
            with self.subTest(path=output), self.assertRaises(ValueError):
                self.run_lane('Novel', '--output', str(output))
        self.assertEqual(json.loads(self.inventory.read_bytes()), original)
        self.assertFalse((self.content / 'test.json').exists())

    def test_limited_resume_cannot_count_previous_extractor_as_complete(self):
        from types import SimpleNamespace
        from dataclasses import asdict
        profile = SourceProfile('WebGL', 'R18', 'All', 'vendor-d-n-h-s-v1')
        atomic_json(self.content / 'master.json', {})
        atomic_json(self.content / 'ui.json', {})
        atomic_json(self.inventory, {'d': [row(), row('next.dmm')]})
        for key in (KEY, 'next.dmm'):
            identity = digest(key.encode())
            record = {'asset_key': key, 'vendor_token': 'a', 'status': 'EXTRACTED',
                      'profile': asdict(profile), 'extraction': {'version': 'obsolete'}}
            atomic_json(self.state / 'all-assets/WebGL/assets' / identity[:2] / (identity + '.json'), record)

        def process(item, **kwargs):
            self.assertTrue(kwargs['acquire'])
            return {**item, 'status': 'EXTRACTED'}

        with patch('scripts.crypto.private_helper', return_value=SimpleNamespace(ng03_helper_sha256='fixture')), \
             patch('tools.update.asset_source.process_asset', side_effect=process) as worker:
            result = self.run_lane('All', '--acquire', '--max-candidates', '1')
        self.assertEqual(worker.call_count, 1)
        self.assertEqual(result['attempted_this_run'], 1)
        self.assertEqual(result['coverage']['asset_statuses'], {'EXTRACTED': 1, 'PENDING': 1})
        self.assertEqual(result['status'], 'PARTIAL')

    def test_integrity_checks_exported_bytes_and_rejects_changed_dependencies(self):
        def put(name, body):
            path = self.root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(body)
            return {'path': name, 'sha256': digest(body), 'size': len(body)}

        export = put('out/audio/data', b'old')
        export['path'] = 'audio/data'
        indexes = {'objects': put('out/objects', json.dumps({'exports': [export]}).encode()),
                   'strings': put('out/strings', b''), 'failures': put('out/failures', b'')}
        item = {'vendor_token': 'a', 'vendor_size': 3, 'asset_key': KEY}
        record = {**item, 'raw': put('bundle', b'abc'), 'status': 'EXTRACTED', 'extraction': {
            'version': 'v', 'path': 'out', 'objects': 1, 'indexes': indexes,
            'dependencies': [{'asset_key': 'dep', 'vendor_token': 't', 'raw': put('dep', b'dep')}]}}
        self.assertTrue(reusable(record, item, self.root, 'v', {'dep': 't'}, True, False))
        self.assertFalse(reusable(record, item, self.root, 'v', {'dep': 'new'}, False, False))
        put('out/audio/data', b'new')
        self.assertTrue(reusable(record, item, self.root, 'v', {'dep': 't'}, False, False))
        self.assertFalse(reusable(record, item, self.root, 'v', {'dep': 't'}, True, False))


if __name__ == '__main__':
    unittest.main()
