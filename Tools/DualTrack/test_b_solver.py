"""B6/B7 tests with synthetic inputs only."""
import importlib.util
import unittest
import numpy as np
from .b_arm import SEED, chain, hand, solve, clearance, MOUNT, compose, LIMIT, Rotation
from .b_solver import arm_xml, integrate


class OfflineSolverTests(unittest.TestCase):
    def test_unreachable_before_iteration(self):
        target=np.array([1.,0.,.4]),Rotation.identity()
        self.assertGreater(LIMIT(target),0)
        self.assertEqual(solve(target,SEED),(None,0,'outside'))

    def test_forward_inverse_and_contact(self):
        target=compose(chain(SEED)[0],MOUNT)
        result,count,reason=solve(target,SEED+.03)
        self.assertFalse(reason)
        self.assertGreater(count,0)
        xyz,rot=compose(chain(result)[0],MOUNT)
        np.testing.assert_allclose(xyz,target[0],atol=2e-6)
        self.assertLess((rot*target[1].inv()).magnitude(),1e-5)
        points=hand((0.,)*13).copy()
        self.assertEqual(points.shape,(38,3))
        self.assertGreater(clearance(result,points),0.)
        points[0]=rot.inv().apply(chain(result)[1][2]-xyz)
        self.assertLess(clearance(result,points),0.)

    @unittest.skipUnless(importlib.util.find_spec('mujoco'),'optional independent solver')
    def test_closed_form_first_step(self):
        import mujoco
        # VirtualElbow uses velocity-first integration, initially at rest.
        for t in (-.3,.3):
            change=.01**2*(t-3*(.52-np.pi/9))/.095
            sample=dict(mode='synthetic',step=0,aid=t,input=0.,q=.52+change,
                        positive=max(0,t*change),negative=min(0,t*change))
            row=next(integrate(mujoco,arm_xml(False),[sample],False))
            self.assertLess(row['angle_error_rad'],1e-12)
            self.assertLess(row['work_error_j'],1e-12)
            self.assertLess(row['end_error_mm'],1e-9)
