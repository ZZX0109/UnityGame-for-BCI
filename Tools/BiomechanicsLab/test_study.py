"""Regression fixtures only. No device drivers or participant files."""

from contextlib import redirect_stdout, redirect_stderr
from copy import deepcopy
import importlib.util
import io
import json
from math import radians
from pathlib import Path
import tempfile
import unittest

HAS_NUMPY = importlib.util.find_spec("numpy") is not None
if HAS_NUMPY:
    from comparison import compare
    from cue_review import activations, compare_sessions, cost, gaze_baseline, review_phase, score
    from design_tasks import Arm, Profile, seat_map, target_matrix, geometry_check
    from fit_replay import fit_geometry, lower_demo, pinch_replay, posture, try_on
    from hand_evidence import dimensions, finger_identity, wrist_benchmark
    from sync_trials import synchronize
    from synthetic_study import fixtures, session
    from study import main
    from test_motion import frame


@unittest.skipUnless(HAS_NUMPY, "study requires NumPy")
class Clock(unittest.TestCase):
    def setUp(self):
        self.s = session("S1", "attempt", "train", 123)
        self.stream = self.s["streams"]["emg"]

    def test_drift_and_validation_pulse(self):
        status, rows = synchronize(self.s)
        self.assertTrue(status["accepted"])
        self.assertEqual(len(rows), self.s["windows"])
        self.assertAlmostEqual(status["streams"]["emg"]["offset_s"], -0.19)
        self.assertAlmostEqual(status["streams"]["emg"]["drift_ppm"], 35)
        self.stream["events"][-1][1] += 0.02
        result, rows = synchronize(self.s)
        self.assertIsNone(rows)
        self.assertIn("sync_error", result["streams"]["emg"]["rejected"])
        self.assertAlmostEqual(result["streams"]["emg"]["drift_ppm"], 35)

    def test_gap_and_bad_signal_rejection(self):
        self.stream["packets"].pop(72)
        status, rows = synchronize(self.s)
        self.assertIsNone(rows[72][2])
        self.assertAlmostEqual(status["streams"]["emg"]["missing_fraction"], 1 / len(rows))
        self.assertEqual(status["complete_windows"], len(rows) - 1)
        self.stream["packets"][72][-1] = None
        self.stream["packets"][73][-1] = None
        status, rows = synchronize(self.s)
        self.assertIsNone(rows)
        self.assertIn("longest_gap_windows", status["streams"]["emg"]["rejected"])

    def test_mismatch_duplicates_and_sequence_failures(self):
        for change in ({"side": 1}, {"session": "foreign"}, {"kind": "gaze"}):
            clone = deepcopy(self.s)
            clone["streams"]["eeg"].update(change)
            self.assertIsNone(synchronize(clone)[1])
        for column, value in enumerate((5, 0.0, -0.01, 0.1, float("nan"))):
            clone = deepcopy(self.s)
            clone["streams"]["gaze"]["packets"][6][column] = value
            self.assertIsNone(synchronize(clone)[1])

    def test_reject_stale_feedback_or_drift(self):
        self.stream["packets"][5][3] = 1.1
        self.assertIn("feedback_ms", synchronize(self.s)[0]["streams"]["emg"]["rejected"])
        for trigger in self.stream["events"]:
            trigger[1] *= 1.001
        self.assertIn("drift", synchronize(self.s)[0]["streams"]["emg"]["rejected"])


