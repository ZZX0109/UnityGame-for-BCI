import unittest
from dataclasses import replace
import numpy as np
from scipy.spatial.transform import Rotation
from .b_baseline import probe
from .b_joint import CHANNELS, Calibration, frame, glove, mirror, pose, sensitivity, script
from .common import TIMEOUT


class JointTests(unittest.TestCase):
    def test_frozen_legacy(self):
        rows=probe()
        for m in 'RT':
            self.assertEqual([r['key'] for r in rows if r['mode']==m and r['changed']],
                             [*CHANNELS[::4],'position'])

    def test_perturb(self):
        rows=sensitivity()
        self.assertEqual(len(rows),312)
        for row in rows:
            self.assertTrue(row['received'])
            self.assertEqual(row['changed_input'], row['tip_moved'])
            self.assertEqual(row['joint_moved'],row['tip_moved'])
        self.assertTrue(any(r['contact_changed'] for r in rows))

    def test_named_and_mirror(self):
        m=Calibration('right','M')
        f=replace(next(script()),controls=pose(.6),rotation=tuple(Rotation.from_euler('y',.7).as_quat()))
        x=frame(m,f)
        self.assertEqual(x['human_m'].shape,(26,3))
        for a in [frame(m,replace(f,rotation=tuple(-np.array(f.rotation)))),
                  frame(m,replace(f,controls=f.controls[::-1]),CHANNELS[::-1]),
                  frame(m,replace(f,rotation=tuple(mirror(mirror(f.rotation))))),
                  frame(m,replace(f,controls=(.4,*f.controls[1:])),reverse=('Thumb.CMC',))]:
            np.testing.assert_allclose(a['human_m'],x['human_m'],atol=1e-12)
        for g in [replace(f,side='left'),replace(f,valid=False),replace(f,controls=f.controls[1:]),
                  replace(f,controls=(float('nan'),*f.controls[1:]))]:
            with self.assertRaises(ValueError):
                frame(m,g)
        with self.assertRaises(ValueError):
            frame(m,f,[CHANNELS[1],*CHANNELS[1:]])

    def test_aggregate(self):
        outputs=[]
        for model in ['equal','proximal','return']:
            x=glove([.42]*5,'left','left',model,35,[.7]*5)
            np.testing.assert_allclose(np.array(x).reshape(5,4)[:,:3].mean(axis=1),.42)
            outputs.append(x)
        self.assertEqual(len(set(outputs)),3)
        for v,s,t in [([.3]*4,'right',5),([.2]*5,'left',5),([.2]*5,'right',TIMEOUT+1)]:
            with self.assertRaises(ValueError):
                glove(v,s,'right','equal',t)
