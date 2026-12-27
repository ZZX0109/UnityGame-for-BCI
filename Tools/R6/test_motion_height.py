import unittest
import numpy as np
from motion_height import Ground, extend
from motion_prior import NAMES, examples
from body import MASKS


class HeightTests(unittest.TestCase):
    def test_hidden_and_future_cannot_change_input(self):
        a = np.random.default_rng(22).normal(size=(73, len(NAMES), 3))
        for n in [3, 4]:
            b = a.copy()
            b[50:] += 7
            b[:, [i not in MASKS[n - 3] for i in NAMES]] += 5
            x, y = (
                extend(examples(q, n)[0], q[:, NAMES.index("head"), 1]) for q in (a, b)
            )
            np.testing.assert_array_equal(x[:50], y[:50])

    def test_symmetry_and_hip_width(self):
        l, r = "Lhip", "Rhip"
        pair = {l: np.array([1.0, 0.0, 0.0]), r: np.array([-1.0, 0.0, 0.0])}
        prior = {l: np.array([0.0, 0.0, 2.0]), r: np.array([0.0, 0.0, -2.0])}
        Ground.refine_hips(None, pair, prior, 1.0)
        self.assertGreater(pair[l][2], 0)
        np.testing.assert_allclose(pair[l] + pair[r], 0)
        self.assertAlmostEqual(np.linalg.norm(pair[l] - pair[r]), 2.0)
