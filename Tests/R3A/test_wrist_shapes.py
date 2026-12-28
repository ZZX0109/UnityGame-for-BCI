import importlib.util
import unittest

READY = importlib.util.find_spec("numpy") is not None
if READY:
    import numpy as np
    from Tools.R3A.wrist_shapes import REFERENCE, analyse, sample, trajectory


@unittest.skipUnless(READY, "requires R3A scientific environment")
class Shapes(unittest.TestCase):
    def test_endpoints_and_pause(self):
        for name in REFERENCE:
            p = trajectory(name, np.linspace(0, 1, 101))
            self.assertAlmostEqual(np.linalg.norm(p[-1]-p[0]), .25)
            if name == "pause":
                np.testing.assert_allclose(p[40:61, 0], .125)
            if name.endswith("turn"):
                split = 50 if name == "turn" else 80
                np.testing.assert_allclose(p[:split+1, 1], 0.)
                np.testing.assert_allclose(p[split:, 0], .25/np.sqrt(2))

    def test_dense_reference(self):
        for name, ref in REFERENCE.items():
            with self.subTest(shape=name):
                result = analyse(sample(name, 2000, 0., 0., 0), span_s=2.)
                self.assertLess(abs(result["raw"]/ref-1.), .02)

    def test_paired_windows(self):
        rows = sample("late_turn", 90, .2, .1, 5)
        before = [r["p_m"][:] for r in rows]
        short, default = analyse(rows, span_s=.15), analyse(rows)
        self.assertEqual(short["raw"], default["raw"])
        self.assertNotEqual(short["polynomial"], default["polynomial"])
        self.assertEqual(before, [r["p_m"] for r in rows])

    def test_window_guards(self):
        rows = sample("cycloid", 30, 0., 0., 0)
        self.assertEqual(analyse(rows, span_s=.15)["reason"], "insufficient_fit_support")
        self.assertIsNotNone(analyse(rows)["polynomial"])
        for span in (0., -1., float("nan"), float("inf")):
            with self.assertRaises(ValueError):
                analyse(rows, span_s=span)
