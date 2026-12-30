import copy
import importlib.util
import tempfile
import unittest

from comparison import compare, metrics
from elbow import Arm


@unittest.skipUnless(importlib.util.find_spec("mujoco"), "optional MuJoCo unavailable")
class Physics(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        from physics import run
        with tempfile.TemporaryDirectory() as folder:
            cls.output = run(Arm(), folder)

    def test_hinge_equilibrium(self):
        self.assertEqual(len(self.output["static"]), 18)
        for sample in self.output["static"]:
            for field in ("torque_error_nm", "wrist_error_m", "jacobian_error_m_rad"):
                self.assertLess(sample[field], 1e-8)

    def test_pd(self):
        pd = self.output["pd"]
        self.assertLess(pd["overshoot_deg"], 3)
        self.assertLess(pd["settling_s"], 1)
        self.assertLess(pd["endpoint_error_m"], 0.0001)

    def test_contact_transition_and_friction(self):
        low, mid, high = self.output["pinch"]
        for trial in [low, mid, high]:
            self.assertTrue(trial["contacts"])
            self.assertLess(trial["first_dual_contact_s"], .3)
            self.assertLess(abs(trial["end_lift_m"]), 0.001)
        self.assertFalse(low["raised_25mm"])
        self.assertTrue(mid["raised_25mm"] and high["raised_25mm"])
        self.assertGreater(low["peak_hold_slip_m"], mid["peak_hold_slip_m"])
        self.assertFalse(mid["drop_before_release"])
        # Negative sample: an actual drop after acquiring height, before release.
        frames = copy.deepcopy(mid["samples"])
        frames[700]["lift_m"] = 0
        self.assertTrue(metrics(frames)["drop_before_release"])

    def test_external_comparator_contract_only(self):
        # A synthetic copy exercises the importer. This is not a Unity run.
        other = copy.deepcopy(self.output)
        other["engine"] = "Unity"
        pairs = compare(self.output, other)
        self.assertEqual([p["delta_peak_slip_m"] for p in pairs], [0, 0, 0])
        other["pinch"][0]["samples"][10]["t_s"] = .5
        self.assertEqual(compare(self.output, other)[0]["excluded"], "time_or_command_mismatch")
        other["scene"]["mass_kg"] = 1
        self.assertEqual(compare(self.output, other)[0]["excluded"], "scene_or_timebase_mismatch")


if __name__ == "__main__":
    unittest.main()
