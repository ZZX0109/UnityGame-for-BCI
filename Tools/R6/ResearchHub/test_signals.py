import json
import unittest
from signals import Gate, Packet, replay_r6, demo_cases


def row(i, label="fist", stop=False):
    return dict(schema="r6.trial/1", run_id="run", trial_id="trial", module="A",
                source="synthetic", source_version="1", condition="normal", side="R",
                clock_id="virtual-ms", sha="fixture", sample_index=i, sample_ms=i*50,
                arrival_ms=i*50, applied_ms=i*50, valid=not stop,
                accepted_action=None if stop else label, event="STOP" if stop else "window",
                outcome="abort" if stop else "running", terminal=stop)


class Signals(unittest.TestCase):
    def test_demo(self):
        case = demo_cases()
        self.assertEqual(json.loads(json.dumps(case)), case)
        self.assertEqual([r["action"] for r in case],
                         ["NONE"]*4 + ["CLOSE","STOP","NONE","NONE","OPEN","STOP"])

    def test_priority(self):
        close = Packet("test", "EMG", 1, 1, "CLOSE")
        stop = Packet("test", "GAZE", 2, 0, "STOP", valid=False)
        for batch in ([close, stop], [stop, close]):
            g = Gate("test")
            self.assertEqual(g.step(1, batch)["action"], "STOP")
            self.assertEqual(g.step(2, [close])["action"], "NONE")

    def test_reopen(self):
        g = Gate("A")
        old = Packet("A", "EMG", 1, 0, "CLOSE")
        self.assertEqual(g.step(0, [old])["action"], "CLOSE")
        self.assertEqual(g.step(1, [old])["action"], "STOP")
        with self.assertRaises(ValueError):
            g.reset("A")
        g.reset("B")
        self.assertEqual(g.step(0, [old])["action"], "NONE")
        self.assertEqual(g.step(0, [Packet("B", "EMG", 0, 0, "OPEN")])["action"], "OPEN")

    def test_fail_closed(self):
        for kw in (dict(confidence=float("nan")), dict(valid=False),
                   dict(sample_ms=251), dict(sample_ms=-1), dict(seq=-1)):
            fields = dict(session="A", source="EEG", seq=0, sample_ms=1, action="CLOSE")
            fields.update(kw)
            self.assertEqual(Gate("A", ["EEG"]).step(250, [Packet(**fields)])["action"], "STOP")

    def test_replay(self):
        rows = [row(0), row(1, "rest_release"), row(2, "palm"), row(3, stop=True)]
        self.assertEqual([r["action"] for r in replay_r6(rows)], ["CLOSE","NONE","OPEN","STOP"])
        self.assertEqual(replay_r6(rows, "HAND")[0]["action"], "NONE")
        rows[2]["applied_ms"] = 150
        self.assertEqual([r["action"] for r in replay_r6(rows)], ["CLOSE","NONE","STOP"])
        with self.assertRaises(ValueError):
            replay_r6(rows+[row(4)])

    def test_bad_replay(self):
        for update in (dict(source="mutated"), dict(sample_index=2), dict(applied_ms=0),
                       dict(valid=False), dict(event="STOP")):
            with self.assertRaises(ValueError):
                replay_r6([row(0), dict(row(1), **update)])


if __name__ == "__main__":
    unittest.main()
