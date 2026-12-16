"""Synthetic fixtures exercise the decoder contract, never report accuracy."""
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from types import SimpleNamespace
import unittest
from unittest.mock import patch

import mne
import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import ofner
from ofner_check import audit_test_run
from ofner_gdf import EEG, FS, Epochs, channel_audit, cue_events, cut_run, discover, native_signals


ID = dict(dataset="Ofner2017", subject="S02", session="ME")
CUES = [(0, 1536), (512, 1540), (2304, 1541), (4096, 1542)]


def fake_run(seed, run):
    data = np.random.default_rng(seed).normal(size=(61, 5600))
    return cut_run(data, CUES, run, {})


class OfnerFiles(unittest.TestCase):
    def test_discover_and_split(self):
        with TemporaryDirectory() as name:
            data = Path(name)
            for n in (1, 2, 10):
                (data / f"motorexecution_subject2_run{n}.gdf").touch()
            (data / "motorimagination_subject2_run1.gdf").touch()
            (data / "motorexecution_subject3_run9.gdf").touch()
            files = discover(data, 2, "ME")
            self.assertEqual(list(files), [1, 2, 10])
            self.assertEqual(list(discover(data, 2, "MI")), [1])
            self.assertEqual(ofner.parse_runs("10,02,1"), [1, 2, 10])
            with self.assertRaisesRegex(ValueError, "Missing"):
                ofner.check_split(dict(train=[1], val=[2], test=[9]), files)
            with self.assertRaisesRegex(ValueError, "overlapping"):
                ofner.check_split(dict(train=[1], val=[2], test=[2]), files)
            (data / "motorexecution_subject02_run01.gdf").touch()
            with self.assertRaisesRegex(ValueError, "Duplicate"):
                discover(data, 2, "ME")

    def test_events_are_codes_relative_to_run_not_mne_ids(self):
        raw = mne.io.RawArray(np.ones((1, 5600)), mne.create_info(["F3"], FS, "eeg"),
                              first_samp=1234, verbose="ERROR")
        raw.set_annotations(mne.Annotations([1, 4.5, 8], [0] * 3, ["0x604", "1541", "1542"]))
        self.assertEqual(cue_events(raw, raw.annotations.description), CUES[1:])

    def test_quality_and_channel_order(self):
        channels = [*EEG, "eog-l", "eog-m", "eog-r", "thumb_near", "dummy"]
        data = np.random.default_rng(5).normal(size=(len(channels), 20))
        data[-2] = np.nan
        data[-1] = 1
        result = channel_audit(channels, data)
        self.assertEqual(sum(c["excluded_reason"] is None for c in result), 61)
        self.assertIn("empty", result[-2]["flags"])
        self.assertEqual(result[-1]["flags"], ["constant", "placeholder"])
        channels[0] = "eog-l"
        self.assertIn("expected F3", channel_audit(channels, data)[0]["flags"])

    def test_mixed_rate_nan_padding_does_not_erase_glove(self):
        rates = [512] * 64 + [64] * 32
        records = np.zeros((2, sum(rates)), dtype="<f8")
        records[0, 64 * FS:64 * FS + 64] = np.arange(64) / 64
        records[1, 64 * FS:64 * FS + 64] = np.arange(1, 65) / 64
        records[1, 64 * FS + 63] = np.nan
        header = dict(n_samps=rates, dtype_np="<f8", n_records=2, data_offset=0,
                      cal=np.ones(96), offsets=np.zeros(96), units=np.ones(96))
        with TemporaryDirectory() as temp:
            path = Path(temp) / "records.bin"
            records.tofile(path)
            raw = SimpleNamespace(_raw_extras=[header], ch_names=EEG + ["aux"] * 35,
                                  n_times=2 * FS, filenames=[path],
                                  get_data=lambda picks: np.zeros((len(picks), 2 * FS)))
            fast, auxiliary = native_signals(raw)
            self.assertEqual(auxiliary.shape, (32, 128))
            self.assertEqual(auxiliary[0, 64], 1 / 64)
            row = channel_audit(raw.ch_names, fast, auxiliary=auxiliary)[64]
            self.assertEqual(row["sampling_hz"], 64)
            self.assertEqual(row["invalid_trailing"], 1)
            self.assertEqual(row["invalid_interior"], 0)
            self.assertEqual(row["at_zero_or_one_fraction"], 1 / 127)
            self.assertNotIn("empty", row["flags"])

    def test_boundary_exclusions_and_missing_cues(self):
        audit = {}
        eeg = np.random.default_rng(77).normal(size=(61, 4096))
        run = cut_run(eeg, CUES, 9, audit)
        self.assertEqual(run.windows.shape, (2, 61, 1024))
        self.assertEqual(run.trials[0].trial_id, "009-002")
        self.assertEqual(audit["excluded_other_movements"], 1)
        self.assertEqual(audit["exclusions"][0]["trial_id"], "009-004")
        with self.assertRaisesRegex(ValueError, "Missing cue"):
            cut_run(eeg, CUES[:-1], 9, {})
        with self.assertRaisesRegex(ValueError, "Duplicate"):
            cut_run(eeg, CUES + [CUES[-1]], 9, {})
        eeg[:, 2200] = np.nan
        retained = cut_run(eeg, CUES, 9, audit)
        self.assertEqual(len(retained.trials), 1)
        self.assertEqual(audit["exclusions"][0]["reason"], "invalid EEG filter history")

    def test_inspect_failure_preserves_diagnostics(self):
        with TemporaryDirectory() as name:
            data = Path(name)
            (data / "motorexecution_subject2_run6.gdf").write_bytes(b"not gdf")
            with patch("ofner_gdf.mne.io.read_raw_gdf", side_effect=ValueError("bad header")):
                with self.assertRaisesRegex(ValueError, "R06"):
                    ofner.main(["inspect", "--data", name, "--session", "ME", "--out", name])
            inventory = json.loads((data / "inventory.json").read_text())
            self.assertIn("bad header", inventory["runs"][0]["error"])
            self.assertEqual(len(inventory["runs"][0]["sha256"]), 64)
            with self.assertRaisesRegex(ValueError, "another dataset"):
                ofner.main(["inspect", "--data", name, "--session", "MI", "--out", name])


