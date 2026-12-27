"""Small physical regressions on development objects. Run with python -B test_control.py."""

import unittest
from unittest.mock import patch

import pybullet as p

from control import Feedback
from experiment import DEV, TEST, plan, run_one
from scene import LIMIT, STEPS, Sensors, base, trial


class VirtualPads(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.client = p.connect(p.DIRECT)

    @classmethod
    def tearDownClass(cls):
        p.disconnect(cls.client)

    def test_unchanged_scores_and_release_failures(self):
        for seed, mode, residual, height in ((13, "wrap", 3, 0), (63, "pinch", 0, 10)):
            before = base.trial(seed, mode, "normal")
            now = trial(seed, mode, "normal")
            for name, value in before.items():
                if not name.startswith("retry"):
                    self.assertEqual(now[name], value)
            self.assertEqual(now["outcome"], "release")
            self.assertEqual(now["residual_frames"], residual)
            self.assertEqual(now["off_height_frames"], height)

    def test_only_joint_drives_free_body_and_unchanged_timing(self):
        trace = []
        with (
            patch.object(p, "resetBasePositionAndOrientation", side_effect=AssertionError),
            patch.object(p, "resetBaseVelocity", side_effect=AssertionError),
            patch.object(p, "createConstraint", side_effect=AssertionError),
            patch.object(p, "applyExternalForce", side_effect=AssertionError),
            patch.object(p, "stepSimulation", wraps=p.stepSimulation) as advance,
            patch.object(p, "setJointMotorControlArray", wraps=p.setJointMotorControlArray) as motors,
        ):
            result = run_one("fixture", 13, "wrap", "normal", "adaptive", trace)
        self.assertEqual(p.getNumConstraints(), 0)
        self.assertEqual(p.getNumBodies(), 3)
        self.assertGreater(p.getDynamicsInfo(1, -1)[0], 0)
        self.assertEqual(advance.call_count, 264)
        self.assertEqual(motors.call_count, STEPS)
        for call in motors.call_args_list:
            forces = call.kwargs["forces"]
            self.assertAlmostEqual(forces[1], sum(forces[2:]))
            self.assertLessEqual(forces[1], 9.6)
        self.assertEqual(result["accepted"], 1)
        self.assertGreaterEqual(
            sum(
                frame["z"] > 0.05 and frame["support"] == 0 and min(frame["thumb"], frame["opposing"]) > LIMIT
                for frame in trace[118:150]
            ),
            30,
        )
        self.assertTrue(any(min(f["thumb"], f["opposing"], f["support"]) > LIMIT for f in trace[211:218]))
        self.assertGreaterEqual(
            sum(f["support"] > LIMIT and not f["pads"] and abs(f["z"]) < 0.002 for f in trace[254:]), 8
        )
        release = result["release_tick"]
        self.assertTrue(all(f["support"] > LIMIT for f in trace[release - 3 : release]))
        self.assertLess(result["post_217_mm"], 1.0)

    def test_landing_only_has_identical_approach_and_hold(self):
        before, after = [], []
        run_one("fixture", 13, "wrap", "normal", "original", before)
        run_one("fixture", 13, "wrap", "normal", "landing", after)
        for old, new in zip(before[:187], after[:187], strict=True):
            self.assertTrue(all(old[key] == new[key] for key in old if key != "release"))

    def test_increased_limit_only_on_opposed_slip(self):
        trace = []
        result = run_one("fixture", 13, "wrap", "reduced", "adaptive", trace)
        self.assertGreater(result["boosts"], 0)
        self.assertEqual(result["accepted"], 1)
        for k in range(65, 185):
            step = trace[k]["load"] - trace[k - 1]["load"]
            if step > 0:
                previous = trace[k - 1]
                self.assertGreater(min(previous["thumb"], previous["opposing"]), LIMIT)
                self.assertGreater(previous["stage"] - previous["z"], 0.0001)
                self.assertLessEqual(step, 2.4000001)
        self.assertLessEqual(trial(13, "wrap", "reduced", Feedback("fixed"))["max_load"], 4.8)

    def test_heavy_slick_object_stops_instead_of_another_lift(self):
        trace = []
        result = run_one("fixture", 0, "pinch", "reduced", "adaptive", trace)
        self.assertEqual(result["stop"], "slip")
        self.assertEqual(result["accepted"], 0)
        self.assertLess(result["max_lift_cmd_mm"], 20.0)
        self.assertTrue(all(f["phase_stop"] == "slip" for f in trace[result["stop_tick"] :]))

    def test_absent_thumb_and_missing_feedback_are_different(self):
        for mode in base.GRASPS:
            missing = run_one("fixture", 0, mode, "blind_thumb", "adaptive")
            removed = run_one("fixture", 0, mode, "no_thumb", "adaptive")
            self.assertGreaterEqual(missing["first_opposition"], 0)
            self.assertEqual(removed["first_opposition"], -1)
            for r in (missing, removed):
                self.assertEqual(r["accepted"], 0)
                self.assertEqual(r["max_lift_cmd_mm"], 0)
                self.assertTrue(r["stop"])

    def test_mid_hold_sensor_cut_descends_before_opening(self):
        trace = []
        r = run_one("fixture", 0, "pinch", "cut_thumb", "adaptive", trace)
        self.assertGreater(trace[125]["z"], 0.05)
        self.assertGreater(trace[125]["thumb"], LIMIT)
        self.assertEqual((r["stop"], r["stop_tick"], r["accepted"]), ("lost_contact", 127, 0))
        release = r["release_tick"]
        self.assertGreater(release, 127)
        self.assertTrue(all(f["support"] > LIMIT for f in trace[release - 3 : release]))
        self.assertTrue(all(f["cmd_thumb"] == 0.038 for f in trace[127:release]))

    def test_missing_support_never_authorizes_an_open(self):
        r = run_one("fixture", 0, "pinch", "blind_support", "adaptive")
        self.assertEqual((r["stop"], r["release_tick"], r["accepted"]), ("missing_support", -1, 0))
        self.assertGreater(r["supported_frames"], 0)

    def test_contact_debounce_and_latched_abort(self):
        controller = Feedback()
        pads = (0.012,) * 5
        good = Sensors(0.0, 0.0, 2.0, 2.0, 3.0)
        bad = good._replace(thumb=LIMIT)
        for tick in range(100):
            cmd = controller.step(tick, bad if tick == 62 else good, pads)
            self.assertAlmostEqual(cmd.lift, 0.0)
        self.assertEqual(controller.stop, "no_opposition")

    def test_frozen_seed_sets_and_no_duplicates(self):
        attempts = list(plan())
        self.assertTrue(set(DEV).isdisjoint(TEST))
        self.assertEqual(len(attempts), len(set(attempts)))
        self.assertEqual(len(attempts), 7296)


if __name__ == "__main__":
    unittest.main(verbosity=2)
