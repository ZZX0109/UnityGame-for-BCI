import unittest
from copy import deepcopy
from datetime import timedelta
from protocol import examples, plan, redon, replay, simulator, stamp, FAULTS


class TrialTests(unittest.TestCase):
    def setUp(self):
        self.cal, self.cfg = examples()
        self.now = stamp(self.cal["at"])
        self.setup = self.cfg["setup"]
        self.lock = plan(self.cal, self.cfg, self.now)

    def play(self, stream, source="synthetic"):
        return replay(self.cal, self.lock, self.setup, self.now, stream, source)

    def test_balanced(self):
        self.assertEqual(self.lock, plan(self.cal, self.cfg, self.now))
        for target in (0, 1):
            rows = [r["condition"] for r in self.lock["trials"] if r["target"] == target]
            self.assertIn("".join(rows), ["ABBA", "BAAB"])
        result = self.play(simulator(self.lock))
        self.assertIsNone(result["reason"])
        self.assertEqual(len(result["attempts"]), 8)

    def test_abort_is_terminal(self):
        for f in FAULTS:
            with self.subTest(f=f):
                res = self.play(simulator(self.lock, f))
                self.assertEqual(res, self.play(simulator(self.lock, f)))
                self.assertTrue(res["reason"] and res["needs_new_session"])
                self.assertFalse(res["active_hold"] or res["timer_running"] or res["commands_written"])
                self.assertEqual(res["attempts"][0]["outcome"], "aborted")
                self.assertEqual(len(res["attempts"]), 1)

    def test_untrusted(self):
        rows = list(simulator(self.lock))
        self.assertEqual(self.play(rows[:-1])["reason"], "incomplete")
        self.assertEqual(self.play(rows+rows)["reason"], "after_end")
        self.assertEqual(self.play([None])["reason"], "invalid")
        with self.assertRaises(ValueError):
            self.play(rows, "file")
        self.lock["trials"][0]["target"] = 1
        with self.assertRaises(ValueError):
            self.play(rows)

    def test_rekey_and_expiry(self):
        rows = list(simulator(self.lock))
        self.lock = plan(self.cal, dict(self.cfg, session=72), self.now)
        self.assertEqual(self.play(rows)["reason"], "old_session")
        self.now += timedelta(milliseconds=3599970)
        self.assertEqual(self.play(simulator(self.lock))["reason"], "expired")
        with self.assertRaises(ValueError):
            plan(self.cal, self.cfg, self.now + timedelta(seconds=1))

    def test_config(self):
        for delta in [dict(hints=True), dict(setup=dict(self.setup, side="Right")),
                      dict(setup=dict(self.setup, device="B")), dict(repeat_pairs=3),
                      dict(targets_mm=[[1900, 50, 240]]), dict(scene="goose"),
                      dict(schema="trial-plan/2"), dict(session=False)]:
            with self.assertRaises(ValueError):
                plan(self.cal, dict(self.cfg, **delta), self.now)

    def test_remount(self):
        second = deepcopy(self.cal)
        second.update(at="2026-01-01T09:01:00Z", upper_mm=301)
        with self.assertRaises(ValueError):
            redon(self.cal, second)
        second["setup"]["mount"] = "m2"
        self.assertEqual(redon(self.cal, second)["delta_mm"]["upper_mm"], 1)

    def test_real_file_never_fills_missing(self):
        self.cal["source"] = "local"
        self.lock = plan(self.cal, self.cfg, self.now)
        for source in ["read_only", "file"]:
            self.assertEqual(self.play([], source)["reason"], "incomplete")
            events = list(simulator(self.lock))
            del events[2]["pos_mm"]
            self.assertEqual(self.play(events, source)["reason"], "invalid")


class GateTests(unittest.TestCase):
    def test_failure_blocks(self):
        from run_checks import gate, classify, run
        import io
        from contextlib import redirect_stdout
        import sys
        with redirect_stdout(io.StringIO()):
            failure = run("injected", ".", [sys.executable, "-c", "raise SystemExit(17)"],5)
        self.assertEqual(failure["status"],"failed")
        self.assertFalse(gate([failure],False)["offlinePassed"])
        self.assertTrue(gate([dict(status="passed")],True)["releaseBlocked"])
        self.assertEqual(classify("r4-regression",0,"98 passed\nOK (skipped=1)"),"incomplete")


    def test_runtime_evidence(self):
        from run_checks import classify
        self.assertEqual(classify("observation-csharp",0,""),"incomplete")
        self.assertEqual(classify("observation-csharp",0,"33 W02 session checks passed"),"passed")
        for raw in ("not JSON",'{"matched_frames":1200}',"[]"):
            self.assertEqual(classify("arm-drive-csharp",0,raw),"incomplete")


class PoseTests(unittest.TestCase):
    def test_reference(self):
        from pose_review import example, audit
        d=example()
        self.assertTrue(audit(d)["consistent"])
        self.assertFalse(audit(d)["fieldAccepted"])
        d["samples"][1].update(writers=["Rig","Demo"],boneDeg=15,scoreIncrement=True)
        d["samples"][-1].update(fingerMm=[0,1,1],observedPrompt=True)
        r=audit(d)
        self.assertEqual(r["rows"][1]["issues"],["writer","angle","zero_drift","score"])
        self.assertEqual(r["rows"][-1]["issues"],["distance","prompt"])
        self.assertEqual(len(audit(dict(d,samples=[]))["missing"]),42)
