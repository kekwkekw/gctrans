"""Exercise a real installer in pre-populated fixtures. Never operate on a game."""
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
import sys, subprocess, hashlib, configparser, json, time, shutil, tempfile
from product import PRODUCT, ROOT
OLD='BepInEx/plugins/GCMod/GCMod.dll'
NEW='BepInEx/plugins/GCCanvas/GCCanvas.dll'
CFG='BepInEx/config/'+PRODUCT['guid']+'.cfg'
STORE='.GCCanvas-recovery'

def require(ok,msg):
    if not ok:raise RuntimeError(msg)

def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()

def snapshot(folder):
    return {f.relative_to(folder).as_posix():sha(f) for f in folder.rglob('*')
            if f.is_file() and STORE not in f.parts}

def run(folder,setup,action,*args,expected=0,env=None):
    require((folder/'GC.exe').stat().st_size==0,'Only empty GC.exe test fixtures are allowed')
    p=subprocess.run([str(setup.resolve()),action,str(folder.resolve()),*args],capture_output=True,env=env,timeout=600)
    require(p.returncode==expected,(folder,action,p.returncode,(p.stdout+p.stderr).decode("utf-8","replace")[-300:]))
    return p.stdout

def test(folder,package,fixture=False):
    setup=package/'Setup.exe'
    if fixture:
        info = {'test_faults': False, 'setup': sha(setup), 'dll': sha(ROOT/'candidate/GCCanvas.dll')}
    else:
        info = json.loads((package/'build.json').read_bytes())
    require(not info['test_faults'] and sha(setup)==info['setup'],'Wrong setup package')
    start=time.monotonic()
    before=snapshot(folder)
    def action(cmd):return run(folder,setup,cmd)
    action('plan')
    require(snapshot(folder)==before and not (folder/STORE).exists(),'Plan wrote files')
    if folder.name=='fresh':
        with tempfile.TemporaryDirectory(dir=folder) as inside:
            copied=Path(inside)/'Setup.exe'
            shutil.copyfile(setup,copied)
            shutil.copyfile(package/'payload.zip',Path(inside)/'payload.zip')
            run(folder,copied,'plan',expected=1)
    action('apply')
    require(sha(folder/NEW)==info['dll'] and not (folder/OLD).exists(),'Wrong plugin')
    require(all(sha(folder/k)==v for k,v in before.items() if k!=OLD),'Original file changed')
    if OLD not in before:
        require(not list((folder/'BepInEx').rglob('Utility.dll')),'Utility bundled')
    cfg=configparser.ConfigParser(interpolation=None)
    cfg.read(folder/CFG,encoding='utf-8-sig')
    require(cfg.get('Updates','Mode')=='stable','Default channel')
    prior=folder/'BepInEx/config/GCMod.cfg'
    if prior.is_file():
        old=configparser.ConfigParser(interpolation=None)
        old.read(prior,encoding='utf-8-sig')
        for section,key in [('General','FrameRate'),('Message.Window','CgModeAlpha'),('Message.Window','NormalAlpha'),
                            ('Message.Text','Modified'),('Translation','Enabled'),('Translation','ToggleHotkeyEnabled'),
                            ('QoL','CgZoomEnabled'),('QoL','ScreenshotHotkeyEnabled')]:
            if old.has_option(section,key):
                require(cfg.get(section,key).lower()==old.get(section,key).lower(),'Setting mismatch '+key)
    print('installed',folder.name,round(time.monotonic()-start,1),flush=True)
    with (folder/CFG).open('ab') as f:f.write(b'\n# edit\n')
    changed=sha(folder/CFG)
    action('apply')
    require(sha(folder/CFG)==changed and len(list((folder/STORE).glob('*/journal')))==1,'Repeat install')
    action('restore')
    require(snapshot(folder)==before,'Wrong restoration')
    require(any(sha(p)==changed for p in (folder/STORE).glob('*/replaced/'+CFG)),'Lost edit')
    action('restore')
    require(snapshot(folder)==before,'Restore twice')
    print('PASS',folder.name,'before',len(before),'seconds',round(time.monotonic()-start,1),flush=True)

if __name__=='__main__':
    root,migrate,full=map(Path,sys.argv[1:4])
    targets=sys.argv[4:] or sorted(p.name for p in root.iterdir() if p.is_dir())
    def one(v):
        try:test(root/v,full if v=='fresh' else migrate)
        except Exception as e:
            print('FAIL',v,str(e),flush=True)
            return False
        return True
    with ThreadPoolExecutor(4) as pool:require(all(list(pool.map(one,targets))),'Installer matrix failed')
