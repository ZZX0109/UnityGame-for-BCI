"""Test the separate Miller timeline, held-out boundaries and sensor isolation."""
import json
from pathlib import Path
import sys
import tempfile
import unittest

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import flex_benchmark as b
import replay_audit


class FlexBenchTests(unittest.TestCase):
    def test_one_interval_per_original_prompt_not_per_flexion(self):
        cue = np.zeros(605000, dtype=np.uint8)
        for i in range(150):
            cue[2000+4000*i:4000+4000*i] = 1+i % 5
        starts, labels = b.schedule(cue)
        self.assertEqual(starts[b.TEST][0], 482000)
        self.assertEqual(len(labels[b.TRAIN]), 90)
        self.assertEqual(len(labels[b.VAL]), 30)
        cue[2000] = 0
        with self.assertRaisesRegex(ValueError, "Truncated"):
            b.schedule(cue)
        cue[4000:6000] = 255
        with self.assertRaisesRegex(ValueError, "cue"):
            b.schedule(cue)

    def test_no_zero_filling_or_borrowing_a_neighbor(self):
        glove = np.full((4000, 5), 100.)
        starts = np.array([1000])
        glove[1125] = [150., 120., 200., 110., np.nan]
        glove[1250] = 0.
        ref = b.references(glove, starts, [100]*5)
        np.testing.assert_allclose(ref[0, 0], [.5, .2, 1., .1, np.nan])
        self.assertTrue(np.isnan(ref[0, 1]).all())
        self.assertTrue(np.all(ref[0, 2] == 0))
        glove[:, 4] = np.nan
        np.testing.assert_allclose(b.references(glove, starts, [100]*5)[:, :, :4], ref[:, :, :4])
        with self.assertRaisesRegex(ValueError, "gain"):
            b.references(glove, starts, [100, 100, 100, 100, 0])

    def test_bad_glove_cannot_become_a_five_lane_model(self):
        starts = 1000 + np.arange(90)*4000
        labels = np.tile(np.arange(1, 6), 18)
        glove = np.ones((361000, 5))
        for t, digit in zip(starts, labels):
            glove[t:t+2001, digit-1] = 101.
        gains, _ = b.calibrate(glove, starts, labels)
        self.assertEqual(gains, [100.]*5)
        glove[:, 4] = glove[:, 3]
        with self.assertRaisesRegex(ValueError, "digit 5"):
            b.calibrate(glove, starts, labels)
        with self.assertRaisesRegex(ValueError, "90 training"):
            b.calibrate(glove, starts[:-1], labels[:-1])

    def test_causal_windows_consume_integer_samples_and_exclude_future(self):
        signal = np.random.default_rng(17).integers(-200, 200, size=(4000, 6), dtype=np.int32)
        old = signal.copy()
        starts = np.array([1250])
        before = b.features(signal, starts)
        np.testing.assert_array_equal(old, signal)
        signal[2250:, 0] *= -1
        signal[:250, 1] = 0
        after = b.features(signal, starts)
        for name in before:
            np.testing.assert_array_equal(before[name][0, :8], after[name][0, :8])
            self.assertFalse(np.array_equal(before[name][0, 8:], after[name][0, 8:]))
        with self.assertRaisesRegex(ValueError, "Short"):
            b.features(signal, [999])

    def test_wire_has_no_cue_and_keeps_source_time_offsets(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            raw = np.zeros((2, 16, 6))
            raw[0, 0] = [1.1, -.01, .5, .3, .9, .1]
            b.playback(root, "bp", np.array([480012, 484012]), raw)
            path = root/"inventory.json"
            data = json.loads(path.read_bytes())
            session = dict(dataset=b.DATASET, subject="bp", session="ME", mode="fingers", available=32, run="R01")
            wire = (root/"predictions/R01.jsonl").read_bytes()
            rows = replay_audit.expected(wire, session)
            self.assertEqual(rows[1]["values"], [1., 0., .5, .3, .9])
            self.assertNotIn("cue", rows[1])
            self.assertEqual(rows[1]["time_s"], 1.125)
            self.assertEqual(rows[17]["time_s"], 5.125)
            self.assertEqual(len(replay_audit.windows(path, session, rows)), 32)
            data["runs"][0]["origin_sample"] += 1
            b.save(path, data)
            with self.assertRaisesRegex(ValueError, "origin"):
                replay_audit.windows(path, session, rows)
