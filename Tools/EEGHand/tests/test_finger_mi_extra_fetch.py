"""Isolated checks for the first-round inventory and test separation."""
import hashlib
from io import BytesIO
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import finger_mi_extra_fetch as extra
import finger_mi as mi


def recording():
    rng = np.random.default_rng(31)
    cues = np.concatenate([rng.permutation(5)+3 for _ in range(15)])
    phases = [code for digit in cues for code in (1, 2, digit, digit)] + [1, 2]
    marker = np.r_[np.zeros(10*mi.FS), np.repeat(phases, 3*mi.FS)]
    samples = np.arange(10*mi.FS, len(marker))
    table = np.column_stack((samples/mi.FS**2, np.zeros(len(samples)), marker[samples]))
    return table, marker


class ExtraFetchTests(unittest.TestCase):
    def test_resume_requires_matching_range_and_final_hash(self):
        name = "sub-05/eeg/sub-05_task-random_run-01_eeg.edf"
        digest = hashlib.sha256(b"ABCDEFGH").hexdigest()
        with TemporaryDirectory() as folder, patch.object(extra, "published_size", return_value=8):
            file = Path(folder)/"record.edf"
            file.write_bytes(b"ABC")
            for status, payload in [(200, b"DEFGH"), (206, b"wrong"), (206, b"DEFGH")]:
                response = BytesIO(payload)
                response.status = status
                response.headers = {"Content-Range": "bytes 3-7/8"}
                with patch.object(extra, "urlopen", return_value=response) as opened:
                    if status == 200 or payload == b"wrong":
                        with self.assertRaises(ValueError):
                            extra.resume_data(file, name, digest)
                        self.assertEqual(file.read_bytes(), b"ABC")
                    else:
                        extra.resume_data(file, name, digest)
                        self.assertEqual(file.read_bytes(), b"ABCDEFGH")
                    self.assertEqual(opened.call_args.args[0].get_header("Range"), "bytes=3-")

    def test_default_manifest_is_exactly_sixteen_random_first_runs(self):
        selected = extra.targets()
        files = {f"sub-{i:02}/eeg/sub-{i:02}_task-random_run-01_{name}"
                 for i in range(5, 21) for name in extra.SUFFIXES}
        self.assertEqual(set(selected), set(extra.COMMON) | files)
        for digest in selected.values():
            self.assertRegex(digest, "^[a-f0-9]{64}$")
        self.assertEqual(len({d for path, d in selected.items() if path.endswith(".edf")}), 16)

    def test_only_requested_subjects_and_no_test_fallback(self):
        files = set(extra.targets(True)) - extra.COMMON.keys()
        self.assertEqual(len(files), 16)
        self.assertTrue(all("_task-random_run-02_" in path for path in files))
        self.assertEqual({p.split("/")[0] for p in files}, {"sub-05", "sub-06", "sub-07", "sub-08"})
        with self.assertRaisesRegex(ValueError, "pinned"):
            extra.targets(True, ["sub-18"])
        for group in ([], ["sub-04"], ["sub-21"], ["sub-05", "sub-05"]):
            with self.assertRaisesRegex(ValueError, "unique"):
                extra.targets(False, group)
        with patch.object(extra, "R02", {}), patch.object(extra, "fetch") as fetch:
            with self.assertRaisesRegex(ValueError, "pinned"):
                extra.collect(Path("not-used"), ["sub-05"], True, False, None)
            fetch.assert_not_called()

    def test_second_group_requires_explicit_request(self):
        second = ["sub-09", "sub-10", "sub-11", "sub-12"]
        extra_files = set(extra.targets(True, second)) - extra.COMMON.keys()
        self.assertEqual(len(extra_files), 16)
        self.assertEqual({p.split("/")[0] for p in extra_files}, set(second))
        self.assertTrue(all("_task-random_run-02_" in path for path in extra_files))
        with patch.object(extra, "fetch") as fetch:
            extra.collect(Path("not-used"), None, True, True, None)
            self.assertEqual({call.args[1] for call in fetch.call_args_list}, set(extra.targets(True)))
            self.assertTrue(all(call.args[1] not in extra_files for call in fetch.call_args_list))

    def test_confirmation_manifest_skips_short_training_participant(self):
        subjects = [f"sub-{s}" for s in (13, 14, 15, 16, 17, 19, 20)]
        files = set(extra.targets(True, subjects)) - extra.COMMON.keys()
        self.assertEqual(len(files), 28)
        self.assertEqual({name.split("/")[0] for name in files}, set(subjects))
        self.assertTrue(files.isdisjoint(extra.targets(True)))
        self.assertTrue(all("_task-random_run-02_" in name for name in files))
        for name, expected in extra.targets(True, subjects).items():
            self.assertRegex(expected, "^[a-f0-9]{64}$")

    def test_run_selection_and_offline_switch_are_explicit(self):
        with patch.object(extra, "fetch") as fetch:
            extra.collect(Path("not-used"), ["sub-05"], False, True, None)
            self.assertEqual(fetch.call_count, 7)
            self.assertTrue(all(call.args[-1] and "_run-02_" not in call.args[1]
                                for call in fetch.call_args_list))
        with patch.object(extra, "R02", {"sub-05": ("a", "b", "c")}):
            names = set(extra.targets(True, ["sub-05"])) - extra.COMMON.keys()
            self.assertTrue(all("sub-05_task-random_run-02_" in path for path in names))
            self.assertEqual(len(names), 4)

    def test_trace_must_match_complete_five_digit_blocks_and_clock(self):
        table, marker = recording()
        report = extra.check_events(table, marker)
        self.assertTrue(report["eligible"])
        self.assertEqual(report["support"], dict.fromkeys(mi.DIGITS, 15))
        marker[20*mi.FS] = 0
        invalid = extra.check_events(table, marker)
        self.assertFalse(invalid["eligible"])
        self.assertFalse(invalid["marker_matches_events"])
        table, marker = recording()
        table[:, 0] += .005
        self.assertFalse(extra.check_events(table, marker)["eligible"])

    def test_short_recording_preserves_evidence_and_exclusion(self):
        table, marker = recording()
        short = extra.check_events(table[:684*mi.FS], marker[:694*mi.FS])
        self.assertEqual(short["complete_cues"], 57)
        self.assertTrue(short["marker_matches_events"])
        self.assertFalse(short["eligible"])
        self.assertTrue(any("694" in reason for reason in short["exclusion_reasons"]))
        partial = extra.check_events(table[:683*mi.FS], marker[:693*mi.FS])
        self.assertEqual((partial["complete_cues"], partial["partial_cues"]), (56, 1))
        self.assertFalse(partial["eligible"])
        padded = extra.check_events(table[:684*mi.FS-214], marker[:694*mi.FS])
        self.assertEqual(padded["partial_cue_samples"], [2858])
        self.assertEqual(padded["event_end_exclusive_s"], 693.58203125)
        self.assertFalse(padded["eligible"])


if __name__ == "__main__":
    unittest.main()
