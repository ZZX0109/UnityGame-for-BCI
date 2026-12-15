"""Offline fixtures for participant selection, reliability, byte ranges and lock integrity."""
import io
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
import zipfile

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import glove_cohort as cohort
import glove_cohort_fetch as fetch


def example():
    events = [((i*4+1)*512, 1540+i%3) for i in range(18)]
    base = np.full(18*4*64, .5)
    for cue, code in events:
        start = cue//8
        base[start:start+192] = {1540: .7, 1541: .3, 1542: .5}[code]
    signals = {name: base.copy() for pair in cohort.fr.SENSORS for name in pair}
    signals["litte_near"] = 1-base
    return signals, events


class TestGloveCohort(unittest.TestCase):
    def test_pilot_cutoff_and_standalone_reference(self):
        signals, events = example()
        for name in cohort.LITTLE:
            signals[name][64:256] = .5
        record = signals, events
        self.assertTrue(cohort.screen([record])["passed"])  # five CLOSE responses
        for name in cohort.LITTLE:
            signals[name][832:1024] = .5
        self.assertFalse(cohort.screen([record])["passed"])  # four CLOSE responses
        signals, events = example()
        for name in cohort.fr.SENSORS[2]:
            signals[name].fill(np.nan)
        records = [(signals, events)]*6
        self.assertFalse(cohort.fit(records)["passed"])
        cfg = cohort.fit(records, allow_little_only=True)
        self.assertTrue(cfg["passed"])
        self.assertFalse(cfg["whole_passed"])
        measured = cohort.evaluate(records[:2], cfg, "val", allow_little_only=True, whole=False)
        self.assertEqual(measured["pass_by_digit"], {"little": True})
        self.assertFalse(measured["whole_passed"])
        self.assertEqual(len(measured["rows"]), 2)

    def test_high_gate_and_selection_without_substitution(self):
        record = example()
        signals, _ = record
        signals["litte_far"][64] = .95
        initial = cohort.screen([record]*2)
        self.assertTrue(initial["passed"])
        self.assertFalse(initial["channels"]["litte_far"]["accepted"])
        trained = cohort.fit([record]*6)
        self.assertEqual(trained["selected"]["little"], ["litte_near"])
        self.assertTrue(trained["passed"])
        signals["litte_near"][64] = np.nan
        x = cohort.reference(record, trained, ["litte_near"])
        self.assertTrue(np.isnan(x[0, 0]))
        np.testing.assert_allclose(x[:3, 1], [1., 0., .5])
        with self.assertRaises(ValueError):
            cohort.reference(record, trained, ["litte_far"])

    def test_flat_or_one_sided_sensors_fail_screening(self):
        signals, events = example()
        signals["litte_near"] = .5+np.abs(signals["litte_near"]-.5)
        signals["litte_far"][:] = np.nan
        outcome = cohort.screen([(signals, events)]*2)
        self.assertFalse(outcome["passed"])
        json.dumps(outcome, allow_nan=False)

    def test_held_measurements_do_not_refit(self):
        trained = cohort.fit([example()]*6)
        original = json.dumps(trained, sort_keys=True)
        record = example()
        measured = cohort.evaluate([record]*2, trained, "val")
        self.assertTrue(measured["passed"])
        record[0]["litte_far"][100] = .9999
        failed = cohort.evaluate([record]*2, trained, "test")
        self.assertFalse(failed["passed"])
        self.assertFalse(failed["pass_by_digit"]["little"])
        self.assertEqual(original, json.dumps(trained, sort_keys=True))
        json.dumps(failed, allow_nan=False)

    def test_decision_lock_precedes_test_data_and_cannot_be_bypassed(self):
        def synthetic(data, metadata, subject, stage):
            numbers = cohort.STAGES[stage]
            return [example() for _ in numbers], [dict(run=n) for n in numbers]
        with TemporaryDirectory() as tmp, patch.object(cohort, "read", side_effect=synthetic) as read:
            out = Path(tmp)
            meta = out/"fixture"
            meta.write_text("synthetic", encoding="utf-8")
            with self.assertRaises(ValueError):
                cohort.run(out, meta, out, 1, "test")
            with self.assertRaises(ValueError):
                cohort.run(out, meta, out, 3, "screen")
            read.assert_not_called()
            for stage in ("screen", "train", "val", "test"):
                self.assertTrue(cohort.run(out, meta, out, 1, stage)["passed"])
            self.assertEqual(cohort.summary(out)["selected_subject"], "S01")
            with self.assertRaises(ValueError):
                cohort.run(out, meta, out, 3, "screen")
            with (out/"S01"/"train.json").open("a", encoding="utf-8") as stream:
                stream.write("\n")
            with self.assertRaises(ValueError):
                cohort.run(out, meta, out, 1, "test")
            self.assertEqual(read.call_count, 4)

    def test_extension_chain_and_report_no_candidate(self):
        def synthetic(data, metadata, subject, stage):
            signals, events = example()
            for x in signals.values():
                x.fill(.5)
            numbers = cohort.STAGES[stage]
            return [(signals, events)]*len(numbers), [dict(run=n) for n in numbers]
        with TemporaryDirectory() as tmp, patch.object(cohort, "read", side_effect=synthetic):
            out = Path(tmp)
            meta = out/"fixture"
            meta.write_text("synthetic", encoding="utf-8")
            for subject in cohort.CANDIDATES:
                first = "screen" if subject in cohort.INITIAL else "pilot"
                self.assertFalse(cohort.run(out, meta, out, subject, first)["passed"])
                with self.assertRaises(ValueError):
                    cohort.run(out, meta, out, subject, "val")
            result = cohort.summary(out)
            self.assertIsNone(result["selected_subject"])
            self.assertEqual(len(result["candidates"]), len(cohort.CANDIDATES))
            self.assertFalse((out/"selection.json").exists())

    def test_sensitivity_keeps_original_lock_and_uses_separate_masks(self):
        def synthetic(data, metadata, subject, stage):
            signals, events = example()
            signals["litte_near"].fill(.5)
            if stage == "test":
                signals["litte_far"][384] = .93  # below high plateau gate, .43 above baseline
            numbers = cohort.STAGES[stage]
            return [(signals, events)]*len(numbers), [dict(run=n) for n in numbers]
        with TemporaryDirectory() as tmp, patch.object(cohort, "read", side_effect=synthetic):
            out = Path(tmp)
            meta = out/"fixture"
            meta.write_text("synthetic", encoding="utf-8")
            for stage in cohort.stages(1):
                self.assertTrue(cohort.run(out, meta, out, 1, stage)["passed"])
            frozen = {p: p.read_bytes() for p in out.rglob("*.json")}
            report = cohort.sensitivity(out, meta, out)
            row = report["rows"][-1]
            self.assertEqual(row["original_high_displacements"], 0)
            self.assertEqual(row["displacements"], 1)
            self.assertEqual(row["valid"], 431)
            self.assertEqual(frozen, {p: p.read_bytes() for p in out.rglob("*.json")})

    def test_range_reader_denies_unrequested_member(self):
        f = io.BytesIO()
        with zipfile.ZipFile(f, "w", compression=zipfile.ZIP_DEFLATED) as z:
            z.writestr("allowed", b"first")
            z.writestr("later", b"second")
        payload = f.getvalue()
        with zipfile.ZipFile(f) as full:
            start = full.start_dir
            stop = full.getinfo("later").header_offset
        partial = fetch.PartialZip(len(payload), payload[start:])
        partial.part = payload[:stop]
        with zipfile.ZipFile(partial) as z:
            self.assertEqual(z.read("allowed"), b"first")
            with self.assertRaises(ValueError):
                z.read("later")


if __name__ == "__main__":
    unittest.main()
