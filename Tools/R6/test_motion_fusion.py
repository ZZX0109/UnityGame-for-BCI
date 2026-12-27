import unittest
import numpy as np
from motion_fusion import Fusion, dynamics, mirror
from motion_prior import SWAP, examples, NAMES
from body import MASKS


class MotionFusionTests(unittest.TestCase):
    def test_involution_and_equivariance(self):
        class Map:
            def infer(self, x):
                return x[:, :60].reshape(len(x), 20, 3)

        a = np.random.default_rng(8).normal(size=(6, 60))
        m = Fusion(Map(), Map())
        np.testing.assert_array_equal(mirror(mirror(a)), a)
        np.testing.assert_allclose(m.infer(mirror(a)), m.infer(a)[:, SWAP] * [-1, 1, 1])
        np.testing.assert_allclose(m.infer(a), np.vstack([m.infer(x[None]) for x in a]))

    def test_only_visible_past(self):
        a = np.random.default_rng(9).normal(size=(72, len(NAMES), 3))
        for n in (3, 4):
            b = a.copy()
            b[53:] += 20
            b[:, [k not in MASKS[n - 3] for k in NAMES]] += 15
            xa, xb = [dynamics(examples(q, n)[0]) for q in (a, b)]
            np.testing.assert_array_equal(xa[:53], xb[:53])
            if n == 3:
                np.testing.assert_array_equal(xa[:, :45].reshape(-1, 3, 3)[:, 2], 0)
