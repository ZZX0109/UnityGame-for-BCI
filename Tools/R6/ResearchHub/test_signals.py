import json
import unittest
from signals import Gate, Packet, replay_r6, demo_cases, confirmation_cases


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


class Confirmation(unittest.TestCase):
    def p(self, seq, t, action="CLOSE", confidence=.8, source="EMG"):
        return Packet("S", source, seq, t, action, confidence)

    def test_demo(self):
        rows = confirmation_cases()
        self.assertEqual(json.loads(json.dumps(rows, allow_nan=False)), rows)
        self.assertEqual([r["action"] for r in rows], [
            "NONE", "NONE", "CLOSE", "CLOSE", "NONE", "NONE", "NONE",
            "STOP", "NONE", "NONE", "NONE", "CLOSE", "STOP"])
        for i, reason in [(0, "持续确认"), (4, "维持"), (5, "进入"),
                          (7, "断流"), (8, "已锁止"), (12, "序号缺失")]:
            self.assertIn(reason, rows[i]["reason"])

    def test_ttl_boundary(self):
        for age, action in [(-.1, "STOP"), (250, "CLOSE"), (250.001, "STOP")]:
            g = Gate("S", ttl_ms=250, timeout_ms=500)
            self.assertEqual(g.step(300, [self.p(0, 300-age)])["action"], action)

    def test_duration_is_sample_time(self):
        g = Gate("S", confirm_ms=100)
        self.assertEqual(g.step(10, [self.p(0, 0)])["action"], "NONE")
        self.assertEqual(g.tick(110)["action"], "NONE")
        self.assertEqual(g.step(120, [self.p(1, 99)])["action"], "NONE")
        self.assertEqual(g.step(121, [self.p(2, 100)])["action"], "CLOSE")
        self.assertEqual(g.step(122, [self.p(3, 122, "OPEN")])["action"], "NONE")

    def test_hold_only_after_entry(self):
        g = Gate("S", confirm_ms=100, hold_threshold=.4)
        values = [.6, .59, .8, .7, .65, .4, .39, .41]
        outcomes = [g.step(50*i, [self.p(i, 50*i, confidence=x)])["action"]
                    for i, x in enumerate(values)]
        self.assertEqual(outcomes, ["NONE"]*4 + ["CLOSE"]*2 + ["NONE"]*2)

    def test_no_observer_or_late_keepalive(self):
        for source in ["EMG", "HAND", "EEG"]:
            g = Gate("S", controls=["EEG", "EMG"], timeout_ms=100)
            g.step(0, [self.p(0, 0)])
            g.step(75, [self.p(0, 75, source="GAZE")])
            self.assertEqual(g.step(101, [self.p(1, 101, source=source)])["action"], "STOP")
            self.assertEqual(g.step(102, [self.p(2, 102)])["action"], "NONE")

    def test_clock_and_gap(self):
        g = Gate("S")
        g.tick(50)
        self.assertEqual(g.step(40, [self.p(0, 40)])["action"], "STOP")
        g = Gate("S")
        g.step(0, [self.p(0, 0)])
        self.assertEqual(g.step(50, [self.p(2, 50)])["action"], "STOP")

    def test_sources_independent_and_conflict_resets(self):
        for reverse in (True, False):
            g = Gate("S", controls=("EMG", "EEG"), confirm_ms=100)
            g.step(0, [self.p(0, 0)])
            self.assertEqual(g.step(100, [self.p(0, 100, source="EEG")])["action"], "NONE")
            batch = [self.p(1, 150), self.p(1, 150, "OPEN", source="EEG")]
            self.assertIn("冲突", g.step(150, batch[::-1] if reverse else batch)["reason"])
            self.assertEqual(g.step(200, [self.p(2, 200)])["action"], "NONE")

    def test_alternating_sources_never_steal_authority(self):
        for a, b in [("EEG", "EMG"), ("EMG", "EEG")]:
            g = Gate("S", controls=(a, b))
            for i in range(32):
                t = i*10
                packet = self.p(i//2, t, "OPEN" if i%2 else "CLOSE",
                                source=b if i%2 else a)
                r = g.step(t, [packet])
                self.assertEqual(r["action"], "NONE" if i else "CLOSE")
                if i:
                    self.assertIn("冲突", r["reason"])
            # 撤销一方不能自动重发剩下那一方的旧动作。
            self.assertEqual(g.step(320, [self.p(16, 320, "REST", source=b)])["action"], "NONE")
            self.assertEqual(g.tick(330)["action"], "NONE")
            self.assertEqual(g.step(340, [self.p(16, 340, source=a)])["action"], "CLOSE")

    def test_conflict_forgets_confirmation_until_agreement(self):
        g = Gate("S", controls=("EEG","EMG"), confirm_ms=40)
        def send(seq, t, src, act):
            return g.step(t, [self.p(seq, t, act, source=src)])["action"]
        self.assertEqual(send(0, 0, "EEG", "OPEN"), "NONE")
        self.assertEqual(send(1, 40, "EEG", "OPEN"), "OPEN")
        self.assertEqual(send(0, 50, "EMG", "CLOSE"), "NONE")
        self.assertEqual(send(2, 60, "EEG", "OPEN"), "NONE")
        self.assertEqual(send(1, 70, "EMG", "OPEN"), "NONE")
        self.assertEqual(send(3, 100, "EEG", "OPEN"), "NONE")
        self.assertEqual(send(2, 110, "EMG", "OPEN"), "OPEN")

    def test_direction_ttl_uses_sample_not_arrival(self):
        for t, expected in [(100, "NONE"), (100.01, "OPEN")]:
            g = Gate("S", controls=("EEG","EMG"), ttl_ms=100, timeout_ms=200)
            g.step(30, [self.p(0, 0)])
            self.assertEqual(g.step(t, [self.p(0,t,"OPEN",source="EEG")])["action"], expected)
        g = Gate("S", ttl_ms=100, timeout_ms=200, hold_threshold=.4)
        g.step(0, [self.p(0, 0)])
        self.assertEqual(g.step(101, [self.p(1, 101, confidence=.5)])["action"], "NONE")

    def test_old_packet_cannot_mask_timeout_or_stop_new_session(self):
        g = Gate("S", timeout_ms=100)
        stale = Packet("prior", "EMG", 17, 9000, "STOP", valid=False)
        g.step(0, [self.p(0, 0)])
        self.assertEqual(g.step(100, [stale])["action"], "NONE")
        self.assertEqual(g.latest, {"EMG": (0, 0)})
        self.assertEqual(g.step(101, [stale])["action"], "STOP")
        self.assertIn("断流", g.stop_reason)
        self.assertEqual(g.step(102, [self.p(1, 102)])["action"], "NONE")
        g.reset("new")
        new = Packet("new","EEG",0,0,"STOP")
        self.assertEqual(g.step(0, [stale, new])["action"], "STOP")
        self.assertIn("停止优先", g.stop_reason)

    def test_disabled_sources_and_reset_do_not_veto(self):
        g = Gate("S")
        g.step(0, [self.p(0, 0, source="EEG")])
        self.assertEqual(g.step(10, [self.p(0,10,"OPEN")])["action"], "OPEN")
        g = Gate("S", controls=("EEG","EMG"))
        g.step(0, [self.p(0, 0, source="EEG")])
        g.reset("T")
        batch = [self.p(1, 10, "STOP"), Packet("T","EMG",0,0,"OPEN")]
        self.assertEqual(g.step(0, batch)["action"], "OPEN")

    def test_reset_starts_from_zero(self):
        g = Gate("S", confirm_ms=30)
        g.step(0, [self.p(0, 0)])
        self.assertEqual(g.step(30, [self.p(1, 30)])["action"], "CLOSE")
        self.assertIn("停止优先", g.step(300, [self.p(3, 300, "STOP")])["reason"])
        g.reset("fresh")
        self.assertEqual(g.stop_reason, "")
        self.assertEqual(g.step(300, [Packet("fresh","EMG",0,300,"CLOSE")])["action"], "NONE")

    def test_grouped_replay(self):
        rows = [dict(row(0), applied_ms=50), row(1, "rest_release")]
        self.assertEqual(replay_r6(rows)[0]["action"], "NONE")
        self.assertEqual([r["action"] for r in replay_r6([row(0),row(1),row(2)],
                                                          confirm_ms=100)],
                         ["NONE", "NONE", "CLOSE"])

    def test_config(self):
        for kw in [dict(confirm_ms=-1),dict(timeout_ms=float("inf")),
                   dict(hold_threshold=.7),dict(hold_threshold=True)]:
            with self.assertRaises(ValueError):
                Gate("S", **kw)


if __name__ == "__main__":
    unittest.main()
