import json
import unittest
from unittest.mock import mock_open, patch

import grip


class GripTests(unittest.TestCase):
    def test_demo(self):
        report = grip.analyze(grip.demo_frames())
        self.assertEqual(report["summary"]["max_penetration_mm"], 4)
        events = [e["reason"] for e in report["events"]]
        self.assertEqual(events.count("slip_over_8mm"), 1)
        self.assertIn("unexpected_release", events)
        self.assertIn("penetration_over_3mm", events)
        json.dumps(report, allow_nan=False)

    def test_r6_nested(self):
        r = grip.analyze([dict(sample_ms=1, state=dict(palm=dict(
            contacts={"thumb": {}, "index": {}}, slip=.008, phase="hold")))])
        self.assertEqual(r["series"][0]["contacts"], 2)
        self.assertEqual(r["series"][0]["slip_mm"], 8)
        self.assertIsNone(r["series"][0]["penetration_mm"])
        self.assertFalse(r["events"])

    def test_tracking(self):
        r = grip.analyze([dict(sample_ms=0, state=dict(peak_m=.0031, contacts={},
                          contact_map={"5": {"penetration_m": .0031}}))])
        self.assertAlmostEqual(r["summary"]["max_penetration_mm"], 3.1)
        self.assertEqual(r["series"][0]["contacts"], 1)

    def test_release_and_missing(self):
        frames = [dict(ms=20, state={"contacts": [{"gap": -.0001}]}),
                  dict(ms=40, state={"contacts": [], "phase": "release"}),
                  dict(ms=60, state={"contacts": {"x": {}}}),
                  dict(ms=80, state={}), dict(ms=100, state={"contacts": []})]
        r = grip.analyze(frames)
        self.assertEqual(r["summary"]["missing"]["contacts"], 1)
        self.assertIsNone(r["summary"]["max_slip_mm"])
        self.assertEqual(r["events"], [])

    def test_no_stale_stop(self):
        frame = dict(ms=100, state={"contacts": [{}], "slip": .01},
                     valid=False, reason="tracking_or_support", event="STOP")
        r = grip.analyze([frame])
        self.assertIsNone(r["series"][0]["contacts"])
        self.assertEqual(r["events"], [{"t_ms":100, "reason":"tracking_or_support"}])
        with self.assertRaises(ValueError):
            grip.analyze([frame, dict(ms=120)])

    def test_jsonl(self):
        with patch("pathlib.Path.open", mock_open(read_data='{"sample_ms":0}\n{"sample_ms":4}')):
            rows = grip.read_jsonl("trial.jsonl")
        self.assertEqual(grip.analyze(rows)["summary"]["duration_ms"], 4)
        for bad in [[], rows[::-1], [rows[0], rows[0]], [dict(ms=0, trial_id="a"), dict(ms=5, trial_id="b")]]:
            with self.assertRaises(ValueError):
                grip.analyze(bad)


