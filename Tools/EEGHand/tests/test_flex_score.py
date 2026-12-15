"""Synthetic trial, reference-mask and pooled scoring tests for Miller ECoG."""
import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from flex_score import score


def fixture(cues=None):
    rows = []
    for trial, cue in enumerate(cues or [1, 2, 3, 4, 5] * 6, 121):
        target = [float(i == cue) for i in range(1, 6)]
        for slot in range(16):
            rows.append(dict(trial=trial, slot=slot, cue=cue, stop=4000 * trial + 125 * (slot + 1),
                             ref=target.copy(), raw=target.copy(), copy=.2,
                             predicted=cue, base_predicted=1))
    return rows


class TestFlexScore(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)

    def write(self, rows, record="bp"):
        path = self.root / record / "test.jsonl"
        path.parent.mkdir(exist_ok=True)
        path.write_text("".join(json.dumps(r) + "\n" for r in rows), encoding="utf-8")

    def test_per_trial_classification_and_per_frame_regression(self):
        self.write(fixture())
        report = score(self.root)
        self.assertEqual(report, json.loads((self.root / "scores.json").read_text()))
        self.assertEqual(report["modality"], "ECoG")
        self.assertEqual(set(report["sha256"]), {"bp/test.jsonl"})
        pooled = report["pooled"]
        self.assertEqual(pooled, report["by_record"]["bp"])
        self.assertEqual((pooled["n_trials"], pooled["n_frames"]), (30, 480))
        predicted = pooled["classification"]["predicted"]
        base = pooled["classification"]["base_predicted"]
        self.assertEqual((predicted["n"], predicted["correct"]), (30, 30))
        self.assertEqual(predicted["balanced_accuracy_all_five"], 1)
        self.assertEqual(base["confusion"][4], [6, 0, 0, 0, 0])
        self.assertEqual(base["accuracy"], .2)
        self.assertEqual((base["correct_by_class"]["little"], base["support"]["little"]), (0, 6))
        self.assertEqual(pooled["main"]["raw"]["n"], 2400)
        little = pooled["fingers"]["little"]
        self.assertEqual(little["raw"]["n"], 480)
        self.assertAlmostEqual(little["raw"]["r"], 1.)
        self.assertIsNone(little["copy"]["r"])
        self.assertEqual(little["residual"]["mae"], 0.)
        self.assertAlmostEqual(little["zero_residual"]["mae"], .32)
        self.assertAlmostEqual(little["copy"]["mae"], .32)
        self.assertEqual(pooled["isolation"]["by_cue"]["little"]["n_trials"], 6)
        self.assertEqual(pooled["isolation"]["pooled"]["ref_mean"], 1.)
        self.assertEqual(pooled["isolation"]["pooled"]["raw_mean"], 1.)

    def test_record_local_trial_ids_and_missing_class_are_not_double_counted(self):
        self.write(fixture())
        second = fixture([5] * 30)
        for row in second:
            row["predicted"] = 2
        self.write(second, "cc")
        report = score(self.root)
        rec = report["by_record"]["cc"]["classification"]["predicted"]
        self.assertEqual(rec["missing_classes"], ["thumb", "index", "middle", "ring"])
        self.assertIsNone(rec["recall"]["thumb"])
        self.assertIsNone(rec["balanced_accuracy_all_five"])
        pooled = report["pooled"]["classification"]["predicted"]
        self.assertEqual((pooled["n"], pooled["correct"], pooled["accuracy"]), (60, 30, .5))
        self.assertEqual(pooled["support"]["little"], 36)
        self.assertEqual(pooled["correct_by_class"]["little"], 6)
        self.assertAlmostEqual(pooled["balanced_accuracy"], (4 + 6 / 36) / 5)

    def test_missing_references_never_imputed_or_used_for_centering(self):
        rows = fixture()
        for row in rows:
            row.update(ref=[1., .5, None, None, None], raw=[1.5, .5, 12., -42., 6.])
        rows[0]["ref"][1] = None
        self.write(rows)
        pooled = score(self.root)["pooled"]
        thumb = pooled["fingers"]["thumb"]
        self.assertEqual(thumb["raw"]["mae"], .5)
        self.assertEqual(thumb["raw"]["out_of_range_rate"], 1.)
        self.assertEqual(thumb["residual"]["n"], 479)
        self.assertEqual(thumb["residual"]["mae"], .25)
        self.assertEqual(thumb["zero_residual"]["mae"], .25)
        self.assertEqual(pooled["main"]["raw"]["n"], 959)
        self.assertEqual(pooled["main"]["residual"]["n"], 958)
        self.assertIsNone(pooled["fingers"]["little"]["raw"]["mae"])
        self.assertIsNone(pooled["isolation"]["by_cue"]["little"]["ref_mean"])
        self.assertEqual(pooled["isolation"]["by_cue"]["thumb"]["n_frames"], 95)
        self.assertEqual(pooled["isolation"]["by_cue"]["thumb"]["raw_mean"], 1.)

    def test_isolation_weights_trials_equally_despite_gaps(self):
        rows = fixture([5, 5] + [1] * 28)
        for row in rows[1:16]:
            row["ref"][4] = None
        for row in rows[16:32]:
            row.update(ref=[.5] * 5, raw=[1., 1., 1., 1., 0.])
        self.write(rows)
        little = score(self.root)["pooled"]["isolation"]["by_cue"]["little"]
        self.assertEqual((little["n_trials"], little["n_frames"]), (2, 17))
        self.assertEqual((little["ref_mean"], little["raw_mean"], little["copy_mean"]), (.5, 0., 0.))
        self.assertEqual(little["mae"], .5)
        self.assertAlmostEqual(little["r"], 1.)

    def test_incomplete_out_of_order_and_duplicate_exports_fail(self):
        with self.assertRaises(ValueError):
            score(self.root)
        rows = fixture()
        for bad in ([], rows[:-1], rows[:-16], rows[16:], rows[1:], rows + rows[-16:],
                    rows[:32] + rows[16:32] + rows[48:], rows[:1] + rows[2:]):
            with self.subTest(size=len(bad)):
                self.write(bad)
                with self.assertRaises(ValueError):
                    score(self.root)
        self.assertFalse((self.root / "scores.json").exists())

    def test_invalid_reference_score_label_or_timing_fails_before_export(self):
        rows = fixture()
        changes = [dict(trial=120), dict(slot=True), dict(slot=0), dict(stop=rows[1]["stop"]+1),
                   dict(cue=0), dict(cue=2), dict(predicted=2), dict(base_predicted=2),
                   dict(predicted=6), dict(predicted=1.), dict(raw=[0.] * 4), dict(copy=float("nan")),
                   dict(raw=[float("inf")] * 5), dict(ref=[1.1] * 5), dict(ref=[None] * 4),
                   dict(ref=[False] * 5), dict(extra=1)]
        for change in changes:
            with self.subTest(change=change):
                self.write([rows[0], rows[1] | change, *rows[2:]])
                with self.assertRaises(ValueError):
                    score(self.root)
        rows[16]["stop"] = rows[15]["stop"]
        self.write(rows)
        with self.assertRaisesRegex(ValueError, "overlapping"):
            score(self.root)
        self.assertFalse((self.root / "scores.json").exists())


if __name__ == "__main__":
    unittest.main()
