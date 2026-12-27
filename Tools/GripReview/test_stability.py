import hashlib
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

import stability


class StabilityTests(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.log = Path(tmp.name) / "a.ndjson"
        self.labels = stability.fixture(self.log)
        self.windows = self.labels["windows"]

    def update(self, step, **changes):
        rows = [json.loads(r) for r in self.log.read_text().splitlines()]
        rows[step].update(changes)
        self.log.write_text("".join(json.dumps(r)+"\n" for r in rows))
        self.labels["sha256"] = hashlib.sha256(self.log.read_bytes()).hexdigest()

    def run_eval(self):
        return stability.evaluate(self.log, self.labels)["hands"]

    def test_separate_hands_and_detect_release(self):
        a, b = self.run_eval()
        self.assertEqual((a["windows"], a["unknown"], a["broken"], a["carry"]), (4, 1, 1, 2))
        self.assertEqual((a["openP95Ms"], a["late"]), (60, 0))
        self.assertEqual((b["avoid"], b["falseGrab"], b["openP95Ms"]), (1, 0, None))

    def test_initial_failure_is_not_a_release(self):
        self.update(2, owner=1)
        a, b = self.run_eval()
        self.assertEqual((a["carry"], a["missedAcquire"], a["broken"]), (2, 1, 1))
        self.assertEqual(b["falseGrab"], 1)

    def test_missing_tracking_invalidates_window_even_if_owner_retained(self):
        self.update(4, trackedLeft=False, scorePaused=True)
        a, b = self.run_eval()
        self.assertEqual((a["carry"], a["unscorable"], b["avoid"]), (1, 1, 1))

    def test_open_without_prior_hold_not_counted(self):
        self.update(7, owner=-1)
        self.assertEqual(self.run_eval()[0]["unscorable"], 1)

    def test_no_release_is_not_zero_latency(self):
        for step in range(11, 15):
            self.update(step, owner=0)
        a = self.run_eval()[0]
        self.assertEqual((a["open"], a["neverReleased"], a["late"], a["openP95Ms"]), (1, 1, 1, None))
        self.update(14, owner=-1)
        self.assertEqual(self.run_eval()[0]["late"], 0)
        self.update(14, observedAt=.281)
        self.assertEqual(self.run_eval()[0]["late"], 1)

    def test_no_estimation_across_epoch_or_bad_clock(self):
        self.update(10, epoch=2)
        self.update(18, observedAt=0)
        a = self.run_eval()[0]
        self.assertEqual((a["open"], a["unscorable"]), (0, 2))

    def test_overlap_refused(self):
        self.windows[0]["end"] = 8
        with self.assertRaises(ValueError):
            self.run_eval()

    def test_wrong_digest_attribution_or_mixed_policy_rejected(self):
        self.labels["labels"] = "observer"
        with self.assertRaises(ValueError):
            self.run_eval()
        self.labels["labels"] = "synthetic"
        self.labels["sha256"] = "0"*64
        with self.assertRaises(ValueError):
            self.run_eval()
        self.update(4, gripPolicy="baseline")
        with self.assertRaises(ValueError):
            self.run_eval()
        self.update(4, gripPolicy=None)
        with self.assertRaises(ValueError):
            self.run_eval()


if __name__ == "__main__":
    unittest.main()
