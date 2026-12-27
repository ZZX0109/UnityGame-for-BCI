import unittest
import numpy as np
import finger_plan, features


class Search(unittest.TestCase):
    def test_gate(self):
        g = [
            dict(source="R:" + n + ":pad", confidence=0.85, gap=-0.001)
            for n in ("thumb", "index", "middle")
        ]
        self.assertIsNone(finger_plan.decide(-25, g, 0.0, 0.6, 20))
        self.assertIsNone(finger_plan.decide(-25, g, 0.0, 1.0, 20, False))
        self.assertIsNone(finger_plan.decide(-25, g[1:], 0.0, 1.0, 20))
        self.assertEqual(finger_plan.decide(-25, g[::2], 0.0, 1.0, 20)[1], "support")
        self.assertEqual(
            finger_plan.test(71001, "manual", True),
            finger_plan.test(71001, "hint", True),
        )
        q = finger_plan.test(71001, "plan", True)
        self.assertLessEqual(q["peak"], 2.0)
        self.assertLessEqual(q["aid"], 50.0001)

    def test_log(self):
        x = np.arange(48).reshape(2, -1)
        for a in ("raw", "log", "ratio", "relative", "log_raw"):
            y = features.transform(x, a)
            self.assertTrue(np.isfinite(y).all())
            np.testing.assert_allclose(y[:1], features.transform(x[:1], a))
