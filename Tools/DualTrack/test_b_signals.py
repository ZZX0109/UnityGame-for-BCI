import unittest
import numpy as np
from .b_coverage import spans
from .b_retarget import OPEN, NEUTRAL, gestures, palm, named, CHANNELS, solve, fk, LO, HI


class CoverageAndPalmTests(unittest.TestCase):
    def test_no_stitching(self):
        self.assertEqual(spans([(200,0),(250,2),(350,2),(400,2)]),[[200,250],[350,400]])
        self.assertEqual(spans([(200,2),(250,-1),(300,2)]),[[200,200],[300,300]])
        self.assertFalse(spans([]))

    def test_thumb_is_not_reference(self):
        np.testing.assert_allclose(palm(NEUTRAL)[0],OPEN[:,:3],atol=1e-12)
        p,_=palm(dict(gestures())['opposition'])
        self.assertGreater(np.linalg.norm(p[0]-OPEN[0,:3]),.01)
        np.testing.assert_allclose(p[1:],OPEN[1:,:3],atol=1e-12)

    def test_no_artificial_followers(self):
        q=dict(gestures())['cylinder']
        x=named(CHANNELS,q)
        y,n,status=solve(x,x,palm(q),4)
        self.assertEqual((len(y),len(fk(y)[1])),(13,5))
        self.assertTrue(np.all((LO<=y)&(y<=HI)))
        self.assertTrue(0<n<=16 and status>0)
