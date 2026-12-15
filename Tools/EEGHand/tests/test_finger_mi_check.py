"""Small reproducible checks of the post hoc R02 statistics and controls."""
import itertools
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import finger_mi_check as check
import finger_mi as mi


class FingerCheckTests(unittest.TestCase):
    def test_do_not_silently_relax_block_randomization(self):
        labels = np.tile(np.arange(5), (2, 15))
        labels[0, 0], labels[0, 6] = labels[0, 6], labels[0, 0]
        # The total support remains balanced despite invalid within-block support.
        with self.assertRaisesRegex(ValueError, "Unbalanced"):
            check.blocked(labels)
        with self.assertRaisesRegex(ValueError, "whole"):
            check.blocked(labels[:, :-1])

    def test_permutations_preserve_each_block_and_are_independent(self):
        labels = np.tile(np.arange(5), (2, 15))
        reference = labels.copy()
        draws = check.randomizations(check.blocked(labels), np.random.default_rng(7), 100)
        self.assertEqual(draws.shape, (100, 2, 15, 5))
        self.assertTrue(np.all(np.sort(draws, axis=-1) == np.arange(5)))
        self.assertFalse(np.array_equal(draws[:, 0], draws[:, 1]))
        self.assertFalse(np.array_equal(draws[:, :, 0], draws[:, :, 1]))
        np.testing.assert_equal(labels, reference)

    def test_compare_one_block_with_all_exact_permutations(self):
        truth = np.arange(5)[None, :]
        pred = np.array([[0, 1, 2, 4, 3]])
        exact = sum(np.sum(pred == row) >= 3 for row in itertools.permutations(range(5))) / 120
        estimates = {"classifier": pred, "constant": np.zeros_like(pred)}
        result = check.permutation(truth, estimates, draws=9999)
        self.assertEqual(result, check.permutation(truth, estimates, draws=9999))
        r = result["classifier"]
        self.assertEqual(r["p_greater"], (1 + r["null_at_least_observed"]) / 10000)
        self.assertAlmostEqual(r["p_greater"], exact, delta=.012)
        self.assertEqual(result["constant"]["p_greater"], 1.)

    def test_exact_mcnemar_uses_only_discordant_pairs(self):
        truth = np.zeros(8, int)
        baseline = np.array([0, 1, 0, 1, 1, 1, 1, 1])
        candidate = np.array([0, 1, 1, 0, 0, 0, 0, 0])
        self.assertEqual(check.paired(truth, baseline, candidate),
                         dict(both_correct=1, both_wrong=1, baseline_only=1, candidate_only=5,
                              p_exact_two_sided=14/64))
        self.assertEqual(check.paired(truth, baseline, baseline)["p_exact_two_sided"], 1.)
        with self.assertRaisesRegex(ValueError, "Unmatched"):
            check.paired(truth, baseline, candidate[:-1])

    def test_marker_control_changes_every_digit_but_preserves_timing(self):
        rng = np.random.default_rng(12)
        cues = np.concatenate([rng.permutation(5)+3 for _ in range(15)])
        blocks = [n for digit in cues for n in (1, 2, digit, digit)] + [1, 2]
        values = np.repeat(blocks, 3*mi.FS)
        marker = np.r_[np.zeros(10*mi.FS), values]
        times = np.arange(10*mi.FS, 916*mi.FS)/mi.FS**2
        table = np.column_stack([times, np.zeros(len(times)), values])
        with patch.object(mi, "events", wraps=mi.events) as reader:
            onsets = check.change_markers(table, marker, rng)
            new_table, new_marker = reader.call_args.args
        np.testing.assert_array_equal(onsets, np.arange(16, 916, 12)*mi.FS)
        self.assertEqual(np.count_nonzero(np.rint(marker) != np.rint(new_marker)), 75*6*mi.FS)
        np.testing.assert_array_equal(table[:, :2], new_table[:, :2])
        np.testing.assert_array_equal(marker[onsets], cues)

    def test_misaligned_prediction_keys_stop_before_statistics(self):
        with TemporaryDirectory() as directory:
            folder = Path(directory) / "test"
            folder.mkdir()
            wrong = dict(subject="sub-01", run=2, trial_id="sub-01-R02-001", seq=1,
                         time_s=20.99, cue_sample=8192)
            for file in ("predictions.jsonl", "reference.jsonl"):
                (folder/file).write_text((json.dumps(wrong)+"\n")*150, encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "identity"):
                check.records(folder.parent)


if __name__ == "__main__":
    unittest.main()
