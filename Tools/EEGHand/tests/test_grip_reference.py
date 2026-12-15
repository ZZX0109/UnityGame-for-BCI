"""Check reference construction on small deterministic sensor traces."""
import json
from pathlib import Path
import sys
import unittest
from unittest.mock import patch

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import grip_reference as gr


NAMES = [f"channel_{i}" for i in range(96)]
for i, pair in enumerate(gr.SENSORS):
    NAMES[64 + 3*i:66 + 3*i] = list(pair)


def training():
    cues = [(i * 3 * 512, 1540 + i % 3) for i in range(12)]
    ramp = np.repeat([0.8, 0.2, 0.5] * 4, 3 * 64)
    return [({name: ramp.copy() for pair in gr.SENSORS for name in pair}, cues) for _ in gr.TRAIN]


class TestReference(unittest.TestCase):
    def test_consistent_and_inverted_channels(self):
        records = training()
        for signals, _ in records:
            for key in gr.SENSORS[0]:
                signals[key] = 1 - signals[key]
        with patch.object(gr, "_training_data", return_value=(records, {})):
            cal = gr.fit_reference(Path("."))
        cal = json.loads(json.dumps(cal, allow_nan=False))
        self.assertEqual(cal["channels"]["thumb_near"]["direction"], -1)
        self.assertEqual(cal["training_reference"][0]["coverage"], 1)
        aux = np.full((32, 3), 0.5)
        aux[0:2] = [0.9, 0.5, 0.1]
        aux[3:5] = [0.1, 0.5, 0.9]
        grip, fingers = gr.apply_reference(cal, NAMES, aux)
        np.testing.assert_allclose(fingers[:2], [[0., 0.5, 1.]] * 2)
        np.testing.assert_allclose(grip, 0.5)
        self.assertEqual(fingers.shape, (5, 3))

    def test_reject_flat_missing_boundary_and_conflict(self):
        records = training()
        for signals, _ in records:
            signals["thumb_near"].fill(0.5)
            signals["thumb_far"].fill(np.nan)
            signals["index_far"] = 1 - signals["index_far"]
            signals["middle_near"][::3] = 0
            signals["ring_far"] *= 0.01
        cal = gr._fit(records)
        self.assertEqual(cal["digits"]["index"]["accepted"], [])
        self.assertTrue(cal["usable"])  # middle, ring and little still have at least one sensor
        for signals, _ in records:
            signals["middle_far"].fill(np.nan)
        self.assertFalse(gr._fit(records)["usable"])
        for key in ("thumb_near", "thumb_far", "middle_near", "ring_far"):
            self.assertFalse(cal["channels"][key]["accepted"])
        json.dumps(cal, allow_nan=False)

    def test_three_finger_minimum_and_missing_propagation(self):
        cal = gr._fit(training())
        aux = np.full((32, 3), np.nan)
        aux[0] = [0.5, 0.8, 0.2]
        aux[3] = [0.2, 0.2, 0.2]
        aux[6] = [0.8, np.inf, 1.2]
        grip, fingers = gr.apply_reference(cal, NAMES, aux)
        np.testing.assert_allclose(grip, [0.5, np.nan, np.nan])
        self.assertTrue(np.isnan(fingers[3:]).all())
        self.assertTrue(np.isnan(fingers[2, 1:]).all())
        aux[2] = 1
        np.testing.assert_allclose(gr.apply_reference(cal, NAMES, aux)[0], grip)

    def test_label_session_and_layout_checks(self):
        cal = gr._fit(training())
        with self.assertRaises(ValueError):
            gr.apply_reference(dict(cal, session="MI"), NAMES, np.zeros((32, 1)))
        with self.assertRaises(ValueError):
            gr.apply_reference(cal, NAMES, np.zeros((31, 1)))
        with self.assertRaises(ValueError):
            gr.apply_reference(cal, ["unknown"] * 96, np.zeros((32, 1)))
        with patch.object(gr, "discover", return_value={1: Path("unused")}):
            with self.assertRaisesRegex(ValueError, "R01 through R06"):
                gr.fit_reference(Path("."))

    def test_neutral_and_per_run_consistency(self):
        records = training()
        for signals, _ in records[:3]:
            signals["ring_near"] = 1 - signals["ring_near"]
        for signals, _ in records:
            x = signals["litte_far"]
            x[x == 0.5] = 0.1
        cal = gr._fit(records)
        self.assertFalse(cal["channels"]["ring_near"]["accepted"])
        self.assertEqual(cal["channels"]["litte_far"]["centered_runs"], 0)
        self.assertFalse(cal["channels"]["litte_far"]["accepted"])
