"""M2 signal-processing and wire-contract regression tests."""
import json
from pathlib import Path
import sys
import tempfile
import unittest

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import grip_decode as gd
import replay_audit
from grip_report import project
from grip_sensitivity import active_digits, alternate_reference


class GripDecodeTests(unittest.TestCase):
    def test_native_axis_keeps_unchanged_channels_out_of_projection(self):
        session = dict(open20=[0., 0., 0., 0.5] * 5, fist20=[1., 1., 1., 0.5] * 5)
        self.assertAlmostEqual(project(session, [0.2, 0.4, 0.6, 0.5] * 5), 0.4)
        with self.assertRaises(ValueError):
            project(session, [0.5] * 19)

    def test_post_hoc_quality_flag_never_fills_flat_or_missing_fingers(self):
        a = dict(thumb="0.2", index="0.9", middle="0", ring="0.5", little="")
        b = dict(thumb="0.6", index="0.2", middle="0", ring="0.4", little="")
        qc = active_digits([a, b])
        self.assertEqual(qc["middle"]["status"], "flat")
        self.assertEqual(qc["little"]["status"], "missing")
        self.assertEqual(alternate_reference(a, qc), 0.5)
        self.assertIsNone(alternate_reference(dict(a, ring=""), qc))

    def test_first_tick_is_causal_and_order_independent_of_class(self):
        cues = [(30, 1536), (1417, 1540), (4096, 1541), (7200, 1542)]
        rows = gd.schedule(cues, 9, 9000)
        self.assertEqual(len(rows), 72)
        self.assertEqual(rows[0]["trial_id"], "009-002")
        self.assertEqual(rows[0]["stop_sample_exclusive"], 1424)
        self.assertEqual(rows[0]["glove_sample"], 178)
        self.assertEqual(rows[23]["stop_sample_exclusive"], 1424 + 23*64)
        relabeled = [(s, {1540:1541, 1541:1542, 1542:1540}.get(k, k)) for s, k in cues]
        self.assertEqual(gd.schedule(relabeled, 9, 9000), rows)
        with self.assertRaises(ValueError):
            gd.schedule(cues, 9, 8200)
        with self.assertRaises(ValueError):
            gd.schedule(cues[:3], 9, 9000)
        with self.assertRaises(ValueError):
            gd.schedule([(1024,1540), (1100,1541), (4000,1542)], 9, 9000)

    def test_no_future_or_auxiliary_data_and_band_order(self):
        eeg = np.random.default_rng(42).normal(size=(61, 2048))
        t = np.arange(2048)/512
        eeg[0] += 50*np.sin(2*np.pi*10*t)
        eeg[1] += 50*np.sin(2*np.pi*22*t)
        before = gd.features(eeg, [1024, 1088])
        self.assertEqual(before.shape, (2, 122))
        self.assertGreater(before[0, 0], before[0, 61])
        self.assertGreater(before[0, 62], before[0, 1])
        eeg[:, 1024:] *= 1000
        after = gd.features(eeg, [1024, 1088])
        np.testing.assert_array_equal(before[0], after[0])
        self.assertFalse(np.array_equal(before[1], after[1]))
        with self.assertRaises(ValueError):
            gd.features(eeg[:60], [512])
        with self.assertRaisesRegex(ValueError, "Flat EEG"):
            gd.features(np.zeros((61, 512)), [512])
        eeg[0, 1023] = np.nan
        with self.assertRaises(ValueError):
            gd.features(eeg, [1024])

    def test_scaler_and_template_do_not_use_validation_or_missing_targets(self):
        x = np.arange(24.)[:, None]
        y = np.arange(24.) / 24
        train = [gd.Run(x, y, None, {}), gd.Run(x + 2, y.copy(), None, {})]
        train[1].y[0] = np.nan
        val = [gd.Run(x + 100, 1-y, None, {})]
        model, meta = gd.fit(train, val)
        self.assertEqual(meta["training_frames"], 47)
        self.assertAlmostEqual(meta["center"][0], np.r_[x[:, 0], x[1:, 0]+2].mean())
        np.testing.assert_array_equal(meta["template"], y)
        self.assertAlmostEqual(meta["validation_mae"], abs(model.predict(val[0].x) - val[0].y).mean())
        self.assertEqual(meta["validation_mae"], min(i["mae"] for i in meta["candidates"]))

    def test_clip_only_for_display_keep_repeated_trial_and_missing_digits(self):
        rows = gd.schedule([(1024,1540), (3072,1541), (5120,1542)], 9, 7900)[:2]
        info = {"run": 9, "windows": rows, "sampling_hz": 512}
        run = gd.Run(None, [0.5, np.nan], [[0.5]*4+[np.nan], [0.1]*2+[np.nan]*3], info)
        with tempfile.TemporaryDirectory() as d:
            out = Path(d)
            gd.export(out, run, [-0.1, 1.1], {"mean": 0.4, "template": [0.5, 0.6]})
            ref = list(map(json.loads, (out/"reference/R09.jsonl").read_text().splitlines()))
            self.assertIsNone(ref[0]["fingers"][4])
            self.assertIsNone(ref[1]["grip_ref"])
            self.assertEqual(ref[1]["valid_fingers"], 2)
            raw = list(map(json.loads, (out/"estimates/R09.jsonl").read_text().splitlines()))
            self.assertEqual([r["raw"] for r in raw], [-0.1, 1.1])
            data = (out/"predictions/R09.jsonl").read_bytes()
            self.assertNotIn(b"grip_ref", data)
            session = dict(gd.ID, mode="grip", run="R09", available=2)
            decisions = replay_audit.expected(data, session)
            self.assertEqual([p["grip"] for p in decisions.values()], [0., 1.])
            gd.write_json(out/"inventory.json", dict(gd.ID, runs=[info]))
            self.assertEqual(len(replay_audit.windows(out/"inventory.json", session, decisions)), 2)
            rows[0]["glove_sample"] += 1
            gd.write_json(out/"inventory.json", dict(gd.ID, runs=[info]))
            with self.assertRaisesRegex(ValueError, "unaligned"):
                replay_audit.windows(out/"inventory.json", session, decisions)
