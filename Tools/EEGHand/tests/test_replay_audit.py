import hashlib
import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from replay_audit import audit


class ReplayAuditTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.folder = Path(tmp.name)
        self.pred = self.folder / "R09.jsonl"
        self.inventory = self.folder / "inventory.json"
        common = dict(dataset="Ofner2017", subject="S02", session="ME")
        row = dict(trial_id="009-001", action="REST", time_s=2.5, duration_s=0.5, score=0.8, seq=1)
        self.pred.write_text(json.dumps(dict(common, **row, schema="eeg-hand/1", source="prediction",
                                             mode="class", side="R", run=9)), encoding="utf-8")
        self.session = dict(common, source="EEG_OFFLINE_PREDICTION", side="R", mapping="right-hand/1",
                            mode="class", run="R09", initial20=[0]*20, open20=[0]*20, fist20=[1]*20,
                            restGrip=0.5, sha256=hashlib.sha256(self.pred.read_bytes()).hexdigest(),
                            received=1, submitted=1, applied=1, available=1, skipped=0, rejected=0,
                            revision="test", speed=1, restored=True, endReason="播放结束")
        self.window = dict(trial_id=row["trial_id"], cue_sample=0, start_sample=256, stop_sample_exclusive=1280)
        self.data = dict(common, runs=[dict(run=9, sampling_hz=512, windows=[self.window])])
        event = dict(row, step=126, line=1, playback_s=2.5, fixed_s=4, targetAccepted=True, delay_s=0,
                     requested20=[0.5]*20, applied20=[0.4]*20, maxDifference=0.1, routed=True,
                     tableLimited=False, held=False, bindings=0, contactObserved=False)
        self.events = [dict(event, kind="submit", routed=False), dict(event, kind="applied"),
                       dict(event, kind="sample", step=127, playback_s=2.52, fixed_s=4.02,
                            applied20=[0.5]*20, maxDifference=0)]

    def run_audit(self):
        self.inventory.write_text(json.dumps(self.data), encoding="utf-8")
        (self.folder / "session.json").write_text(json.dumps(self.session), encoding="utf-8")
        (self.folder / "control_trace.jsonl").write_text(
            "".join(json.dumps(e) + "\n" for e in self.events), encoding="utf-8")
        return audit(self.pred, self.folder, self.inventory)

    def test_verified_mapping_window_and_settling(self):
        summary, rows = self.run_audit()
        self.assertTrue(summary["complete"])
        self.assertAlmostEqual(rows[0]["settled_fixed_s"], 0.02)
        self.assertIsNone(rows[0]["min_clearance_m"])
        self.assertEqual(rows[0]["stop_sample_exclusive"], 1280)
        self.session["endReason"] = "已停止"
        self.assertFalse(self.run_audit()[0]["complete"])

    def test_missing_route_or_wrong_request(self):
        self.events[1]["step"] += 1
        with self.assertRaisesRegex(ValueError, "same-step"):
            self.run_audit()
        self.events[0]["requested20"] = [0]*20
        with self.assertRaisesRegex(ValueError, "target"):
            self.run_audit()

    def test_fingers_require_same_values_and_neutral_spread_in_trace(self):
        values = [0, .25, .5, .75, 1]
        row = json.loads(self.pred.read_text(encoding="utf-8"))
        del row["action"], row["score"]
        row.update(mode="fingers", values=values, duration_s=.125)
        self.pred.write_text(json.dumps(row), encoding="utf-8")
        self.session.update(mode="fingers", sha256=hashlib.sha256(self.pred.read_bytes()).hexdigest())
        self.window.update(start_sample=768, glove_sample=160, seq=1)
        for event in self.events:
            target = [v for amount in values for v in (amount, amount, amount, 0)]
            event.update(action="FINGERS", grip=-1, score=-1, duration_s=.125,
                         fingers=values.copy(), requested20=target, applied20=target, maxDifference=0)
        self.assertTrue(self.run_audit()[0]["complete"])
        self.events[1]["fingers"].reverse()
        with self.assertRaisesRegex(ValueError, "finger mismatch"):
            self.run_audit()
        self.events[1]["fingers"].reverse()
        self.events[2]["requested20"][19] = .5
        with self.assertRaisesRegex(ValueError, "target"):
            self.run_audit()

    def test_early_publication_and_file_substitution(self):
        self.window["stop_sample_exclusive"] += 1
        with self.assertRaisesRegex(ValueError, "precedes"):
            self.run_audit()
        self.pred.write_text("{}", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "hash"):
            self.run_audit()

    def test_partial_playback_lists_unreached_trials(self):
        self.events.clear()
        self.session.update(received=0, submitted=0, applied=0, endReason="已停止")
        summary, rows = self.run_audit()
        self.assertFalse(summary["complete"])
        self.assertEqual(rows[0]["status"], "not_reached")