class OfnerCausality(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.train = {n: fake_run(n, n) for n in (1, 2, 3)}
        cls.model, _ = ofner.fit(cls.train, [1, 2, 3])

    def test_after_window_samples_cannot_change_earlier_predictions(self):
        raw = np.random.default_rng(19).normal(size=(61, 5600))
        first = cut_run(raw, CUES, 9, {})
        raw[:, CUES[2][0] + 1280:] += np.random.default_rng(2).normal(size=(61, 2016))
        second = cut_run(raw, CUES, 9, {})
        np.testing.assert_array_equal(first.windows[:2], second.windows[:2])
        self.assertFalse(np.array_equal(first.windows[2], second.windows[2]))
        self.assertEqual(ofner.infer(self.model, first.windows)[0][:2],
                         ofner.infer(self.model, second.windows)[0][:2])

    def test_held_out_reference_and_glove_changes(self):
        # Actual reader and filtering, without creating a fake GDF binary.
        rng = np.random.default_rng(21)
        data = rng.normal(size=(65, 5600))
        names = [*EEG, "eog-l", "eog-m", "eog-r", "thumb_near"]
        onsets = [s / FS for s, _ in CUES]
        exports = []
        with TemporaryDirectory() as temp:
            path = Path(temp) / "mock.gdf"
            path.touch()
            for index, actions in enumerate(([1536, 1540, 1541, 1542], [1536, 1542, 1540, 1541])):
                data[64] *= -2
                raw = mne.io.RawArray(data, mne.create_info(names, FS, "eeg"), verbose="ERROR")
                raw.set_annotations(mne.Annotations(onsets, [0] * 4, list(map(str, actions))))
                with patch("ofner_gdf.mne.io.read_raw_gdf", return_value=raw):
                    batch = ofner.read_run(path, 9, {}, True)
                decisions, _ = ofner.infer(self.model, batch.windows)
                out = Path(temp) / str(index)
                ofner.export(out, ID, 9, batch.trials, decisions)
                exports.append([(out / folder / "R09.jsonl").read_bytes() for folder in ("predictions", "reference")])
            self.assertEqual(exports[0][0], exports[1][0])
            self.assertNotEqual(exports[0][1], exports[1][1])
            first = json.loads(exports[0][0].splitlines()[0])
            self.assertEqual(first["time_s"], 3.5)
            self.assertNotIn("expected_action", first)
            self.assertEqual(first["duration_s"], 0.5)

    def test_published_prediction_audit(self):
        data = np.random.default_rng(29).normal(size=(64, 5600))
        raw = mne.io.RawArray(data, mne.create_info([*EEG, "eog-l", "eog-m", "eog-r"], FS, "eeg"),
                              verbose="ERROR")
        raw.set_annotations(mne.Annotations([s / FS for s, _ in CUES], [0] * 4,
                                            [str(c) for _, c in CUES]))
        batch = cut_run(data[:61], CUES, 9, {})
        decisions, _ = ofner.infer(self.model, batch.windows)
        with TemporaryDirectory() as temp:
            out = Path(temp)
            ofner.export(out, ID, 9, batch.trials, decisions)
            rows = [json.loads(s) for s in (out / "predictions/R09.jsonl").read_text().splitlines()]
            report = audit_test_run(self.model, raw, 9, rows)
            self.assertEqual(report["unchanged_after_relabel_and_aux"], 3)
            self.assertEqual(report["unchanged_decisions_through_boundary"], 1)
            rows[0]["time_s"] -= 0.5
            with self.assertRaisesRegex(ValueError, "Cannot reproduce"):
                audit_test_run(self.model, raw, 9, rows)

    def test_fit_excludes_unseen_runs_and_missing_classes(self):
        training = self.train[1]
        missing = Epochs(training.windows[:2], training.trials[:2])
        with self.assertRaisesRegex(ValueError, "Training"):
            ofner.fit({1: missing}, [1])
        groups = dict(train=[1, 2, 3], val=[7], test=[9])
        epochs = dict(self.train)
        epochs[7], epochs[9] = fake_run(7, 7), fake_run(9, 9)
        with TemporaryDirectory() as temp, patch("ofner.fit", wraps=ofner.fit) as fit:
            out = Path(temp)
            ofner.decode(out, ID, groups, epochs, 42)
            fit.assert_called_once_with(epochs, [1, 2, 3])
            split = json.loads((out / "split.json").read_text())
            meta = json.loads((out / "model_meta.json").read_text())
            self.assertEqual(split["trials"]["9"], ["009-002", "009-003", "009-004"])
            self.assertEqual(meta["fit_runs"], [1, 2, 3])
            self.assertTrue((out / "validation/predictions/R07.jsonl").exists())
            self.assertFalse((out / "predictions/R07.jsonl").exists())
            self.assertTrue((out / "reference/R09.jsonl").exists())
            self.assertEqual(meta["majority_action"], "CLOSE")
