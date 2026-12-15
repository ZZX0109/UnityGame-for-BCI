"""Exercise offline matching, fixed-label metrics and the six bundled replay files."""

import csv
import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import legacy_score
from score import score


def write_rows(path, rows):
    path.write_text("".join(json.dumps(r) + "\n" for r in rows), encoding="utf-8")


def read_csv(path):
    with path.open(encoding="utf-8", newline="") as f:
        return list(csv.DictReader(f))


class TestScore(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.pred, self.truth, self.out = (self.root / name for name in
                                           ("predictions", "reference", "report"))
        self.pred.mkdir()
        self.truth.mkdir()
        self.model = self.root / "model_meta.json"
        self.model.write_text('{"majority_action":"CLOSE"}', encoding="utf-8")
        self.split = self.root / "split.json"
        self.manifest = {"train": [1, 2], "val": [7], "test": [9, 10], "trials": {}}
        for run in (9, 10):
            self.p, self.t = [], []
            for i, (label, action) in enumerate(zip(("OPEN", "CLOSE", "REST"),
                                                     ("OPEN", "CLOSE", "OPEN")), 1):
                key = dict(schema="eeg-hand/1", dataset="Ofner2017", session="ME",
                           subject="S02", run=run, trial_id=f"{run:03}-{i:03}")
                self.p.append(dict(key, source="prediction", side="R", mode="class",
                                   action=action, seq=i, score=.05, time_s=4*i+2.5, duration_s=.5))
                self.t.append(dict(key, source="labels", expected_action=label, cue_time_s=4*i))
            self.manifest["trials"][str(run)] = [p["trial_id"] for p in self.p]
            self.pred_file, self.ref_file = self.pred / f"R{run}.jsonl", self.truth / f"R{run}.jsonl"
            write_rows(self.pred_file, self.p)
            write_rows(self.ref_file, reversed(self.t))
        self.split.write_text(json.dumps(self.manifest), encoding="utf-8")

    def run_score(self):
        return score(self.pred, self.truth, self.out)

    def test_pair_by_full_key_even_if_reference_shuffled(self):
        result = self.run_score()
        self.assertEqual(result, json.loads((self.out / "metrics.json").read_text()))
        self.assertEqual(result["n"], 6)
        self.assertEqual(result["confusion"], [[2, 0, 0], [0, 2, 0], [2, 0, 0]])
        self.assertAlmostEqual(result["balanced_accuracy"], 2/3)
        self.assertAlmostEqual(result["macro_f1"], 5/9)
        self.assertEqual(result["rest_false_activation_rate"], 1)
        self.assertEqual(result["majority_baseline"]["action"], "CLOSE")
        self.assertAlmostEqual(result["majority_baseline"]["balanced_accuracy"], 1/3)
        self.assertEqual(result["by_run"]["R09"]["correct"], 2)
        self.assertEqual(result["by_run"]["R10"]["rest_false_activations"], 1)
        self.assertEqual(result["evaluation_group"], "test")
        self.assertEqual(read_csv(self.out / "confusion.csv")[-1]["OPEN"], "2")
        errors = read_csv(self.out / "errors.csv")
        self.assertEqual([e["trial_id"] for e in errors], ["009-003", "010-003"])
        self.assertEqual(errors[0]["score"], "0.05")

    def test_missing_or_duplicate_pair_is_never_dropped(self):
        for rows, cause in [(self.t[:2], "missing references"), (self.t + self.t, "duplicate"),
                            ([], "empty file"), ([dict(t, session="MI") for t in self.t], "one dataset")]:
            with self.subTest(cause=cause):
                write_rows(self.ref_file, rows)
                with self.assertRaisesRegex(ValueError, cause):
                    self.run_score()
                self.assertFalse(self.out.exists())
        write_rows(self.ref_file, self.t)
        write_rows(self.pred_file, self.p[:2])
        with self.assertRaisesRegex(ValueError, "missing predictions"):
            self.run_score()
        write_rows(self.pred_file, self.p + self.p)
        with self.assertRaisesRegex(ValueError, "duplicate trial"):
            self.run_score()

    def test_split_rejects_loss_on_both_sides(self):
        write_rows(self.pred_file, self.p[:2])
        write_rows(self.ref_file, self.t[:2])
        with self.assertRaisesRegex(ValueError, "trial list mismatch"):
            self.run_score()
        self.pred_file.unlink()
        self.ref_file.unlink()
        with self.assertRaisesRegex(ValueError, "runs do not match"):
            self.run_score()

    def test_validation_group_and_training_isolation(self):
        self.manifest.update(evaluation_group="val", val=[9, 10], test=[7])
        self.split.write_text(json.dumps(self.manifest), encoding="utf-8")
        self.assertEqual(self.run_score()["evaluation_group"], "val")
        self.manifest["train"].append(9)
        self.split.write_text(json.dumps(self.manifest), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "overlap"):
            self.run_score()

    def test_missing_baseline_is_not_derived_from_test_labels(self):
        self.model.unlink()
        self.assertIsNone(self.run_score()["majority_baseline"])
        self.model.write_text('{"majority_action":"left"}', encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "majority_action"):
            self.run_score()

    def test_fit_runs_and_majority_must_match_training_metadata(self):
        meta = dict(majority_action="CLOSE", fit_runs=[1, 10],
                    training_counts={"CLOSE": 3, "OPEN": 6, "REST": 3})
        self.model.write_text(json.dumps(meta), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "fit_runs"):
            self.run_score()
        meta["fit_runs"] = [1, 2]
        self.model.write_text(json.dumps(meta), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "majority mismatch"):
            self.run_score()

    def test_invalid_source_fields_timings_and_confidences(self):
        for change in (dict(source="labels"), dict(expected_action="OPEN"), dict(side="L"),
                       dict(score=float("nan")), dict(score=1.1), dict(score=True),
                       dict(action="REJECT"), dict(seq=1), dict(time_s=6.9),
                       dict(duration_s=0), dict(time_s=10.4), dict(run=9), dict(session="MI")):
            with self.subTest(change=change):
                write_rows(self.pred_file, [self.p[0], dict(self.p[1], **change), self.p[2]])
                with self.assertRaises(ValueError):
                    self.run_score()
                self.assertFalse(self.out.exists())

    def test_duplicate_json_fields_report_location(self):
        self.pred_file.write_text('{"seq":1,"seq":2}\n', encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "R10.jsonl:1: duplicate JSON field"):
            self.run_score()

    def test_legacy_regression_on_bundled_samples(self):
        result = legacy_score.audit(legacy_score.REPLAYS, self.out)
        self.assertEqual(result["n"], 157)
        self.assertEqual(len(result["sha256"]), 6)
        for sid, n, hit, ba in [("S001", 52, 10, .0833), ("S002", 53, 12, .2783),
                                ("S003", 52, 17, .4664)]:
            metrics = result["subjects"][sid]
            self.assertEqual((metrics["n"], metrics["correct"]), (n, hit))
            self.assertAlmostEqual(metrics["balanced_accuracy"], ba, places=4)
        trials = read_csv(self.out / "trials.csv")
        pairs = [(row["time_ms"], row["expected_intent"], row["intent"])
                 for row in trials if row["subject"] == "S002" and row["run"] == "R12"]
        self.assertEqual(pairs[:5], [("2500", "rest", "rest"), ("6600", "left", "right"),
                                    ("10700", "rest", "right"), ("14800", "right", "right"),
                                    ("18900", "rest", "rest")])
