import dataclasses as dc
import json
from pathlib import Path
import tempfile
import unittest

import numpy as np
from scipy.spatial.transform import Rotation
from .challenges import manual_path,opposed,motor_gate,fault_trial,duration_check
from .common import Domain,OBJECTS,freeze,read_input
from .experiment import script,run
from .reach import load,dex_bound,compose,origin,inverse
from .teleop import Wrist


class Conditions(unittest.TestCase):
    def test_duration_is_not_authority(self):
        times=list(range(2000,7000,10))
        self.assertEqual(duration_check(times,2000,8280,10)['missing_end_ms'],1280)
        self.assertTrue(duration_check(times,2000,6500,10)['eligible'])
        times.remove(4000)
        self.assertFalse(duration_check(times,2000,6500,10)['eligible'])

    def test_motor_file_and_heartbeat(self):
        with tempfile.TemporaryDirectory() as folder:
            path=Path(folder)/'motor.jsonl'
            rows=[dict(session='synthetic',model='fixture',side='right',seq=i,tMs=i*25,
                       v='neuralife.motor/1',command=cmd,decision=i==1,quality='ok',origin='external')
                  for i,cmd in enumerate(['REST','OPEN','OPEN','STOP'])]
            frames=tuple(script())
            def convert():
                path.write_text(''.join(json.dumps(x)+chr(10) for x in rows))
                return tuple(motor_gate(path,frames))
            gated=convert()
            for mode in 'RT':
                s=run(gated,mode)['summary']
                self.assertEqual((s['commands'],s['reason'],s['first_ms']),(1,'STOP',80))
            rows[1]['target']='A'
            with self.assertRaises(ValueError): convert()
            del rows[1]['target']
            rows.pop()
            with self.assertRaises(ValueError): convert()

    def test_no_stale_mode_reuse(self):
        a,b=Domain('R'),Domain('T')
        for d in (a,b): d.align('right',1)
        r=a.arm()
        t=b.arm()
        frame=next(script())
        self.assertIsNone(b.accept(r,0,[frame]))
        self.assertIsNone(a.accept(t,0,[frame]))
        b.accept(t,0,[frame,dc.replace(frame,command='STOP')])
        self.assertEqual(b.count,0)
        self.assertEqual(b.terminal['reason'],'STOP')
        with self.assertRaises(ValueError): b.reset(False)
        self.assertIsNone(b.reset().accept(t,0,[frame]))

    def test_parked_and_calibration(self):
        d=Domain('R')
        with self.assertRaises(ValueError): d.align('right',1,False)
        with self.assertRaises(ValueError): d.align('right',0)
        with self.assertRaises(ValueError): d.arm()

    def test_fault_aftercare(self):
        for m in 'RT':
            for fault in ('power','jam','overload','host','supervisor','focus','shutdown','sensor','polarity'):
                for loaded in (False,True):
                    r,log=fault_trial(m,loaded,fault)
                    self.assertEqual(r['drop'],fault=='power' and loaded)
                    self.assertEqual(r['post_stop_commands'],0)
                    self.assertTrue(log[-1]['locked'])
                    self.assertEqual(r['detected_ms'],60 if fault in ('host','supervisor') else 10)

    def test_opposed(self):
        for kind in OBJECTS:
            for mode in 'RT':
                for fault in ('','unknown','graze'):
                    f=tuple(opposed(kind,'right',1701,fault))
                    self.assertEqual(run(f,mode,kind=kind,grip='opposed',fault=fault)['summary']['completed'],not fault)
            if kind!='cup':
                self.assertFalse(run(tuple(script()),'R',kind=kind)['summary']['completed'])

    def test_manual_and_truncated(self):
        for side in ('left','right'):
            f=tuple(manual_path(script(side)))
            with tempfile.TemporaryDirectory() as folder:
                p=Path(folder)/'demo.json'
                data=freeze(f)
                p.write_text(json.dumps(data))
                self.assertEqual(read_input(p),f)
                data['frames'].pop(9)
                p.write_text(json.dumps(data))
                with self.assertRaises(ValueError):read_input(p)

    def test_dex_bound(self):
        m=load()
        g=dex_bound(m)
        rng=np.random.default_rng(987)
        for _ in range(512):
            f=(m['bench'],Rotation.identity())
            for j in m['joints']:
                a=rng.uniform(j['lo'],j['hi'])
                f=compose(compose(f,origin(j)),(np.zeros(3),Rotation.from_rotvec(a*np.array(j['axis']))))
            tool=compose(compose(compose(f,origin(m['fh'])),origin(m['hp'])),inverse(origin(m['sp'])))
            self.assertLessEqual(g(tool),1e-9)
            self.assertGreater(g((tool[0]+[2,0,0],tool[1])),0.)

    def test_clutch_and_quaternion(self):
        w=Wrist(.5,1.5)
        p=(np.array([.1,0,0]),np.array([0,0,0,1.]))
        w.step([0,0,0],p[1],p)
        q=Rotation.from_rotvec([0,0,.2]).as_quat()
        a=w.step([.1,0,0],q,p)
        b=w.step([.1,0,0],-q,p)
        np.testing.assert_allclose(a[0],b[0])
        np.testing.assert_allclose(a[1],b[1])
        self.assertAlmostEqual(Rotation.from_quat(a[1]).magnitude(),.3)
        self.assertAlmostEqual(a[0][0],.15)
        np.testing.assert_allclose(w.step([.7,0,0],p[1],p,True)[0],a[0])
        np.testing.assert_allclose(w.step([.7,0,0],p[1],p)[0],p[0])

    def test_capsules_and_mirrors(self):
        from .geometry import segment_gap,pose,Calibration
        from .envelope import gaps,inspect
        rng=np.random.default_rng(71)
        a,b,c,d=rng.random((4,9,3))
        x=gaps(a,b,c,d)
        for i in range(9):
            for j in range(9):
                self.assertAlmostEqual(x[i,j],segment_gap(a[i],b[i],c[j],d[j]),places=8)
        for mech in ('link','tendon','capture'):
            sides=[inspect(Calibration(side,'M'),pose(.55),mech,False,True) for side in ('left','right')]
            self.assertAlmostEqual(sides[0]['clearance_mm'],sides[1]['clearance_mm'])

    def test_frame_calibration(self):
        from .teleop import HUMAN_TO_G2,operator_feature,named,feature
        from .common import pose,CHANNELS
        from .geometry import gestures,Calibration
        m=Calibration('right','M')
        self.assertAlmostEqual(np.linalg.det(HUMAN_TO_G2),1.)
        np.testing.assert_allclose(operator_feature(m,pose(0.)),feature(named(CHANNELS,pose(0.))),atol=1e-12)
        for _,q in gestures():
            targets=operator_feature(m,q)[15:].reshape(5,3)
            np.testing.assert_allclose(np.linalg.norm(targets,axis=1),.015)
        w=Wrist(basis=Rotation.from_matrix(HUMAN_TO_G2).as_quat())
        p=(np.zeros(3),np.array([0.,0.,0.,1.]))
        w.step(p[0],p[1],p)
        np.testing.assert_allclose(w.step([0,.1,0],p[1],p)[0],[0.,0.,.1],atol=1e-12)
        with self.assertRaises(ValueError):w.step(p[0],p[1],([np.nan]*3,p[1]))

    def test_sealed_input_requires_complete_side(self):
        from .common import read_manual,CHANNELS
        f=next(script())
        doc=dict(schema='dual-hand/1',page=0,session='sample',revision='test',
                 channels=CHANNELS,side=0,sealedPath=True,recorded=[
                   dict(seq=n,ms=n*25,wrist=f.wrist,controls=f.controls,command='OPEN',side=0)
                   for n in range(4)])
        with tempfile.TemporaryDirectory() as folder:
            p=Path(folder)/'sample.json'
            def parse():
                p.write_text(json.dumps(doc))
                return read_manual(p)
            self.assertEqual(len(parse()),4)
            doc['recorded'][-1]['side']=1
            with self.assertRaises(ValueError):parse()
            doc['recorded'][-1]['side']=0
            doc['stopped']=True
            with self.assertRaises(ValueError):parse()
            doc['stopped']=False
            doc['recorded'][-1]['ms']=301
            with self.assertRaises(ValueError):parse()
