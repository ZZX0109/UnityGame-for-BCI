import csv
import math
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
import eye01 as e
import operator_eye01 as op

class Audit(unittest.TestCase):
    def setUp(self):
        t=tempfile.TemporaryDirectory()
        self.addCleanup(t.cleanup)
        self.path=Path(t.name)

    def read(self,n):
        with (self.path/(n+'.csv')).open(encoding='utf-8-sig') as f:
            return list(csv.DictReader(f))

    def test_known_lag(self):
        def pt(i):return e.unit((.2*math.sin(i*.09),.1*math.sin(i*.04),1))
        data=[(i*.02,pt(i),pt(i-6),0) for i in range(170)]
        self.assertEqual(120,e.lag(data))
        self.assertIsNone(e.lag(data[:24]))
        self.assertIsNone(e.lag([(t,v,v,t) for t,v,d,s in data]))

    def test_affine_rotated_head(self):
        r=dict(head_qx=0,head_qy=0,head_qz=2**-.5,head_qw=2**-.5)
        ans=e.corrected(e.unit((0,.2,1)),r,{'affine':'1|0|-0.2|0|1|0'})
        self.assertAlmostEqual(1,ans[2])

    def test_wrong_then_correct_and_miss(self):
        q=dict(kind='select',start=0,end=4,expected='1')
        res=e.behavioral([(q,[(1,'2'),(2,'1')]),(q,[]),(dict(q,kind='observe'),[(1,'3')])])
        self.assertEqual((0,.5,.5,2,15,1),tuple(res[k] for k in
            ('first_correct','wrong_rate','miss_rate','time_correct_s','false_per_min','failures')))
        self.assertIsNone(e.behavioral([])['first_correct'])

    def test_cutoff(self):
        p=self.path/'GraspGaze_sample.csv'
        def write(lead):
            p.write_text('event,source,hand_source,hand,object_id,result\n'
                'intent_before_contact,OpenXREye,Fixture,L,B,episode_id=1;hand_only=B;eye_only=A;fusion=?;lead_observed_s='+lead)
        write('.12')
        self.assertEqual(['hit','miss','uncertain'],[x['state'] for x in e.contacts(p)])
        write('.01')
        with self.assertRaises(ValueError):list(e.contacts(p))

    def test_operator_is_preview(self):
        with patch.object(op.subprocess,'check_output') as adb:
            op.main(['start','--participant','P010','--seed','120','--order','DA','--hands'])
            with self.assertRaises(ValueError):op.main(['start','--participant','name','--seed','1'])
            adb.assert_not_called()

    def test_integrity(self):
        p=self.path/'fixture.csv'
        attrs='time_s task event source valid status source_time_s head_tracked expected_id origin_x origin_y origin_z dir_x dir_y dir_z stimulus_x stimulus_y stimulus_z result'.split()
        def file(bad=''):
            with p.open('w',newline='') as f:
                out=csv.DictWriter(f,attrs)
                out.writeheader()
                def put(event,result,**kw):
                    out.writerow(dict(time_s=0,task='Eye01',event=event,result=result,**kw))
                put('begin','origin=Synthetic;participant=P000')
                put('trial','trial=0;position=z;kind=static;zone=center;block=0;arm=A')
                for i,t in enumerate([1,1,.9,None,1.1]):
                    fields=''.join(';'+a+'='+('1|0|0|90' if bad==a else '0|0|1|0')+'||||16||0' for a in e.ARMS)
                    put('sample',f'trial=0;seq={i+1}'+fields,source='OpenXREye',valid=int(t!=None),
                        source_time_s=t,head_tracked=1,origin_x=1,origin_y=0,origin_z=0,
                        dir_x=0,dir_y=0,dir_z=1,stimulus_x=1,stimulus_y=0,stimulus_z=2)
        file()
        m,tr=e.parse(p)
        result=e.trial_stats(tr[0],'A')[0]
        self.assertEqual([2,1,1,1,1,1],[result[k] for k in
            ('updates','duplicates','out_of_order','invalid','losses','recovered')])
        self.assertAlmostEqual(2/3,result['valid_rate'])
        self.assertFalse(m['complete'])
        for key in 'AD':
            file(key)
            with self.assertRaises(ValueError):e.parse(p)

    def test_matching_order_and_weighting(self):
        # Mock in memory only. No test acquisition or device result is written.
        def sample(p,order='AD',clean=True):
            m=dict(session=p,origin='Live',participant=p,order=order,complete=True,build='mock',
                protocol='AD',blind='True',strict_pass='1',partial_validation='0',app_calibration='affine12',
                eye_permission='granted',board_m='1.8',dwell_s='0.8',device_model='mock')
            d=(0,0,1)
            rays={a:(d,'',mask,'') for a,mask in zip(e.ARMS,[16,17 if clean else 16,19,31,19,0])}
            trials=[]
            for i,kind in enumerate(['static']*12+['dynamic']*5+['select','observe']*18):
                block=0 if i<17 else 1+(i-17)//18
                arm=order[max(0,block-1)]
                trials.append(dict(trial=str(i),kind=kind,position='p',zone='edge',expected='1',
                    block=str(block),arm=arm,mask=str(rays[arm][2]),duplicates=0,reordered=0,
                    start=0,end=4,confirm=[],data=[(1,1,d,rays)]))
            return m,trials
        def run(*mocks):
            with patch.object(e,'parse',side_effect=mocks):
                return e.analyze([Path(str(i)) for i in range(len(mocks))],self.path)[-1]
        self.assertEqual([],run(sample('P001',clean=False)))
        run(sample('P001'),sample('P002'))
        self.assertEqual('debug_only',self.read('group')[0]['scope'])
        run(sample('P001'),sample('P002','DA'))
        self.assertEqual('paired',self.read('group')[0]['scope'])
        bad=sample('P001')
        bad[1][-1]['position']='other'
        with self.assertRaises(ValueError):run(bad)

if __name__=='__main__':
    unittest.main()
