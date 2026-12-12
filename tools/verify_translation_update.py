"""One local/CI check command. Does not launch a game or publish anything."""
from pathlib import Path
import argparse
import json
import os
import subprocess
import sys
import tempfile
from gcmod_release import verify_repo


def main():
    if hasattr(sys.stdout,'reconfigure'): sys.stdout.reconfigure(encoding='utf-8')
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--repo',type=Path,default=Path(__file__).resolve().parents[1])
    p.add_argument('--output',type=Path)
    a=p.parse_args();repo=a.repo.resolve()
    scratch=repo/'work/translation-update';scratch.mkdir(parents=True,exist_ok=True)
    cases=['test_translation_update.py','test_gcmod_release.py','test_ui_source.py',
           'test_export_ui.py','test_master_coverage.py','test_ng04_source.py',
           'test_all_asset_source.py', 'test_crawler_audit.py', 'test_collect_ui_literals.py',
           'test_text_census.py', 'test_unity_schema_text.py', 'test_audit_text_sources.py', 'test_image_index.py',
           'test_novel_workflow.py', 'test_translation_knowledge.py',
           'repository_layout_tests.py', 'retirement_scope_tests.py']
    with tempfile.TemporaryDirectory(dir=scratch) as temp:
        env={**os.environ,'TEMP':temp,'TMP':temp,'PYTHONUTF8':'1'}
        for case in cases:
            subprocess.run([sys.executable,'-m','unittest','discover','-s','tests','-p',case],cwd=repo,env=env,check=True)
        subprocess.run(['dotnet','run','--project','tests/UiTextLookup','--','translations/ko/ui.json'],cwd=repo,env=env,check=True)
        subprocess.run(['dotnet','run','--project','tests/UiTextScope','--','translations/ko/ui.json'],cwd=repo,env=env,check=True)
        subprocess.run(['dotnet','run','--project','tests/ImageCache','--','translations/ko'],cwd=repo,env=env,check=True)
        subprocess.run(['dotnet','run','--project','tests/ImageLoader'],cwd=repo,env=env,check=True)
        subprocess.run(['dotnet','run','--project','tests/ImagePresentation'],cwd=repo,env=env,check=True)
        subprocess.run(['dotnet','run','--project','tests/TranslationCache'],cwd=repo,env=env,check=True)
    report={'status':'PASS','test_suites':cases,'package':verify_repo(repo),'native':'NOT_RUN_BY_THIS_TOOL','publication':'NOT_PERFORMED'}
    if a.output:
        a.output.parent.mkdir(parents=True,exist_ok=True);a.output.write_text(json.dumps(report,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    print(json.dumps(report,ensure_ascii=False))

if __name__=='__main__':main()
