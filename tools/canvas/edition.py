"""Offline GCCanvas v1 publisher. Never pushes. Export only verified, explicit inputs."""
import subprocess, argparse, hashlib, json, re, sys, zipfile
from pathlib import Path
from product import PRODUCT,ROOT

sys.path.insert(0,str(ROOT/'tools'))
from image_data import collect_image_files, validate_image_index
from legacy_semantic import compute, root_hash
from build_manifests import previous_inventory
from export_ui import export
from contract_validation import decode_master_json
from edition_limits import check_edition

ZERO='0'*40
BASE=json.loads(Path(__file__).with_name('baselines.json').read_bytes())
def sha(data):return hashlib.sha256(data).hexdigest()
def encode(obj):return (json.dumps(obj,ensure_ascii=False,sort_keys=True,separators=(',',':'))+'\n').encode()
def need(ok,msg):
    if not ok:raise ValueError(msg)
def put(path,raw):
    if path.exists():
        need(path.read_bytes()==raw,'Output conflict '+str(path))
        return
    path.parent.mkdir(parents=True,exist_ok=True)
    with path.open('xb') as stream:stream.write(raw)

def source(root):
    previous_inventory(root)
    need(export(root)[0]==(root/'ui.json').read_bytes(),'Stale UI')
    m=json.loads((root/'manifest.json').read_bytes())
    need(m['hash']==root_hash(m),'Root hash')
    read=lambda key:(root/key).read_bytes()
    files=collect_image_files(m,read,read('images.json'))
    data={k:read(k) for k in files}
    index='image-indexes/'+m['image_index']+'.json'
    need(index in data,'No image index')
    for name,digest in [(k+'.json',m[k]) for k in ('master','names','ui')]+[
            ('novels/'+n+'.json',h) for n,h in m['novels'].items()]:
        need(re.fullmatch(r'(names|master|ui|novels/[0-9]{1,16})\.json',name),name)
        raw=read(name)
        need(compute(decode_master_json(raw) if name == 'master.json' else json.loads(raw))==digest,name)
        data[name]=raw
    data['manifest.json']=read('manifest.json')
    return data,index

def minimum_runtime(sequence, digest):
    # Only this verified reflow of edition 16 can reuse the previous client's contract.
    if (sequence == 17 and PRODUCT['version'] == '1.0.13' and
            digest == '5881fb3d5e061ea060bd1a7cbf840a76e2500589a1e02180fc6cc4af4b3081b3'):
        return '1.0.12'
    return PRODUCT['version']


def generate(data,index,commit=ZERO,sequence=0):
    from glyph_preflight import preflight
    need(bool(re.fullmatch('[a-f0-9]{40}',commit)) and (sequence==0)==(commit==ZERO) and sequence>=0,'Invalid source')
    files={k:v for k,v in data.items() if k not in {'images.json','manifest.json'}}
    inventory=encode(dict(schema=1,locale='ko',imageIndex=index,files={
        k:dict(bytes=len(v),sha256=sha(v)) for k,v in files.items()}))
    pointer=encode(dict(schema=1,locale='ko',sequence=sequence,sourceCommit=commit,
                        inventorySha256=sha(inventory),minRuntime=minimum_runtime(sequence,sha(inventory))))
    check_edition(files,index,inventory,pointer)
    preflight(files)
    from gacha_layout import warn_titles
    warn_titles(files)
    return files,inventory,pointer

def require_community_archive(archive):
    community = BASE['community']
    need(sha(archive.read_bytes()) in (community['archive'], community['githubArchive']),
         'Expected an approved community 7.3.2 full ZIP')

