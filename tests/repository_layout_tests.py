"""Current documentation/build layout regressions; no game, network or account access."""
from pathlib import Path
import ast
import json
import os
import re
import subprocess
import sys
import tempfile
import unittest
from urllib.parse import unquote, urlsplit
ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT/'tools'), str(ROOT/'tests')]
from export_git_rc import REFERENCE_FILES, REQUIRED_FILES, extract_operating_files, select_paths
from retirement_scope_tests import RETIRED


def export_fixture(out):
    """Default to the real CLI on HEAD. Local tree previews get no commit receipt."""
    tree = os.environ.get('GCTRANS_TEST_TREE')
    if tree is not None:
        if os.environ.get('GITHUB_ACTIONS') == 'true':
            raise ValueError('CI requires the committed HEAD')
        if not re.fullmatch(r'[0-9a-f]{40}', tree) or subprocess.check_output(
                ['git', '-C', str(ROOT), 'cat-file', '-t', tree]).strip() != b'tree':
            raise ValueError('Expected a Git tree object ID')
        extract_operating_files(ROOT, out, tree)
        return tree
    subprocess.run([sys.executable, '-B', str(ROOT/'tools/export_git_rc.py'), '--repo', str(ROOT),
                    '--ref', 'HEAD', '--output', str(out)], check=True, stdout=subprocess.PIPE)
    return 'HEAD'


DOCS = ('INDEX.md','EXTERNAL_DEPENDENCIES_KO.md','LAUNCH_PROCEDURE_KO.md','OPERATOR_KO.md',
 'HISTORY_INDEX_KO.md','SUPPORT_SCOPE_KO.md','PUBLICATION_KO.md',
 'REPRODUCE_KO.md','SUPPORT_SCOPE_KO.md','UPSTREAM_ATTRIBUTION_KO.md')
