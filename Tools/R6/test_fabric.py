import unittest, numpy as np
from fabric import Surface, rim
from fold import fold_step
from pages import turn


class Contact(unittest.TestCase):
    def test_coplanar_contact_keeps_entry_side(self):
        for sign in (-1, 1):
            for residual in (-1e-17, 0, 1e-17):
                c = Surface(n=5, stable_normal=True)
                c.x[:4] = [[.02, residual, .02], [0, 0, 0], [.08, 0, 0], [0, 0, .08]]
                old = c.x.copy()
                old[0, 1] = .003 * sign
                c.resolve(old, c.w, np.array([[0, 1, 2, 3]]))
                self.assertGreater(sign * c.x[0, 1], .001)
                self.assertLess(abs(c.x[:4, 1].sum()), 1e-10)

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

    def test_coupled_jaws(self):
        from pad_cloth import Jaws, exercise

        result = []
        for case in ("normal", "zero"):
            trace = []
            r = exercise("coupled", case, trace=trace)
            self.assertLess(r["impulse_residual_Ns"], 1.0e-12)
            self.assertLessEqual(r["rest_mm"], 0.001)
            self.assertFalse(
                any(v["contacts"] or v["reaction"].any() for v in trace[45:])
            )
            result.append(r["peak_mm"])
        self.assertGreater(result[0], 30)
        self.assertAlmostEqual(result[1], 0.0)
        c = Surface()
        jaw = Jaws(c.x[0])
        jaw.step(c, c.x[0] + [0, 0.003, 0])
        self.assertTrue(jaw.anchors)
        self.assertFalse(jaw.step(c, [0, np.nan, 0]))
        self.assertFalse(jaw.anchors or jaw.force.any() or c.pins)
        self.assertFalse(jaw.step(c, c.x[0]))

    def test_sweep(self):
        c = Surface(n=4)
        c.x[-1] = c.x[c.tri[0]].mean(0) + [0, 0.01, 0]
        old = c.x.copy()
        c.x[-1, 1] -= 0.025
        c.swept(old, c.w, 0.01)
        self.assertGreater(c.counts[0], 0)
        self.assertGreater(c.worst[0], 0.006)

    def test_candidates(self):
        rng = np.random.default_rng(742)
        for n in (3, 5, 7, 9, 10):
            c = Surface(n=n)
            for _ in range(3):
                y = c.x + rng.uniform(-0.018, 0.018, c.x.shape)
                for old, new in zip(c.broad(y), c.candidates(y)):
                    np.testing.assert_array_equal(old, new)
        from pages import first_contact

        upper = np.array([0.003, 0.004, 0])
        lower = np.zeros(3)
        for order in ([lower, upper], [upper, lower]):
            i = first_contact(order, np.zeros(3))
            self.assertIs(order[i], upper)
            self.assertIsNone(first_contact(order, np.ones(3)))
        self.assertFalse(
            turn(71004, loss=4, material_contact=True, approach=True)["pins"]
        )

    def test_cloth_eyelet(self):
        for mode in ("proxy", "deform", "cloth"):
            with self.subTest(mode=mode):
                self.assertTrue(rim(0, mode)["ok"])
                for offset in (-0.03, 0.03, float("nan")):
                    self.assertFalse(rim(offset, mode)["ok"])
                for fault in ("support", "back", "late_loss", "reverse", "partial"):
                    self.assertFalse(rim(0, mode, fault)["ok"])
        self.assertEqual(rim(0.009, "cloth")["reason"], "strain")

    def test_rim(self):
        self.assertTrue(rim(0.001)["ok"])
        for f in ("reverse", "support", "back"):
            self.assertFalse(rim(0.001, fault=f)["ok"])
        self.assertFalse(turn(71009, loss=4, material_contact=True)["pins"])
