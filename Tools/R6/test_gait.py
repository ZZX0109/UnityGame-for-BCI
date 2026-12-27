import unittest
import numpy as np
from sparse import Sparse, calibration
from gait import SupportIK, TravelIK
from travel_study import ambiguity
from body import MASKS


class GaitTests(unittest.TestCase):
    def pose(self, n=3):
        return dict(
            zip(
                MASKS[-1][:n],
                map(
                    np.array,
                    [
                        [0.0, 1.62, 0.09],
                        [0.24, 0.86, 0],
                        [-0.24, 0.86, 0],
                        [0.0, 0.97, 0],
                        [0.1, 0.09, 0],
                        [-0.1, 0.09, 0],
                    ],
                ),
            )
        )

    def test_ambiguous_and_mask_switch(self):
        for q in ambiguity():
            self.assertEqual(q["visible"], 0)
            if q["pitch"] >= 20:
                self.assertGreater(q["one_frame_bound_mm"], 80)
        q = self.pose(4)
        m = TravelIK(calibration([q]))
        for k in range(5):
            m.feed(k * 10, q)
        self.assertEqual(len(m.planted), 2)
        m.feed(50, self.pose(6))
        self.assertFalse(m.planted)
        self.assertFalse(m.feed(60, {})["control"])
        self.assertFalse(m.feed(70, q)["control"])
        self.assertFalse(m.planted)

    def test_causal(self):
        obs = self.pose()
        model = SupportIK(calibration([obs]))
        for t in range(21):
            q = {k: v + [0, 0, 0.012 * t] for k, v in obs.items()}
            ans = model.solve(q)
            self.assertLess(ans["drift"], 1e-8)
            self.assertFalse(any("ankle" in k for k in ans["errors"]))
            self.assertEqual(set(q), set(obs))
        self.assertGreater(np.linalg.norm(model.vel), 0.3)
        model.feed(1000, {}, 0)
        self.assertFalse(model.feed(1010, obs)["control"])
        self.assertEqual(np.linalg.norm(model.vel), 0)

    def test_unchanged(self):
        for n, seat in [(6, None), (3, 0.51)]:
            q = self.pose(n)
            cfg = calibration([q], seat=seat)
            a = Sparse(cfg).solve(q)["joints"]
            b = SupportIK(cfg).solve(q)["joints"]
            for k in a:
                np.testing.assert_array_equal(a[k], b[k])

    def test_pause_and_relabel(self):
        q = self.pose(4)
        m = SupportIK(calibration([q]))
        m.feed(10, q)
        swap = dict(q, Lwrist=q["Rwrist"], Rwrist=q["Lwrist"])
        self.assertFalse(m.feed(20, swap)["control"])
        self.assertFalse(m.feed(90, {}, 0)["control"])
        self.assertFalse(m.feed(100, swap)["control"])
        for ms in [110, 120, 130]:
            r = m.feed(ms, q)
        self.assertTrue(r["control"])
