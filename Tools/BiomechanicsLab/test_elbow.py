import math
import unittest
from dataclasses import replace

from elbow import Arm, MAX_Q, PATHS, G, balance, scenario


class Mechanics(unittest.TestCase):
    def setUp(self):
        self.arm = Arm()

    def test_fk_ik_jacobian(self):
        for deg in [0, 30, 90, 120, 145]:
            q = math.radians(deg)
            self.assertAlmostEqual(q, self.arm.ik(*self.arm.fk(q)))
            if q in (0, MAX_Q):
                continue
            h = 1e-6
            diff = [(x-y)/(2*h) for x, y in zip(self.arm.fk(q+h), self.arm.fk(q-h))]
            for observed, expected in zip(diff, self.arm.jacobian(q)):
                self.assertAlmostEqual(observed, expected, places=8)
            step = self.arm.damped_step(q, *(h*j for j in self.arm.jacobian(q)))
            self.assertAlmostEqual(step-q, h, delta=2e-9)

    def test_targets(self):
        for target in [(0, 0), (1, 0), (-0.26, 0), (0, 0.26)]:
            with self.assertRaises(ValueError):
                self.arm.ik(*target)
        with self.assertRaises(ValueError):
            self.arm.fk(90)
        with self.assertRaises(ValueError):
            Arm(length_m=260)
        with self.assertRaises(ValueError):
            Arm(length_m=1e-8).damped_step(0, 0.01, 0, 0)

    def test_hand_calculation(self):
        q = math.pi/2
        bare = G * (1.1 * 0.26 * 0.43 + 0.4 * 0.34)
        self.assertAlmostEqual(self.arm.demand(q, [])["required_nm"], bare)
        f = scenario(self.arm, q, 0.5, 0.2, 5)
        self.assertAlmostEqual(self.arm.demand(q, f)["required_nm"], bare + G*0.5*0.34 - 1)
        self.assertAlmostEqual(self.arm.demand(0, f)["required_nm"], 0)
        self.assertAlmostEqual(self.arm.demand(0, [{"along_m": .1, "fx_n": 5,
                                                    "fy_n": 0}])["required_nm"], -.5)

    def test_invalid_load(self):
        for forces in (None, [{}], [{"along_m": 1, "fx_n": 0, "fy_n": 0}],
                       [{"along_m": 0, "fx_n": math.nan, "fy_n": 0}]):
            with self.assertRaises(ValueError):
                self.arm.demand(1, forces)

    def test_virtual_work(self):
        for path in PATHS:
            for q in (.05, 1, 2.4):
                h = 1e-6
                dl = path.geometry(q+h)[0] - path.geometry(q-h)[0]
                self.assertAlmostEqual(-dl/(2*h), path.geometry(q)[1], places=8)

    def test_both_directions_and_saturation(self):
        for torque in (-12.5, 0, 5, 25):
            out = balance(1, torque)
            self.assertTrue(out["balanced"])
            self.assertAlmostEqual(out["residual_nm"], 0)
            for m in out["paths"]:
                self.assertTrue(0 <= m["fraction"] <= 1)
                self.assertGreaterEqual(torque * m["torque_nm"], 0)
        out = balance(1, 900)
        self.assertFalse(out["balanced"])
        self.assertIsNone(out["paths"])
        self.assertGreater(out["residual_nm"], 0)
        # First group reaches its box constraint before the second.
        paths = (PATHS[0], replace(PATHS[0], capacity_n=140))
        result = balance(0, 12, paths)
        self.assertEqual(result["paths"][0]["fraction"], 1)
        self.assertLess(result["paths"][1]["fraction"], 1)


if __name__ == "__main__":
    unittest.main()