def legacy(data,baseline,phase):
    """Retain the community client's v1 protocol and its already served image set."""
    community = BASE['community']
    if phase == 'bridge':
        require_community_archive(baseline)
    with zipfile.ZipFile(baseline) as z:
        prefix='BepInEx/plugins/GCMod/translations/ko/'
        old={k[len(prefix):]:z.read(k) for k in z.namelist() if k.startswith(prefix)}
    prev=json.loads(old['manifest.json'])
    need(all(k and not k.startswith('/') and '..' not in k and chr(92) not in k for k in old),'Unexpected legacy key')
    for k,h in [(k+'.json',prev[k]) for k in ('master','names','ui')]+[
            ('novels/'+n+'.json',h) for n,h in prev['novels'].items()]:
        need(compute(json.loads(old[k]))==h,'Invalid legacy text '+k)
    need(prev['hash']==root_hash(prev),'Invalid baseline')
    collect_image_files(prev,old.__getitem__,old['images.json'])
    if phase == 'bridge':
        # The live v1 catalog has more targets than the original client ZIP.
        # Keep those fixes without advertising v2 indexes to the community client.
        need(sha(data['images.json']) == community['images'], 'Review legacy image catalog change first')
        prev['images'] = community['images']
        image_files = collect_image_files(prev, data.__getitem__, data['images.json'])
        old = {name: data[name] for name in image_files}
        new=json.loads(data['manifest.json'])
        for key in ('master','names','ui','novels'):prev[key]=new[key]
        old.update({k:v for k,v in data.items() if k in ('master.json','names.json','ui.json') or k.startswith('novels/')})
        prev['hash']=root_hash(prev)
        old['manifest.json']=encode(prev)
    need('image_index' not in prev and prev['images'] == community['images'], 'Wrong frozen community catalog')
    need(set(old) == {'ui.json', 'master.json', 'names.json', 'manifest.json'} |
         {'novels/' + key + '.json' for key in prev['novels']} |
         collect_image_files(prev, old.__getitem__, old['images.json']), 'Unexpected community files')
    return old

def verify_commit(repo,commit,files):
    """The channel may only refer to exact content/ko blobs from this Git commit."""
    git=['git','-C',str(repo),'--no-replace-objects']
    need(subprocess.check_output(git+['cat-file','-t',commit]).strip()==b'commit','Expected commit')
    listing=subprocess.check_output(git+['ls-tree','-r','-z',commit+':content/ko'])
    blobs={}
    for line in listing.split(b'\0'):
        if not line:continue
        meta,name=line.split(b'\t',1)
        mode,kind,oid=meta.split()
        if mode==b'100644' and kind==b'blob':blobs[name.decode()]=oid.decode()
    for k,raw in files.items():
        need(blobs.get(k)==hashlib.sha1(b'blob %d\0'%len(raw)+raw).hexdigest(),'Commit mismatch: '+k)

def snapshot(old,dest):
    with zipfile.ZipFile(dest,'x',zipfile.ZIP_DEFLATED,compresslevel=3) as z:
        for k,v in sorted(old.items()):
            z.writestr(zipfile.ZipInfo('BepInEx/plugins/GCMod/translations/ko/'+k,(2026,1,1,0,0,0)),v,compress_type=zipfile.ZIP_DEFLATED,compresslevel=3)
    put(dest.with_suffix('.sha256'),(sha(dest.read_bytes())+'  '+dest.name+'\n').encode())

