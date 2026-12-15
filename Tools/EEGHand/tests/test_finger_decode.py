"""Causality, training masks, saved coefficients and playback stream isolation."""
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import closure_model as cm
import finger_decode as fd
import finger_report as report
import replay_audit


class FingerDecodeTests(unittest.TestCase):
    def test_modified_lock_stops_before_opening_held_out_data(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            cm.write_json(root/"validation/lock.json", {"model_sha256": "different"})
            cm.write_json(root/"fingers.json", {})
            with patch.object(fd, "inputs", return_value=({}, {}, {})), patch.object(cm, "read") as read:
                with self.assertRaisesRegex(ValueError, "Changed"):
                    fd.evaluate(None, root)
                read.assert_not_called()

    def test_report_rejects_partial_unity_evidence(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            self.assertIsNone(report.unity_summary(root, []))
            (root/"Unity/ME-R09").mkdir(parents=True)
            with self.assertRaisesRegex(ValueError, "both"):
                report.unity_summary(root, [])

    def test_one_second_history_only(self):
        eeg = np.random.default_rng(4).normal(size=(61, 1500))
        original = cm.feature_bank(eeg, [768])
        eeg[:, :256] *= -10
        eeg[:, 768:] = np.nan
        changed = cm.feature_bank(eeg, [768])
        self.assertEqual(tuple(changed), cm.FAMILIES)
        for family in cm.FAMILIES:
            np.testing.assert_array_equal(changed[family], original[family])
        with self.assertRaises(ValueError):
            cm.feature_bank(eeg, [769])
        with self.assertRaises(ValueError):
            cm.feature_bank(np.vstack((eeg, eeg[:3])), [768])

    def test_proxy_never_enters_grip_reference(self):
        digits = np.array([[.1, .8, .6, np.nan, np.nan], [.3, .4, np.nan, np.nan, np.nan]])
        np.testing.assert_allclose(cm.pool(digits), [.6, np.nan])
        self.assertIsNone(cm.stats(digits[:, 4], np.ones(2))["mae"])
        self.assertIsNone(cm.stats(digits[:, 0], np.ones(2))["r"])

    def test_selection_uses_only_its_own_labels_and_scaling(self):
        def batch(seed):
            rng = np.random.default_rng(seed)
            x = rng.normal(size=(48, 3))
            y = rng.random((48, 5))
            y[:, 4] = np.nan
            proxy = rng.random(48)
            proxy[:7] = np.nan
            return cm.Batch(dict.fromkeys(cm.FAMILIES, x), cm.pool(y), y, {}, proxy)
        train, val = batch(1), batch(2)
        selected = cm.select([train], [val], "little_proxy")
        meta = selected["model"]
        self.assertEqual(meta["training_frames"], 41)
        np.testing.assert_allclose(meta["center"], train.x["m2"][7:].mean(axis=0))
        self.assertEqual(selected["chosen"], "m2")
        for b in train, val:
            b.fingers[:, :4] = 1
            b.y[:] = 0
        self.assertEqual(cm.select([train], [val], "little_proxy"), selected)
        train.fingers[:, 4] = .5
        with self.assertRaises(ValueError):
            cm.select([train], [val], "little_proxy")

    def test_prediction_file_has_no_reference_or_auxiliary_values(self):
        def regressor(offset):
            return dict(family="potential", center=[0], scale=[1], coefficients=[1.0],
                        intercept=offset, mean=.5, template=[.5]*24)
        digits = {name: dict(model=regressor(i*.3)) for i, name in enumerate(fd.LANES)}
        hand = dict(model=regressor(.4), baseline=regressor(.6))
        windows = cm.schedule([(1024,1540), (3072,1541), (5120,1542)], 9, 7600)[:2]
        b = cm.Batch({"potential": np.array([[-.1], [0.]])}, np.full(2, .5),
                     np.array([[.5]*4+[np.nan]]*2), dict(run=9, windows=windows),
                     np.array([np.nan, .6]))
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            fd.export(root, b, hand, digits)
            p = root/"predictions/R09.jsonl"
            original = p.read_bytes()
            self.assertEqual(len(report.read_rows(p, 9)), 2)
            p.write_bytes(original.replace(b'"prediction"', b'"glove"'))
            with self.assertRaisesRegex(ValueError, "source"):
                report.read_rows(p, 9)
            rows = replay_audit.expected(original, dict(cm.ID, mode="fingers", run="R09", available=2))
            np.testing.assert_allclose(rows[1]["fingers"], [0, .2, .5, .8, 1])
            refs = list(map(json.loads, (root/"reference/R09.jsonl").read_text().splitlines()))
            self.assertIsNone(refs[0]["little_proxy"])
            self.assertIsNone(refs[1]["fingers"][4])
            raw = json.loads((root/"estimates/R09.jsonl").read_text().splitlines()[0])
            self.assertEqual(raw["raw"][0], -.1)
            b.y[:] = b.little_proxy[:] = 0.
            b.fingers[:, :4] = 0.
            fd.export(root, b, hand, digits)
            self.assertEqual(original, p.read_bytes())
