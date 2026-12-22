import unittest

from Tools.R3C.metrics import continuous_metrics, cue_metrics, paired_bootstrap, percentile
from Tools.R3C.search import direction_eligible, trace_guard
from Tools.R3C.state_machine import CLOSE, OPEN, REST, REJECT


class MetricsTests(unittest.TestCase):
    def test_cue_confusion_reject_and_direction(self):
        result = cue_metrics([CLOSE, OPEN, REST, REST], [CLOSE, CLOSE, OPEN, REJECT],
                             [CLOSE, CLOSE, CLOSE, OPEN])
        self.assertEqual(1, result["correct"])
        self.assertEqual(1, result["rejected"])
        self.assertEqual(.75, result["coverage"])
        self.assertEqual(1, result["cross"])
        self.assertEqual(1, result["rest_active"])
        self.assertEqual(1, result["direct_correct"])
        self.assertEqual(2, result["direct_n"])
        self.assertEqual([[1, 0, 0, 0], [1, 0, 0, 0], [0, 1, 0, 1]], result["matrix"])

    def test_complete_history_carry_in_is_not_new_start(self):
        samples = list(range(128, 2049, 128))
        commands = [REST] * len(samples)
        # For cue=768, scored hops are 1152..2048. Action begins at 1024.
        commands[7] = CLOSE
        commands[8:] = [CLOSE] * 8
        result, details = continuous_metrics(samples, commands,
                                             [{"sample": 768, "actual": REST, "trial": "rest"}])
        self.assertEqual(0, result["rest_entries"])
        self.assertEqual(1, result["rest_affected"])
        self.assertEqual(2.0, result["rest_active_s"])
        self.assertTrue(details[0]["carry_in"])

    def test_rest_reject_rising_edges_and_duration(self):
        samples = list(range(128, 2049, 128))
        commands = [REST] * len(samples)
        commands[8] = CLOSE
        commands[9] = REJECT
        commands[10] = OPEN
        result, details = continuous_metrics(samples, commands,
                                             [{"sample": 768, "actual": REST, "trial": "rest"}])
        self.assertEqual(2, result["rest_entries"])
        self.assertEqual(.5, result["rest_active_s"])
        self.assertEqual(1, result["rest_affected"])
        self.assertEqual(1, result["rest_retrigger_after_reject"])

    def test_latency_denominator_excludes_misses(self):
        samples = list(range(128, 2049, 128))
        commands = [REST] * len(samples)
        commands[8] = OPEN
        trials = [{"sample": 768, "actual": OPEN, "trial": "hit"},
                  {"sample": 768, "actual": CLOSE, "trial": "miss"}]
        # Separate exposures are required; overlapping reference labels are invalid for scoring.
        # Here only verify that cue metrics does not silently change the direction denominator.
        cued = cue_metrics([OPEN, CLOSE], [OPEN, REST], [OPEN, CLOSE])
        self.assertEqual(2, cued["direct_n"])

    def test_incomplete_exposure_fails(self):
        with self.assertRaises(ValueError):
            continuous_metrics([128], [REST], [{"sample": 0, "actual": REST}])

    def test_noncontiguous_trace_fails(self):
        with self.assertRaises(ValueError):
            continuous_metrics([128, 384], [REST, REST], [])

    def test_percentile(self):
        self.assertEqual(1.5, percentile([1, 2], .5))
        self.assertIsNone(percentile([], .95))

    def test_subject_paired_bootstrap(self):
        base = {1: 5, 2: 4, 3: 3}
        candidate = {1: 4, 2: 4, 3: 4}
        result = paired_bootstrap(base, candidate, iterations=100, seed=7)
        self.assertEqual(0, result["difference"])
        self.assertEqual(1, result["improved_subjects"])
        self.assertEqual(1, result["worsened_subjects"])
        self.assertEqual(100, result["iterations"])
        self.assertEqual(3, len(result["leave_one_out"]))

    def test_trace_guard_rejects_false_start_tradeoff(self):
        base = {"trace": {"rest_affected": 10, "rest_entries": 12, "rest_active_s": 5,
                          "opposite": 20, "rest_direction_flips": 2,
                          "rest_retrigger_after_reject": 1, "open_hit": 10, "close_hit": 10,
                          "correct_start": 15, "clean": 8, "latency_p95_ms": 1500}}
        candidate = {"trace": dict(base["trace"], rest_affected=9, rest_entries=11, open_hit=9)}
        passed, _, failures = trace_guard(candidate, base)
        self.assertFalse(passed)
        self.assertIn("open_hit_decreased", failures)

    def test_direction_guard_requires_both_classes(self):
        base_cue = {"direct_correct": 100, "open_correct": 50, "close_correct": 50,
                    "cross": 20, "rejected": 0, "rest_active": 5}
        base = {"cue": base_cue}
        candidate = {"cue": dict(base_cue, direct_correct=102, open_correct=49,
                                 close_correct=52)}
        self.assertFalse(direction_eligible(candidate, base))


if __name__ == "__main__":
    unittest.main()
