"""Offline fixtures only. No Unity process, recordings or peripherals."""
import copy
import importlib.util
import io
import json
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path

HAS_NUMPY = importlib.util.find_spec("numpy") is not None
if HAS_NUMPY:
    import numpy as np
    from arm_chain import CHANNELS, G, LIMITS, Profile, jacobian, load, pose, solve_position
    from arm_lab import demo, evaluate, from_unity, main, preview_demo, residual_summary
    from motion import checksum
    from muscle_drive import Calibration, Drive, MOMENT, emg_drive
    from test_motion import frame

ZERO = [0.] * 7


def short_trial(count=3):
    trial = demo()
    trial["frames"] = trial["frames"][:count]
    return trial


@unittest.skipUnless(HAS_NUMPY, "arm7 requires NumPy")
class Chain(unittest.TestCase):
    def test_lab_axes_and_mirror(self):
        p = Profile()
        q = np.radians([0, 0, 0, 90, 0, 0, 0])
        np.testing.assert_allclose(pose(p, 2, q)[0],
                                   [[0,0,0], [0,-.30,0], [.27,-.30,0], [.43,-.30,0]],
                                   atol=1e-12)
        q = np.radians([20, 30, 40, 55, 10, 15, -20])
        right = load(p, 2, q, q, -q, .3, 6)[0]
        left = load(p, 1, q, q, -q, .3, 6)[0]
        np.testing.assert_allclose(left["joints_m"], np.array(right["joints_m"]) * [1,1,-1])
        np.testing.assert_allclose(left["required_nm"], right["required_nm"])

    def test_tip_jacobian_and_ik(self):
        q = np.radians([30, 35, -20, 60, 10, 20, 12])
        p = Profile()
        joints, _, axes, origins = pose(p, 1, q)
        exact = jacobian(axes, origins, joints[-1])
        for j, delta in enumerate(1e-6 * np.eye(7)):
            numeric = (pose(p, 1, q+delta)[0][-1] - pose(p, 1, q-delta)[0][-1]) / 2e-6
            np.testing.assert_allclose(exact[:, j], numeric, atol=1e-8)
        solution = solve_position(p, 1, joints[-1], q + .1)
        self.assertTrue(solution["converged"])
        with self.assertRaises(ValueError):
            solve_position(p, 1, [2,0,0], ZERO)
        # At full extension, purely radial local error can be singular.
        self.assertFalse(solve_position(p, 1, [0,-.6,0], ZERO)["converged"])

    def test_analytic_static_torque_and_assist(self):
        p = Profile(support_cap_n=7)
        q = np.radians([0, 0, 0, 90, 0, 0, 0])
        row = load(p, 2, q, ZERO, ZERO, .5, 5.)[0]
        hand = .4*.08 + .5*.16
        elbow = 1.1*.27*.43 + .4*.35 + .5*.43
        self.assertAlmostEqual(row["required_nm"][5], hand*G)
        self.assertAlmostEqual(row["required_nm"][3], elbow*G - 5*.27*.8)
        self.assertEqual(row["design_support_n"], 7.)
        self.assertEqual(load(p, 2, ZERO, ZERO, ZERO, 0, 0)[0]["design_support_n"], 0)
        for n in np.arange(0, 7.1, .5):
            other = load(p, 2, q, ZERO, ZERO, .5, float(n))[0]
            self.assertLessEqual(np.linalg.norm(row["design_required_nm"]),
                                 np.linalg.norm(other["required_nm"])+1e-12)

    def test_limits_and_nonfinite(self):
        for kwargs in [dict(masses_kg=[1,0,1]), dict(lengths_m=[.25, .27, True]),
                       dict(strength_scale=[1]), dict(support_fraction=1.1)]:
            with self.assertRaises(ValueError):
                Profile(**kwargs)
        for q in ([float("nan")]*7, [0,0,0,-.01,0,0,0], ZERO[:-1]):
            with self.assertRaises(ValueError):
                pose(Profile(), 2, q)
        with self.assertRaises(ValueError):
            pose(Profile(), True, ZERO)

    @unittest.skipUnless(importlib.util.find_spec("mujoco"), "optional MuJoCo unavailable")
    def test_cross_engine_dynamic_trials(self):
        from arm_reference import check
        rng = np.random.default_rng(264)
        p = Profile(lengths_m=[.25,.23,.13], masses_kg=[1.4,1.0,.35], support_fraction=.7)
        for side in (1, 2):
            for payload in (0., .7):
                rows = []
                for i in range(32):
                    q = rng.uniform(*LIMITS.T)
                    dq, ddq = rng.normal(0, 2, (2, 7))
                    row = load(p, side, q, dq, ddq, payload, float(rng.uniform(0.,14.)))[0]
                    row.update(q_rad=q, dq_rad_s=dq, ddq_rad_s2=ddq)
                    rows.append(row)
                _, report = check(p, side, rows)
                self.assertLess(report["max_torque_error_nm"], 1e-8)
                rows[0]["required_nm"][3] += .001
                with self.assertRaises(ValueError):
                    check(p, side, rows)


