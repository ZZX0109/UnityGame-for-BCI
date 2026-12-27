"""Integrity check counterexamples, standard library only."""
import json
from pathlib import Path
import unittest

from verify import validate

REPORT = Path(__file__).resolve().parents[3] / "Docs/R5Rehab12/IntentLab/summary.json"


class IntegrityTests(unittest.TestCase):
    def setUp(self):
        self.result = json.loads(REPORT.read_text(encoding="utf-8"))

    def test_reference(self):
        validate(self.result)

    def test_split_overlap(self):
        self.result["holdout"][0] = self.result["train"][0]
        with self.assertRaisesRegex(ValueError, "split"):
            validate(self.result)

    def test_removed_reject(self):
        self.result["continuous"]["raw"]["matrix"][1][3] -= 1
        with self.assertRaisesRegex(ValueError, "sample counts"):
            validate(self.result)

    def test_invalid_exposure(self):
        self.result["continuous"]["temperature"]["rest_ms"] = 0
        with self.assertRaisesRegex(ValueError, "denominator"):
            validate(self.result)

    def test_stopped_action(self):
        self.result["timing"]["stop_with_close"]["off"]["actions"] = 1
        with self.assertRaisesRegex(ValueError, "stop_with_close"):
            validate(self.result)

    def test_stale_session(self):
        self.result["timing"]["old_session"]["fixed50"]["outcomes"] = {"no_placement": 128}
        with self.assertRaisesRegex(ValueError, "old_session"):
            validate(self.result)

    def test_unknown_input(self):
        self.result["scope"] = "clinical"
        with self.assertRaisesRegex(ValueError, "provenance"):
            validate(self.result)

    def test_mismatched_labels(self):
        self.result["timing"]["idle_error"]["off"]["actions"] = 1
        with self.assertRaisesRegex(ValueError, "scoring label leak"):
            validate(self.result)

    def test_out_of_order(self):
        self.result["duration_study"]["extended_raw_grip_off"]["swapped_matches"] = 1
        with self.assertRaisesRegex(ValueError, "invalid evaluation"):
            validate(self.result)


if __name__ == "__main__":
    unittest.main()
