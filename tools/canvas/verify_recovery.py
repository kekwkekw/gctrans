"""Create an isolated, complete 7.x fixture; exercise crash recovery and refusal cases."""
from verify_setup import *
import os,zipfile,tempfile
from package import BASE
from edition import need

def verify(archive,broken,normal,folder):
    need(sha(archive)==BASE['community']['archive'],'Expected community 7.3.2 full')
    with zipfile.ZipFile(archive) as z:z.extractall(folder)
    (folder/'GC.exe').touch(exist_ok=False)
    require(json.loads((broken/'build.json').read_bytes())['test_faults'],'Use a fault-enabled test build')
    require(sha(normal/'payload.zip')==sha(broken/'payload.zip'),'Different payload')
    setup=broken/'Setup.exe'
    cfg=folder/'BepInEx/config/GCMod.cfg'
    dll=folder/OLD
    before=snapshot(folder)
    with tempfile.TemporaryDirectory(prefix='gc-negative-') as temp:
        corrupt = Path(temp)/'Setup.exe'
        corrupt.write_bytes((normal/'Setup.exe').read_bytes())
        (corrupt.parent/'payload.zip').write_bytes(b'corrupt')
        run(folder,corrupt,'apply',expected=1)
        # apply takes the exclusive installer lock before inspecting any payload.
        require(before == snapshot(folder), 'Corrupt payload modified fixture')
        store = folder / STORE
        require(not store.exists() or (list(store.iterdir()) == [store / 'lock'] and
                (store / 'lock').read_bytes() == b''), 'Unexpected recovery files after refusal')
        print('PASS corrupt payload refusal',flush=True)
    raw=dll.read_bytes()
    dll.write_bytes(raw+b'changed')
    run(folder,setup,'plan',expected=1)
    dll.write_bytes(raw)
    extra=dll.parent/'duplicate.dll'
    extra.write_bytes(raw)
    run(folder,setup,'plan',expected=1)
    extra.unlink()
    original=cfg.read_bytes()
    for invalid in ['[General]\nFrameRate=1\nFrameRate=3','[Translation]\nCDN=https://example.invalid/']:
        cfg.write_bytes(invalid.encode())
        run(folder,setup,'plan',expected=1)
    run(folder,setup,'plan','--offline')
    cfg.write_bytes(original)
    require(before==snapshot(folder),'Negative case changed original')
    with zipfile.ZipFile(broken/'payload.zip') as z:last=len(z.namelist())+1
    for count in (1,last):
        run(folder,setup,'apply',expected=87,env=dict(os.environ,CANVAS_TEST_BREAK=str(count)))
        require(not (folder/OLD).exists() and (folder/NEW).exists()==(count==last),'Order')
        run(folder,setup,'apply',expected=1)
        run(folder,setup,'restore')
        require(before==snapshot(folder),'Wrong restoration after forced exit')
        print('PASS crash after',count,'original files',len(before),flush=True)
    print('PASS complete old archive recovery',flush=True)

if __name__=='__main__':
    with tempfile.TemporaryDirectory(prefix='gc-') as tmp:verify(*map(Path,sys.argv[1:4]),Path(tmp))
