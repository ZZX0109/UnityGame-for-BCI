"""Independent M3c score checker tests. No real records or new fitting."""
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import finger_spatial_check as verify


def synthetic():
    train = {k: np.zeros((75, 1)) for k in verify.SINGLE}
    test = {k: np.ones((75, 1)) for k in verify.SINGLE}
    models = {m: dict(mean=[0.], scale=[1.], weights=[[0.]]*5, bias=np.roll([3., 0, 0, 0, 0], i).tolist())
              for i, m in enumerate(verify.SINGLE)}
    return models, train, test


class IndependentScoringTests(unittest.TestCase):
    def test_mixture_and_fixed_training_window(self):
        models, train, test = synthetic()
        result = verify.probabilities(models, train, test)
        np.testing.assert_allclose(result["fusion"], .5*(result["relative_bands"]+result["central_evoked"]))
        np.testing.assert_allclose(result["ensemble"], np.mean([result[m] for m in verify.COMPONENTS], axis=0))
        train["power"][60:] = 900
        verify.probabilities(models, train, test)
        train["power"][59] = 900
        with self.assertRaisesRegex(ValueError, "scaler"):
            verify.probabilities(models, train, test)

    def test_reject_extra_labels_bad_order_and_corrupted_probabilities(self):
        bank = verify.probabilities(*synthetic())
        key = dict(subject="sub-05", run=2, seq=1, trial_id="sub-05-R02-001", hand=None,
                   cue_sample=8192, stop_sample_exclusive=10752)
        ref = dict(key, cue="thumb")
        pred = dict(key, probabilities={m: bank[m][0].tolist() for m in bank})
        args = ("sub-05", 1, 0, bank)
        self.assertEqual(set(verify.check_row(pred, ref, *args)), set(verify.METHODS))
        for a, b in ((dict(pred, cue="thumb"), ref), (pred, dict(ref, cue="index")),
                     (dict(pred, seq=2), ref), (dict(pred, subject="sub-01"), ref),
                     (pred, dict(ref, cue_sample=8193))):
            with self.assertRaises(ValueError):
                verify.check_row(a, b, *args)
        for vector in ([.2]*5, [1.1, -.1, 0, 0, 0], [float("nan")]*5, [.5, .5]):
            pred["probabilities"]["fusion"] = vector
            with self.assertRaisesRegex(ValueError, "Probability"):
                verify.check_row(pred, ref, *args)

    def test_source_manifests_must_match_content_and_exclude_duplicate_edfs(self):
        with TemporaryDirectory() as folder:
            path = Path(folder)
            (path/"a.edf").write_bytes(b"input")
            hashes = {"a.edf": verify.digest(path/"a.edf")}
            seen = set()
            verify.validate_files(path, hashes, hashes, seen)
            with self.assertRaisesRegex(ValueError, "Repeated"):
                verify.validate_files(path, hashes, hashes, seen)
            with self.assertRaisesRegex(ValueError, "manifest"):
                verify.validate_files(path, {}, hashes, seen)
            (path/"a.edf").write_bytes(b"changed")
            with self.assertRaisesRegex(ValueError, "Modified"):
                verify.validate_files(path, hashes, hashes, set())

    def test_exact_mcnemar_and_subject_stratification(self):
        truth = np.tile(np.arange(5), (2, 15))
        a, b = truth.copy(), truth.copy()
        a[0] = (truth[0] + 1) % 5
        b[1] = (truth[1] + 1) % 5
        metrics = verify.compare(truth, a, b, 100)
        self.assertEqual(metrics["difference"]["block_bootstrap_95"], [0., 0.])
        self.assertEqual(metrics["paired"]["p_exact_two_sided"], 1.)
        metrics = verify.compare(truth[:1, :5], a[:1, :5], b[:1, :5], 100)
        self.assertEqual(metrics["paired"]["candidate_only"], 5)
        self.assertAlmostEqual(metrics["paired"]["p_exact_two_sided"], 2/32)
        self.assertEqual(metrics["difference"]["block_bootstrap_95"], [1., 1.])

    def test_exact_hits_on_balanced_blocks_and_chance_control(self):
        truth = np.tile(np.arange(5), (4, 15))
        outputs = {m: truth.copy() for m in verify.METHODS}
        outputs["broadband"][:] = 0
        stats = verify.summarize(verify.GROUPS[1], truth, outputs, 199)
        self.assertEqual(stats["methods"]["fusion"]["correct"], 300)
        self.assertEqual(stats["methods"]["broadband"]["p_greater"], 1.)
        self.assertEqual(stats["methods"]["broadband"]["hits_per_subject"], [15]*4)
        self.assertAlmostEqual(stats["comparisons"]["broadband"]["difference"]["delta"], .8)
        truth[0, 0] = 1
        with self.assertRaisesRegex(ValueError, "Unbalanced"):
            verify.summarize(verify.GROUPS[1], truth, outputs, 199)

    def test_bad_lock_rejected_before_feature_extraction(self):
        with TemporaryDirectory() as folder, patch.object(verify.spatial, "read") as read:
            root = Path(folder)
            (root/"lock.json").write_text(json.dumps(dict(code={})), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "Source code"):
                verify.check_group(root, root, 1)
            read.assert_not_called()

    def test_combined_rejects_shared_test_or_training_record(self):
        item = dict(hashes={"development.json": "identical"}, edf=["same"])
        with TemporaryDirectory() as folder, patch.object(verify, "check_group", return_value=(item, None, None)):
            root = Path(folder)
            with self.assertRaisesRegex(ValueError, "Overlapping"):
                verify.combine(root, root)
            self.assertFalse((root/"combined.json").exists())


if __name__ == "__main__":
    unittest.main()
