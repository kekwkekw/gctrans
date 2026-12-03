"""Validate legacy image catalogs and pinned, on-demand v2 indexes."""
import hashlib
import json
import re
import struct

SHA = re.compile('[0-9a-f]{64}')
ENTRY_FIELDS = {'kind','name','width','height','file','sha256','bytes'}

def validate_images(catalog_raw, read):
    return _validate(catalog_raw, read, False)

def validate_image_index(catalog_raw, read):
    return _validate(catalog_raw, read, True)

def _validate(raw, read, extended):
    if extended and len(raw) > 2*1024*1024:
        raise ValueError('IMAGE_INDEX_SIZE')
    catalog = json.loads(raw)
    if (not isinstance(catalog,dict)
        or catalog.get('schema') != ('gc-images-v2' if extended else 'gc-images-v1')
        or not isinstance(catalog.get('entries'),list)
        or len(catalog['entries']) > (4096 if extended else 256)):
        raise ValueError('IMAGE_CATALOG_SCHEMA')
    if extended and set(catalog) != {'schema','entries','prefetch'}:
        raise ValueError('IMAGE_INDEX_FIELDS')
    targets=set();paths=set();payloads={};total=0;keys=set()
    for e in catalog['entries']:
        if (not isinstance(e,dict) or set(e) != ENTRY_FIELDS
            or e['kind'] not in ('sprite','texture') or not isinstance(e['name'],str)
            or not 1 <= len(e['name']) <= 160 or not e['name'].strip()
            or any(type(e[n]) is not int or not 1 <= e[n] <= 4096 for n in ('width','height'))
            or type(e['bytes']) is not int or not 33 <= e['bytes'] <= 8*1024*1024
            or not isinstance(e['sha256'],str) or not SHA.fullmatch(e['sha256'])
            or e['file'] != 'images/'+e['sha256']+'.png'):
            raise ValueError('IMAGE_ENTRY')
        target=(e['kind'],e['name'],e['width'],e['height'])
        if target in targets:raise ValueError('IMAGE_DUPLICATE_TARGET')
        targets.add(target);keys.add(f"{e['kind']}:{e['name']}:{e['width']}x{e['height']}")
        if extended and e['file'] in payloads:
            peer=payloads[e['file']]
            if any(peer[n] != e[n] for n in ('bytes','width','height')):
                raise ValueError('IMAGE_SHARED_IDENTITY')
        if not extended or e['file'] not in payloads:total+=e['bytes']
        if e['file'] not in payloads:
            content=read(e['file'])
            if (len(content)!=e['bytes'] or hashlib.sha256(content).hexdigest()!=e['sha256']
                or content[:8]!=b'\x89PNG\r\n\x1a\n' or content[12:16]!=b'IHDR'
                or struct.unpack('>II',content[16:24])!=(e['width'],e['height'])):
                raise ValueError('IMAGE_PAYLOAD:'+e['name'])
        elif not extended:
            # The same legacy PNG must satisfy every alias's geometry.
            content=read(e['file'])
            if (len(content)!=e['bytes'] or hashlib.sha256(content).hexdigest()!=e['sha256']
                or struct.unpack('>II',content[16:24])!=(e['width'],e['height'])):
                raise ValueError('IMAGE_PAYLOAD:'+e['name'])
        payloads[e['file']]=e;paths.add(e['file'])
    if total>(512 if extended else 64)*1024*1024:raise ValueError('IMAGE_TOTAL_SIZE')
    if extended:
        prefetch=catalog['prefetch']
        if (not isinstance(prefetch,list) or len(prefetch)>64 or any(not isinstance(x,str) for x in prefetch)
            or len(set(prefetch))!=len(prefetch) or not set(prefetch).issubset(keys)):
            raise ValueError('IMAGE_PREFETCH')
    return paths

def collect_image_files(manifest, read, legacy_raw=None):
    """Return exactly the catalogs and PNG union selected by this manifest."""
    selected=set();legacy=None
    if legacy_raw is not None:
        if manifest.get('images')!=hashlib.sha256(legacy_raw).hexdigest():
            raise ValueError('IMAGE_MANIFEST_HASH')
        selected.add('images.json');selected.update(validate_images(legacy_raw,read))
        legacy=json.loads(legacy_raw)
    elif manifest.get('images') is not None:
        raise ValueError('IMAGE_CATALOG_MISSING')
    identity=manifest.get('image_index')
    if identity is not None:
        if not isinstance(identity,str) or not SHA.fullmatch(identity):raise ValueError('IMAGE_INDEX_HASH')
        path='image-indexes/'+identity+'.json';raw=read(path)
        if hashlib.sha256(raw).hexdigest()!=identity:raise ValueError('IMAGE_INDEX_HASH')
        selected.add(path);selected.update(validate_image_index(raw,read))
        current={ (e['kind'],e['name'],e['width'],e['height']):e for e in json.loads(raw)['entries'] }
        if legacy and any(current.get((e['kind'],e['name'],e['width'],e['height']))!=e for e in legacy['entries']):
            raise ValueError('IMAGE_INDEX_LEGACY_DIVERGENCE')
    return selected
