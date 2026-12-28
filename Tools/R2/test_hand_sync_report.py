import json
from pathlib import Path
import tempfile
import unittest

from hand_sync_report import cylinder, generate, validate


class HandSyncReportTests(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.path=Path(tmp.name)/'sample.sync.ndjson'

    def rows(self,ticks,trial='Free',quality='OK'):
        data=[dict(session='HS03',trial=trial,build='synthetic',hand='Right',clock='sim_tick_25ms',
                   seq=i,t_ms=25*i,intent='HOLD',quality=quality,source='SIM',glove=[.5]*5,
                   elena=[.5]*20,rh5=[.5]*13) for i in ticks]
        self.path.write_text('\n'.join(map(json.dumps,data)),encoding='utf-8')
        return validate(self.path)

    def test_offset_keeps_clock_and_isolates_glove_dropout(self):
        rows=self.rows(range(431,434),quality='channel')
        self.assertIsNone(rows[0]['glove'])
        self.assertEqual(rows[0]['t_ms'],10775)
        report=generate(self.path.parent,self.path.parent)['trials'][0]
        self.assertEqual((report['first_seq'],report['last_seq'],report['duration_ms']),(431,433,50))
        self.assertEqual(report['valid_samples']['elena'],3)
        self.assertEqual(report['valid_samples']['rh5'],3)
        self.assertEqual(report['valid_samples']['glove'],0)

    def test_gap_duplicate_and_rebased_time_are_invalid(self):
        for ticks in ([4,6],[5,5],[-1,0]):
            with self.assertRaises(ValueError): self.rows(ticks)
        row=self.rows([51])[0]
        row['t_ms']=0
        self.path.write_text(json.dumps(row),encoding='utf-8')
        with self.assertRaises(ValueError): validate(self.path)

    def transfer(self):
        rows=self.rows(range(300),'Cylinder')
        for i,r in enumerate(rows):
            r['intent']='CLOSE' if i==2 else 'OPEN' if i>=8 or i<2 else 'HOLD'
            r['RH']=dict(gap_mm=[0]*5,slip_mm=None,palm_support=i<9,
                         geometry_valid=True,min_proxy_gap_mm=0.,contact=3<=i<9,grip=4<=i<9,
                         lifted=5<=i<9,released=i==9,dropped=False)
        return rows

    def test_cylinder_rejects_midtrial_assistance_and_source_switch(self):
        rows=self.transfer()
        for r in rows:
            r.update(origin='synthetic',assist='off')
        for field,value in [('source','MANUAL'),('assist','glove_preposition_only'),('origin','offline_replay')]:
            with self.subTest(field=field):
                old=rows[6][field]
                rows[6][field]=value
                self.path.write_text('\n'.join(map(json.dumps,rows)),encoding='utf-8')
                with self.assertRaisesRegex(ValueError,'inconsistent cylinder'):
                    validate(self.path)
                rows[6][field]=old

    def test_assisted_and_unassisted_cylinder_rates_never_pool(self):
        rows=self.transfer()
        for i,assist in enumerate(('off','glove_preposition_only')):
            for r in rows:
                r.update(assist=assist,origin='synthetic')
            rows[9]['RH']['dropped']=bool(i)
            (self.path if i==0 else self.path.with_name('second.sync.ndjson')).write_text('\n'.join(map(json.dumps,rows)),encoding='utf-8')
        report=generate(self.path.parent,self.path.parent)
        self.assertIsNone(report['cylinder']['RH']['rate'])
        self.assertEqual({g['assist']:g['models']['RH']['rate'] for g in report['cylinder_by_condition']},
                         {'off':1,'glove_preposition_only':0})

    def test_cropped_successful_transfer_cannot_pass(self):
        rows=self.transfer()
        self.assertTrue(cylinder(rows,'RH')['completed'])
        for cut in (rows[1:],rows[:-1]):
            result=cylinder(cut,'RH')
            self.assertFalse(result['completed'])
            self.assertEqual(result['failure'],'incomplete_recording')
            self.assertEqual(result['first_ms']['released'],225)

    def test_geometry_gate_preserves_independent_failures(self):
        rows=self.transfer()
        rows[6]['RH'].update(geometry_valid=False,min_proxy_gap_mm=-2.25)
        result=cylinder(rows,'RH')
        self.assertFalse(result['completed'])
        self.assertEqual(result['invalid_geometry_frames'],1)
        self.assertEqual(result['min_proxy_gap_mm'],-2.25)
        self.assertEqual(result['failure'],'invalid_geometry')
        self.assertEqual(result['first_ms']['released'],225)
        rows[9]['RH'].update(dropped=True,released=False)
        result=cylinder(rows,'RH')
        self.assertEqual(result['failure'],'dropped')
        self.assertEqual(result['geometry_failure'],'invalid_geometry')
        for missing in ('palm_support','geometry_valid','min_proxy_gap_mm'):
            rows=self.transfer()
            del rows[6]['RH'][missing]
            result=cylinder(rows,'RH')
            self.assertFalse(result['completed'])
            self.assertEqual(result['unverified_geometry_frames'],1)

    def test_null_slip_and_goals_do_not_create_contact(self):
        rows=self.transfer()
        rows[0].update(elena_goal=[.3]*20,glove_goal=None,rh5=None,followers=None)
        self.path.write_text('\n'.join(map(json.dumps,rows)),encoding='utf-8')
        trial=generate(self.path.parent,self.path.parent)['trials'][0]
        self.assertEqual(trial['valid_samples']['elena_goal'],1)
        rh=trial['models']['RH']
        self.assertTrue(rh['initial_palm_support'])
        self.assertEqual(rh['first_ms']['palm_support'],0)
        self.assertEqual(rh['first_ms']['contact'],75)
        self.assertIsNone(rh['max_slip_mm'])
