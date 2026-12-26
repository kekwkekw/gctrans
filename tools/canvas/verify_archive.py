"""Verify the final wrapper, metadata, nested contents and all data bytes."""
import io,json,sys,hashlib,zipfile
from pathlib import Path
from product import PRODUCT, ROOT
from edition import need,sha
from package import PLUGIN,CONFIG,BASE

def validate(path):
    need(sha(path.read_bytes())==(path.parent/'SHA256SUMS.txt').read_text().split()[0],'wrapper')
    with zipfile.ZipFile(path) as outer:
        need(not outer.testzip() and len(set(outer.namelist()))==len(outer.namelist()),'archive')
        info=json.loads(outer.read('build.json'))
        readme=outer.read('INSTALL_KO.txt').decode('utf-8')
        need(PRODUCT['version'] in readme and '1.0.1 실기 검증 후보' not in readme,'INSTALL_KO.txt version')
        need(not info['test_faults'] and info['version']==PRODUCT['version'] and info['phase']==PRODUCT['phase'],'build type')
        for k in outer.namelist():
            need(k in ('Setup.exe','payload.zip','build.json','INSTALL_KO.txt') or k.startswith('notices/'),k)
        need(outer.read('notices/LICENSE')==(ROOT/'LICENSE').read_bytes(),'license')
        need(outer.read('notices/GCMod-upstream-LICENSE') and outer.read('notices/THIRD_PARTY_NOTICES_GCMod.txt'),'notices')
        raw=outer.read('payload.zip')
        need(sha(raw)==info['payload'] and sha(outer.read('Setup.exe'))==info['setup'],'bound package')
    with zipfile.ZipFile(io.BytesIO(raw)) as z:
        names=z.namelist()
        need(len(names)==len({k.lower() for k in names}) and not z.testzip(),'payload')
        need(not any(k.lower().endswith(('/utility.dll','/gcmod.dll')) for k in names),'legacy DLL')
        need(sha(z.read(PLUGIN+'GCCanvas.dll'))==info['dll']==sha((ROOT/'candidate/GCCanvas.dll').read_bytes()),'plugin')
        need(z.read(CONFIG)==(ROOT/'candidate/GCCanvas.cfg').read_bytes(),'config')
        need(sha(z.read(PLUGIN+'fonts/'+PRODUCT['font']))==PRODUCT['fontSha256'],'font')
        if info['kind']=='full':need(sha(z.read('BepInEx/core/BepInEx.Core.dll'))==BASE['loader'],'loader')
        else:need(all(k.startswith(PLUGIN) or k==CONFIG for k in names),'outside plugin')
        prefix=PLUGIN+'data/ko/'
        ptr=json.loads(z.read(prefix+'edition.json'))
        inv=z.read(prefix+'inventory.json')
        need(sha(inv)==ptr['inventorySha256'],'inventory')
        files=json.loads(inv)['files']
        need({k[len(prefix):] for k in names if k.startswith(prefix)}==set(files)|{'edition.json','inventory.json'},'files')
        for k,v in files.items():
            data=z.read(prefix+k)
            need(len(data)==v['bytes'] and sha(data)==v['sha256'],k)
        print('PASS',path.name,len(names),'files',len(files),'data',ptr['inventorySha256'],flush=True)
if __name__=='__main__':
    for folder in sys.argv[1:]:
        [archive]=Path(folder).glob('GCCanvas-*.zip')
        validate(archive)