@unittest.skipUnless(HAS_NUMPY, "arm7 requires NumPy")
class Muscle(unittest.TestCase):
    def test_lengths_velocity_and_passive(self):
        drive = Drive(Profile())
        q = LIMITS.mean(axis=1)
        length, _, isometric, passive = drive._hill(q, ZERO, 0.)
        other, speed, moving, _ = drive._hill(q, np.ones(7), 0.)
        moved = drive._hill(q+1e-6, ZERO, 0.)[0]
        np.testing.assert_allclose((length - moved)/1e-6, MOMENT, atol=1e-9)
        np.testing.assert_allclose(length, other)
        np.testing.assert_allclose(passive, 0.)
        self.assertTrue(np.all(moving[speed < 0] < isometric[speed < 0]))
        self.assertTrue(np.all(moving[speed > 0] > isometric[speed > 0]))
        self.assertTrue(np.all(drive._hill(q+.1, ZERO, 0.)[3][1::2] > 0.))

    def test_activation_fatigue_and_recovery(self):
        drive = Drive(Profile())
        drive.excitation = np.ones(14)
        for _ in range(100):
            drive._advance(.1)
        self.assertTrue(np.all(drive.activation > .99))
        tired = drive.fatigue.copy()
        self.assertTrue(np.all((tired > 0) & (tired < 1)))
        drive.excitation = np.zeros(14)
        for _ in range(100):
            drive._advance(.1)
        self.assertTrue(np.all(drive.fatigue < tired))

    def test_overload_visible(self):
        rows = evaluate(short_trial(), Profile(strength_scale=[.001]*7))["rows"]
        self.assertFalse(rows[0]["feasible"])
        self.assertFalse(rows[0]["balanced"])
        self.assertTrue(any(abs(v) > .05 for v in rows[0]["residual_nm"]))
        for m in rows[0]["muscles"]:
            self.assertTrue(0 <= m["activation"] <= 1)

    def test_causal_no_future_or_reference_leakage(self):
        doc = short_trial()
        baseline = evaluate(doc, Profile())
        doc["frames"][-1].update(support_n=0., reference_nm=[5]*7)
        other = evaluate(doc, Profile())
        self.assertEqual(baseline["rows"][:-1], other["rows"][:-1])
        self.assertNotEqual(baseline["rows"][-1], other["rows"][-1])
        doc["frames"][-1]["support_n"] = demo()["frames"][2]["support_n"]
        self.assertEqual(baseline, evaluate(doc, Profile()))

    def test_preview_comparison(self):
        p = Profile()
        bench = preview_demo(p, 2)
        baseline = evaluate(demo(), p)
        self.assertEqual(bench["comparison"]["causal"], residual_summary(baseline["rows"]))
        self.assertEqual(bench["balance_tolerance_nm"], baseline["balance_tolerance_nm"])
        self.assertLess(bench["comparison"]["preview"]["rms_nm"], 1e-10)
        for row, reference in zip(bench["rows"], baseline["rows"]):
            self.assertEqual(row["required_nm"], reference["required_nm"])
            for muscle in row["muscles"]:
                self.assertTrue(0 <= muscle["excitation"] <= 1)
        weak = preview_demo(Profile(strength_scale=[.01]*7), 1)
        self.assertGreater(weak["comparison"]["preview"]["max_abs_nm"], .05)


