"""Validate scalp-only feature paths and the fixed fusion on synthetic trials."""
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import finger_spatial as fs


class TestFingerSpatial(unittest.TestCase):
    def test_covariance_rejects_flat_and_ignores_global_gain(self):
        a = np.random.default_rng(23).normal(size=(5, 12, 150))
        np.testing.assert_allclose(fs.logcov(a), fs.logcov(3*a), atol=1e-12)
        with self.assertRaisesRegex(ValueError, "Flat"):
            fs.logcov(np.zeros_like(a))

    def test_channel_and_time_separation(self):
        eeg = np.random.default_rng(43).normal(size=(29, 25*fs.FS))
        times = np.array([4, 16])*fs.FS
        src = fs.features(eeg, times)
        eeg[21:] *= -1
        altered = fs.features(eeg, times)
        for name in src.keys()-{"posterior_evoked"}:
            np.testing.assert_array_equal(src[name], altered[name])
        self.assertFalse(np.array_equal(src["posterior_evoked"], altered["posterior_evoked"]))
        eeg[:, times[0]+5*fs.FS:] *= -1
        later = fs.features(eeg, times)
        for name in altered:
            np.testing.assert_array_equal(altered[name][0], later[name][0])
        eeg[:, times[0]:] *= -1
        at_cue = fs.features(eeg, times)
        np.testing.assert_array_equal(later["precue"][0], at_cue["precue"][0])
        self.assertFalse(np.array_equal(later["central_evoked"][0], at_cue["central_evoked"][0]))

    def test_fusion_does_not_consult_visual_control_or_future_training_labels(self):
        rng = np.random.default_rng(45)
        labels = np.tile(np.arange(5), 15)
        bank = {k: rng.normal(size=(75, 11)) for k in (*fs.CONTROLS, *fs.FEATURES, fs.BASE)}
        models = fs.train(bank, labels)
        labels[60:] = 0
        self.assertEqual(models, fs.train(bank, labels))
        probabilities = fs.infer(models, bank)
        expected = (probabilities[fs.BASE]+probabilities["central_evoked"])/2
        for k in ("posterior_evoked", "precue"):
            bank[k] *= -1
        np.testing.assert_array_equal(fs.infer(models, bank)["fusion"], expected)
        with self.assertRaisesRegex(ValueError, "Invalid source"):
            fs.paths(Path("."), "sub-05", 3)

    def test_artifact_tampering_and_paired_statistics(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            fs.mi.save(root/"lock.json", {"code": {}})
            with self.assertRaisesRegex(ValueError, "Changed lock"):
                fs.locked(root, root)
            with patch.object(fs, "targets", return_value={"lock.json": "invalid"}):
                with self.assertRaisesRegex(ValueError, "Incomplete"):
                    fs.verify_inputs(root, ("sub-05",), True)
        y = np.tile(np.arange(5), (2, 15))
        result = fs.metrics(y, {fs.BASE: (y+1) % 5, "fusion": y}, "fusion", draws=40)
        self.assertEqual(result["difference"]["delta"], 1.)
        self.assertEqual(result["methods"]["fusion"]["correct"], 150)
        self.assertEqual(result["methods"]["fusion"]["recall"]["little"], 1.)
