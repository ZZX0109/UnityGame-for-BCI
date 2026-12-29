from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from finger_feedback import fixture, replay


class FeedbackTests(unittest.TestCase):
    def test_fingers_and_feedback(self):
        data = fixture()
        no = replay(data)
        self.assertEqual(no["feedback"], [])
        rows = no["decision"]["summary"]
        self.assertEqual(len(rows), 10)
        self.assertEqual(sum(r["hits"] for r in rows), 38)
        self.assertEqual(sum(r["misses"] for r in rows), 2)
        self.assertEqual(sum(r["adjacent"] for r in rows), 1)
        self.assertEqual(sum(r["short"] for r in rows), 1)
        self.assertEqual(sum(r["repeats"] for r in rows), 1)
        self.assertTrue(all(r["latency_ms"] == 15 for r in rows))
        for visual, haptic in ((True, False), (False, True), (True, True)):
            result = replay(data, visual, haptic)
            self.assertEqual(result["decision"], no["decision"])
            self.assertTrue(result["feedback"])
            self.assertFalse(result["hardware_sent"])

    def test_cancel_and_unreleased_unknown(self):
        data = fixture()
        data["events"] = data["events"][:3]
        data["events"][-1]["event"] = "cancel"
        result = replay(data)["decision"]
        self.assertEqual(sum(r["unknown"] for r in result["summary"]), 2)
        self.assertTrue(all(r["latency_ms"] is None for r in result["summary"]))

    def test_invalid_sequence(self):
        for key, value in (("finger", 6), ("hand", "unknown"), ("ms", -1), ("event", "up")):
            data = fixture()
            data["events"][0][key] = value
            with self.assertRaises(ValueError):
                replay(data)
