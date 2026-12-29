import json
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from report import report


def line(action, t, mode="Mouse", key="x", **metrics):
    row = dict(schema="goose-cove/1", action=action, round=key, input=mode, seed=42,
               seconds=t, groups=0, slots=0, stores=0, undos=0, attempts=0, hints=0, interruptions=0)
    return json.dumps({**row, **metrics})


class EventTests(unittest.TestCase):
    def test_first_action_and_win_not_reset_time(self):
        win = dict(groups=6, stores=18, attempts=18)
        result, = report([line("start", 0), line("Stored", 1, stores=1, slots=1, attempts=1),
                          line("Won", 35, **win), line("round_end", 50, **win)])
        self.assertEqual((result["outcome"], result["first_attempt_s"], result["elapsed_s"]), ("won", 1, 35))

    def test_separate_attempts_and_losses(self):
        result = list(report([line("start", 0), line("round_end", 1),
                              line("start", 0, "PinchPractice", "y"),
                              line("held", 1, "PinchPractice", "y", attempts=1),
                              line("tracking_lost", 2, "PinchPractice", "y", attempts=1, interruptions=1),
                              line("auto_return", 2, "PinchPractice", "y", attempts=1, interruptions=1)]))
        self.assertIsNone(result[0]["first_attempt_s"])
        self.assertEqual(result[0]["outcome"], "reset")
        self.assertEqual(result[1]["outcome"], "unfinished")
        self.assertEqual(result[1]["auto_return"], 1)
        self.assertEqual(result[1]["tracking_lost"], 1)

    def test_reject_changed_source_clock_or_count(self):
        for event in [line("held", 1, "ExternalHold"), line("Won", 1),
                      line("Stored", .5), line("Stored", 2, slots=1)]:
            with self.assertRaises(ValueError):
                list(report([line("start", 1), event]))
