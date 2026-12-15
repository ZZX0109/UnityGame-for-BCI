"""Follow-up residual adjustment never sees the action identity or a future frame."""
from pathlib import Path
import sys
import unittest

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from flex_residual import GRID, select, shrink
from flex_check import check_wire


class ResidualTests(unittest.TestCase):
    def test_mean_preserved_without_borrowing_other_frames(self):
        x = np.random.default_rng(17).uniform(-.1, 1.1, (4, 5))
        for threshold in GRID:
            y = shrink(x, threshold)
            np.testing.assert_allclose(y.mean(axis=-1), x.mean(axis=-1))
            np.testing.assert_allclose(y[:1], shrink(x[:1], threshold))
        np.testing.assert_array_equal(x, shrink(x, 0))
        np.testing.assert_array_equal(np.ptp(shrink(x, None), axis=-1), np.zeros(4))

    def test_tuning_uses_complete_validation_frames(self):
        x = np.random.default_rng(11).random((30, 16, 5))
        ref = x.copy()
        ref[0, :, -1] = np.nan
        selection = select(x, ref)
        self.assertEqual(selection["threshold"], 0)
        self.assertEqual(selection["valid_frames"], 464)
        with self.assertRaisesRegex(ValueError, "validation trials"):
            select(x[:-1], ref[:-1])
        with self.assertRaisesRegex(ValueError, "No complete"):
            select(x, np.full_like(x, np.nan))

    def test_wire_rejects_mixed_or_incomplete_predictions(self):
        row = dict(trial=121, stop=1125, raw=[-.1, .1, .2, .5, 1.1])
        frame = dict(dataset="MillerECoG", subject="bp", session="ME", run=1,
                     schema="eeg-hand/1", source="prediction", mode="fingers", side="R",
                     trial_id="bp-121", seq=1, duration_s=.125, time_s=1.125,
                     values=[0, .1, .2, .5, 1])
        check_wire(frame, row, "bp", 0, 1000)
        for change in (dict(run=True), dict(schema="other"), dict(session="MI"), dict(side="L"),
                       dict(duration_s=.25), dict(cue=1), dict(values=[.5]), dict(subject="cc")):
            with self.subTest(change=change), self.assertRaises(ValueError):
                check_wire(frame | change, row, "bp", 0, 1000)
