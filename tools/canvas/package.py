"""Build offline Windows x64 setup packages from a pinned loader and checked edition."""
import json,os,subprocess,zipfile,argparse
from pathlib import Path
from product import PRODUCT,ROOT,verify_build
from edition import sha,need,put
HERE=Path(__file__).resolve().parent
BASE=json.loads((HERE/'baselines.json').read_text())
PLUGIN='BepInEx/plugins/GCCanvas/'
CONFIG='BepInEx/config/'+PRODUCT['guid']+'.cfg'

def compile_setup(dest,kind,dll,payload,qa=None,faults=False):
    # Bind executable to this exact payload, including all archive paths.
    def array(items):return '{'+','.join(json.dumps(x) for x in items)+'}'
    authorized=list(BASE['legacy'].values())
    if qa:authorized.append(sha(qa.read_bytes()))
    display=PRODUCT['version']+('-'+PRODUCT['phase'] if PRODUCT['phase'] else '')
    generated=dest/'Product.g.cs'
    generated.write_text(f'''namespace GCCanvas.Setup {{
internal static class Product {{
    internal const string PayloadHash="{payload}", DllHash="{dll}", Font="{PRODUCT['font']}";
    internal const string Loader="{BASE['loader']}", Guid="{PRODUCT['guid']}";
    internal static readonly string Kind="{kind}", Version="{display}";
    internal static readonly string[] Legacy={array(authorized)}, Fonts={array(BASE['fonts'])}, Upgrades={array(BASE.get("upgrades",{}).values())};
}}
}}''',encoding='utf8')
    fw=Path(os.environ['SystemRoot'])/'Microsoft.NET/Framework64/v4.0.30319'
    version = subprocess.check_output(['dotnet', '--version'], text=True).strip()
    sdks = subprocess.check_output(['dotnet', '--list-sdks'], text=True).splitlines()
    sdk = next(line for line in sdks if line.startswith(version + ' ['))
    csc = Path(sdk.split('[', 1)[1].removesuffix(']'))/version/'Roslyn/bincore/csc.dll'
    refs=['mscorlib','System','System.Core','System.Windows.Forms','System.Drawing','System.IO.Compression','System.IO.Compression.FileSystem']
    subprocess.run(['dotnet',str(csc),'/noconfig','/nostdlib+','/nologo','/deterministic+','/platform:x64','/optimize+','/target:exe',
                    '/out:'+str(dest/'Setup.exe'),*(['/define:INSTALLER_TEST'] if faults else []),
                    *['/reference:'+str(fw/(n+'.dll')) for n in refs],str(generated),*map(str,sorted((HERE/'setup').glob('*.cs')))],check=True)

def package(out,edition,base,kind,qa=None,faults=False):
    verify_build()
    need(PRODUCT["phase"] or not (qa or faults), "Internal switches require a preview build")
    need(not out.exists(),'Use new directory')
    out.mkdir(parents=True)
    need(sha(base.read_bytes())==BASE['full741'],'Unverified loader')
    edition=edition/'data/ko'
    listing=(edition/'inventory.json').read_bytes()
    pointer=json.loads((edition/'edition.json').read_bytes())
    need(pointer['inventorySha256']==sha(listing),'Wrong inventory')
    if PRODUCT['phase']:
        need(pointer['sequence']==0 and pointer['sourceCommit']=='0'*40,'Preview requires a local edition')
    else:
        need(pointer['sequence']>0 and pointer['sourceCommit']!='0'*40,'No public release of a test pointer')
    need(pointer['minRuntime']==PRODUCT['version'],'Runtime version drift')
    dll=(ROOT/'candidate/GCCanvas.dll').read_bytes()
    payload=out/'payload.zip'
    with zipfile.ZipFile(base) as z,zipfile.ZipFile(payload,'w',zipfile.ZIP_DEFLATED,compresslevel=3) as pack:
        def add(name,raw):
            item=zipfile.ZipInfo(name,(2026,1,1,0,0,0))
            pack.writestr(item,raw,compress_type=zipfile.ZIP_DEFLATED,compresslevel=3)
        for k in z.namelist():
            if kind=='full' and (k.startswith(('dotnet/','BepInEx/core/')) or k in ('doorstop_config.ini','.doorstop_version','winhttp.dll')):
                add(k,z.read(k))
            if k.startswith('GCMod-licenses/') or k in ('GCMod-upstream-LICENSE','THIRD_PARTY_NOTICES_GCMod.txt'):
                put(out/'notices'/k,z.read(k))
        font=z.read('BepInEx/plugins/GCMod/fonts/'+PRODUCT['font'])
        need(sha(font)==PRODUCT['fontSha256'],'Invalid font')
        add(PLUGIN+'fonts/'+PRODUCT['font'],font)
        add(PLUGIN+'GCCanvas.dll',dll)
        add(CONFIG,(ROOT/'candidate/GCCanvas.cfg').read_bytes())
        for name in ['edition.json','inventory.json']:
            add(PLUGIN+'data/ko/'+name,(edition/name).read_bytes())
        for k,v in sorted(json.loads(listing)['files'].items()):
            import re
            need(re.fullmatch(r'(names|master|ui|novels/[0-9]+|image-indexes/[0-9a-f]{64})\.json|images/[0-9a-f]{64}\.png',k),k)
            raw=(edition/k).read_bytes()
            need(sha(raw)==v['sha256'] and len(raw)==v['bytes'],k)
            add(PLUGIN+'data/ko/'+k,raw)
    put(out/'notices/LICENSE',(ROOT/'LICENSE').read_bytes())
    compile_setup(out,kind,sha(dll),sha(payload.read_bytes()),qa,faults)
    info=dict(kind=kind,version=PRODUCT["version"],phase=PRODUCT['phase'],internal_baseline=bool(qa),test_faults=faults,dll=sha(dll),payload=sha(payload.read_bytes()),setup=sha((out/'Setup.exe').read_bytes()))
    put(out/'build.json',json.dumps(info,indent=2).encode())
    if not faults:
        archive=out/('GCCanvas-'+PRODUCT['version']+('-'+PRODUCT['phase'] if PRODUCT['phase'] else '')+'-'+kind+('-internal' if qa else '')+'-win-x64.zip')
        with zipfile.ZipFile(archive,'x',zipfile.ZIP_STORED) as z:
            for item in ['Setup.exe','payload.zip','build.json']:
                z.write(out/item,item)
            for f in sorted((out/'notices').rglob('*')):
                if f.is_file():z.write(f,f.relative_to(out))
            z.write(HERE/'INSTALL_KO.txt','INSTALL_KO.txt')
        put(out/'SHA256SUMS.txt',(sha(archive.read_bytes())+'  '+archive.name+'\n').encode())
    print(kind,info['payload'],flush=True)
if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('out',type=Path)
    p.add_argument('edition',type=Path)
    p.add_argument('base',type=Path)
    p.add_argument('kind',choices=['full','migrate','update'])
    p.add_argument('--internal-baseline',type=Path)
    p.add_argument('--test-faults',action='store_true')
    a=p.parse_args()
    package(a.out,a.edition,a.base,a.kind,a.internal_baseline,a.test_faults)
