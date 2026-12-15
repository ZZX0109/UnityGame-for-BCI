"""Synthetic ds008446 safeguards. No EDF downloads or lock changes required."""
import json
import hashlib
from io import BytesIO
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import numpy as np
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import finger_mi as mi
import finger_mi_fetch as download


def markers(sequential=False):
    digits = np.tile(np.arange(3, 8), 15)
    if not sequential:
        np.random.default_rng(7).shuffle(digits)
    blocks = [v for cue in digits for v in (1, 2, cue, cue)] + [1, 2]
    labels = np.repeat(blocks, 3*mi.FS)
    samples = np.arange(10*mi.FS, 916*mi.FS)
    table = np.column_stack([samples/mi.FS**2, samples*0, labels])
    return table, np.r_[np.zeros(10*mi.FS), labels], digits


class FingerMITests(unittest.TestCase):
    def test_download_limits_and_hash_mismatch(self):
        for test in (False, True):
            files = download.targets(test)
            self.assertEqual(len(files), 11)
            run = 2 if test else 1
            wanted = {p.as_posix() for subject in mi.SUBJECTS
                      for p in mi.source_files(Path("."), subject, run).values()}
            self.assertEqual({name for name in files if "/" in name}, wanted)
        with TemporaryDirectory() as folder:
            path = Path(folder)
            digest = hashlib.sha256(b"verified").hexdigest()
            with patch.object(download, "urlopen", return_value=BytesIO(b"truncated")):
                with self.assertRaisesRegex(ValueError, "SHA-256"):
                    download.fetch(path, "example", digest)
                self.assertEqual(list(path.iterdir()), [])
            with patch.object(download, "urlopen", return_value=BytesIO(b"verified")):
                download.fetch(path, "example", digest)
            self.assertEqual((path/"example").read_bytes(), b"verified")
            with self.assertRaisesRegex(ValueError, "Unexpected bytes"):
                download.fetch(path, "example", "other", True)

    def test_exact_sample_indices_and_complete_run(self):
        table, marker, digits = markers()
        samples, y = mi.events(table, marker)
        np.testing.assert_array_equal(samples, np.arange(16, 916, 12)*mi.FS)
        np.testing.assert_array_equal(y, digits-3)
        table[:, 0] *= mi.FS
        with self.assertRaisesRegex(ValueError, "clock"):
            mi.events(table, marker)
        with self.assertRaisesRegex(ValueError, "Truncated"):
            mi.events(table[1:], marker)

    def test_reject_trigger_corruption_or_sequential_controls(self):
        table, marker, _ = markers()
        marker[9000] = 0
        with self.assertRaisesRegex(ValueError, "Marker"):
            mi.events(table, marker)
        with self.assertRaisesRegex(ValueError, "Sequential"):
            mi.events(*markers(True)[:2])
        for p in mi.source_files(Path("data"), "sub-01", 1).values():
            self.assertIn("task-random_run-01_", p.name)

    def test_only_central_eeg_and_no_future_signal(self):
        names = list(mi.CHANNELS) + [str(i) for i in range(41)] + ["Ref1", "Ref2", "Marker"]
        self.assertEqual(mi.electrode_indices(names), list(range(21)))
        names[0], names[-1] = names[-1], names[0]
        with self.assertRaisesRegex(ValueError, "montage"):
            mi.electrode_indices(names)
        rng = np.random.default_rng(71)
        signal = rng.normal(size=(21, 23*mi.FS))
        times = np.array([5, 17])*mi.FS
        original = mi.features(signal, times)
        signal[:, 10*mi.FS:] *= 100
        changed = mi.features(signal, times)
        for method in mi.METHODS:
            np.testing.assert_array_equal(original[method][0], changed[method][0])
        with self.assertRaisesRegex(ValueError, "overlapping"):
            mi.features(signal, np.array([5, 6])*mi.FS)

    def test_training_ignores_validation_features_and_labels(self):
        x = np.random.default_rng(9).normal(size=(75, 21))
        y = np.arange(75) % 5
        with threadpool_limits(limits=1):
            trained = mi.train(x, y)
            x[60:] *= 900
            y[60:] = 0
            self.assertEqual(mi.train(x, y), trained)
        np.testing.assert_allclose(trained["mean"], x[:60].mean(axis=0))
        models = {m: trained for m in mi.METHODS}
        outputs = mi.decisions(models, {m: x for m in models}, "sub-01", 1,
                               np.arange(16, 916, 12)*mi.FS, 60)
        self.assertEqual(len(outputs), 15)
        self.assertEqual(outputs[0]["time_s"], 16 + 12*60 + 5)
        for record in outputs:
            self.assertNotIn("cue", record)
            self.assertIsNone(record["hand"])
            for method in mi.METHODS:
                self.assertAlmostEqual(sum(record["probabilities"][method]), 1.)
                self.assertEqual(max(record["probabilities"][method]), record["confidence"][method])

    def test_score_keeps_all_classes_and_confusion_direction(self):
        rows = [dict(subject=s, cue=d, broadband="little", relative_bands=d)
                for s in mi.SUBJECTS for d in mi.DIGITS]
        pooled = mi.score(rows)["pooled"]
        self.assertEqual(pooled["broadband"]["balanced_accuracy"], .2)
        self.assertEqual(pooled["broadband"]["confusion"][0], [0, 0, 0, 0, 2])
        self.assertEqual(pooled["relative_bands"]["macro_f1"], 1.)
        with self.assertRaisesRegex(ValueError, "Missing"):
            mi.score(rows[1:])

    def test_lock_and_model_integrity_checked_before_test_read(self):
        with TemporaryDirectory() as path, patch.object(mi, "read") as read:
            root = Path(path)
            for file in ("protocol.json", "frozen.json", "validation/scores.json"):
                mi.save(root/file, {})
            mi.save(root/"lock.json", dict(script=mi.digest(Path(mi.__file__)),
                    files={file: mi.digest(root/file) for file in
                           ("protocol.json", "frozen.json", "validation/scores.json")}))
            (root/"frozen.json").write_text(json.dumps(dict(chosen="changed")), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "Invalid model lock"):
                mi.evaluate(root, root)
            read.assert_not_called()


if __name__ == "__main__":
    unittest.main()
