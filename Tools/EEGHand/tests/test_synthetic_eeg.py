import json
import sys
import tempfile
import unittest
from argparse import Namespace
from pathlib import Path

import numpy as np

HERE = Path(__file__).resolve().parent
SYNTHETIC = HERE.parent / "Synthetic"
sys.path.insert(0, str(SYNTHETIC if SYNTHETIC.is_dir() else HERE))
import eeg_simulator as simulator


class SyntheticEegTests(unittest.TestCase):
    def arguments(self, folder: str, **changes):
        values = dict(out=folder, session="unit-test", duration=20.0, sample_rate=250,
                      seed=7, noise_uv=2.0, line_hz=50.0, blink_rate=0.0,
                      dropout_probability=0.0, rest_seconds=2.0,
                      action_seconds=3.0, csv=False)
        values.update(changes)
        return Namespace(**values)

    def test_deterministic_signal_and_separate_truth(self):
        first = simulator.synthesize(20, 250, 9, 2, 50, 0, 0, 2, 3)
        second = simulator.synthesize(20, 250, 9, 2, 50, 0, 0, 2, 3)
        np.testing.assert_array_equal(first[0], second[0])
        self.assertEqual(first[2], second[2])
        self.assertEqual(first[0].shape, (5000, 32))
        self.assertEqual(first[1].sum(), 5000)

    def test_dataset_is_self_describing_and_oracle_is_marked(self):
        with tempfile.TemporaryDirectory() as folder:
            output = simulator.write_dataset(self.arguments(folder))
            meta = json.loads((output / "metadata.json").read_text(encoding="utf-8"))
            self.assertTrue(meta["synthetic"])
            self.assertFalse(meta["algorithm_evidence"])
            self.assertEqual(meta["sample_count"], 5000)
            oracle = [json.loads(row) for row in (output / "oracle_predictions.jsonl").read_text().splitlines()]
            self.assertEqual(oracle[0]["subject"], "SYNTHETIC_DO_NOT_SCORE")
            self.assertEqual({row["intent"] for row in oracle}, {"rest", "left", "right"})
            with np.load(output / "signal.npz", allow_pickle=False) as data:
                self.assertNotIn("state", data.files)
                self.assertNotIn("events", data.files)

    def test_raw_udp_packet_contains_no_truth_label(self):
        values = np.zeros((25, 32), dtype=np.float32)
        packet = simulator._packet("s", 0, 0, 250, list(simulator.CHANNELS_32), values, np.ones(25, dtype=bool))
        encoded = json.dumps(packet)
        self.assertNotIn("OPEN", encoded)
        self.assertNotIn("CLOSE", encoded)
        self.assertEqual(len(packet["values_uv"]), 25)

    def test_dropouts_are_explicit(self):
        signal, valid, _, quality = simulator.synthesize(10, 250, 1, 2, 50, 0, 1.0, 2, 3)
        self.assertFalse(valid.any())
        self.assertTrue(np.isnan(signal).all())
        self.assertEqual(quality["valid_sample_fraction"], 0.0)


if __name__ == "__main__":
    unittest.main()
