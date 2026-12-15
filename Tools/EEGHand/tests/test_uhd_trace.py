"""FixedUpdate coverage and channel isolation using only generated commands."""
import hashlib
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import replay_audit
import uhd_commands
import uhd_score
import uhd_trace as trace


DT = 0.019999999552965164
WIRE = [dict(time_s=t, duration_s=d, seq=i)
        for i, (t, d) in enumerate(((1.01, .5), (1.51, 1.), (2.51, .5),
                                    (4., .5), (4.5, 1.), (5.5, .5)), 1)]


def records(wire=WIRE, speed=1, pauses=()):
    """Use integer centiseconds and advance only on non-paused updates."""
    origin = 1.3999999687075615
    previous = None
    step = ticks = index = 0
    while True:
        step += 1
        if step != 1 and step not in pauses:
            ticks += 1
        t = ticks*int(2*speed)/100
        while index < len(wire) and t >= wire[index]["time_s"] + wire[index]["duration_s"]:
            index += 1
        if index == len(wire):
            return
        seq = wire[index]["seq"] if t >= wire[index]["time_s"] else 0
        event = dict(step=step, playback_s=t, fixed_s=origin+(step-1)*DT, seq=seq,
                     paused=step in pauses, targetAccepted=True)
        if seq != previous:
            yield dict(event, kind="submit", routed=False)
        yield dict(event, kind="sample" if seq == previous else "applied", routed=True)
        previous = seq


class UhdTraceTests(unittest.TestCase):
    def verify(self, rows, speed=1):
        return trace.verify_steps(rows, dict(fixedDeltaTime=DT, speed=speed), WIRE)

    def test_partial_tick_boundaries_and_supported_speeds(self):
        for speed in (.5, 1, 2):
            with self.subTest(speed=speed):
                frames, coverage = self.verify(records(speed=speed), speed)
                self.assertEqual(coverage["physics_steps"], 300/speed)
                self.assertEqual(coverage["command_steps"], 200/speed)
                self.assertEqual(coverage["no_data_steps"], 100/speed)
                self.assertEqual([len(frames[i]) for i in (2, 5)], [50/speed]*2)

    def test_pause_stops_only_the_playback_clock(self):
        rows = list(records(pauses=(84, 85, 86)))
        frames, coverage = self.verify(rows)
        self.assertEqual(len(frames[2]), 53)
        self.assertEqual(coverage["physics_steps"], 303)
        self.assertEqual(coverage["paused_steps"], 3)
        frames[2][9]["paused"] = False
        with self.assertRaisesRegex(ValueError, "clock"):
            self.verify(rows)

    def test_missing_duplicate_and_truncated_samples(self):
        rows = list(records())
        for seq in (0, 1, 2, 3, 6):
            i = next(i for i, r in enumerate(rows) if r["seq"] == seq and r["kind"] == "sample")
            with self.subTest(seq=seq):
                with self.assertRaisesRegex(ValueError, "missing"):
                    self.verify(rows[:i]+rows[i+1:])
                with self.assertRaisesRegex(ValueError, "expected"):
                    self.verify(rows[:i+1]+rows[i:])
        with self.assertRaisesRegex(ValueError, "truncated tail"):
            self.verify(rows[:-1])

    def test_clocks_and_substitutions(self):
        for field, value in (("playback_s", 1.805), ("fixed_s", 4.2), ("seq", 0),
                             ("paused", True), ("routed", False), ("targetAccepted", False)):
            rows = list(records())
            sample = next(r for r in rows if r["step"] == 91)
            sample[field] = value
            with self.subTest(field=field), self.assertRaises(ValueError):
                self.verify(rows)
        for field in ("playback_s", "fixed_s"):
            rows = list(records())
            submit = next(r for r in rows if r["seq"] == 2 and r["kind"] == "submit")
            submit[field] -= .001
            with self.subTest(field=field), self.assertRaisesRegex(ValueError, "expected"):
                self.verify(rows)

    def test_all_75_commands_must_be_observed_throughout(self):
        predictions = []
        for seq in range(1, 26):
            cue = (8*seq + 2)*600 + 1
            digit = seq % 5
            p = [float(i == digit) for i in range(5)]
            predictions.append(dict(subject="S2", trial_id=f"S2-R02-{seq:03}", run=2, seq=seq,
                                    cue_sample=cue, stop_sample_exclusive=cue+1800,
                                    predictions=dict.fromkeys(uhd_score.MODELS, uhd_score.FINGERS[digit]),
                                    probabilities=dict.fromkeys(uhd_score.MODELS, p)))
        inventory, runs = uhd_commands.build(predictions, (2,))
        wire = runs[2]
        with TemporaryDirectory() as work:
            folder = Path(work)
            pred = folder/"R02.jsonl"
            inv = folder/"inventory.json"
            path = folder/"control_trace.jsonl"
            inv.write_text(json.dumps(inventory), encoding="utf8")
            pred.write_text("".join(json.dumps(r)+"\n" for r in wire), encoding="utf8")
            session = dict(source="EEG_DIGIT_COMMAND", dataset="LeeUHD", subject="S2", session="ME",
                           side="R", mapping="right-hand/1", mode="fingers", run="R02", speed=2,
                           fixedDeltaTime=DT, initial20=[.5]*20, open20=[0., 0., 0., .5]*5,
                           fist20=[1., 1., 1., .5]*5, revision="test", available=75,
                           sha256=hashlib.sha256(pred.read_bytes()).hexdigest(), received=75,
                           submitted=75, applied=75, skipped=0, rejected=0, restored=True, endReason="播放结束")
            (folder/"session.json").write_text(json.dumps(session), encoding="utf8")
            lines = []
            for row in records(wire, speed=2):
                seq = row["seq"]
                if seq:
                    command = wire[seq-1]
                    row.update(action="FINGERS", fingers=command["values"], line=seq,
                               trial_id=command["trial_id"], time_s=command["time_s"],
                               duration_s=command["duration_s"], score=-1, grip=-1,
                               delay_s=row["playback_s"]-command["time_s"])
                else:
                    row.update(action="NO_DATA")
                target = replay_audit.target(session, row["action"], row.get("fingers"))
                row.update(requested20=target, applied20=target, maxDifference=0, held=False,
                           bindings=0, tableLimited=False, contactObserved=False)
                lines.append(json.dumps(row)+"\n")
            path.write_text("".join(lines), encoding="utf8")
            result = trace.run_checks(folder, pred, inv, wire, 2)
            self.assertEqual(result["replay"]["command_steps"], 25*50)
            self.assertEqual([t["steps"] for t in result["trials"]], [25]*25)
            # Drop every intermediate observation in one extension, keeping
            # both the first routed observation and a stable final sample.
            indices = [i for i, line in enumerate(lines) if json.loads(line)["seq"] == 2]
            path.write_text("".join(lines[:indices[2]] + lines[indices[-1]:]), encoding="utf8")
            with self.assertRaisesRegex(ValueError, "missing"):
                trace.run_checks(folder, pred, inv, wire, 2)
