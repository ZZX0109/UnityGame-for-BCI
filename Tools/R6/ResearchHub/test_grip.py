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