@unittest.skipUnless(HAS_NUMPY, "arm7 requires NumPy")
class Imports(unittest.TestCase):
    def setUp(self):
        root = tempfile.TemporaryDirectory()
        self.addCleanup(root.cleanup)
        self.folder = Path(root.name)
        self.cal = dict(side=2, electrode_site="test-location", weight=1.,
                        rest_uv=[10,10], reference_uv=[110,110])

    def test_emg_normalization_activation_and_privacy(self):
        doc = short_trial(2)
        doc["calibration"] = self.cal
        for frame_data, values in zip(doc["frames"], [[60,10], [0,120]]):
            frame_data["emg"] = dict(side=2, t_s=frame_data["t_s"], quality="ok",
                                     electrode_site="test-location", rms_uv=values)
        out = evaluate(doc, Profile())
        a, b = out["rows"]
        self.assertEqual(a["muscles"][6]["activation"], .5)
        self.assertEqual(b["muscles"][6]["activation"], .5)
        self.assertEqual(b["muscles"][6]["excitation"], 0.)
        self.assertTrue(b["emg_clipped"])
        self.assertNotIn("test-location", json.dumps(out))
        del doc["frames"][1]["emg"]
        with self.assertRaises(ValueError):
            evaluate(doc, Profile())

    def test_emg_window_and_mismatch(self):
        calibration = Calibration(**self.cal)
        sample = dict(side=2, t_s=1., quality="ok", electrode_site="test-location",
                      window_uv=[[70,20],[-50,-20]]*10, sample_hz=1000)
        levels, clipped = emg_drive(sample, calibration, 2, 1.)
        np.testing.assert_allclose(levels, [.5,.1])
        self.assertFalse(clipped)
        for changes in [dict(side=1), dict(t_s=.99), dict(electrode_site="other"),
                        dict(quality="bad"), dict(sample_hz=2000), dict(rms_uv=[10,10])]:
            with self.assertRaises(ValueError):
                emg_drive({**sample, **changes}, calibration, 2, 1.)

    def test_gaps_and_unknown_load(self):
        for changes in [dict(t_s=.2), dict(t_s=.0), dict(support_n=None),
                        dict(support_n=-1), dict(q_rad=[float("nan")]*7)]:
            doc = short_trial()
            doc["frames"][1].update(changes)
            with self.assertRaises(ValueError):
                evaluate(doc, Profile())

    def test_unity_synthetic_binding(self):
        trace = self.folder / "motion.ndjson"
        doc = short_trial(2)
        doc.update(geometry="fixed-base-lab-axes", clock="unity.timestampS")
        rows, doc["frames"] = [], []
        for i in [1,2]:
            row = frame(i, version=5)
            row.update(hasKinematicReferencePose=True, trunkMode=0, hasWristPosePrediction=False,
                       kinematicShoulderPositionBodyM=dict(x=.2,y=.3,z=0),
                       kinematicElbowPositionBodyM=dict(x=.2,y=0,z=0),
                       kinematicWristPositionBodyM=dict(x=.2,y=0,z=.27))
            for k in ("finalOutputAnglesRad", "jointVelocityRadS", "jointAccelerationRadS2"):
                for channel in CHANNELS:
                    row[k].setdefault(channel+"Rad", 0)
            rows.append(row)
            doc["frames"].append(dict(t_s=row["timestampS"], epoch=1, revision=i, support_n=0))
        def bind():
            trace.write_text("".join(json.dumps(r)+"\n" for r in rows), encoding="utf-8")
            trial = dict(copy.deepcopy(doc), motion_sha256=checksum(trace))
            from_unity(trial, trace, Profile())
            return evaluate(trial, Profile())
        np.testing.assert_allclose(bind()["rows"][1]["joints_m"][2], [.27,-.3,0])
        for changes in [dict(inputFrameStatus=2), dict(hasWristPosePrediction=True),
                        dict(kinematicShoulderPositionBodyM=dict(x=.2,y=.31,z=0),
                             kinematicElbowPositionBodyM=dict(x=.2,y=.01,z=0),
                             kinematicWristPositionBodyM=dict(x=.2,y=.01,z=.27)),
                        dict(kinematicWristPositionBodyM=dict(x=.2,y=0,z=.29)),
                        dict(revision=1), dict(trunkMode=1), dict(sourceId="other")]:
            old = rows[1]
            rows[1] = {**old, **changes}
            with self.assertRaises(ValueError):
                bind()
            rows[1] = old
        with self.assertRaises(ValueError):
            from_unity({**doc, "motion_sha256":"wrong"}, trace, Profile())

    def test_cli_no_overwrite_or_trial_preview(self):
        trial = self.folder / "trial.json"
        trial.write_text(json.dumps(short_trial()))
        dest = self.folder / "run"
        args = ["--trial", str(trial), "--out", str(dest)]
        with redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
            main(args+["--preview"])
        self.assertFalse(dest.exists())
        with redirect_stdout(io.StringIO()):
            main(args)
        self.assertEqual(json.loads((dest/"results.json").read_text())["trial_sha256"], checksum(trial))
        html = (dest/"index.html").read_text(encoding="utf-8")
        self.assertNotIn("__ARM_DATA__", html)
        self.assertNotIn(checksum(trial), html)
        self.assertIn('"model":"arm7/1"', html)
        with redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
            main(args)


if __name__ == "__main__":
    unittest.main()
