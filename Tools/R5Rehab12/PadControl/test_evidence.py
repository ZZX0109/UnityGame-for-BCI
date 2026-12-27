"""Independent sample replay and negative tests for the saved experiment evidence."""

import unittest
from unittest.mock import patch

import pybullet as p

import report
from experiment import PRIMARY, TEST, base


class Evidence(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.prior = report.csv_rows(report.ARCHIVE)
        cls.replay = report.csv_rows(report.DOC / "archive.csv")
        cls.rows = report.csv_rows(report.DOC / "trials.csv")

    def test_independent_original_replay(self):
        # Original PadStudy.trial also runs any optional retry. Compare only its first result.
        client = p.connect(p.DIRECT)
        try:
            index = {
                (int(r["seed"]), r["mode"], r["condition"]): r for r in self.rows if r["arm"] == "original"
            }
            for seed in (TEST.start, TEST.stop - 1):
                for mode in base.GRASPS:
                    for condition in PRIMARY:
                        row = index[seed, mode, condition]
                        prior = base.trial(seed, mode, condition)
                        for key, value in prior.items():
                            if not key.startswith("retry"):
                                self.assertEqual(row[key], str(value))
        finally:
            p.disconnect(client)

    def check_rejection(self, items, error):
        # Patch only the CSV reader. No modification of the saved data or simulator.
        with (
            patch.object(report, "csv_rows", side_effect=[self.prior, self.replay, items]),
            self.assertRaisesRegex(ValueError, error),
        ):
            report.audit(report.DOC)

    def test_missing_attempt(self):
        self.check_rejection(self.rows[:-1], "attempt count")

    def test_duplicate_pair(self):
        self.check_rejection([self.rows[1], *self.rows[1:]], "missing or reordered trial")

    def test_forged_acceptance_after_abort(self):
        changed = self.rows.copy()
        i = next(i for i, row in enumerate(changed) if row["stop"])
        changed[i] = dict(changed[i], accepted="1")
        self.check_rejection(changed, "accepted after abort")

    def test_forged_release(self):
        changed = self.rows.copy()
        i = next(i for i, row in enumerate(changed) if row["outcome"] == "placed")
        changed[i] = dict(changed[i], release_frames="7")
        self.check_rejection(changed, "score mismatch")


if __name__ == "__main__":
    unittest.main(verbosity=2)
