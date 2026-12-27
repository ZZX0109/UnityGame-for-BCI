"""Run from this directory with python -m unittest -v test_arm."""
from dataclasses import replace
import unittest

import numpy as np
import pybullet as pb

from arm import (AXES, HIGH, LOW, TOOL, VELOCITY, analytic_ik, batch_fk, fk, ik,
                 log_rotation, rx, ry, rz)
from dynamics import simulate
from model import load_arm
from task import Motion, generate, route, sweep


class Kinematics(unittest.TestCase):
    def test_jacobian_against_finite_differences(self):
        for q in np.random.default_rng(17).uniform(LOW, HIGH, (12, 6)):
            _, _, j = fk(q, True)
            for i, delta in enumerate(np.eye(6)*1e-6):
                x1, r1 = fk(q+delta)
                x0, r0 = fk(q-delta)
                numerical = np.r_[x1-x0, log_rotation(r1@r0.T)]/2e-6
                np.testing.assert_allclose(j[:, i], numerical, atol=2e-8, rtol=0.)

    def test_sweep_fk_matches_reference(self):
        samples = np.random.default_rng(83).uniform(LOW, HIGH, (20, 6))
        _, _, frames, xyz = batch_fk(samples)
        for q, p, rotation in zip(samples, xyz, frames):
            x, f = fk(q)
            np.testing.assert_allclose(x, p, atol=1e-12)
            np.testing.assert_allclose(f, rotation, atol=1e-12)

    def test_pose_with_roll_pitch_and_yaw(self):
        p = [.32, -.16, .09]
        r = rz(.42)@ry(.3)@rx(-.26)
        dls = ik(p, r)
        self.assertEqual(dls.reason, "ok")
        cross = analytic_ik(p, r, dls.q)
        self.assertEqual(cross.reason, "ok")
        self.assertLess(cross.angle_deg, .000001)
        self.assertLess(np.linalg.norm(dls.q-cross.q), .002)

    def test_dls_limit_case_is_reproducible(self):
        rng = np.random.default_rng(1000000+10278)
        target = rng.uniform(LOW+.06, HIGH-.06)
        p, r = fk(target)
        q = np.clip(target+rng.normal(0., .20, 6), LOW, HIGH)
        self.assertEqual(ik(p, r, q).reason, "iteration_limit")
        self.assertEqual(analytic_ik(p, r, q).reason, "ok")

    def test_rotation_boundary(self):
        self.assertAlmostEqual(np.linalg.norm(log_rotation(ry(np.pi))), np.pi)
        self.assertAlmostEqual(np.linalg.norm(log_rotation(rx(-np.pi+1e-6))), np.pi-1e-6, 7)

    def test_reject_inputs_and_no_partial_solution(self):
        for x, rot, expected in (([np.nan, 0., 0.], np.eye(3), "invalid_pose"),
                                 ([.4, 0., 0.], np.diag([1., 1., -1.]), "invalid_pose"),
                                 ([1., 0., 0.], rz(0.), "unreachable")):
            for result in (ik(x, rot), analytic_ik(x, rot, np.zeros(6))):
                self.assertEqual(result.reason, expected)
                self.assertIsNone(result.q)
        self.assertEqual(ik([.4, 0., .2], rz(0.), np.ones(4)).reason, "invalid_seed")


class Planning(unittest.TestCase):
    def test_invalid_requests(self):
        for params in (dict(width=.12), dict(mass=0.), dict(yaw=np.nan), dict(shape="invalid"),
                       dict(pick=np.array([.4, np.inf, .05]))):
            self.assertEqual(route(replace(generate(1), **params)).reason, "invalid_task")

    def test_unknown_obstacle_does_not_start(self):
        plan = route(generate(123, "blocked"))
        self.assertEqual(plan.reason, "no_safe_route")
        self.assertEqual(plan.route, "hold")
        self.assertEqual(plan.moves[-1].phase, "outbound")
        self.assertNotIn("release", [m.phase for m in plan.moves])
        with self.assertRaises(ValueError):
            simulate(plan)

    def test_clear_endpoints_cannot_hide_a_collision(self):
        plan = route(generate(10001))
        start = next(m for m in plan.moves if m.phase == "outbound")
        arrival = next(m for m in plan.moves if m.phase == "transfer")
        for q in (start.end, arrival.end):
            self.assertIsNone(sweep(plan, Motion("check", q, q, .1, True, plan.trigger))[0])
        reason, _, n = sweep(plan, Motion("cross", start.end, arrival.end, 2., True, plan.trigger))
        self.assertTrue(reason.startswith("blocker"))
        self.assertGreater(n, 20)

    def test_routes_limits_continuity(self):
        for seed, expected in ((10000, "direct"), (10001, "over"),
                               (10002, "around"), (10010, "inward")):
            plan = route(generate(seed))
            self.assertEqual(plan.reason, "ok")
            self.assertEqual(plan.route, expected)
            last = plan.initial
            for movement in plan.moves:
                np.testing.assert_allclose(last, movement.start, atol=1e-10)
                self.assertTrue(np.all(1.875*abs(movement.end-last)/movement.duration <= VELOCITY))
                self.assertTrue(np.all(5.78*abs(movement.end-last)/movement.duration**2 <= 4.0001))
                last = movement.end


class RigidBody(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.client = pb.connect(pb.DIRECT)

    @classmethod
    def tearDownClass(cls):
        pb.disconnect(cls.client)

    def test_fk_and_axes_against_bullet(self):
        pb.resetSimulation()
        robot = load_arm(route(generate(2)).initial)
        for i in range(6):
            joint = pb.getJointInfo(robot, i)
            self.assertEqual(tuple(joint[13]), tuple(AXES[i]))
            self.assertEqual((joint[8], joint[9]), (LOW[i], HIGH[i]))
        for q in np.random.default_rng(18).uniform(LOW+.01, HIGH-.01, (48, 6)):
            for i, x in enumerate(q):
                pb.resetJointState(robot, i, x)
            state = pb.getLinkState(robot, 5, computeForwardKinematics=True)
            frame = np.array(pb.getMatrixFromQuaternion(state[5])).reshape((3, 3))
            x, r = fk(q)
            np.testing.assert_allclose(state[4]-TOOL*frame[:, 2], x, rtol=0., atol=2e-7)
            np.testing.assert_allclose(frame, r, rtol=0., atol=6e-7)

    def test_dynamic_clearance_box_and_cylinder(self):
        for seed in [1, 2]:
            result = simulate(route(generate(seed)))
            self.assertEqual(result["event"], "placed")
            self.assertTrue(result["stable"])
            self.assertEqual(result["collisions"], "")

    def test_pads_never_trigger_without_valid_target(self):
        for fault in ("wrong", "no_contact"):
            result = simulate(route(generate(2)), fault)
            self.assertTrue(result["expected"])
            self.assertFalse(result["liftEnabled"])

    def test_cancel_with_and_without_gear(self):
        plan = route(generate(2))
        original = simulate(plan, "cancel", sync=False)
        corrected = simulate(plan, "cancel")
        self.assertGreater(original["pauseDriftMm"], 3.)
        self.assertEqual(corrected["event"], "held")
        self.assertLess(corrected["pauseDriftMm"], 3.)

    def test_force_drop_measured(self):
        result = simulate(route(generate(1)), "weak")
        self.assertEqual(result["event"], "slip")
        self.assertLess(result["minFrictionRatio"], 1.)
        self.assertTrue(result["landedAfterSlip"])


if __name__ == "__main__":
    unittest.main()
