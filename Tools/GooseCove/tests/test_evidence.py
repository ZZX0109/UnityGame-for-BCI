"""Synthetic contract tests. These do not certify the XR player or its sensors."""
import hashlib
import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from device_trials import summarize
from pairs import select
from report import report
from test_courses import round_events


def encode(rows):
    return [json.dumps(r) for r in rows]


def make(key="a", mode="Assessment", source="W02", loss=False, full=False):
    row = json.loads(next(round_events(key)))
    carry = source == "W02"
    row.update(schema="goose-cove/2", purpose=mode, id=-1, epoch=1, ticket=0,
               serial=0, assistedRetry=mode == "Practice" and loss, buildGuid="a"*32, endReason="",
               observations=0, peakRise=0, largestGap=0, input="ExternalHold" if carry else source,
               swapId=-1, source=source, level=3 if full else 1, goal=6 if full else 2)
    rows = []

    def emit(action, **extra):
        row.update(extra)
        row.update(serial=row["serial"]+1, action=action, seconds=round(row["seconds"]+.01, 4))
        rows.append(row.copy())

    emit("start")
    if loss:
        emit("held", attempts=1, hand=0, ticket=1, id=2)
        emit("tracking_lost", interruptions=1)
        if mode == "Practice":
            emit("near_retry", swapId=5)
        emit("auto_return", swapId=-1)
    for i, item in enumerate((0, 1, 3, 4, 6, 7, 9) if full else range(6)):
        row.update(id=item, attempts=i+1+int(loss), hand=0)
        if carry:
            emit("held", ticket=row["attempts"], observations=0, peakRise=0, largestGap=0)
            emit("lift", observations=1, peakRise=.04, largestGap=.01)
            emit("tray_enter", observations=2)
            emit("opening_observed")
        if full:
            emit("Stored", stores=i+1, slots=i+1)
        else:
            emit("Won" if i == 5 else "Matched" if i == 2 else "Stored",
                 stores=i+1, slots=(i+1)%3, groups=(i+1)//3)
    emit("round_end", endReason="tray_full" if full else "won",
         id=-1, hand=-1, ticket=0, observations=0, peakRise=0, largestGap=0)
    return rows


class TrialEvidence(unittest.TestCase):
    def test_carry_and_current_modes(self):
        clean, = report(encode(make()))
        self.assertEqual((clean["outcome"], clean["purpose"], clean["left_stores"]), ("won", "Assessment", 6))
        practice, = report(encode(make(mode="Practice", loss=True)))
        self.assertEqual((practice["attempts"], practice["interruptions"], practice["near_retry"]), (7, 1, 1))
        self.assertEqual(practice["auto_return"], 1)
        full, = report(encode(make(source="ControllerRay", full=True)))
        self.assertEqual((full["end_reason"], full["stores"], full["groups"]), ("tray_full", 7, 0))

    def test_mismatched_transfer_or_settings(self):
        for idx, patch in ((1, dict(ticket=0)), (2, dict(peakRise=.009)), (3, dict(observations=1)),
                           (3, dict(largestGap=.16)), (4, dict(hand=1)), (5, dict(ticket=2)),
                           (5, dict(action="Matched")), (6, dict(ticket=1)), (2, dict(id=3)),
                           (2, dict(serial=1)), (1, dict(epoch=0)), (1, dict(buildGuid="f"*32)),
                           (1, dict(purpose="Practice")), (-1, dict(endReason="reset"))):
            rows = make()
            rows[idx].update(patch)
            with self.subTest(idx=idx, patch=patch), self.assertRaises(ValueError):
                list(report(encode(rows)))

    def test_cannot_invent_a_score_or_repeat_a_goose(self):
        for index in (1, 2, 3, 4):
            rows = make()
            rows.pop(index)
            for j, row in enumerate(rows):
                row["serial"] = j+1
            with self.assertRaises(ValueError):
                list(report(encode(rows)))
        rows = make(source="ControllerRay")
        rows[2]["id"] = rows[1]["id"]
        with self.assertRaises(ValueError):
            list(report(encode(rows)))
        rows = make(loss=True)
        rows[2]["action"] = "auto_return"
        with self.assertRaises(ValueError):
            list(report(encode(rows)))

    def test_assessment_only_and_complete(self):
        select(encode(make()), "a")
        for rows in (make(mode="Practice"), make(loss=True), make()[:-1]):
            with self.assertRaises(ValueError):
                select(encode(rows), "a")
        rows = make()
        for row in rows:
            row["assistedRetry"] = True
        with self.assertRaises(ValueError):
            list(report(encode(rows)))
        with self.assertRaises(ValueError):
            list(report(encode(make(source="PinchPractice"))))

    def test_matrix_keeps_incomplete_out_and_separates_inputs(self):
        cases = [make(), make("b", "Practice"), make("c", source="ControllerRay", full=True),
                 make("d")[:-1], make("e")[:3]]
        with tempfile.TemporaryDirectory() as folder:
            data = "\n".join(encode(sum(cases, []))).encode()
            root = Path(folder)
            (root/"trial").write_bytes(data)
            manifest = dict(schema="goose-device/1", build="f"*40, model="fixture", firmware="fixture",
                            posture="seated", buildGuid="a"*32,
                            logs=[dict(file="trial", sha256=hashlib.sha256(data).hexdigest())])
            summary = summarize(manifest, root)
            self.assertEqual([(v["purpose"], v["source"], v["rounds"]) for v in summary["by_mode"] if v["rounds"]],
                             [("Practice", "W02", ["b"]), ("Assessment", "ControllerRay", ["c"]),
                              ("Assessment", "W02", ["a"])])
            self.assertEqual([r["outcome"] for r in summary["rounds"][-2:]], ["unfinished", "unfinished"])
            self.assertTrue(all(not v["rounds"] for v in summary["matrix"]))
            with self.assertRaises(ValueError):
                summarize(dict(manifest, buildGuid="b"*32), root)
