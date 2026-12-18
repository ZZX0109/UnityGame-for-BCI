"""Deterministic causality, missing-frame and fast-opening development fixtures."""
import json
import unittest
import numpy as np
from scipy.spatial.transform import Rotation
from pose_filter import PARENT, calibrate, evaluate, filtered, fk, frames, variants


def anatomy():
    bones = np.tile([0.,0.,.024],(25,1))
    bones[PARENT==0,0] = np.linspace(-.05,.05,6)
    return bones


def fixture(hz, seed=27):
    rng = np.random.default_rng(seed)
    bones = anatomy()
    # Synthetic local index MCP moves from 80 degrees to 0 at exactly 1 s.
    for i in range(2*hz):
        angles = np.zeros((26,3))
        angles[7,0] = 80 if i<hz else 0
        p,q = fk(np.zeros(3),Rotation.from_rotvec(np.deg2rad(angles)),bones)
        n = Rotation.from_rotvec(rng.normal(0,.012,(26,3)))
        yield i/hz, p + rng.normal(0,.0008,p.shape), q*n


def benchmark(hz):
    hold = list(fixture(hz))
    # Separate synthetic open calibration with independent position noise.
    rng = np.random.default_rng(33)
    p, neutral = fk(np.zeros(3),Rotation.identity(26),anatomy())
    cal = [(i/hz,p+rng.normal(0,.0008,p.shape),neutral) for i in range(3*hz)]
    bones = calibrate(cal)
    report = {}
    for label,samples in variants(hold,bones):
        angle = [(r[6].inv()*r[7]).magnitude()*180/np.pi for t,x,r in samples]
        first = next((i for i in range(hz,len(angle)) if angle[i]<=10),None)
        tips = np.array([s[1][10] for s in samples[:hz]])
        report[label] = dict(index_scatter_p95_mm=float(np.percentile(
            np.linalg.norm(tips-np.median(tips,axis=0),axis=1),95)*1000),
            open_10deg_ms=None if first is None else 1000*(first-hz)/hz)
    return report


class PoseFilter(unittest.TestCase):
    def test_clock_and_missing(self):
        joint = dict(position=dict(x=0,y=0,z=0),rotation=dict(x=0,y=0,z=0,w=1))
        r = dict(side='Right',receivedTime=1.,dynamicSequence=2,valid=[True]*26,
                 tracked=[joint]*26,units='m')
        loss = dict(r,valid=[False]*26)
        self.assertEqual(len(list(frames([r,r,loss],'Right'))),2)
        self.assertRaises(ValueError,list,frames([r,dict(r,receivedTime=.99,dynamicSequence=3)],'Right'))
        self.assertRaises(ValueError,calibrate,list(fixture(30)))

    def test_fk_and_short_arc(self):
        samples = list(fixture(30))
        bones = np.full((25,3),.01)
        a,b = [Rotation.from_euler('y',np.full((26,1),deg),degrees=True) for deg in (179,-179)]
        seq = [(0,samples[0][1],a),(.02,samples[1][1],b)]
        _,p,q = list(filtered(seq,bones,1,2))[-1]
        self.assertGreater(np.rad2deg(q[0].magnitude()),178)
        np.testing.assert_allclose(np.linalg.norm(p[1:]-p[PARENT],axis=1),np.linalg.norm(bones,axis=1))

    def test_loss_and_no_future(self):
        f = list(fixture(30))
        bones = np.full((25,3),.02)
        a = list(filtered(f[:5],bones,1,2))
        b = list(filtered(f[:6]+[None,f[7],f[18]],bones,1,2))
        np.testing.assert_array_equal(a[-1][1],b[4][1])
        self.assertIsNone(b[6])
        for i,j in ((7,7),(8,18)):
            np.testing.assert_array_equal(b[i][1][0],f[j][1][0])

    def test_separate_calibration_and_hold(self):
        p,q = fk(np.zeros(3),Rotation.identity(26),anatomy())
        cal = [(i/30,p,q) for i in range(90)]
        out = evaluate(cal,[(3.,p,q),None,(3.3,p,q)])
        self.assertEqual((out['valid'],out['invalid_observations']),(2,1))
        self.assertEqual(len(out['variants']),11)
        for m in out['variants'].values():
            self.assertLess(m['max_length_error_mm'],1e-8)
            self.assertAlmostEqual(m['tip_scatter_mm'][0]['p95'],0)
        with self.assertRaises(ValueError):
            calibrate(cal[:10]+cal[21:])

    def test_opening_cost_not_hidden(self):
        report = benchmark(30)
        self.assertEqual(report['raw']['open_10deg_ms'],0)
        self.assertGreater(report['1Hz_gain0']['open_10deg_ms'],200)
        self.assertLess(report['1Hz_gain2']['open_10deg_ms'],report['1Hz_gain0']['open_10deg_ms'])


if __name__ == '__main__':
    print(json.dumps({hz:benchmark(hz) for hz in (30,60,90)},allow_nan=False))