def canvas_data(data, index):
    """Build the independent edition without mutating any legacy input."""
    extra = json.loads(Path(__file__).with_name('ui-exact.ko.json').read_bytes())
    ui = json.loads(data['ui.json'])
    need(all(isinstance(k,str) and isinstance(v,str) and k and v and
             (k not in ui or ui[k] == v) for k,v in extra.items()), 'Invalid or conflicting Canvas UI')
    # Fit narrow UI slots without mutating the frozen legacy 7.3.2 source.
    if ui.get('遊び方') == '플레이 방법':
        ui['遊び方'] = '이용법'
    if ui.get('必要数') == '필요 수량':
        ui['必要数'] = '필요 수'
    if ui.get('※1枠目はリセット対象外') == '※1번째 슬롯은 초기화 대상이 아닙니다':
        ui['※1枠目はリセット対象外'] = '※1번 슬롯 초기화 제외'
    if ui.get('等倍') == '기본 배율':
        ui['等倍'] = '1배'
    merged = json.dumps(ui | extra, ensure_ascii=False, sort_keys=True, indent=2) + '\n'
    files = {**data, 'ui.json': merged.encode()}
    # Only replace untranslated source echoes. Future reviewed text wins.
    master = decode_master_json(data['master.json'])
    for table, fields in json.loads(Path(__file__).with_name('master-exact.ko.json').read_bytes()).items():
        for field, entries in fields.items():
            labels = master[table][field]
            for key, value in entries.items():
                need(key in labels and isinstance(value, str) and value.strip(), 'Invalid Canvas master entry')
                if labels[key] == key:
                    labels[key] = value
    # Normalize U+00A0 (NBSP) in translated values so missing NBSP glyphs never render as tofu.
    for fields in master.values():
        for entries in fields.values():
            for key, value in entries.items():
                if isinstance(value, str) and '\u00a0' in value:
                    entries[key] = value.replace('\u00a0', ' ')
    files['master.json'] = json.dumps(master, ensure_ascii=False, indent=2).encode() + b'\n'
    # Canvas-only novel overlay (ruby kana, inline JP, tofu fixes) without mutating frozen legacy 7.3.2 novels.
    novel_overlay_path = Path(__file__).with_name('novel-exact.ko.json')
    need(novel_overlay_path.is_file(), 'Missing Canvas novel overlay')
    for novel_id, entries in json.loads(novel_overlay_path.read_bytes()).items():
        need(bool(re.fullmatch(r'[0-9]{1,16}', novel_id)), 'Invalid Canvas novel id ' + novel_id)
        rel = f'novels/{novel_id}.json'
        need(rel in files, 'Unknown Canvas novel ' + rel)
        novel_doc = json.loads(files[rel])
        for key, value in entries.items():
            need(key in novel_doc and isinstance(value, str) and value.strip(), f'Invalid Canvas novel entry {novel_id}')
            novel_doc[key] = value
        files[rel] = json.dumps(novel_doc, ensure_ascii=False, indent=2).encode() + b'\n'
    folder = ROOT / 'translations/canvas-ko'
    overlay = (folder / 'images.json').read_bytes()
    paths = validate_image_index(overlay, lambda k: (folder/k).read_bytes())
    need(paths == {p.relative_to(folder).as_posix() for p in (folder/'images').glob('*.png')},
         'Canvas image payload inventory')
    for name in paths:
        files[name] = (folder/name).read_bytes()
    catalog = json.loads(files.pop(index))
    additions = json.loads(overlay)
    overridden = {(e['kind'], e['name'], e['width'], e['height']) for e in additions['entries']}
    catalog['entries'] = [
        e for e in catalog['entries']
        if (e['kind'], e['name'], e['width'], e['height']) not in overridden
    ] + additions['entries']
    catalog['prefetch'].extend(additions['prefetch'])
    referenced = {e['file'] for e in catalog['entries']}
    for stale in [k for k in files if k.startswith('images/') and k not in referenced]:
        files.pop(stale)
    raw = encode(catalog)
    validate_image_index(raw, files.__getitem__)
    index = 'image-indexes/' + sha(raw) + '.json'
    files[index] = raw
    return files, index

def export_tree(root,out,baseline,phase,commit,sequence,repo=ROOT):
    need(not out.exists(),'Choose a fresh directory outside the source')
    need(not out.resolve().is_relative_to(root.resolve()),'Nested output')
    data,index=source(root)
    files,inventory,pointer=generate(*canvas_data(data,index),commit,sequence)
    if sequence:verify_commit(repo,commit,files)
    for name,raw in files.items():put(out/'data/ko'/name,raw)
    put(out/'data/ko/inventory.json',inventory)
    put(out/'data/ko/edition.json',pointer)
    if phase!='closed':
        need(baseline,'7.x snapshot required')
        old=legacy(data,baseline,phase)
        for name,raw in old.items():
            need(re.fullmatch(r'((names|master|ui|images|manifest|novels/[0-9]+|image-indexes/[0-9a-f]{64})\.json|images/[0-9a-f]{64}\.png)',name),name)
            put(out/'compat/translations/ko'/name,raw)
        snapshot(old,out/'legacy.zip')
    # Only emit the channel pointer after every other output passed validation.
    if sequence:
        put(out/'channel/inventories'/(sha(inventory)+'.json'),inventory)
        put(out/'channel/v1/ko.json',pointer)
    print(len(files),sha(inventory),phase)
if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('out',type=Path)
    p.add_argument('--root',type=Path,default=ROOT/'translations/ko')
    p.add_argument('--snapshot',type=Path)
    p.add_argument('--phase',choices=('bridge','frozen','closed'),default='closed')
    p.add_argument('--repo',type=Path,default=ROOT)
    p.add_argument('--commit',default=ZERO)
    p.add_argument('--sequence',type=int,default=0)
    a=p.parse_args()
    export_tree(a.root,a.out,a.snapshot,a.phase,a.commit,a.sequence,a.repo)
