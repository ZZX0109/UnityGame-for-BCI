import tempfile
from pathlib import Path
import unittest

import numpy as np

from Tools.R3A.experiment import TRAIN, VAL, TEST
from Tools.R3C.direction import DirectionConfig, DirectionFusion, FEATURE_SETS, calibration_metrics
from Tools.R3C.runtime import process_lock


class ProtocolTests(unittest.TestCase):
    def test_split_isolation(self):
        self.assertEqual((1, 2, 3, 4, 5, 6), TRAIN)
        self.assertEqual((7, 8), VAL)
        self.assertEqual((9, 10), TEST)
        self.assertFalse(set(TRAIN) & set(VAL) or set(TRAIN) & set(TEST) or set(VAL) & set(TEST))

    def test_direction_excludes_diagnostic_onset(self):
        self.assertNotIn(8, FEATURE_SETS["primary"])
        self.assertNotIn(8, FEATURE_SETS["compact"])

    def test_direction_fit_and_predict_contract(self):
        rng = np.random.default_rng(7)
        oof = {}
        for subject in (1, 2):
            y = np.tile([0, 1, 2], 12)
            cue = rng.normal(size=(36, 9, 2))
            cue[y == 0, :, 1] -= .5
            cue[y == 1, :, 1] += .5
            stream = np.repeat(cue, 8, axis=0)
            oof[subject] = {"c": cue, "z": stream, "y": y}
        model = DirectionFusion(DirectionConfig(c=.1, personal_weight=.5), "cue").fit(oof, 1)
        score = model.predict_open(oof[1]["c"])
        self.assertEqual((36,), score.shape)
        self.assertTrue(np.isfinite(score).all())
        self.assertTrue(((0 <= score) & (score <= 1)).all())
        self.assertEqual(64, len(model.fingerprint()))

    def test_calibration_metrics(self):
        result = calibration_metrics([0., 1., 0., 1.], [0, 1, 1, 0])
        self.assertEqual(.5, result["brier"])
        self.assertEqual(4, result["n"])

    def test_independent_process_lock(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "test.lock"
            with process_lock(path):
                with self.assertRaises(OSError):
                    with process_lock(path):
                        pass


if __name__ == "__main__":
    unittest.main()
