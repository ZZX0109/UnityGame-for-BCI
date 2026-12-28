"""Synthetic checks for the training-only MI candidate selection."""
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import numpy as np
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import mi_validation as mi
from ofner_gdf import cut_run


EVENTS = [(512, 1540), (2304, 1541), (4096, 1542)]


def signals(seed):
    return np.random.default_rng(seed).normal(size=(61, 5600))


class MiValidationTests(unittest.TestCase):
    def test_disjoint_group_folds_and_validation_barrier(self):
        self.assertEqual(mi.TRAIN, (1, 2, 3, 4, 5, 6))
        self.assertEqual(mi.VALIDATION, (7, 8))
        self.assertEqual([held for _, held in mi.folds()], list(mi.TRAIN))
        for training, held in mi.folds():
            self.assertNotIn(held, training)
            self.assertEqual(set(training) | {held}, set(mi.TRAIN))
        with self.assertRaisesRegex(ValueError, "R01"):
            mi.cross_validate(dict.fromkeys(mi.TRAIN + mi.VALIDATION))
        for runs in ((1, 2, 7), (1, 1), ()):
            with self.assertRaisesRegex(ValueError, "unique"):
                mi.fit_model("power", {}, runs)
        with patch.object(mi, "read_run") as read:
            with self.assertRaisesRegex(ValueError, "outside"):
                mi.read_group(Path("fixture"), (99,), set())
            read.assert_not_called()

    def test_predeclared_ties_and_no_baseline_in_candidate_set(self):
        def row(ba=0.5, macro=0.4, close=0.3, false=0.2):
            return dict(balanced_accuracy=ba, macro_f1=macro,
                        recall={"CLOSE": close}, rest_false_activation_rate=false)
        candidates = {name: row() for name in mi.CANDIDATES}
        candidates[mi.M1] = row(ba=1)
        self.assertEqual(mi.select(candidates), "hierarchy")
        for metric in (dict(false=0.1), dict(close=0.4, false=1),
                       dict(macro=0.5, close=0), dict(ba=0.51, macro=0)):
            candidates["power"] = row(**metric)
            self.assertEqual(mi.select(candidates), "power")

    def test_candidate_features_and_decisions_are_causal(self):
        training = {r: cut_run(signals(r), EVENTS, r, {}) for r in mi.TRAIN}
        source = signals(7)
        first = cut_run(source, EVENTS, 7, {})
        source[:, EVENTS[1][0] + 1280:] *= -2
        changed = cut_run(source, EVENTS, 7, {})
        np.testing.assert_array_equal(first.windows[:2], changed.windows[:2])
        self.assertFalse(np.array_equal(first.windows[-1], changed.windows[-1]))
        cov = mi.covariances(first.windows)
        self.assertEqual(cov.shape, (3, 21, 21))
        np.testing.assert_allclose(np.trace(cov, axis1=1, axis2=2), 1)
        self.assertGreater(np.linalg.eigvalsh(cov).min(), 0)
        self.assertEqual(mi.powers(first.windows).shape, (3, 183))
        with threadpool_limits(limits=1):
            for name in mi.CANDIDATES:
                model = mi.fit_model(name, training, mi.TRAIN)
                original = mi.predict(model, first.windows)
                later = mi.predict(model, changed.windows)
                self.assertEqual(original[:2], later[:2], name)
                self.assertTrue(all(a in mi.LABELS and 0 <= s <= 1 for a, s in original))
                # A single window must not depend on earlier or later validation trials.
                single = mi.predict(model, first.windows[1:2])[0]
                self.assertEqual(single[0], original[1][0])
                self.assertAlmostEqual(single[1], original[1][1], places=10)

    def test_training_feature_reuse_keeps_folds_independent(self):
        training = {r: cut_run(signals(r), EVENTS, r, {}) for r in mi.TRAIN}
        with threadpool_limits(limits=1):
            for name in ("power", "tangent"):
                cache = {}
                for runs, held in mi.folds():
                    plain = mi.fit_model(name, training, runs)
                    cached = mi.fit_model(name, training, runs, features_by_run=cache)
                    x = training[held].windows
                    self.assertEqual(mi.predict(plain, x), mi.predict(cached, x))
                self.assertEqual(set(cache), {(name, r) for r in mi.TRAIN})
                with self.assertRaises(ValueError):
                    mi.fit_model(name, training, (1, 7), features_by_run=cache)

    def test_frozen_evaluation_separates_false_close_from_all_rest_errors(self):
        rows = [dict(run=9, cue=cue, power=action) for cue, action in (
            ("OPEN", "CLOSE"), ("OPEN", "OPEN"), ("CLOSE", "CLOSE"),
            ("REST", "OPEN"), ("REST", "CLOSE"), ("REST", "REST"))]
        metrics = mi.with_close_counts(mi.summarize(rows, ["power"], [9]))
        for group in ("pooled", "R09"):
            m = metrics[group]["power"]
            self.assertEqual(m["rest_false_activations"], 2)
            self.assertEqual(m["rest_as_close"], 1)
            self.assertEqual(m["open_as_close"], 1)
            self.assertEqual(m["false_closes"], 2)
            self.assertEqual(m["false_close_rate"], 2 / 5)
            self.assertEqual(m["correct_closes"], 1)
            self.assertEqual(m["recall"]["CLOSE"], 1)

    def test_frozen_selection_and_gdf_checks_precede_holdout(self):
        self.assertEqual(mi.HOLDOUT, (9, 10))
        saved = dict(candidate="power", train=list(mi.TRAIN), training_hashes=["frozen"] * 6)
        with patch.object(mi, "read_group") as load, patch.object(mi, "fit_model") as fit:
            for change in (dict(candidate="tangent"), dict(train=[1, 2, 3, 4, 5, 6, 7])):
                with self.assertRaisesRegex(ValueError, "frozen"):
                    mi.frozen_models(Path("fixture"), saved | change)
            load.assert_not_called()
            load.return_value = ({}, [{"sha256": "changed"}] * 6)
            with self.assertRaisesRegex(ValueError, "Training inputs"):
                mi.frozen_models(Path("fixture"), saved)
            fit.assert_not_called()
            load.return_value = ({}, [{"sha256": "frozen"}] * 6)
            models = mi.frozen_models(Path("fixture"), saved)
            self.assertEqual(list(models), [mi.M1, "power"])
            self.assertEqual([call.args[2] for call in fit.call_args_list], [mi.TRAIN, mi.TRAIN])

    def test_evaluation_cannot_overwrite_holdout_or_reselect(self):
        with TemporaryDirectory() as directory, patch.object(mi, "cross_validate") as cv:
            report = Path(directory) / "holdout.csv"
            report.write_text("preserve", encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "already exists"):
                mi.main(["--evaluate-frozen", "--data", directory, "--out", directory])
            self.assertEqual(report.read_text(encoding="utf-8"), "preserve")
            cv.assert_not_called()


if __name__ == "__main__":
    unittest.main()
