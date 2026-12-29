"""Run from project root with python -B -m unittest Tools.DualTrack.test_dual -v."""
import dataclasses as dc
from pathlib import Path
import tempfile
import unittest
import numpy as np
from .common import *
from .experiment import run,script,score
from .geometry import Calibration,configurations,mirror,gestures,fit,segment_gap
from .rehab import closed_loop,observe,compensation
from .teleop import named,fk,LO,HI,optimize,Wrist


def armed(mode='R'):
    d=Domain(mode)
    d.align('right',1)
    return d,d.arm()


class Contract(unittest.TestCase):
    def setUp(self):
        self.frames=tuple(script())

    def test_P03_01(self):
        for rate in (40,100,240):
            self.assertEqual(len(schedule(rate)),rate)
            outcomes=[]
            for display in (30,60,90,120):
                d,key=armed()
                input_frames=[*self.frames[:4],dc.replace(self.frames[3],command='STOP')]
                order=[]
                n=0
                for t in sorted(set(schedule(rate))|set(schedule(display))):
                    if t not in schedule(rate):
                        continue
                    batch=[]
                    while n<len(input_frames) and input_frames[n].received*(HZ//1000)<=t:
                        batch.append(input_frames[n]); n+=1
                    f=d.accept(key,t*1000/HZ,batch)
                    if t>=75*HZ//1000: self.assertIsNone(f)
                    if f: order.append((t*1000/HZ,f.ms))
                if rate==100:
                    self.assertIn((30,25),order)
                    self.assertNotIn((20,25),order)
                outcomes.append((order,d.count,d.terminal))
            self.assertTrue(all(v==outcomes[0] for v in outcomes))

    def test_P03_02(self):
        x=pose(.42)
        for i in range(20):
            a=list(x);a[i]+=.1
            self.assertEqual(ordered(CHANNELS[::-1],a[::-1]),tuple(a))
        for names in (CHANNELS[:-1],CHANNELS[:-1]+CHANNELS[:1]):
            self.assertRaises(ValueError,ordered,names,x)
        self.assertRaises(ValueError,Domain('T','left').align,'left',1)
        self.assertRaises(ValueError,Domain('R').align,'right',2)
        self.assertRaises(ValueError,Domain('R').align,'right',1,False)
        self.assertRaises(ValueError,named,CHANNELS,x,'left')
        np.testing.assert_allclose(named(CHANNELS,x,'left',True),named(CHANNELS,x))
        d,key=armed()
        self.assertIsNone(d.accept(key,0,[dc.replace(self.frames[0],valid=False)]))
        self.assertEqual(d.state,'locked')

    def test_P03_03(self):
        for fault in ('rest','conflict','empty','graze','friction','early','unknown'):
            r=run(tuple(script(fault=fault)),'T',fault=fault)['summary']
            self.assertFalse(r['completed'],fault)
            if fault in ('rest','conflict'): self.assertEqual(r['commands'],0)
        for kwargs in (dict(origin='gaze'),dict(confirmed=False),dict(decision=False)):
            d,k=armed()
            self.assertIsNone(d.accept(k,0,[dc.replace(self.frames[0],**kwargs)]))
            self.assertEqual(d.count,0)

    def test_P03_04(self):
        for mode in 'RT':
            for ms in (775,1700,2600,4200):
                d=run(tuple(script(fault='stop',stop_at=ms)),mode)
                self.assertEqual(d['summary']['reason'],'STOP')
                self.assertLess(d['frames'][-1]['ms']-ms,10)
                self.assertIsNone(d['frames'][-1]['target'])
            d,key=armed(mode)
            self.assertIs(d.stop(0,'STOP'),d.stop(1,'again'))
            self.assertIsNone(d.accept(key,25,self.frames[1:2]))
            self.assertEqual(len(d.audit),1)

    def test_P03_05(self):
        for age in (249,250,251):
            d,key=armed()
            self.assertEqual(d.accept(key,age,self.frames[:1]) is None,age>250)
        for f in [self.frames[0],dc.replace(self.frames[1],ms=0),dc.replace(self.frames[1],clock='sensor')]:
            d,k=armed()
            d.accept(k,0,self.frames[:1])
            self.assertIsNone(d.accept(k,30,[f]))
            self.assertEqual(d.state,'locked')
        for mode in 'RT':
            r=run(tuple(script(fault='stream')),mode)['summary']
            self.assertEqual(r['reason'],'timeout')
            self.assertEqual(r['first_ms'],2480)

    def test_P03_06(self):
        for mode in 'RT':
            for fault in ('power','jam','overload','disconnect'):
                for held in (True,False):
                    d,k=armed(mode)
                    a=d.stop(1000,fault,held)
                    self.assertIn(a['action'],('preserve_support','unload') if mode=='R' else ('hold','exit'))
                    self.assertIsNone(d.accept(k,1000,[]))
                    r,log=closed_loop(1,'need','step',fault,held)
                    self.assertEqual(r['detected_ms'],990+60 if fault=='disconnect' else 1000)
                    self.assertTrue(all(not any(f['command']) for f in log if f['stopped']))

    def test_P03_07(self):
        a,k=armed('T')
        b,j=armed('R')
        self.assertIsNone(b.accept(k,0,self.frames[:1]))
        self.assertRaises(ValueError,Domain('P').arm)
        a.stop(0,'focus_lost',True)
        self.assertRaises(ValueError,a.reset,False)
        c=a.reset()
        self.assertRaises(ValueError,c.arm)
        c.align('right',1);c.arm()
        self.assertIsNone(c.accept(k,0,self.frames[:1]))
        w=Wrist(scale=.5,spin=.25)
        q=[0.,0.,0.,1.]
        actual=([.1,0.,0.],q)
        w.step([0,0,0],q,actual)
        p,_=w.step([.2,0,0],q,actual)
        np.testing.assert_allclose(p,[.2,0,0])
        np.testing.assert_allclose(w.step([.8,0,0],q,actual,True)[0],p)
        np.testing.assert_allclose(w.step([.8,0,0],-np.array(q),actual)[0],actual[0])
        self.assertEqual(w.step([2.,0,0],q,actual)[0][0],.45)

    def test_P03_08(self):
        c=Contact('cup')
        for i in range(12):
            c.observe(i,'R',0 if i==5 else 31,True,i!=4,i==5,False,0.,0.,.64)
        self.assertEqual(c.epoch,2)
        self.assertIsNone(c.release)
        c.observe(12,'R',0,True,True,True,None,0,0,.64)
        self.assertEqual(c.fault,'unknown_contact')

    def test_P03_09(self):
        a,b=Contact('A'),Contact('B')
        for k in range(6):
            if k!=3:a.observe(k,'R',31,True,True,False,False,0,0,.64)
            b.observe(k,'L',31,True,True,False,False,0,0,.64)
        self.assertEqual(a.fault,'gap')
        self.assertIsNone(a.owner)
        self.assertEqual(b.owner,'L')
        b.observe(6,'R',31,True,True,False,False,0,0,.64)
        self.assertEqual(b.owner,'L')
        self.assertEqual(b.fault,'contested')

    def test_P03_10(self):
        for source in ('echo','target','measured','total_pressure'):
            self.assertRaises(ValueError,observe,np.ones(3),source)
        self.assertTrue(all(not value['physical_write'] for value in CAPABILITIES.values()))
        with tempfile.TemporaryDirectory() as folder:
            path=Path(folder)/'sample.json'
            obj=freeze(self.frames)
            save(path,obj)
            self.assertEqual(self.frames,read_input(path))
            self.assertRaises(FileExistsError,save,path,obj)
            obj['frames'].pop(2)
            save(path.with_suffix('.bad'),obj)
            self.assertRaises(ValueError,read_input,path.with_suffix('.bad'))

    def test_P03_11(self):
        for mode in 'RT':
            a=run(self.frames,mode)
            b=run(self.frames,mode,goal=-.1)
            self.assertTrue(a['summary']['completed'])
            self.assertFalse(b['summary']['completed'])
            self.assertEqual(a['frames'],b['frames'])

    def test_P03_12(self):
        first={m:run(self.frames,m) for m in 'RT'}
        for _ in range(3):
            self.assertEqual(first,{m:run(self.frames,m) for m in 'TR'})
        self.assertTrue(run(tuple(script('left')),'R')['summary']['completed'])
        self.assertFalse(run(self.frames,'R','none',.12)['summary']['completed'])
        self.assertTrue(run(self.frames,'R','need_slew',.12)['summary']['completed'])

    def test_fit(self):
        for m in configurations():
            for _,q in gestures():
                np.testing.assert_allclose(m.estimate(m.joints(q),[True]*26),q,atol=1e-6)
            self.assertRaises(ValueError,m.estimate,m.joints(q),[False]*26)
            self.assertTrue(fit(dc.replace(m,mount=(0,0,0)),pose(0.),'capture')['interference'])
            self.assertGreater(fit(dc.replace(m,shift=.02),q,'link')['axis_mm'],18.)
        self.assertRaises(ValueError,Calibration,'right','XL')
        x=np.array([.2,.1,.3,.9]);x/=np.linalg.norm(x)
        self.assertAlmostEqual(abs(x@mirror(mirror(x))),1.)

    def test_R04_06(self):
        for policy in ('none','fixed','need'):
            for n in (1,2,5):
                a,_=closed_loop(n,policy,'zero')
                self.assertEqual(a['intervention_ms'],0)
                a,b=closed_loop(n,policy,'reverse')
                self.assertTrue(all(not any(i['command']) for i in b[100:]))
                self.assertTrue(min(a['positive_j'])>=0>=max(a['negative_j']))
        self.assertIsNone(compensation([0]*3,[0]*3,None,None,[0]*3))

    def test_T02(self):
        for name,q in gestures():
            mapped=named(CHANNELS,q)
            tips,followers=fk(mapped)
            self.assertEqual(len(followers),5)
            self.assertTrue(np.isfinite(tips).all())
            self.assertTrue(np.all((LO<=mapped)&(mapped<=HI)))
        self.assertRaises(ValueError,optimize,np.full(30,np.nan),LO,HI)
