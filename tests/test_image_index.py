import copy
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import zipfile
import struct
import zlib
from translation_update_fixture import ROOT, fixture, build
from image_data import validate_images, validate_image_index, collect_image_files
import gcmod_release as release
from build_image_index import merge


def encode(value):return (json.dumps(value,ensure_ascii=False,sort_keys=True,indent=2)+'\n').encode('utf8')
def sha(raw):return hashlib.sha256(raw).hexdigest()


class ExtendedImageTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory();self.repo=Path(self.temp.name);self.package=fixture(self.repo)
        self.entry=json.loads((ROOT/'translations/ko/images.json').read_bytes())['entries'][0]
        self.png=(ROOT/'translations/ko'/self.entry['file']).read_bytes()
        (self.package/'images').mkdir();(self.package/self.entry['file']).write_bytes(self.png)
        self.legacy={'schema':'gc-images-v1','entries':[self.entry]};(self.package/'images.json').write_bytes(encode(self.legacy))
        build(self.package,added=['images.json',self.entry['file']])
        self.index={'schema':'gc-images-v2','entries':[self.entry],'prefetch':[]}
        for i in range(320):self.index['entries'].append({**self.entry,'name':'guide-'+str(i)+'가'*100})
        self.index['prefetch']=[self.key(self.entry)]
    def tearDown(self):self.temp.cleanup()
    def key(self,e):return f"{e['kind']}:{e['name']}:{e['width']}x{e['height']}"
    def activate(self):
        raw=encode(self.index);identity=sha(raw);path='image-indexes/'+identity+'.json'
        (self.package/'image-indexes').mkdir(exist_ok=True);(self.package/path).write_bytes(raw)
        build(self.package,added=[path],image_index=identity)
        return path

    def test_large_index_shared_payload_and_legacy_coexist_in_package(self):
        before=json.loads((self.package/'manifest.json').read_bytes());path=self.activate()
        raw=(self.package/path).read_bytes();self.assertGreater(len(raw),128*1024)
        self.assertEqual(validate_image_index(raw,lambda p:(self.package/p).read_bytes()),{self.entry['file']})
        after=json.loads((self.package/'manifest.json').read_bytes())
        for name in ('images','names','master','ui','novels'):self.assertEqual(before.get(name),after.get(name))
        archive=self.repo/'extended.zip';release.pack(self.repo,archive);_,files=release.verify_archive(archive)
        self.assertIn(release.PLUGIN+'translations/ko/'+path,files)
        self.assertEqual(sum(p.endswith(self.entry['file']) for p in files),1)
        self.assertEqual(len(json.loads(files[release.PLUGIN+'translations/ko/images.json'])['entries']),1)

    def test_explicit_disable_clears_pointer_without_discarding_legacy(self):
        self.activate();build(self.package,image_index='none')
        manifest=json.loads((self.package/'manifest.json').read_bytes());self.assertNotIn('image_index',manifest)
        self.assertEqual(collect_image_files(manifest,lambda p:(self.package/p).read_bytes(),(self.package/'images.json').read_bytes()),{'images.json',self.entry['file']})

    def test_corrupt_index_and_shared_identity_fail(self):
        path=self.activate();(self.package/path).write_bytes(b'corrupt')
        with self.assertRaisesRegex(ValueError,'IMAGE_INDEX_HASH'):release.verify_repo(self.repo)
        bad=copy.deepcopy(self.index);bad['entries'][1]['width']+=1
        with self.assertRaisesRegex(ValueError,'IMAGE_SHARED_IDENTITY'):validate_image_index(encode(bad),lambda _:self.png)
        bad=copy.deepcopy(self.index);bad['entries'][1]['file']='../escape.png'
        with self.assertRaisesRegex(ValueError,'IMAGE_ENTRY'):validate_image_index(encode(bad),lambda _:self.png)

    def test_index_cannot_silently_remove_legacy_mapping(self):
        self.index['entries']=self.index['entries'][1:];self.index['prefetch']=[];self.activate()
        with self.assertRaisesRegex(ValueError,'IMAGE_INDEX_LEGACY_DIVERGENCE'):release.verify_repo(self.repo)

    def test_old_boundary_new_boundary_prefetch_and_size(self):
        with self.assertRaisesRegex(ValueError,'IMAGE_CATALOG_SCHEMA'):
            validate_images(encode({'schema':'gc-images-v1','entries':self.index['entries']}),lambda _:self.png)
        bad=copy.deepcopy(self.index);bad['prefetch']=['texture:missing:1x1']
        with self.assertRaisesRegex(ValueError,'IMAGE_PREFETCH'):validate_image_index(encode(bad),lambda _:self.png)
        with self.assertRaisesRegex(ValueError,'IMAGE_INDEX_SIZE'):validate_image_index(b' '*(2*1024*1024+1),lambda _:self.png)
        with self.assertRaisesRegex(ValueError,'IMAGE_INDEX_HASH'):build(self.package,image_index='../not-a-hash')

    def test_unreferenced_image_index_is_not_allowed_in_archive(self):
        self.activate();archive=self.repo/'extended.zip';release.pack(self.repo,archive)
        with zipfile.ZipFile(archive) as z:files={n:z.read(n) for n in z.namelist()}
        extra=release.PLUGIN+'translations/ko/image-indexes/'+('b'*64)+'.json';files[extra]=b'{}'
        receipt=json.loads(files['package.json']);receipt['files'][extra]={'size':2,'sha256':sha(b'{}')};files['package.json']=encode(receipt)
        changed=self.repo/'extra.zip'
        with zipfile.ZipFile(changed,'w') as z:
            for n,raw in files.items():z.writestr(n,raw)
        with self.assertRaisesRegex(ValueError,'IMAGE_ARCHIVE_MEMBERSHIP'):release.verify_archive(changed)

    def test_authoring_merge_keeps_legacy_existing_guides_and_exact_conflicts(self):
        first=merge(self.package,[self.index['entries'][1]],[self.key(self.entry)])
        previous=(self.package/'manifest.json').read_bytes()
        again=merge(self.package,[self.index['entries'][1]])
        self.assertEqual(first,again)
        self.assertEqual(previous,(self.package/'manifest.json').read_bytes())
        second=merge(self.package,[self.index['entries'][2]])
        self.assertEqual(second['entries'],3)
        self.assertFalse((self.package/'image-indexes'/(first['image_index']+'.json')).exists())
        with self.assertRaisesRegex(ValueError,'Conflicting image key'):
            merge(self.package,[{**self.entry,'bytes':self.entry['bytes']+1}])
        self.assertEqual(json.loads((self.package/'manifest.json').read_bytes())['image_index'],second['image_index'])
        release.verify_repo(self.repo)

    def test_reviewed_replacement_prunes_only_unreferenced_previous_payload(self):
        def revision(tag):
            chunk=b'tEXt'+b'Comment\0'+tag
            png=self.png[:-12]+struct.pack('>I',len(chunk)-4)+chunk+struct.pack('>I',zlib.crc32(chunk))+self.png[-12:]
            digest=sha(png);path='images/'+digest+'.png';(self.package/path).write_bytes(png)
            return {**self.entry,'name':'isolated-guide','file':path,'sha256':digest,'bytes':len(png)}
        old=revision(b'first');merge(self.package,[old])
        new=revision(b'second');before=(self.package/'manifest.json').read_bytes()
        with patch('build_image_index.build',side_effect=RuntimeError('simulated metadata failure')):
            with self.assertRaisesRegex(RuntimeError,'simulated metadata failure'):
                merge(self.package,[new],replace_keys=[self.key(old)])
        self.assertEqual((self.package/'manifest.json').read_bytes(),before)
        self.assertTrue((self.package/old['file']).exists())
        old_index=json.loads(before)['image_index']
        self.assertTrue((self.package/'image-indexes'/(old_index+'.json')).exists())
        merge(self.package,[new],replace_keys=[self.key(old)])
        self.assertFalse((self.package/old['file']).exists())
        self.assertTrue((self.package/new['file']).exists())
        self.assertEqual((self.package/self.entry['file']).read_bytes(),self.png)
        release.verify_repo(self.repo)


if __name__=='__main__':unittest.main()
