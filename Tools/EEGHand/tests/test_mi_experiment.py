"""Synthetic contract checks for the pre-specified MI comparison."""
from pathlib import Path
import sys
import unittest

import numpy as np
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import mi_experiment as mi
from ofner_gdf import cut_run


EVENTS = [(512, 1540), (2304, 1541), (4096, 1542)]


def examples(seed):
    data = np.random.default_rng(seed).normal(size=(61, 5600))
    epochs = cut_run(data, EVENTS, seed, {})
    return epochs, mi.filter_bank(data, epochs.trials, data.shape[1])


class MiExperimentTests(unittest.TestCase):
    def test_file_allowlist_and_mapping(self):
        root = Path("fixture")
        files = mi.source_paths(root)
        self.assertEqual(tuple(files), tuple(range(1, 9)))
        self.assertEqual(mi.TRAIN, tuple(range(1, 7)))
        self.assertEqual(mi.VALIDATION, (7, 8))
        self.assertEqual(mi.ACTIONS, {1540: "CLOSE", 1541: "OPEN", 1542: "REST"})
        for n, path in files.items():
            self.assertEqual(path, root / f"motorimagination_subject2_run{n}.gdf")

    def test_future_samples_leave_earlier_features_and_decisions_unchanged(self):
        # No validation keys exist during fitting. An accidental read would fail.
        train = {r: examples(r) for r in mi.TRAIN}
        epochs = {r: batch for r, (batch, _) in train.items()}
        bank = {r: bands for r, (_, bands) in train.items()}
        with threadpool_limits(limits=1):
            model = mi.fit_bank(epochs, bank)
            self.assertEqual(len(model[0]), 3)
            self.assertEqual(model[1].n_features_in_, 18)
            raw = np.random.default_rng(7).normal(size=(61, 5600))
            trials = cut_run(raw, EVENTS, 7, {}).trials
            original = mi.filter_bank(raw, trials, raw.shape[1])
            raw[:, EVENTS[1][0] + 1280:] *= -3
            changed = mi.filter_bank(raw, trials, raw.shape[1])
            for a, b in zip(original, changed, strict=True):
                np.testing.assert_array_equal(a[:2], b[:2])
                self.assertFalse(np.array_equal(a[2], b[2]))
            self.assertEqual(mi.infer_bank(model, original)[:2], mi.infer_bank(model, changed)[:2])
            with self.assertRaisesRegex(ValueError, "61 EEG"):
                mi.filter_bank(np.vstack((raw, raw[0])), trials, raw.shape[1])

    def test_metrics_report_false_activation_and_close_recall_separately(self):
        rows = [dict(run=r, cue=cue, baseline=cue, bank="CLOSE")
                for r in mi.VALIDATION for cue in mi.LABELS]
        result = mi.summarize(rows)
        for name, count in (("pooled", 6), ("R07", 3), ("R08", 3)):
            self.assertEqual(result[name]["baseline"]["n"], count)
            self.assertEqual(result[name]["baseline"]["macro_f1"], 1)
            self.assertEqual(result[name]["bank"]["recall"]["CLOSE"], 1)
            self.assertEqual(result[name]["bank"]["rest_false_activation_rate"], 1)
            self.assertAlmostEqual(result[name]["bank"]["balanced_accuracy"], 1 / 3)


if __name__ == "__main__":
    unittest.main()
