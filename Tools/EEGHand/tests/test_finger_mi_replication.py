"""Synthetic checks of the preselected two-subject replication."""
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import finger_mi as mi
import finger_mi_check as audit
import finger_mi_replication as rep
import finger_mi_replication_fetch as download


class ReplicationTests(unittest.TestCase):
    def test_new_downloads_are_limited_to_locked_random_runs(self):
        decoder, _ = rep.replica()
        for test, run in ((False, 1), (True, 2)):
            expected = {p.as_posix() for subject in rep.NEW
                        for p in decoder.source_files(Path("."), subject, run).values()}
            self.assertEqual(set(download.targets(test)), expected)
        self.assertEqual(len(download.SHA256), 16)

    def test_original_cohort_and_validator_remain_isolated(self):
        decoder, check = rep.replica()
        self.assertEqual(decoder.SUBJECTS, ("sub-03", "sub-04"))
        self.assertIs(check.mi, decoder)
        self.assertEqual(mi.SUBJECTS, ("sub-01", "sub-02"))
        self.assertIs(audit.mi, mi)
        self.assertEqual(decoder.features.__code__.co_code, mi.features.__code__.co_code)
        self.assertEqual(decoder.train.__code__.co_code, mi.train.__code__.co_code)
        with self.assertRaisesRegex(ValueError, "cohort"):
            decoder.source_files(Path("."), "sub-02", 1)
        self.assertEqual(mi.PROTOCOL["subjects"], mi.SUBJECTS)

    def test_fixed_selection_does_not_use_last_fifteen_or_test(self):
        decoder, check = rep.replica()
        inputs = np.random.default_rng(23).normal(size=(75, 10))
        labels = np.arange(75) % 5
        seen = []

        def read(data, subject, run):
            self.assertEqual(run, 1)
            seen.append(subject)
            return {m: inputs for m in mi.METHODS}, labels, None, {subject+".edf": subject}

        with TemporaryDirectory() as folder, patch.object(rep, "originals", return_value={}), \
                patch.object(rep, "replica", return_value=(decoder, check)), \
                patch.object(decoder, "read", side_effect=read), \
                patch.object(decoder, "predict", side_effect=AssertionError("No validation predictions")):
            path = Path(folder)
            rep.lock(None, None, path)
            self.assertEqual(seen, list(rep.NEW))
            frozen = mi.load(path/"frozen.json")
            self.assertEqual(frozen["chosen"], "relative_bands")
            for model in frozen["models"].values():
                for method in mi.METHODS:
                    np.testing.assert_allclose(model[method]["mean"], inputs[:60].mean(axis=0))
            with (path/"frozen.json").open("a") as stream:
                stream.write(" ")
            with self.assertRaisesRegex(ValueError, "lock"):
                rep.evaluate(None, None, path)
            self.assertEqual(seen, list(rep.NEW))

    def test_block_bootstrap_resamples_paired_trials_within_person(self):
        truth = np.tile(np.arange(5), (2, 15))
        a, b = truth.copy(), truth.copy()
        a[0] = (a[0] + 1) % 5
        b[1] = (b[1] + 1) % 5
        stats = rep.paired_interval(truth, a, b, draws=1000)
        self.assertEqual(stats, dict(delta=0., block_bootstrap_95=[0., 0.]))
        b[1] = truth[1]
        self.assertEqual(rep.paired_interval(truth, a, b, 1000),
                         dict(delta=.5, block_bootstrap_95=[.5, .5]))
        with self.assertRaisesRegex(ValueError, "mismatch"):
            rep.paired_interval(truth, a, b[:1], 1000)

    def test_duplicate_participants_and_broken_blocks_are_rejected(self):
        truth = np.tile(np.arange(5), (2, 15))
        predictions = {k: truth for k in mi.METHODS}
        with self.assertRaisesRegex(ValueError, "Duplicate"):
            rep.summarize(("sub-03", "sub-03"), truth, predictions)
        truth[1, 0] += 1
        with self.assertRaisesRegex(ValueError, "Unbalanced"):
            rep.summarize(rep.NEW, truth, predictions)


if __name__ == "__main__":
    unittest.main()
