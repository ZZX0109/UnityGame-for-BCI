"""Self-contained Lee S2 score contracts. No participant files or decoder imports."""
import csv
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import uhd_score as u


def rows(split):
    predictions, references = [], []
    for run in u.RUNS[split]:
        for i in range(25):
            cue = i*4800+2400
            base = dict(subject="S2", run=run, seq=i+1, trial_id=f"S2-R{run:02}-{i+1:03}",
                        cue_sample=cue, stop_sample_exclusive=cue+1800)
            references.append(dict(base, cue=u.FINGERS[i % 5]))
            labels = dict(selected=u.FINGERS[i % 5], precue="thumb", broadband=u.FINGERS[(i+1) % 5])
            probs = {m: [.2]*5 if m == "precue" else
                     [.8 if x == name else .05 for x in u.FINGERS] for m, name in labels.items()}
            predictions.append(dict(base, predictions=labels, probabilities=probs))
    return predictions, references


class TestUhdScore(unittest.TestCase):
    def setUp(self):
        directory = TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.folder = self.root/"validation"
        self.folder.mkdir()

    def write(self, pred, ref, out=None):
        for name, records in (("predictions", pred), ("reference", ref)):
            path = (out or self.folder)/(name+".jsonl")
            path.write_text("".join(json.dumps(row)+"\n" for row in records), encoding="utf-8")

    def test_scoring_balanced_expected_counts_and_outputs(self):
        pred, ref = rows("validation")
        self.write(pred, reversed(ref))
        result = u.score(self.root, "validation")
        self.assertEqual(result, json.loads((self.folder/"scores.json").read_text(encoding="utf-8")))
        self.assertEqual({p.name for p in self.folder.iterdir()},
                         {"predictions.jsonl", "reference.jsonl", "scores.json", "errors.csv"})
        self.assertFalse((self.root/"test").exists())
        selected = result["models"]["selected"]
        self.assertEqual(selected["correct"], 50)
        self.assertEqual(selected["confusion"], (np.eye(5, dtype=int)*10).tolist())
        self.assertEqual(selected["permutation_p_two_sided"], 1/(u.DRAWS+1))
        self.assertEqual(selected["permutation_p_two_sided_holm"], 3/(u.DRAWS+1))
        self.assertEqual(result["models"]["broadband"]["confusion"][0], [0, 10, 0, 0, 0])
        neg = result["models"]["precue"]
        self.assertEqual(neg["balanced_accuracy"], .2)
        self.assertEqual(neg["permutation_p_two_sided"], 1.)
        self.assertEqual(neg["runs"]["8"]["recall"]["little"], 0.)
        self.assertEqual(result["paired"]["selected_vs_broadband"]["p_two_sided"], 2**-49)
        with (self.folder/"errors.csv").open(encoding="utf-8", newline="") as f:
            wrong = list(csv.DictReader(f))
        self.assertEqual(len(wrong), 90)
        self.assertTrue(all(e["prediction"] != e["cue"] for e in wrong))

    def test_only_selected_split_is_read(self):
        (self.folder/"predictions.jsonl").write_text("corrupt", encoding="utf-8")
        out = self.root/"test"
        out.mkdir()
        self.write(*rows("test"), out)
        self.assertEqual(u.score(self.root, "test")["runs"], [9, 10])
        self.assertFalse((self.folder/"scores.json").exists())
        with self.assertRaises(ValueError):
            u.score(self.root, "../test")

    def test_malformed_keys_or_clock(self):
        for edit in (dict(seq=True), dict(run=7.0), dict(subject="S02"), dict(run=9),
                     dict(seq=0), dict(trial_id="S2-R07-1"), dict(cue_sample=2400.),
                     dict(stop_sample_exclusive=4199), dict(cue_sample=-1, stop_sample_exclusive=1799),
                     dict(cue_sample=2401, stop_sample_exclusive=4201)):
            pred, ref = rows("validation")
            pred[0].update(edit)
            self.write(pred, ref)
            with self.subTest(edit=edit), self.assertRaises(ValueError):
                u.score(self.root, "validation")
        pred, ref = rows("validation")
        for items in [pred, ref]:
            items[1].update(cue_sample=4199, stop_sample_exclusive=5999)
        self.write(pred, ref)
        with self.assertRaises(ValueError):
            u.score(self.root, "validation")

    def test_duplicates_missing_trial_or_run_and_unbalanced_cues(self):
        for issue in ("identical_missing", "run", "duplicate", "imbalance", "invalid_cue"):
            pred, ref = rows("validation")
            if issue == "identical_missing":
                pred.pop()
                ref.pop()
            elif issue == "run":
                del pred[25:]
                del ref[25:]
            elif issue == "duplicate":
                pred[-1] = pred[0]
            elif issue == "imbalance":
                ref[0]["cue"] = "ring"
            else:
                ref[0]["cue"] = "pinky"
            self.write(pred, ref)
            with self.subTest(issue=issue), self.assertRaises(ValueError):
                u.score(self.root, "validation")
        self.assertFalse((self.folder/"errors.csv").exists())

    def test_forbidden_truth_extra_fields_and_duplicate_json_names(self):
        pred, ref = rows("validation")
        for dest in [pred[0], pred[0]["predictions"], pred[0]["probabilities"], ref[0]]:
            dest["expected_finger"] = "thumb"
            self.write(pred, ref)
            with self.assertRaises(ValueError):
                u.score(self.root, "validation")
            del dest["expected_finger"]
        self.write(pred, ref)
        path = self.folder/"predictions.jsonl"
        original = path.read_text(encoding="utf-8")
        path.write_text(original.replace('"selected":', '"selected":"thumb","selected":', 1),
                        encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "Duplicate field"):
            u.score(self.root, "validation")

    def test_probability_shape_range_normalization_and_argmax(self):
        for p in ([.25]*4, [.19]*5, [.5, .5, -.2, .2, .0], [.2, .2, .2, .2, float("nan")],
                  [.21, .0, float("inf"), .3, .1], [True, .0, .0, .0, .0],
                  [.0, .0, .0, .5, .5], ["1", .0, .0, .0, .0]):
            pred, ref = rows("validation")
            pred[0]["probabilities"]["selected"] = p
            self.write(pred, ref)
            with self.subTest(p=p), self.assertRaises(ValueError):
                u.score(self.root, "validation")
        pred[0]["probabilities"]["selected"] = [.2]*5
        pred[0]["predictions"]["selected"] = "index"
        self.write(pred, ref)
        with self.assertRaisesRegex(ValueError, "argmax"):
            u.score(self.root, "validation")

    def test_stratified_null_reproducible_and_paired_ties(self):
        truth = np.tile(np.arange(5), 10)
        # Predict one class per run. Stratification guarantees exactly ten hits each draw.
        fixed = np.repeat([0, 1], 25)
        guesses = np.stack([fixed, truth])
        a = u.randomization(truth, guesses, 101)
        self.assertEqual(a, u.randomization(truth, guesses, 101))
        self.assertEqual(a[0]["permutation_p_greater"], 1.)
        self.assertEqual(a[1]["permutation_p_greater"], 1/102)
        self.assertEqual(u.paired(truth == fixed, truth == fixed)["p_two_sided"], 1.)


if __name__ == "__main__":
    unittest.main()
