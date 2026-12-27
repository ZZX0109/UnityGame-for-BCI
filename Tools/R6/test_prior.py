import unittest

import numpy as np
from body import MASKS
from sparse import calibration
from motion_prior import Hybrid, NAMES, examples, features, DELAYS
from gait import TravelIK


class MockPrior:
    def __init__(self):
        self.calls = []

    def infer(self, x):
        self.calls.append(x.copy())
        return np.zeros((1, len(NAMES), 3))


class MotionTest(unittest.TestCase):
    def setUp(self):
        self.obs = dict(
            zip(
                MASKS[2],
                np.array(
                    [
                        [0, 1.6, 0.08],
                        [0.24, 0.95, 0],
                        [-0.24, 0.95, 0],
                        [0, 0.96, 0],
                        [0.1, 0.04, 0],
                        [-0.1, 0.04, 0],
                    ]
                ),
            )
        )

    def test_no_hidden_or_future_features(self):
        a = np.random.default_rng(2).normal(size=(80, len(NAMES), 3))
        for n in (3, 4):
            b = a.copy()
            b[:, [k not in MASKS[n - 3] for k in NAMES]] += 7
            b[51:] += 10
            np.testing.assert_array_equal(
                examples(a, n)[0][:51], examples(b, n)[0][:51]
            )

    def test_runtime_matches_training(self):
        for n in (3, 4):
            view = {k: self.obs[k].copy() for k in MASKS[n - 3]}
            net = MockPrior()
            ik = Hybrid(calibration([view]), net)
            clip = []
            for i in range(52):
                view["head"][0] = i * 0.001
                clip.append([view.get(k, np.zeros(3)).copy() for k in NAMES])
                r = ik.feed(i * 1000 / 120, view)
                self.assertTrue(r["display"] is not None)
            np.testing.assert_allclose(
                np.vstack(net.calls), examples(np.array(clip), n)[0], atol=1e-10
            )
            self.assertFalse(ik.feed(500, {}, 0)["control"])
            self.assertFalse(ik.feed(510, view)["control"])
            self.assertEqual(len(ik.history), 1)

    def test_six_unchanged_and_loss(self):
        net = MockPrior()
        cfg = calibration([self.obs])
        a = Hybrid(cfg, net).solve(self.obs)
        b = TravelIK(cfg, stance=False).solve(self.obs)
        for k in b["joints"]:
            np.testing.assert_allclose(a["joints"][k], b["joints"][k])
        self.assertFalse(net.calls)

    def test_degenerate_axis(self):
        v, r, w = features(np.zeros((1, len(DELAYS), 3, 3)))
        self.assertEqual(w[0], 0)
        self.assertTrue(np.isfinite(r).all())
        with self.assertRaises(ValueError):
            features(np.zeros((1, len(DELAYS), 6, 3)))
