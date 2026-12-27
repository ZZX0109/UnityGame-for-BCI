"""Run in ArmControl with python -m unittest -v test_control."""
import math
import unittest
from unittest.mock import patch

import numpy as np

from compare import OLD_STOPS, trial, pb, jobs, scene, task_signature
from task import generate, route, sweep
from arm import VELOCITY, fk
from dynamics import simulate
from report import changes, summarize
from policy import adapt, heading, TRIGGER_RAD, MAX_TWIST_RATE, MAX_TWIST_ACCEL


class ControlTests(unittest.TestCase):
    def test_unmodified_small_turn(self):
        spec = generate(0)
        spec.final_yaw = spec.yaw+.1
        plan = route(spec)
        result, reason = adapt(plan)
        self.assertIs(result, plan)
        self.assertEqual(reason, "small_turn")

    def test_preserve_scene_and_recheck_clock(self):
        for seed in OLD_STOPS:
            before = route(generate(seed))
            original = tuple((m.phase, m.duration, m.end.tolist()) for m in before.moves)
            controlled, tag = adapt(before)
            self.assertTrue(tag.startswith("pivot_wait_"), (seed, tag))
            self.assertEqual(task_signature(before.task), task_signature(controlled.task))
            self.assertEqual(before.trigger, controlled.trigger)
            self.assertEqual(original, tuple((m.phase, m.duration, m.end.tolist()) for m in before.moves))
            self.assertGreater(controlled.total_time, before.total_time)
            # The trigger itself and every previous motion are unchanged.
            cut = next(i for i,m in enumerate(before.moves) if m.phase == "outbound")+1
            for a,b in zip(before.moves[:cut], controlled.moves[:cut]):
                self.assertIs(a, b)
            for phase in ("close", "lower", "release", "settle"):
                a = next(m for m in before.moves if m.phase == phase)
                b = next(m for m in controlled.moves if m.phase == phase)
                np.testing.assert_array_equal(a.end, b.end)
                np.testing.assert_array_equal(a.start, b.start)
            previous, elapsed = before.initial, 0.
            for i, move in enumerate(controlled.moves):
                self.assertAlmostEqual(move.start_time, elapsed, places=8)
                self.assertAlmostEqual(move.duration*400, round(move.duration*400))
                np.testing.assert_allclose(move.start, previous, atol=1e-12)
                displacement = abs(move.end-move.start)
                self.assertTrue(np.all(1.875*displacement/move.duration <= VELOCITY+1e-8))
                self.assertTrue(np.all(5.78*displacement/move.duration**2 <= 4.+1e-8))
                if i >= cut:
                    self.assertIsNone(sweep(controlled, move)[0])
                    if move.carry:
                        angle = abs(heading(move.end)-heading(move.start))
                        self.assertLessEqual(1.875*angle/move.duration, MAX_TWIST_RATE+1e-6)
                        self.assertLessEqual(5.78*angle/move.duration**2, MAX_TWIST_ACCEL+1e-6)
                previous, elapsed = move.end, elapsed+move.duration

    def test_pivot_has_fixed_tool_centre(self):
        for seed in OLD_STOPS:
            plan, _ = adapt(route(generate(seed)))
            pivot = [m for m in plan.moves if m.phase == "transfer"][-1]
            self.assertTrue(pivot.carry)
            start = fk(pivot.start)[0]
            self.assertGreater(start[2], .20)
            self.assertGreater(abs(heading(pivot.end)-heading(pivot.start)), .18)
            for q in pivot.at(np.linspace(0, pivot.duration, 30)[:,None]):
                np.testing.assert_allclose(fk(q)[0], start, atol=1e-8)

    def test_unsafe_retiming_never_accepted(self):
        base = route(generate(10098))
        revised, tag = adapt(base)
        self.assertEqual(tag, "pivot_wait_500ms")
        self.assertNotEqual(revised.total_time, base.total_time)
        # Fail only the proposed sweeps, preserving the already validated reference.
        with patch("task.sweep", return_value=("blocker_payload", -.01, 10)):
            fallback, reason = adapt(base)
        self.assertIs(fallback, base)
        self.assertEqual(reason, "original_validated")

    def test_reject_blocked_and_invalid_orientation(self):
        blocked = route(generate(2, "blocked"))
        with self.assertRaises(ValueError):
            adapt(blocked)
        with self.assertRaises(ValueError):
            simulate(blocked)
        malformed = route(generate(10087))
        malformed.moves[3].end[4] = .5
        with self.assertRaises(ValueError):
            adapt(malformed)

    def test_predeclared_pairs(self):
        keys = list(jobs())
        self.assertEqual((len(keys),len(set(keys))), (292,292))
        self.assertEqual(len([k for k in keys if k[0]=="new"]), 192)
        self.assertFalse({k[1] for k in keys if k[0]!="prior"} & set(OLD_STOPS))
        self.assertGreater(math.degrees(TRIGGER_RAD), 20.)
        for seed in (70000,70003,70037,70063):
            spec = scene("stress", seed)
            self.assertGreater(abs(math.degrees(spec.yaw-spec.final_yaw)), 42.)
            self.assertLess(abs(spec.yaw), .45)
            self.assertLess(abs(spec.final_yaw), .42)


class EvidenceTests(unittest.TestCase):
    def test_incomplete_pair_cannot_be_counted(self):
        with self.assertRaises(ValueError):
            summarize({("new",52000,"normal"):{}}, {})
        with self.assertRaises(ValueError):
            summarize({}, {})

    def test_both_directions_of_change_are_counted(self):
        success = {"event":"placed"}
        fail = {"event":"slip"}
        stats = changes([(success,fail), (fail,success), (fail,fail), (success,success)])
        self.assertEqual(stats["recovered"], 1)
        self.assertEqual(stats["regressed"], 1)
        self.assertEqual(stats["neither"], 1)
        self.assertEqual(stats["both"], 1)
        self.assertEqual(stats["exactPairedP"], 1.)


class PhysicsTests(unittest.TestCase):
    @classmethod
    def tearDownClass(cls):
        if pb.isConnected():
            pb.disconnect()

    def test_protective_stops_reproduced_with_same_400_hz_simulator(self):
        for seed in OLD_STOPS:
            job = ("prior", seed, "normal")
            a, _ = trial(job)
            b, _ = trial(job, "controlled")
            self.assertEqual(a["event"], "slip")
            self.assertFalse(a["landedAfterSlip"])
            self.assertEqual(a["signature"], b["signature"])
            self.assertEqual(b["event"], "placed")
            self.assertEqual(b["collisions"], "")
            self.assertTrue(b["stable"])
            self.assertLess(b["finalYawErrorDeg"], 1.)
            self.assertGreater(b["minCos"], .88)

    def test_controls_remain_enforced(self):
        for mode, event in (("weak", "slip"), ("wrong", "wrong_target"),
                            ("no_contact", "no_contact"), ("cancel", "held")):
            result, _ = trial(("controls", 10087, mode), "controlled")
            self.assertEqual(result["event"], event)
            self.assertEqual(result["liftEnabled"], mode in ("weak", "cancel"))
            if mode == "weak":
                self.assertTrue(result["landedAfterSlip"])


if __name__ == "__main__":
    unittest.main()
