"""Physical regressions using simulation only. Run in the same environment as grasp.py."""
import unittest
import pybullet as p
from grasp import GRASPS, trial


class PadRegression(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.connection = p.connect(p.DIRECT)

    @classmethod
    def tearDownClass(cls):
        p.disconnect(cls.connection)

    def test_parked_pad_is_still_a_backstop(self):
        parked = trial(4, 'pinch', 'parked')
        removed = trial(4, 'pinch', 'no_thumb')
        self.assertEqual(parked['outcome'], 'placed')
        self.assertEqual(removed['opposed_frames'], 0)
        self.assertEqual(removed['outcome'], 'no_lift')

    def test_contact_chain(self):
        for mode in GRASPS:
            trace=[]
            result=trial(0,mode,'normal',trace)
            self.assertEqual(result['outcome'], 'placed')
            self.assertEqual(len(trace),49)
            self.assertGreaterEqual(sum(height>.05 and opposed and not support
                                         for k,height,_,opposed,support in trace if k<150),30)
            self.assertTrue(any(opposed and support for k,_,_,opposed,support in trace if 211<=k<218))
            self.assertGreaterEqual(sum(n==0 and support for k,_,n,_,support in trace if k>=254),8)

    def test_low_friction(self):
        for mode in GRASPS:
            self.assertNotEqual(trial(0,mode,'slick')['outcome'],'placed')

    def test_same_body_retry(self):
        result=trial(3,'tripod','reduced')
        self.assertNotEqual(result['outcome'],'placed')
        self.assertEqual(result['retry'],'placed')
        self.assertEqual(result['retry_blocked_by'],'')
        blocked=trial(0,'pinch','reduced')
        self.assertEqual(blocked['retry'],'ineligible')
        self.assertTrue(blocked['retry_blocked_by'])

    def test_reset_reproduces(self):
        first=trial(118,'pinch','reduced')
        trial(93,'tripod','normal')
        self.assertEqual(first,trial(118,'pinch','reduced'))


if __name__=='__main__':
    unittest.main()
