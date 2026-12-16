"""Synthetic checks for causal, prediction-only recalibration."""
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import uhd_drift as drift
import uhd_score as score
import uhd_training as training


class DriftTests(unittest.TestCase):
    def test_training_uses_corrected_scores_but_excludes_precue(self):
        row = {k: dict(raw=9, centered=7) for k in training.bank.CANDIDATES}
        row["precue"] = dict(raw=25, centered=25)
        row["spectral"] = dict(raw=5, centered=10)
        name, hits = training.choose([row]*6)
        self.assertEqual(name, "spectral")
        self.assertEqual(hits[name], [30, 60])
        with self.assertRaises(ValueError):
            training.choose([row]*5)

    def test_resets_and_uses_only_previous_scores(self):
        history = [[.1, .1, .6, .1, .1]] * 20
        x = [.24, .16, .29, .15, .16]
        extended = drift.center(history + [x, [1, 0, 0, 0, 0]])
        np.testing.assert_allclose(extended[:-1], drift.center(history + [x]))
        np.testing.assert_allclose(extended[0], history[0])
        self.assertEqual(extended[20].argmax(), 0)
        np.testing.assert_allclose(drift.center([x])[0], x)
        for bad in ([1, 0], [1, 1, 0, 0, 0], [float("nan")]*5):
            with self.assertRaises(ValueError):
                drift.center([bad])

    def test_freeze_then_score_and_reject_changes(self):
        with TemporaryDirectory() as tmp, patch.object(score, "randomization", return_value=[
                {"permutation_p_greater": .5}]*3):
            root = Path(tmp)
            (root/"spatial.lock").write_text("locked", encoding="utf8")
            for split, stage in (("validation", "lock"), ("test", "evaluate")):
                folder = root/split
                folder.mkdir()
                preds, refs = [], []
                for run in score.RUNS[split]:
                    for i in range(1, 26):
                        row = dict(subject="S2", run=run, seq=i, trial_id=f"S2-R{run:02}-{i:03}",
                                   cue_sample=i*5000, stop_sample_exclusive=i*5000+1800)
                        p = [.12, .09, .57, .1, .12]
                        preds.append(dict(row, predictions=dict.fromkeys(score.MODELS, "middle"),
                                          probabilities=dict.fromkeys(score.MODELS, p)))
                        refs.append(dict(row, cue=score.FINGERS[i%5]))
                for file, rows in (("predictions", preds), ("reference", refs)):
                    (folder/f"{file}.jsonl").write_text("".join(json.dumps(r)+"\n" for r in rows),
                                                        encoding="utf8")
                with self.assertRaises(ValueError):
                    drift.predict(preds[1:], score.RUNS[split])
                drift.run(root, stage)
                result = json.loads((folder/"drift.json").read_bytes())
                self.assertEqual(result["methods"]["selected"]["correct"], 10)
                a, b = [result["corrected"][i] for i in (0, 25)]
                self.assertEqual(a["probabilities"], b["probabilities"])
                self.assertNotIn("cue", a)
            (root/"spatial.lock").write_text("altered", encoding="utf8")
            with self.assertRaisesRegex(ValueError, "Changed"):
                drift.run(root, "evaluate")
            with self.assertRaisesRegex(ValueError, "opened"):
                drift.run(root, "lock")
