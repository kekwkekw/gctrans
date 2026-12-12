"""Round-trip the three compatibility phases against an isolated Git object store."""
from edition import *
import tempfile
from verify_legacy import verify

def exercise(base,tmp):
    repo=tmp/'isolated.git'
    subprocess.run(['git','init','-q','--bare',str(repo)],check=True)
    data,index=source(ROOT/'translations/ko')
    files,listing,pointer=generate(*canvas_data(data,index))
    archive=bytearray(b'commit refs/heads/local\ncommitter Offline Test <nobody@example.invalid> 1700000000 +0000\ndata 4\ntest\n')
    for name,raw in sorted(files.items()):
        archive.extend(('M 100644 inline content/ko/'+name+'\ndata '+str(len(raw))+'\n').encode()+raw+b'\n')
    archive.extend(b'\ndone\n')
    subprocess.run(['git','-C',str(repo),'fast-import','--quiet'],input=archive,check=True)
    commit=subprocess.check_output(['git','-C',str(repo),'rev-parse','refs/heads/local']).decode().strip()
    verify_commit(repo,commit,files)
    try:verify_commit(repo,commit,{'names.json':b'{}'})
    except ValueError:pass
    else:raise AssertionError('Wrong Git blob accepted')
    print('PASS exact Git blobs and modified source refusal',flush=True)
    bridge=tmp/'bridge'
    export_tree(ROOT/'translations/ko',bridge,base,'bridge',commit,1,repo)
    ref=json.loads((bridge/'channel/v1/ko.json').read_bytes())
    need(ref['sourceCommit']==commit and ref['sequence']==1 and sha(listing)==ref['inventorySha256'],'channel')
    need((bridge/'channel/inventories'/(sha(listing)+'.json')).read_bytes()==listing,'listing')
    old=legacy(data,bridge/'legacy.zip','frozen')
    verify(base, bridge/'compat/translations/ko', False)
    for k,v in old.items():
        need(v==(bridge/'compat/translations/ko'/k).read_bytes(),k)
        if k.startswith('novels/') or k in ['ui.json','master.json','names.json']:need(v==data[k],k)
    need(not (tmp/'closed').exists(),'fixture')
    export_tree(ROOT/'translations/ko',tmp/'closed',None,'closed',ZERO,0,repo)
    need(not (tmp/'closed/compat').exists() and not (tmp/'closed/channel').exists(),'Preview channel')
    print('PASS bridge, frozen snapshot',len(old),'closed, local preview',flush=True)
if __name__=='__main__':
    with tempfile.TemporaryDirectory() as folder:exercise(Path(sys.argv[1]),Path(folder))
