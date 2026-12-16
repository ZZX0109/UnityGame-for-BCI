"""M2 synthetic scoring checks. No model fitting or real signal claims."""

import csv
import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from grip_score import score


class GripScoreTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.pred, self.truth, self.est = (self.root / n for n in ("predictions", "reference", "estimates"))
        self.out = self.root / "report"
        for d in (self.pred, self.truth, self.est):
            d.mkdir()
        self.p, self.t, self.e = [], [], []
        for seq, (raw, ref) in enumerate([(-.25, 0.), (.5, .5), (1.25, 1.)], 1):
            common = dict(dataset="Ofner2017", subject="S02", session="ME", run=9,
                          trial_id="009-003", seq=seq, time_s=2 + seq / 8, duration_s=.125)
            self.p.append(dict(common, schema="eeg-hand/1", source="prediction", side="R",
                               mode="grip", values=[max(0., min(1., raw))]))
            self.t.append(dict(common, source="glove", grip_ref=ref, valid_fingers=4,
                               fingers=[ref]*4 + [None]))
            self.e.append(dict(common, source="estimate", raw=raw, mean=.5, template=1-ref))

    def write_run(self, run):
        for directory, data in ((self.pred, self.p), (self.truth, self.t), (self.est, self.e)):
            rows = [dict(row, run=run) for row in data]
            (directory / f"R{run:02d}.jsonl").write_text(
                "".join(json.dumps(row) + "\n" for row in rows), encoding="utf-8")

    def evaluate(self):
        self.write_run(9)
        return score(self.pred, self.truth, self.out)

    def pairs(self):
        with (self.out / "pairs.csv").open(encoding="utf-8", newline="") as f:
            return list(csv.DictReader(f))

    def manifests(self, group="test", runs=(9,)):
        identity = dict(dataset="Ofner2017", subject="S02", session="ME")
        split = dict(identity, train=[1, 2], val=[7], test=[10], trials={})
        split[group] = list(runs)
        inventory = dict(identity, runs=[])
        for run in runs:
            windows = [dict(trial_id=r["trial_id"], seq=r["seq"],
                            stop_sample_exclusive=int(512*r["time_s"])) for r in self.p]
            inventory["runs"].append(dict(run=run, sampling_hz=512, frames=len(windows), windows=windows))
            split["trials"][str(run)] = [windows[0]["trial_id"]]
        for name, obj in (("split", split), ("inventory", inventory)):
            (self.root / f"{name}.json").write_text(json.dumps(obj), encoding="utf-8")

    def test_complete_inventory_and_standalone_visibility(self):
        self.assertFalse(self.evaluate()["inventory_check"]["verified"])
        self.manifests()
        result = self.evaluate()
        self.assertEqual(result["inventory_check"], dict(
            verified=True, group="test", runs=[9], expected_frames=3))
        self.assertTrue({"inventory.json", "split.json"} <= result["sha256"].keys())

    def test_validation_uses_inventory_above_validation_directory(self):
        self.manifests("val")
        self.pred, self.truth, self.est = (self.root / "validation" / name for name in
                                          ("predictions", "reference", "estimates"))
        for directory in (self.pred, self.truth, self.est):
            directory.mkdir(parents=True)
        self.assertEqual(self.evaluate()["inventory_check"]["group"], "val")
        self.manifests("test")
        with self.assertRaisesRegex(ValueError, "R07"):
            self.evaluate()

    def test_shared_run_or_frame_loss_fails_before_publication(self):
        self.manifests(runs=(9, 10))
        with self.assertRaisesRegex(ValueError, "inventory mismatch.*Missing 3"):
            self.evaluate()
        self.manifests()
        for records in (self.p, self.t, self.e):
            records.pop(1)
        with self.assertRaisesRegex(ValueError, "inventory mismatch.*Missing 1"):
            self.evaluate()
        self.assertFalse(self.out.exists())

    def test_inventory_catches_shared_schedule_changes_and_one_bad_stream(self):
        self.manifests()
        for change in (dict(trial_id="009-004"), dict(seq=4), dict(duration_s=.25), dict(time_s=3.)):
            with self.subTest(change=change):
                originals = [s[-1] for s in (self.p, self.t, self.e)]
                for records in (self.p, self.t, self.e):
                    records[-1] = dict(records[-1], **change)
                with self.assertRaisesRegex(ValueError, "inventory mismatch"):
                    self.evaluate()
                for records, original in zip((self.p, self.t, self.e), originals):
                    records[-1] = original
        self.e.pop()
        with self.assertRaisesRegex(ValueError, "estimate: test inventory mismatch"):
            self.evaluate()
        self.t.pop()
        with self.assertRaisesRegex(ValueError, "glove: test inventory mismatch"):
            self.evaluate()

    def test_valid_grip_requires_median_and_at_least_three_fingers(self):
        self.t[1].update(fingers=[.2, .6, .4, .9, None], grip_ref=.5)
        self.assertEqual(self.evaluate()["valid_frames"], 3)
        for value in (.4, None):
            self.t[1]["grip_ref"] = value
            with self.assertRaisesRegex(ValueError, "R09.jsonl:2: grip_ref.*median"):
                self.evaluate()
        self.t[1].update(fingers=[.4, .6, None, None, None], valid_fingers=2, grip_ref=.5)
        with self.assertRaisesRegex(ValueError, "at least three"):
            self.evaluate()

    def test_unclipped_clipped_two_baselines_and_runs(self):
        self.write_run(10)
        result = self.evaluate()
        self.assertEqual(json.loads((self.out / "metrics.json").read_text()), result)
        self.assertEqual(result["union_frames"], 6)
        self.assertEqual(result["by_run"]["R10"]["valid_frames"], 3)
        self.assertEqual(result["valid_duration_s"], .75)
        self.assertEqual(result["raw_out_of_range_rate"], 2/3)
        self.assertEqual(result["raw"]["mae"], 1/6)
        self.assertAlmostEqual(result["raw"]["correlation"], 1)
        self.assertEqual(result["display"]["mae"], 0)
        self.assertEqual(result["mean"]["mae"], 1/3)
        self.assertIsNone(result["mean"]["correlation"])
        self.assertAlmostEqual(result["template"]["correlation"], -1)
        self.assertEqual(result["finger_coverage"]["little"], 0)
        self.assertEqual(self.pairs()[0]["raw"], "-0.25")
        self.assertEqual(self.pairs()[0]["display"], "0.0")
        self.assertEqual(len(result["sha256"]), 6)

    def test_two_way_union_and_missing_estimates(self):
        self.p.pop(0)
        self.t.pop(1)
        self.e.pop(2)
        result = self.evaluate()
        self.assertEqual(result["union_frames"], 3)
        self.assertEqual(result["matched_frames"], 1)
        self.assertEqual(result["unmatched_rate"], 2/3)
        self.assertEqual(result["valid_frames"], 0)
        self.assertIsNone(result["raw"]["mae"])
        self.assertEqual([r["status"] for r in self.pairs()],
                         ["missing_prediction", "missing_reference", "missing_estimate"])

    def test_incomplete_glove_references_and_constant_target(self):
        self.t[0].update(grip_ref=None, fingers=[0., 0., None, None, None], valid_fingers=2)
        self.t[1].update(grip_ref=1., fingers=[1., 1., 1., None, None], valid_fingers=3)
        result = self.evaluate()
        self.assertEqual(result["glove_coverage"], 2/3)
        self.assertEqual(result["coverage"], 2/3)
        self.assertEqual(result["valid_duration_s"], .25)
        self.assertIsNone(result["raw"]["correlation"])
        self.assertEqual(self.pairs()[0]["grip_ref"], "")
        self.assertEqual(self.pairs()[0]["status"], "missing_glove")

    def test_do_not_shift_reference_even_when_seq_matches(self):
        for r in self.t:
            r["time_s"] += .125
        result = self.evaluate()
        self.assertEqual(result["union_frames"], 4)
        self.assertEqual(result["time_comparisons"], 3)
        self.assertEqual(result["time_mismatches"], 3)
        self.assertEqual(result["time_bias_s"], -.125)
        self.assertEqual(result["max_abs_time_bias_s"], .125)
        self.assertEqual(result["status_counts"]["reference_mismatch"], 2)
        self.assertEqual(result["unmatched_rate"], 1)
        self.assertEqual(result["coverage"], 0)
        self.assertIsNone(result["display"]["correlation"])

    def test_trial_key_and_estimate_seq_checked_independently(self):
        self.t[0]["trial_id"] = "009-007"
        self.e[2]["seq"] = 4
        result = self.evaluate()
        self.assertEqual(result["union_frames"], 4)
        self.assertEqual(result["valid_frames"], 1)
        self.assertEqual(result["status_counts"]["estimate_mismatch"], 1)
        self.assertEqual(result["time_comparisons"], 2)

    def test_reject_duplicate_key_or_seq(self):
        self.t.append(self.t[0])
        with self.assertRaisesRegex(ValueError, "R09.jsonl:4: duplicate glove frame"):
            self.evaluate()
        self.t.pop()
        self.p[2]["seq"] = 2
        with self.assertRaisesRegex(ValueError, "duplicate or decreasing seq"):
            self.evaluate()
        self.assertFalse(self.out.exists())

    def test_prediction_protocol_and_invalid_inputs(self):
        for records, change in ((self.p, dict(values=[2.])), (self.p, dict(grip_ref=.5)),
                                (self.p, dict(mode="class")), (self.p, dict(side="L")),
                                (self.p, dict(time_s=2.2)), (self.t, dict(valid_fingers=5)),
                                (self.t, dict(session="MI")), (self.t, dict(fingers=[.5])),
                                (self.e, dict(raw=float("inf"))), (self.e, dict(mean=True))):
            with self.subTest(change=change):
                old = records[1]
                records[1] = dict(old, **change)
                with self.assertRaises(ValueError):
                    self.evaluate()
                records[1] = old

    def test_unpaired_estimate_and_clipping_mismatch_remain_visible(self):
        self.p[0]["values"] = [.7]
        self.p.pop()
        self.t.pop()
        result = self.evaluate()
        self.assertEqual(result["union_frames"], 2)
        self.assertEqual(result["status_counts"]["estimate_only"], 1)
        self.assertEqual(result["status_counts"]["clipping_mismatch"], 1)
        self.assertEqual(len(self.pairs()), 3)
        self.assertEqual(result["coverage"], .5)