class RepositoryLayoutTests(unittest.TestCase):
    def test_only_entrypoint_readme_in_root(self):
        self.assertEqual(['README.md'], sorted(p.name for p in ROOT.glob('*.md')))
    def test_current_operating_docs_preserved(self):
        self.assertTrue(all((ROOT/'docs'/p).is_file() for p in DOCS))
        self.assertTrue((ROOT/'docs/INDEX.md').is_file())
    def test_local_document_links_resolve(self):
        self.check_document_links(ROOT)

    def check_document_links(self, root):
        paths=[root/'README.md',root/'knowledge-layer/README.md',root/'source/GCMod.Candidate/README_KO.md',*(root/'docs').glob('*.md'), root/'staging/README.md', root/'tools/update/MASTER_COVERAGE_KO.md']
        for p in paths:
            for target in re.findall(r'\]\(([^)\n]+)\)',p.read_text(encoding='utf-8-sig')):
                parsed=urlsplit(target)
                if parsed.scheme or target.startswith('#'):continue
                path=unquote(parsed.path)
                resolved=(root/path.lstrip('/')) if path.startswith('/') else p.parent/path
                self.assertTrue(resolved.is_file(),f'{p.relative_to(root)} -> {target}')

    def test_exporter_rejects_legacy_or_mixed_layout(self):
        valid = REQUIRED_FILES | REFERENCE_FILES
        self.assertEqual(valid, select_paths(valid))
        self.assertEqual(valid, select_paths(valid | {
            'source/GCCanvas.Fonts/RHR_Medium_GFSAFE_ADH.bundle',
            'source/GCCanvas.Fonts/rhr-medium-android', 'tests/test_canvas_glyphs.py'}))
        for paths in (valid - {'tools/update/source_input.py'}, valid | {'tools/update/source_scan.py'},
                      valid | {'scripts/crawl_only.py'}):
            with self.assertRaisesRegex(ValueError, 'INCOMPATIBLE_EXPORT_LAYOUT'):
                select_paths(paths)
        for extra in ('tools/test.dmm', 'source/private-source-cache/input', 'candidate/extra.dll',
                      'source/unexpected.bundle'):
            with self.assertRaisesRegex(ValueError, 'FORBIDDEN_EXPORT_PATH'):
                select_paths(valid | {extra})

    def test_exporter_selects_document_folder(self):
        tree=ast.parse((ROOT/'tools/export_git_rc.py').read_text())
        values={n.targets[0].id:ast.literal_eval(n.value) for n in tree.body if isinstance(n,ast.Assign) and isinstance(n.targets[0],ast.Name) and n.targets[0].id in {'PREFIXES','ROOT_FILES'}}
        self.assertIn('docs/',values['PREFIXES'])
        self.assertEqual({'README.md'},set(x for x in values['ROOT_FILES'] if x.endswith('.md')))
    def test_document_newlines_and_workflow_reference(self):
        self.assertIn('/docs/** -text',(ROOT/'.gitattributes').read_text())
        text=(ROOT/'.github/workflows/translation_update.yml').read_text()
        self.assertIn('contents: read',text)
        self.assertTrue((ROOT/'docs/OPERATOR_KO.md').is_file())
    def test_current_build_input_and_license_are_present(self):
        import hashlib
        for name,digest in {
            'THIRD_PARTY_LICENSES/GCMod-upstream-LICENSE':'606688d2ae1f70514f42b8e27b3b9a1201cce3263d1349754426c273ee4fb732',
        }.items():self.assertEqual(hashlib.sha256((ROOT/name).read_bytes()).hexdigest(),digest)
        candidate=(ROOT/'source/GCMod.Candidate/GCMod.Candidate.csproj').read_text()
        self.assertIn('$(GC_GAME_DEPENDENCY_ROOT)',candidate)
        self.assertIn('Name="CheckGameReferences"',candidate)
    def test_git_export_preserves_docs_staging_and_offline_commands(self):
        # The caller uses a disposable clone/fixture. Never add/commit a user checkout.
        if not (ROOT/'.git').exists(): self.skipTest('A committed isolated checkout is required')
        with tempfile.TemporaryDirectory(prefix='gc-doc-export-') as tmp:
            out=Path(tmp)/'export'
            revision = export_fixture(out)
            git = ['git', '-C', str(ROOT)]
            if revision == 'HEAD':
                receipt = json.loads((out/'GIT_EXPORT.json').read_bytes())
                self.assertEqual(subprocess.check_output(git+['rev-parse','HEAD']).decode().strip(), receipt['commit'])
                self.assertEqual(subprocess.check_output(git+['rev-parse','HEAD^{tree}']).decode().strip(), receipt['tree'])
                self.assertFalse(receipt['working_tree_bytes_used'])
                self.assertEqual({p.relative_to(out).as_posix() for p in out.rglob('*') if p.is_file()},
                                 {'GIT_EXPORT.json'} | {row['path'] for row in receipt['files']})
            else:
                self.assertFalse((out/'GIT_EXPORT.json').exists())
            names=subprocess.check_output(git+['ls-tree','-r','-z','--name-only',revision,'--','docs/','staging/']).decode().rstrip('\0').split('\0')
            self.check_document_links(out)
            self.assertEqual(REFERENCE_FILES, {p.relative_to(out).as_posix()
                             for p in (out/'knowledge-layer').rglob('*') if p.is_file()})
            # Both GCCanvas manuals refer to files outside this 7.x export.
            excluded_docs = {'docs/GCCANVAS_RC_KO.md', 'docs/GCCANVAS_MASTER_KO.md'}
            for path in excluded_docs:
                self.assertFalse((out/path).exists(), path)
            for path in ('source/GCCanvas', 'source/GCCanvas.Fonts', 'tools/canvas', 'tests/test_canvas_glyphs.py',
                         'tests/CanvasEdition', 'tests/CanvasRuntime',
                         'tests/CanvasLegacy732', 'tests/CanvasPreferences', 'candidate/GCCanvas.cfg',
                         '.github/workflows/gccanvas.yml'):
                self.assertFalse((out/path).exists(), path)
            dlls = [p.relative_to(out).as_posix() for p in out.rglob('*.dll')]
            self.assertEqual(['candidate/GCMod.dll'], dlls)
            for name in [*names, *sorted(REFERENCE_FILES)]:
                if name in excluded_docs:
                    continue
                expected=subprocess.check_output(git+['show',revision+':'+name])
                self.assertEqual(expected,(out/name).read_bytes())
            self.assertFalse((out/'OPERATOR_KO.md').exists())
            self.assertTrue((out/'README.md').is_file())
            self.assertFalse((out/'scripts').exists())
            self.assertEqual([], [name for name in RETIRED if (out/name).exists()])
            self.assertTrue((out/'.github/workflows/translation_update.yml').is_file())
            # Run the extracted commands with no checkout or site packages on sys.path.
            replay = Path(tmp)/'replay'
            subprocess.run([sys.executable,'-B','-I','-S','-X','utf8',str(out/'tests/ng06_artifact_replay.py'),
                            '--scratch',str(replay)], cwd=out, check=True)
            self.assertEqual('PASS',json.loads((replay/'REPLAY_RESULTS.json').read_bytes())['status'])
if __name__=='__main__':unittest.main()
