"""Synthetic checks for the retrospective movement-only specialist."""
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import Mock, patch

import numpy as np
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import movement_gate as gate
from ofner_gdf import EEG, FS, cut_run, extract


EVENTS = [(512, 1540), (2304, 1541), (4096, 1542)]


def fixture(run):
    eeg = np.random.default_rng(run).normal(size=(61, 5600))
    return cut_run(eeg, EVENTS, run, {})


class MovementGateTests(unittest.TestCase):
    def test_only_distinct_training_runs_and_both_movement_classes(self):
        with patch.object(gate.ofner, "fit") as fit:
            for runs in ((), (1, 1), (0,), (1, 7), (8,), (9,), (10,)):
                with self.subTest(runs=runs), self.assertRaisesRegex(ValueError, "unique"):
                    gate.train({}, runs)
            fit.assert_not_called()
            one_class = fixture(1)
            one_class.trials.pop(0)
            one_class.windows = one_class.windows[1:]
            with self.assertRaisesRegex(ValueError, "Missing movement"):
                gate.train({1: one_class}, (1,))

    def test_real_m1_is_unchanged_and_specialist_scaler_excludes_rest_and_held_runs(self):
        epochs = {n: fixture(n) for n in (1, 2, 3, 7, 9)}
        runs = (1, 3)
        for n in runs:
            epochs[n].windows[2] *= 100
        with threadpool_limits(limits=1):
            models = gate.train(epochs, runs)
            baseline = gate.ofner.fit(epochs, runs)[0]
            original, gated = gate.classify(models, epochs[9].windows)
            self.assertEqual(original, gate.ofner.infer(baseline, epochs[9].windows)[0])
        self.assertEqual(set(models[1].classes_), {"OPEN", "CLOSE"})
        x = np.concatenate([epochs[n].windows[:2] for n in runs])
        scaler = models[1].named_steps["standardscaler"]
        self.assertEqual(scaler.n_samples_seen_, 4)
        np.testing.assert_allclose(scaler.mean_, gate.powers(x).mean(axis=0))
        for a, b in zip(original, gated, strict=True):
            self.assertEqual(a[0] == "REST", b[0] == "REST")
            if a[0] == "REST":
                self.assertEqual(a, b)

    def test_gate_uses_prediction_even_when_rest_label_disagrees(self):
        # Trial 1 is CLOSE but M1 predicts REST. Trial 3 is an actual REST false activation.
        original = [("REST", .6), ("CLOSE", .7), ("OPEN", .8)]
        specialist = Mock(classes_=np.array(["OPEN", "CLOSE"]))
        specialist.predict_proba.return_value = np.array([[.99, .01], [.8, .2], [.1, .9]])
        with patch.object(gate.ofner, "infer", return_value=(original, 0)):
            rows = gate.assess((None, specialist), fixture(7), 7)
        self.assertEqual([(r["movement_power"], r["movement_power_score"]) for r in rows],
                         [("REST", .6), ("OPEN", .8), ("CLOSE", .9)])
        scores = gate.with_close_counts(gate.summarize(rows, (gate.M1, gate.GATED), [7]))
        first, second = (scores["pooled"][key] for key in (gate.M1, gate.GATED))
        self.assertEqual((first["correct"], second["correct"], second["n"]), (0, 1, 3))
        self.assertEqual((first["rest_false_activations"], second["rest_false_activations"]), (1, 1))
        self.assertEqual((first["rest_as_close"], second["rest_as_close"]), (0, 1))

    def test_cue_labels_eog_glove_and_future_samples_cannot_drive_decisions(self):
        rng = np.random.default_rng(7)
        names = EEG + [f"aux{i}" for i in range(35)]
        signals = rng.normal(size=(64, 5600))
        auxiliary = rng.uniform(size=(32, 700))
        batch = extract(names, signals, FS, EVENTS, 7, {}, auxiliary=auxiliary)
        signals[61:] = np.nan
        auxiliary[:] = np.nan
        relabeled = [(512, 1542), (2304, 1540), (4096, 1541)]
        changed = extract(names, signals, FS, relabeled, 7, {}, auxiliary=auxiliary)
        np.testing.assert_array_equal(batch.windows, changed.windows)
        signals[:61, 2304 + 5 * FS // 2:] *= -3
        future = extract(names, signals, FS, relabeled, 7, {}, auxiliary=auxiliary)
        np.testing.assert_array_equal(batch.windows[:2], future.windows[:2])
        self.assertFalse(np.array_equal(batch.windows[2], future.windows[2]))
        with threadpool_limits(limits=1):
            models = gate.train({n: fixture(n) for n in (1, 2, 3)}, (1, 2, 3))
            rows = gate.assess(models, batch, 7)
            altered = gate.assess(models, changed, 7)
            after = gate.assess(models, future, 7)
        self.assertNotEqual([r["cue"] for r in rows], [r["cue"] for r in altered])
        for key in ("M1", "M1_score", "movement_power", "movement_power_score"):
            self.assertEqual([r[key] for r in rows], [r[key] for r in altered])
            self.assertEqual([r[key] for r in rows[:2]], [r[key] for r in after[:2]])

    def test_malformed_specialist_output_is_rejected_before_export(self):
        batch = fixture(7)
        original = [("REST", .5), ("OPEN", .6), ("CLOSE", .7)]
        classes = ["OPEN", "CLOSE"]
        valid = np.full((3, 2), .5)
        invalid = [
            (classes, np.full((3, 2), np.nan)),
            (classes, np.tile([1.1, -.1], (3, 1))),
            (classes, np.array([[.5, .5], [.7, .1], [.3, .7]])),
            (classes, valid[:2]),
            (classes, np.ones((3, 1))),
            (["OPEN", "REST"], valid),
            (["OPEN", "OPEN"], valid),
            (["OPEN", "CLOSE", "OPEN"], valid),
        ]
        with patch.object(gate.ofner, "infer", return_value=(original, 0)), \
                patch.object(gate.ofner, "export") as export:
            for labels, scores in invalid:
                with self.subTest(labels=labels, scores=scores):
                    specialist = Mock(classes_=np.array(labels))
                    specialist.predict_proba.return_value = scores
                    with self.assertRaisesRegex(ValueError, "Invalid movement"):
                        gate.assess((None, specialist), batch, 7, Path("fixture"), {})
            export.assert_not_called()

    def test_changed_rest_mask_is_rejected_before_export(self):
        original = [("REST", .5), ("OPEN", .6), ("CLOSE", .7)]
        for i, change in ((0, ("CLOSE", .9)), (1, ("REST", .9))):
            invalid = original.copy()
            invalid[i] = change
            with patch.object(gate, "classify", return_value=(original, invalid)), \
                    patch.object(gate.ofner, "export") as export:
                with self.assertRaisesRegex(ValueError, "rest"):
                    gate.assess(None, fixture(7), 7, Path("fixture"), {})
                export.assert_not_called()

    def test_duplicate_recordings_cannot_enter_training_under_different_run_ids(self):
        def read(path, run, audit, decode):
            audit.update(run=run, file=path.name, sha256="a" * 64, windows=[], sampling_hz=FS)
            return fixture(run)

        files = {n: Path(f"R{n:02}.gdf") for n in range(1, 11)}
        with TemporaryDirectory() as directory, patch.object(gate, "discover", return_value=files), \
                patch.object(gate, "read_run", side_effect=read), patch.object(gate, "train") as fit:
            with self.assertRaisesRegex(ValueError, "Duplicate source"):
                gate.run_comparison(Path(directory), Path(directory), "ME")
            fit.assert_not_called()

    def test_cv_excludes_held_run_and_final_model_is_frozen_before_validation(self):
        files = {n: Path(f"R{n:02}.gdf") for n in range(1, 11)}
        trace = []
        evaluated = []
        batches = {}

        def read(path, run, audit, decode):
            trace.append(("read", run))
            audit.update(run=run, file=path.name, sha256=f"{run:064x}", windows=[], sampling_hz=FS)
            batches[run] = fixture(run)
            return batches[run]

        def train(data, runs):
            self.assertEqual(set(data), set(range(1, 7)))
            trace.append(("fit", tuple(runs)))
            return runs

        def classify(runs, windows):
            held = next(n for n, b in batches.items() if b.windows is windows)
            self.assertNotIn(held, runs)
            evaluated.append((held, tuple(runs)))
            decisions = [("REST", .9)] * len(windows)
            return decisions, decisions

        with TemporaryDirectory() as directory, patch.object(gate, "discover", return_value=files), \
                patch.object(gate, "read_run", side_effect=read), patch.object(gate, "train", side_effect=train), \
                patch.object(gate, "classify", side_effect=classify), patch.object(gate, "describe"):
            out = Path(directory)
            gate.run_comparison(out, out, "MI")
            expected = [("read", n) for n in range(1, 7)]
            expected += [("fit", tuple(n for n in range(1, 7) if n != held)) for held in range(1, 7)]
            expected += [("fit", tuple(range(1, 7)))] + [("read", n) for n in range(7, 11)]
            self.assertEqual(trace, expected)
            self.assertEqual(evaluated, [(held, tuple(n for n in range(1, 7) if n != held))
                                         for held in range(1, 11)])
            for group, folder, runs in (("val", out/"validation", [7, 8]), ("test", out, [9, 10])):
                split = json.loads((folder/"split.json").read_text(encoding="utf-8"))
                self.assertEqual(split["evaluation_group"], group)
                self.assertEqual(split[group], runs)
                self.assertEqual(sorted(p.name for p in (folder/"predictions").iterdir()),
                                 [f"R{n:02}.jsonl" for n in runs])
            with self.assertRaises(FileExistsError):
                gate.run_comparison(out, out, "MI")


if __name__ == "__main__":
    unittest.main()
