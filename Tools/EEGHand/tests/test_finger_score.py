"""Synthetic M3 scoring tests with full validation and test manifests."""

import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from finger_score import ID, score


class TestFingerScore(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.inventory = dict(ID, runs=[])
        split = dict(ID, train=list(range(1, 7)), val=[7, 8], test=[9, 10], trials={})
        self.files = {}
        for run in (7, 8, 9, 10):
            group = self.root / "validation" if run < 9 else self.root
            trial_id = f"{run:03}-003"
            split["trials"][str(run)] = [trial_id]
            windows = []
            pred, est, ref = [], [], []
            for seq, targets in enumerate(([0., .25, .5, .75, None], [1., .75, .5, None, None]), 1):
                end = 1024 + (seq-1)*64
                windows.append(dict(trial_id=trial_id, seq=seq, stop_sample_exclusive=end))
                common = dict(ID, run=run, seq=seq, trial_id=trial_id, time_s=end/512, duration_s=.125)
                raw = [0., .25, .5, .75, 1.5] if seq == 1 else [1.25, .75, .5, -20., 0.]
                est.append(dict(common, source="estimate", raw=raw, grip=.5,
                                baseline=.25, mean=.5, template=.375 if seq == 1 else .75))
                ref.append(dict(common, source="glove", fingers=list(targets),
                                grip_ref=.375 if seq == 1 else .75, little_proxy=1. if seq == 1 else None))
                pred.append(dict(common, schema="eeg-hand/1", source="prediction", side="R",
                                 mode="fingers", values=[max(0., min(1., x)) for x in raw]))
            self.inventory["runs"].append(dict(run=run, frames=2, sampling_hz=512, windows=windows))
            for kind, records in (("predictions", pred), ("estimates", est), ("reference", ref)):
                path = group / kind / f"R{run:02}.jsonl"
                path.parent.mkdir(exist_ok=True, parents=True)
                self.files[kind, run] = path, records
        (self.root / "inventory.json").write_text(json.dumps(self.inventory), encoding="utf-8")
        (self.root / "split.json").write_text(json.dumps(split), encoding="utf-8")

    def evaluate(self):
        for path, records in self.files.values():
            path.write_text("".join(json.dumps(r) + "\n" for r in records), encoding="utf-8")
        return score(self.root)

    def test_raw_score_by_run_and_pooled_elapsed_time(self):
        report = self.evaluate()
        self.assertEqual(report, json.loads((self.root / "scores.json").read_text()))
        self.assertEqual(set(report["validation"]["by_run"]), {"R07", "R08"})
        self.assertEqual(set(report["test"]["by_run"]), {"R09", "R10"})
        pooled = report["test"]["pooled"]
        self.assertEqual(pooled["frames"], 4)
        self.assertEqual(pooled["main"]["raw"]["observations"], 14)
        self.assertEqual(pooled["main"]["raw"]["valid_duration_s"], .5)
        self.assertEqual(pooled["main"]["raw"]["coverage"], 14/16)
        self.assertAlmostEqual(pooled["main"]["raw"]["mae"], .25/7)
        thumb = report["test"]["by_run"]["R09"]["fingers"]["thumb"]
        self.assertEqual(thumb["raw"]["mae"], .125)
        self.assertEqual(thumb["raw"]["out_of_range_rate"], .5)
        self.assertEqual(thumb["copy_grip"]["mae"], .5)
        self.assertAlmostEqual(thumb["raw"]["correlation"], 1.)
        self.assertIsNone(thumb["copy_grip"]["correlation"])
        self.assertEqual(pooled["hand"]["grip"]["mae"], .1875)
        self.assertEqual(pooled["hand"]["baseline"]["mae"], .3125)
        self.assertIsNone(pooled["hand"]["mean"]["correlation"])
        self.assertEqual(pooled["hand"]["template"]["mae"], 0.)

    def test_shared_mask_for_centering_and_proxy_exclusion(self):
        pooled = self.evaluate()["test"]["pooled"]
        thumb = pooled["fingers"]["thumb"]
        # The second frame has three valid values. Centering removes 1/3
        # of thumb's .25 error. The missing ring's -20 must not contribute.
        self.assertAlmostEqual(thumb["residual"]["mae"], 1/12)
        self.assertEqual(thumb["copy_residual"]["mae"], (.375 + .25)/2)
        self.assertIsNone(thumb["copy_residual"]["correlation"])
        self.assertFalse(pooled["fingers"]["little"]["evaluable"])
        self.assertIsNone(pooled["fingers"]["little"]["raw"]["mae"])
        self.assertEqual(pooled["little_proxy"]["coverage"], .5)
        self.assertEqual(pooled["little_proxy"]["mae"], .5)
        for run in (9, 10):
            self.files["estimates", run][1][0]["raw"][4] = 100.
            self.files["reference", run][1][0]["little_proxy"] = 0.
        updated = self.evaluate()["test"]["pooled"]
        self.assertEqual(updated["main"], pooled["main"])
        self.assertEqual(updated["hand"], pooled["hand"])
        self.assertEqual(updated["little_proxy"]["mae"], 100.)

    def test_one_digit_has_no_residual_or_grip(self):
        self.files["reference", 9][1][1].update(fingers=[1., None, None, None, None], grip_ref=None)
        run = self.evaluate()["test"]["by_run"]["R09"]
        self.assertEqual(run["fingers"]["thumb"]["raw"]["valid_frames"], 2)
        self.assertEqual(run["fingers"]["thumb"]["residual"]["valid_frames"], 1)
        self.assertEqual(run["hand"]["baseline"]["valid_frames"], 1)

    def test_incomplete_or_misaligned_output_cannot_publish(self):
        for kind in ("predictions", "estimates", "reference"):
            self.files[kind, 10][1].pop()
        with self.assertRaisesRegex(ValueError, "inventory mismatch"):
            self.evaluate()
        self.assertFalse((self.root / "scores.json").exists())

    def test_reject_mislabelled_proxy_invalid_median_or_clipping(self):
        for kind, field, change in (
                ("reference", "fingers", [0., .25, .5, .75, .5]), ("reference", "grip_ref", .2),
                ("reference", "little_proxy", 1.5), ("estimates", "grip", float("nan")),
                ("estimates", "raw", [1., .2]), ("predictions", "values", [.7]*5),
                ("predictions", "time_s", 1.99), ("reference", "seq", 2),
                ("predictions", "side", "L"), ("predictions", "session", "MI")):
            with self.subTest(field=field):
                r = self.files[kind, 7][1][0]
                original = r[field]
                r[field] = change
                with self.assertRaises(ValueError):
                    self.evaluate()
                r[field] = original
        self.assertFalse((self.root / "scores.json").exists())

    def test_reject_full_run_loss_and_unverifiable_inventory(self):
        (self.root / "inventory.json").unlink()
        with self.assertRaisesRegex(ValueError, "required M3 inventory"):
            self.evaluate()
        (self.root / "inventory.json").write_text(json.dumps(self.inventory), encoding="utf-8")
        for kind in ("predictions", "estimates", "reference"):
            path, _ = self.files.pop((kind, 10))
            path.unlink()
        with self.assertRaisesRegex(ValueError, "expected only runs"):
            self.evaluate()
