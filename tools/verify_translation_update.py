"""One local/CI check command. Does not launch a game or publish anything."""
from pathlib import Path
import argparse
import json
import os
import subprocess
import sys
import tempfile
import unittest


CASES = (
    'test_translation_update.py', 'test_gcmod_release.py', 'test_export_ui.py',
    'test_master_coverage.py', 'test_master_capacity.py', 'test_ng04_source.py', 'test_image_index.py',
    'test_novel_workflow.py', 'test_novel_cli_integration.py', 'test_translation_knowledge.py',
    'test_source_input.py', 'test_corpus_consistency.py', 'test_frozen_hold_policy.py',
    'test_font_glyphs.py', 'test_canvas_glyphs.py', 'test_gacha_layout.py', 'data_tools_tests.py', 'ng04_apply_tests.py', 'ng04_master_tests.py',
    'ng05_operator_tests.py', 'ng06_closeout_tests.py', 'ng11_workflow_tests.py',
    'repository_layout_tests.py', 'retirement_scope_tests.py',
)


def run_suite(case, output):
    suite = unittest.defaultTestLoader.discover('tests', pattern=case)
    result = unittest.TextTestRunner().run(suite)
    if not result.wasSuccessful() or result.testsRun <= len(result.skipped):
        raise SystemExit(f'No successful test run for {case}')
    output.write_text(json.dumps(dict(ran=result.testsRun, skipped=len(result.skipped))), 'utf-8')



def main():
    if hasattr(sys.stdout,'reconfigure'): sys.stdout.reconfigure(encoding='utf-8')
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--repo',type=Path,default=Path(__file__).resolve().parents[1])
    p.add_argument('--output',type=Path)
    p.add_argument('--suite', choices=CASES, help=argparse.SUPPRESS)
    a=p.parse_args();repo=a.repo.resolve()
    if a.suite:
        return run_suite(a.suite, a.output)
    from gcmod_release import verify_repo
    subprocess.run([sys.executable, '-B', '-S', '-X', 'utf8', 'tools/canvas/glyph_preflight.py'],
                   cwd=repo, check=True)
    scratch=repo/'work/translation-update';scratch.mkdir(parents=True,exist_ok=True)
    counts = {}
    with tempfile.TemporaryDirectory(dir=scratch) as temp:
        env={**os.environ,'TEMP':temp,'TMP':temp,'PYTHONUTF8':'1'}
        for case in CASES:
            print('Testing', case, flush=True)
            summary = Path(temp) / (case + '.json')
            subprocess.run([sys.executable, '-B', '-S', '-X', 'utf8', 'tools/verify_translation_update.py',
                            '--suite', case, '--output', str(summary)], cwd=repo, env=env, check=True)
            counts[case] = json.loads(summary.read_bytes())
        subprocess.run(['dotnet','run','--project','tests/UiTextLookup','--','translations/ko/ui.json'],cwd=repo,env=env,check=True)
        subprocess.run(['dotnet','run','--project','tests/UiTextScope','--','translations/ko/ui.json'],cwd=repo,env=env,check=True)
        subprocess.run(['dotnet','run','--project','tests/ImageCache','--','translations/ko'],cwd=repo,env=env,check=True)
        subprocess.run(['dotnet','run','--project','tests/ImageLoader'],cwd=repo,env=env,check=True)
        subprocess.run(['dotnet','run','--project','tests/ImagePresentation'],cwd=repo,env=env,check=True)
        subprocess.run(['dotnet','run','--project','tests/TranslationCache'],cwd=repo,env=env,check=True)
    report={'status':'PASS','test_suites':CASES,'test_counts':counts,'package':verify_repo(repo),'native':'NOT_RUN_BY_THIS_TOOL','publication':'NOT_PERFORMED'}
    if a.output:
        a.output.parent.mkdir(parents=True,exist_ok=True);a.output.write_text(json.dumps(report,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    print(json.dumps(report,ensure_ascii=False))

if __name__=='__main__':main()
