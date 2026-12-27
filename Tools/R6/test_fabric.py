import unittest, numpy as np
from fabric import Surface, rim
from fold import fold_step
from pages import turn


class Contact(unittest.TestCase):
    def test_pad(self):
        c = Surface(n=4)
        v = c.pad(c.x[0], [0.1, 0.0, 0.0], 0.02, 0.01)
        self.assertGreater(c.v[0, 0], 0)
        self.assertAlmostEqual((c.v[:, 0] / c.w).sum() + 0.02 * v[0], 0.002)
        self.assertLess(c.reaction[0], 0)
        c.pad(c.x[0], v, 0.02, 0.01, False)
        self.assertFalse(c.reaction.any())
        fold_step(c, 0, single=True)
        self.assertEqual(list(c.pins), ["R"])
        fold_step(c, 1, valid=False)
        self.assertFalse(c.pins)

    def test_sweep(self):
        c = Surface(n=4)
        c.x[-1] = c.x[c.tri[0]].mean(0) + [0, 0.01, 0]
        old = c.x.copy()
        c.x[-1, 1] -= 0.025
        c.swept(old, c.w, 0.01)
        self.assertGreater(c.counts[0], 0)
        self.assertGreater(c.worst[0], 0.006)

    def test_rim(self):
        self.assertTrue(rim(0.001)["ok"])
        for f in ("reverse", "support", "back"):
            self.assertFalse(rim(0.001, fault=f)["ok"])
        self.assertFalse(turn(71009, loss=4, material_contact=True)["pins"])
