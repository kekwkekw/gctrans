"""Offline operator commands and review of disposable package changes."""
import copy,subprocess,sys,tempfile,unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'tools'));sys.path.insert(0,str(ROOT/'tests'))
from contract_validation import read_json, read_master_json
from build_manifests import encode
from update.diff_review import fingerprint,source_snapshot_input,source_fingerprint,apply_row
from update.apply_review import apply_review,freeze_input,validate_review
from update.operator_review import plan_ui_edit,plan_master_key,apply_package_ui,apply_master_key
from ng04_apply_tests import small_package,ui_inputs,source


class OperatorTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory(dir=ROOT/'tests');self.area=Path(self.temp.name)
        self.pkg=small_package(self.area/'external');self.state=self.area/'author';self.owned,_=freeze_input(self.pkg,self.state)
        self.resource,_=ui_inputs(self.owned)
    def tearDown(self):
        from update.apply_review import discard
        discard(self.area);self.temp.cleanup()
    def ui(self,new='CPU correction'):
        plan=plan_ui_edit(self.owned,self.resource['id'],new);op=plan['review']['rows'][0];op['decision']='APPROVE';return plan['review']
    def test_A01_snapshot_envelope_bare_and_typed_errors(self):
        bare=source();env={'state':{'profile':bare['profile']},'metrics':{},'sourceSnapshot':bare}
        self.assertEqual(source_snapshot_input(bare),source_snapshot_input(env))
        for bad,reason in [(dict(env,schema='x'),'AMBIGUOUS'),(dict(env,state={'profile':{}}),'PROFILE_MISMATCH'),([], 'CONTRACT_REQUIRED')]:
            with self.assertRaisesRegex(ValueError,reason):source_snapshot_input(bad)
        a=self.area/'a.json';b=self.area/'b.json';report=self.area/'diff.json';a.write_bytes(encode(env));b.write_bytes(encode(bare))
        cmd=[sys.executable,'-B','-X','utf8',str(ROOT/'tools/update/cli.py'),'diff','--previous',str(a),'--current',str(b),'--report',str(report)]
        self.assertEqual(subprocess.run(cmd,capture_output=True).returncode,0)
        b.write_bytes(encode(dict(env,schema='bad')));self.assertEqual(subprocess.run(cmd,capture_output=True).returncode,2);self.assertEqual(read_json(report)['status'],'REJECTED_SOURCE_INPUT')
    def test_A03_draft_hold_and_explicit_ko_without_raw(self):
        draft=plan_ui_edit(self.owned,self.resource['id'],'CPU fixture')
        self.assertEqual(draft['source_basis'],'package_target');self.assertEqual(draft['review']['rows'][0]['decision'],'HOLD')
        held=apply_review(self.owned,draft['review'],{},None,self.state);self.assertEqual(held['status'],'HELD');self.assertEqual(held['next_package'],str(self.owned))
        result=apply_review(self.owned,self.ui(),{},None,self.state);self.assertEqual(result['status'],'PASS');self.assertEqual(result['apply_metrics']['unchanged_novel_payload_reads'],0)
    def test_A04_own_source_binding_ko_stale_hold_unrelated_allowed(self):
        review=self.ui();op=review['rows'][0];resources=read_json(self.owned/'ui/resources.json');bindings=read_json(self.owned/'ui/bindings.json')
        unrelated=next(r for r in resources['resources'] if r['id']!=self.resource['id']);unrelated['ko']='unrelated';self.assertTrue(apply_package_ui(resources,bindings,op))
        for axis in ('ko','jp','binding'):
            resources=read_json(self.owned/'ui/resources.json');bindings=read_json(self.owned/'ui/bindings.json')
            target=next(r for r in resources['resources'] if r['id']==self.resource['id'])
            if axis=='binding':bindings['bindings'].append({'id':'added','resource_id':target['id'],'enabled':False})
            else:target[axis]+='changed'
            with self.assertRaisesRegex(ValueError,'CONCURRENT_KO|STALE_PACKAGE_TARGET'):apply_package_ui(resources,bindings,op)
    def test_A05_protected_and_unknown_basis_no_bypass(self):
        resources=read_json(self.owned/'ui/resources.json')
        for resource in resources['resources']:
            if resource['kind']=='master_ref' or resource['disposition']!='translate':
                with self.assertRaisesRegex(ValueError,'PROTECTED'):plan_ui_edit(self.owned,resource['id'],'copy')
        review=self.ui();review['rows'][0]['source_basis']['kind']='observed_source';self.assertRaisesRegex(ValueError,'PACKAGE_TARGET',validate_review,review)
        review=self.ui();review['rows'][0]['unexpected']=[];self.assertRaisesRegex(ValueError,'CONTRACT',validate_review,review)
    def master(self):
        doc=read_master_json(self.owned/'master.json');table=next(iter(doc));field=next(iter(doc[table]));jp=next(iter(doc[table][field]));keys=[table,field,jp]
        rows=[{'locator':{'table':table,'field':field,'id':i},'jp':jp,'context':{'record':i},'structure':{'field_type':'string'}} for i in ('record-1','record-2')]
        snap=source();snap['master']=rows;return doc,keys,snap
    def test_B01_full_key_explicit_scope_one_write(self):
        doc,keys,snap=self.master();plan=plan_master_key(self.owned,snap,keys,'CPU whole-key');op=plan['review']['master_key_rows'][0];op['decision']='APPROVE'
        self.assertEqual(len(op['source_basis']['peers']),2);self.assertTrue(op['all_uses_same_ko']);self.assertTrue(apply_master_key(doc,snap,op));self.assertEqual(doc[keys[0]][keys[1]][keys[2]],'CPU whole-key')
        result=apply_review(self.owned,plan['review'],snap,None,self.state);self.assertEqual(result['status'],'PASS');self.assertEqual(result['changed_payloads'],['master.json'])
    def test_B02_single_record_refusal_preserved_and_duplicates_held(self):
        doc,keys,snap=self.master();row=snap['master'][0]
        op={'decision':'APPROVE','lane':'master','locator':row['locator'],'source_fingerprint':source_fingerprint(snap['profile'],'master',row),'target':{'file':'master.json','keys':keys},'old_ko_sha256':fingerprint(doc[keys[0]][keys[1]][keys[2]]),'new_ko':'x'}
        self.assertRaisesRegex(ValueError,'SHARED_MASTER',apply_row,doc,op,snap)
        plan=plan_master_key(self.owned,snap,keys,'x')['review'];plan['master_key_rows'][0]['decision']='APPROVE';plan['master_key_rows'].append(copy.deepcopy(plan['master_key_rows'][0]));plan['rows']=self.ui()['rows']
        result=apply_review(self.owned,plan,snap,None,self.state);self.assertEqual(len(result['held_operations']),2);self.assertIn('ui/resources.json',result['changed_payloads']);self.assertNotIn('master.json',result['changed_payloads'])
    def test_B03_new_peer_context_or_old_ko_hold_key_only(self):
        doc,keys,snap=self.master();plan=plan_master_key(self.owned,snap,keys,'x')['review'];op=plan['master_key_rows'][0];op['decision']='APPROVE'
        for change in ('peer','context','ko'):
            current=copy.deepcopy(snap);copydoc=copy.deepcopy(doc)
            if change=='peer':current['master'].append(dict(current['master'][0],locator=dict(current['master'][0]['locator'],id='new')))
            elif change=='context':current['master'][0]['context']={'changed':True}
            else:copydoc[keys[0]][keys[1]][keys[2]]='other'
            self.assertRaisesRegex(ValueError,'STALE_MASTER|CONCURRENT_KO',apply_master_key,copydoc,current,op)


if __name__=='__main__':
    unittest.main(verbosity=2)