class EpisodeTests(unittest.TestCase):
    @staticmethod
    def collect(frames, kind, **options):
        result = grip.analyze(frames, **options)
        episodes = [e for e in result["episodes"] if e["reason"] == kind]
        finding = next(f for f in result["findings"] if f["reason"] == kind)
        return episodes, finding

    def test_measured_duration_and_first_peak(self):
        frames = [
            dict(ms=ms, state={"slip_mm": value, "contacts": 2})
            for ms, value in [(0, 8), (10, 8.01), (26, 9), (50, 9), (70, 8), (90, 8.1)]
        ]
        runs, total = self.collect(frames, "slip_over_8mm")
        self.assertEqual(total["episodes"], 2)
        self.assertEqual(total["sustained"], 1)
        self.assertEqual(total["total_ms"], 40)
        self.assertEqual(total["longest_ms"], 40)
        self.assertEqual((total["peak_mm"], total["peak_ms"]), (9, 26))
        self.assertEqual((runs[0]["start_ms"], runs[0]["end_ms"]), (10, 50))
        self.assertEqual(runs[0]["ended_by"], "cleared")
        self.assertEqual(runs[1]["duration_ms"], 0)
        self.assertFalse(runs[1]["sustained"])

    def test_sampling_frequency(self):
        for step, count in [(5, 25), (10, 13), (20, 7), (40, 4)]:
            rows = [dict(ms=t, state={"peak_m": .004}) for t in range(0, 121, step)]
            runs, total = self.collect(rows, "penetration_over_3mm", sustained_ms=120)
            self.assertEqual(runs[0]["samples"], count)
            self.assertEqual((total["sustained"], total["total_ms"]), (1, 120))

    def test_per_metric_missing_values(self):
        frames = [
            dict(ms=ms, state={"peak_m": value, "slip_mm": 12})
            for ms, value in [(0, .004), (10, None), (50, .005), (60, .003)]
        ]
        r = grip.analyze(frames)
        self.assertEqual([e["duration_ms"] for e in r["episodes"]], [60, 0, 0])
        self.assertEqual(r["episodes"][1]["ended_by"], "missing")
        self.assertIsNone(r["findings"][2]["total_ms"])
        self.assertEqual(r["summary"]["missing"]["penetration_mm"], 1)

    def test_boundary_restarts_metrics_without_inventing_contact_loss(self):
        frames = [
            dict(ms=ms, object_id=obj, sample_index=idx, state={"peak_m": .004, "contacts": n})
            for ms, obj, idx, n in [(0, "a", 1, 2), (60, "a", 2, 2), (121, "a", 3, 0),
                                    (141, "a", 4, 2), (161, "a", 6, 0),
                                    (181, "a", 7, 2), (201, "b", 8, 0)]
        ]
        runs, total = self.collect(frames, "penetration_over_3mm")
        self.assertEqual([e["ended_by"] for e in runs],
                         ["sample_gap", "sample_gap", "object_change", "trace_end"])
        self.assertEqual(total["total_ms"], 100)
        self.assertEqual(total["sustained"], 1)
        self.assertFalse(self.collect(frames, "contact_lost")[0])

    def test_contact_loss_does_not_restart_without_contact(self):
        frames = [dict(ms=i*20, state={"contacts": n, "table": False}, action="hold")
                  for i, n in enumerate([0, 2, 0, 0, 0, None, 0, 3, 0, 1])]
        runs, total = self.collect(frames, "contact_lost")
        self.assertEqual([r["duration_ms"] for r in runs], [40, 0])
        self.assertEqual([r["lost_contacts"] for r in runs], [2, 3])
        self.assertEqual(total["max_lost_contacts"], 3)
        self.assertEqual(runs[0]["ended_by"], "missing")
        self.assertEqual([r["t_ms"] for r in grip.analyze(frames)["events"]
                          if r["reason"] == "unexpected_release"], [40, 160])

    def test_explicit_release_then_separation_then_rearm(self):
        for command in (dict(action="open"), dict(accepted_action="rest_release"),
                        dict(stage="place"), dict(event="released")):
            frames = [
                dict(ms=0, state={"contacts": 2, "slip_mm": 9}),
                dict(ms=20, state={"contacts": 1, "slip_mm": 10}, **command),
                dict(ms=40, state={"contacts": 0, "slip_mm": 10}),
                dict(ms=60, state={"contacts": 2, "phase": "hold"}),
                dict(ms=80, state={"contacts": 0}),
            ]
            runs, _ = self.collect(frames, "contact_lost")
            self.assertEqual([r["start_ms"] for r in runs], [80])
            slip, _ = self.collect(frames, "slip_over_8mm")
            self.assertEqual(slip[0]["ended_by"], "release")
            self.assertEqual(slip[0]["peak_mm"], 9)
            self.assertEqual(grip.analyze(frames)["summary"]["max_slip_mm"], 10)

    def test_invalid_sample_breaks_all_observations(self):
        frames = [dict(ms=i*20, valid=i != 1,
                       state={"contacts": 2 if not i else 0, "peak_m": .004})
                  for i in range(3)]
        runs, _ = self.collect(frames, "penetration_over_3mm")
        self.assertEqual([e["duration_ms"] for e in runs], [0, 0])
        self.assertFalse(self.collect(frames, "contact_lost")[0])

    def test_delayed_release_survives_stale_hold_and_gap(self):
        # Old hold telemetry can persist until fingers actually separate.
        for middle in (
            [dict(ms=40, state={"contacts": 1, "phase": "hold"})],
            [dict(ms=40, state={"contacts": 1}, action="hold")],
            [dict(ms=100, state={"contacts": 1})],
            [dict(ms=40, sample_index=3, state={"contacts": 1})],
            [dict(ms=40, valid=False), dict(ms=60, state={"contacts": 1})],
        ):
            with self.subTest(middle=middle):
                end = middle[-1]
                frames = [
                    dict(ms=0, state={"contacts": 3, "phase": "hold"}),
                    dict(ms=20, state={"contacts": 2}, action="open"),
                    *middle,
                    dict(ms=end["ms"]+20, sample_index=end.get("sample_index", 1+len(middle))+1,
                         action="hold", state={"contacts": 0, "table": False}),
                ]
                result = grip.analyze(frames)
                self.assertEqual(result["episodes"], [])
                self.assertTrue(all(e["reason"] == "sample_gap" for e in result["events"]))

    def test_recontact_after_release_without_controller_tags(self):
        frames = [dict(ms=i*20, state={"contacts": n, "table": False})
                  for i, n in enumerate([3, 2, 0, 0, 2, 0])]
        frames[1]["action"] = "open"
        frames[-1]["action"] = "hold"
        result = grip.analyze(frames)
        self.assertEqual(result["events"], [
            dict(t_ms=100, reason="contact_lost"),
            dict(t_ms=100, reason="unexpected_release"),
        ])
        self.assertEqual(result["episodes"][0]["lost_contacts"], 2)

    def test_missing_object_tag_does_not_prove_object_change(self):
        frames = [dict(ms=0, object_id="cup", action="release", state={"contacts": 2}),
                  dict(ms=20, state={}),
                  dict(ms=40, object_id="cup", state={"contacts": 1}),
                  dict(ms=60, object_id="cup", state={"contacts": 0})]
        self.assertFalse(grip.analyze(frames)["episodes"])

    def test_release_does_not_mask_explicit_regrasp_or_other_object(self):
        for fresh in (dict(accepted_action="close"), dict(action="grip"),
                      dict(event="regrasp"), dict(object_id="pen")):
            with self.subTest(fresh=fresh):
                frames = [
                    dict(ms=0, object_id="key", state={"contacts": 2}, action="open"),
                    dict(ms=20, state={"contacts": 2}, **{"object_id": "key", **fresh}),
                    dict(ms=40, state={"contacts": 0}, object_id=fresh.get("object_id", "key")),
                ]
                runs, _ = self.collect(frames, "contact_lost")
                self.assertEqual([r["start_ms"] for r in runs], [40])

    def test_threshold_input_validation(self):
        for key in ("max_gap_ms", "sustained_ms"):
            for bad in (True, 0, -1, float("inf"), float("nan")):
                with self.assertRaises(ValueError):
                    grip.analyze([dict(ms=0)], **{key: bad})

    def test_fixed_example_trace(self):
        r = grip.analyze(grip.demo_frames())
        self.assertEqual([(e["reason"], e["duration_ms"], e["peak_mm"])
                          for e in r["episodes"]],
                         [("penetration_over_3mm", 40, 4),
                          ("slip_over_8mm", 60, 10),
                          ("contact_lost", 280, None)])