@unittest.skipUnless(HAS_NUMPY, "study requires NumPy")
class Evaluation(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.doc = fixtures()

    def test_no_test_tuning_or_false_budget_bypass(self):
        pair = deepcopy(self.doc["sessions"][:2])
        baseline = compare_sessions(pair)["people"][0]
        for i in (1, 2, 8, 9):
            pair[1]["streams"]["eeg"]["packets"][i][-1] = 1.0
        other = compare_sessions(pair)
        changed = other["people"][0]
        for name, method in baseline["methods"].items():
            self.assertEqual(method["threshold"], changed["methods"][name]["threshold"])
        self.assertEqual(changed["methods"]["eeg_only"]["false_per_min"], 2.0)
        self.assertIsNone(changed["paired_recall_delta"])
        self.assertIsNone(other["groups"][0]["mean_delta"])

    def test_first_event_and_denominators(self):
        events = activations([1, 1, 1, -1, -1, 0, -1, -1], 0.5)
        self.assertEqual(events, [(1, 0.2), (-1, 0.8)])
        data = [
            ("rest", "rest", ([0.0] * 600,)),
            ("close", "close", ([-0.8, -0.8, 0, 0.8, 0.8],)),
            ("open", "open", ([-0.8, -0.8],)),
            ("miss", "open", ([0.0, 0.0],)),
            ("look", "look", ([0.0, 0.0],)),
            ("bad", "close", None),
        ]
        r = score(data, 0, 0.5)
        self.assertEqual(r["recall"], {"open": 0.5, "close": 0.0})
        self.assertEqual(r["reversed"], ["close"])
        self.assertEqual(r["invalid"], ["bad"])
        self.assertEqual(r["rejected"], ["miss"])
        self.assertEqual(r["latency_p95_s"], 0.2)

    def test_day_leakage_and_clock_exclusion(self):
        pair = deepcopy(self.doc["sessions"][:2])
        pair[1]["day"] = pair[0]["day"]
        with self.assertRaises(ValueError):
            compare_sessions(pair)
        pair[1]["streams"]["motion"]["side"] = 1
        result = compare_sessions(pair)
        self.assertEqual(result["people"], [])
        self.assertEqual(len(result["excluded"]), 1)

    def test_missing_cues_and_nonconsecutive_trials(self):
        pair = deepcopy(self.doc["sessions"][:2])
        pair[1]["trials"][2]["start"] += 1
        with self.assertRaises(ValueError):
            compare_sessions(pair)

    def test_gaze_and_stage_source_guards(self):
        data = deepcopy(self.doc["gaze"])
        self.assertEqual(gaze_baseline(data)[0]["lost"], 1)
        data[0]["source"] = "head"
        with self.assertRaises(ValueError):
            gaze_baseline(data)
        rows = deepcopy(self.doc["phases"])
        self.assertEqual(
            [review_phase(r)["state"] for r in rows],
            ["emg_without_motion", "unknown", "motion_after_command", "motion_seen"],
        )
        rows[2]["movement"]["source"] = "command"
        with self.assertRaises(ValueError):
            review_phase(rows[2])

    def test_cost_intersection_only(self):
        rows = deepcopy(self.doc["costs"])
        result = cost(rows)
        self.assertEqual(result[2]["paired"], 2)
        self.assertEqual(result[2]["extra_hits"], 1)
        rows[2]["batch"] = "other"
        result = cost(rows)
        self.assertIsNone(next(r for r in result if r["method"] == "plus_eeg")["extra_hits"])

    def test_unseen_hand_and_independent_reference(self):
        rows = deepcopy(self.doc["wrist"])
        out = wrist_benchmark(rows)[0]
        self.assertEqual((out["train"], out["test"]), (40, 15))
        self.assertIsNone(out["per_finger_prediction"])
        self.assertEqual(out["excluded"][0]["id"], "W55")
        for field in ("shape", "object"):
            clone = deepcopy(rows)
            clone[-1][field] = rows[0][field]
            with self.assertRaises(ValueError):
                wrist_benchmark(clone)
        for change in ({"instrument": "emg"}, {"side": 1}, {"t_s": 0.6}, {"independent": False}):
            clone = deepcopy(rows)
            clone[0]["reference"].update(change)
            with self.assertRaises(ValueError):
                wrist_benchmark(clone)

    def test_finger_controls_and_unseen_people(self):
        prompts = deepcopy(self.doc["prompts"])
        for row in prompts:
            row["visual_only"] = row["imagery"]
        result = finger_identity(prompts)
        self.assertFalse(result["control_enabled"])
        for row in result["subjects"]:
            self.assertLessEqual(row["delta_vs_best_control_ci95"][1], 0.0)
        prompts[-1].update(subject=prompts[0]["subject"], prompt_id=100)
        with self.assertRaises(ValueError):
            finger_identity(prompts)


@unittest.skipUnless(HAS_NUMPY, "study requires NumPy")
class Design(unittest.TestCase):
    def test_pairwise_support_reversal_and_unknown_target(self):
        arm = Arm()
        rows = target_matrix(arm, [[0.26, 0.0], [0.28, 0.0]], [0.4, 0.8], [10.0, 26.0], 0.5)
        self.assertEqual(rows[0]["pairs"][0]["lower_abs_torque_fraction"], 0.8)
        self.assertTrue(rows[1]["pairs"][0]["observed_reversal"])
        self.assertIsNone(rows[1]["pairs"][0]["lower_abs_torque_fraction"])
        self.assertIsNone(rows[2]["required_nm"])
        with self.assertRaises(ValueError):
            target_matrix(arm, [[0.26, 0.0]], [-1, 0.8], [10.0], 0.5)

    def test_bilateral_seated_targets(self):
        seat = fixtures()["seats"][0]
        seat["selected"] = {"1": {"cup1": False, "cup3": False}}
        result = seat_map(Profile(), seat)
        self.assertEqual(len(result), 10)
        rows = {r["name"]: r for r in result if r["side"] == 1}
        self.assertTrue(rows["cup1"]["missed"])
        self.assertEqual(rows["cup3"]["state"], "outside_radius")
        self.assertIsNone(rows["cup3"]["missed"])
        self.assertTrue(rows["cup3"]["fallback_m"])
        seat["parked"] = False
        with self.assertRaises(ValueError):
            seat_map(Profile(), seat)

    def test_geometry_and_independent_visual_scale(self):
        master = try_on()["masters"][0]
        avatar = dict(
            origin="synthetic",
            side=1,
            shape="wide",
            lengths_mm=[58, 71, 80, 71, 55],
            width_mm=88,
            wrist_mm=67,
        )
        before = fit_geometry(master, avatar)
        avatar["render_scale"] = 0.1
        self.assertEqual(fit_geometry(master, avatar), before)
        self.assertEqual(len(before), 24)
        self.assertTrue(sum(r["interference"] for r in dimensions(before)) > 0)
        self.assertEqual(len(dimensions([before[0], dict(before[0], source="photo_estimate")])), 2)
        self.assertTrue(dimensions([dict(before[0], repeat_extent_mm=99.0)])[0]["review"])
        with self.assertRaises(ValueError):
            dimensions([before[0], before[0]])

    def test_contact_and_command_separation(self):
        self.assertFalse(pinch_replay("glove_proxy", False, False, 0)["success"])
        self.assertTrue(pinch_replay("independent", False, False, 0)["success"])
        self.assertIsNone(pinch_replay("independent", False, False, 0, "spread")["success"])

    def test_singular_limit_and_damped_error(self):
        arm = Arm()
        self.assertLess(max(s["damped_error_m"] for s in geometry_check(arm)), 1e-5)
        with self.assertRaises(ValueError):
            arm.damped_step(radians(145), -0.1, 0)
        with self.assertRaises(ValueError):
            Arm(length_m=1e-8).damped_step(0, 0.1, 0.1, 0)

    def test_interface_retains_current_without_evidence(self):
        from interface_review import template, decide

        plan = template()
        self.assertEqual(decide(plan)["recommendation"], "keep_current")
        plan["requested"] = ["multi_node"]
        plan["baseline"] = dict(
            scope="offline",
            replay="same",
            deployment_h=1.0,
            latency_ms=[5.0] * 20,
            fault_recovery_ms={"timeout": 28.0},
            demonstrated=[],
        )
        self.assertEqual(decide(plan)["recommendation"], "keep_current")
        plan["ros2"] = dict(plan["baseline"], demonstrated=["multi_node"], deployment_h=3.0)
        self.assertEqual(decide(plan)["recommendation"], "review_simulator")
        self.assertFalse(decide(plan)["control_enabled"])
        for changes in (
            dict(replay="other"),
            dict(latency_ms=[8.0] * 20),
            dict(deployment_h=7.0),
            dict(fault_recovery_ms={"timeout": None}),
            dict(fault_recovery_ms={"timeout": 30.0}),
            dict(demonstrated=[]),
        ):
            alt = dict(plan, ros2=dict(plan["ros2"], **changes))
            self.assertEqual(decide(alt)["recommendation"], "keep_current")
        with self.assertRaises(ValueError):
            decide(dict(plan, scope="hardware"))

    def test_lower_and_legacy_upper(self):
        for version in (4, 5, 6):
            source = frame(1, version=version)
            copy = posture(source)
            self.assertEqual(copy, source)
            self.assertIsNot(copy, source)
        for lower in lower_demo():
            self.assertIsNone(lower["ankle_m"])
            self.assertNotIn("gait", lower)
            lower["pelvis_m"][0] = 0.5
            with self.assertRaises(ValueError):
                posture(lower)

    @unittest.skipUnless(importlib.util.find_spec("mujoco"), "optional MuJoCo unavailable")
    def test_offline_bundle_and_cross_engine_contract(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "run"
            with redirect_stdout(io.StringIO()):
                main(["--out", str(path), "--physics"])
            result = json.loads((path / "study.json").read_text())
            self.assertIsNone(result["physics"]["paired"])
            self.assertFalse(result["control_enabled"])
            self.assertIn("跨引擎对照未测", (path / "index.html").read_text(encoding="utf-8"))
            sim = json.loads((path / "simulation.json").read_text())
            other = deepcopy(sim)
            other["engine"] = "Unity"  # synthetic adapter check only
            rows = other["pinch"][0]["samples"]
            for row in rows:
                row["pad_count"] = 0
            comparison = compare(sim, other)[0]
            self.assertIn("first_dual_contact_s", comparison["event_discrepancies"])
            self.assertIsNone(comparison["delta_first_contact_s"])
            other["pinch"].pop()
            self.assertIn("excluded", compare(sim, other)[0])
            with redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
                main(["--out", str(path)])


if __name__ == "__main__":
    unittest.main()
