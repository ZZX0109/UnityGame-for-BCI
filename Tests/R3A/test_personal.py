"""No recordings needed. The inference and score boundary is deliberately tested separately."""
import importlib.util
from types import SimpleNamespace
from unittest import TestCase, skipUnless
from unittest.mock import patch

SCIENTIFIC = all(importlib.util.find_spec(s) for s in ("mne", "sklearn", "numpy", "scipy"))
if SCIENTIFIC:
    import numpy as np
    from Tools.R3A import personal as p
    from Tools.R3A.compare_personal import eligible
    from Tools.R3A.personal_stream import ReplayDecoder
    from signal_connector import SignalBlock


@skipUnless(SCIENTIFIC, "install Tools/R3A/requirements.txt for decoder tests")
class Personal(TestCase):
    def test_same_direction(self):
        gate = p.Confirm(2)
        actual = [gate.step(i*128, label, score) for i, (label, score) in enumerate([
            ("OPEN", .7), ("CLOSE", .7), ("CLOSE", .6), ("CLOSE", .59999),
            ("CLOSE", .8), ("REST", .7), ("OPEN", .9), ("OPEN", .8)])]
        self.assertEqual(actual, ["REJECT", "REJECT", "CLOSE", "REJECT",
                                  "REJECT", "REST", "REJECT", "OPEN"])

    def test_no_stale_command_at_jump_or_invalid(self):
        gate = p.Confirm(2)
        for end, q, valid in [(1024, .8, True), (1280, .9, True), (1408, .9, False),
                              (1536, .7, True), (1664, np.nan, True), (1792, .9, True),
                              (1792, .9, True), (1920, .9, True)]:
            self.assertEqual(gate.step(end, "OPEN", q, valid), "REJECT")

    def test_stream_score_does_not_reset_at_cue(self):
        intervals = [SimpleNamespace(sample=1024, trial_id="R", action="REST"),
                     SimpleNamespace(sample=3072, trial_id="O", action="OPEN")]
        trace = [(i, "OPEN") for i in range(1024, 4353, 128)]
        details = p.score_stream(trace, intervals)
        score = p.stream_stats(details)
        self.assertEqual((score["rest_hops"], score["entries"], score["hits"],
                          score["correct_start"]), (8, 0, 1, 0))

    def test_entry_after_reject_and_rest(self):
        trace = [(i, "REJECT" if i in (1280, 1664) else "OPEN") for i in range(1024, 2305, 128)]
        trial = SimpleNamespace(sample=1024, trial_id="R", action="REST")
        row = p.score_stream(trace, [trial])[0]
        self.assertEqual(row["entries"], 2)
        with self.assertRaises(ValueError):
            p.score_stream(trace[:-1], [trial])

    def test_reject_in_denominator(self):
        rows = [dict(actual=a, command=b) for a, b in zip(p.LABELS, ("CLOSE", "REJECT", "OPEN"))]
        s = p.score_cued(rows)
        self.assertEqual((s["open_fp"], s["open_tp"], s["rest_active"]), (1, 0, 1))
        self.assertAlmostEqual(s["balanced"], 1/3)
        self.assertEqual(s["accepted_accuracy"], .5)

    def test_no_future_and_exclusive_sample(self):
        full = np.random.default_rng(18).normal(size=(21, 2304))
        snap = p.windows(full, [1024, 1280])
        full[:, 1280:] = 1e6
        np.testing.assert_array_equal(snap, p.windows(full, [1024, 1280]))
        np.testing.assert_array_equal(snap[1, :, -1], full[:, 1279])
        with self.assertRaises(ValueError):
            p.windows(full, [1023])

    def test_training_guard(self):
        with self.assertRaises(ValueError):
            p.fit({k: SimpleNamespace(run=k, digest=str(k)) for k in (1, 2, 3, 4, 5, 9)})
        with self.assertRaises(ValueError):
            p.fit({k: SimpleNamespace(run=k, digest="same") for k in p.TRAIN})

    def test_silent_or_harmful_candidate(self):
        base = dict(hits=12, correct_start=9, correct_hops=54, opposite=5, rest_hops=20, entries=6)
        self.assertTrue(eligible(dict(base, hits=9, entries=2), base))
        self.assertFalse(eligible(dict(base, hits=0, entries=0), base))
        self.assertFalse(eligible(dict(base, opposite=6, entries=0), base))
        self.assertFalse(eligible(dict(base, correct_start=4, entries=1), base))

    @staticmethod
    def block(first, n, seq, gap=False, clock="test"):
        return SignalBlock(np.zeros((61,n)), first, seq, p.FS, tuple(p.old.gdf.EEG),
                           ("test",)*61, clock, "synthetic", "preset", gap=gap)

    def test_hole_requires_refill_and_reconfirmation(self):
        decoder = ReplayDecoder(None, dict(stream="multi", count=2))
        with patch.object(p, "predict", return_value={"multi": np.array([[.1,.8,.1]])}):
            self.assertEqual([r[1] for r in decoder.feed(self.block(0, 1152, 1))], ["REJECT","OPEN"])
            self.assertEqual(decoder.feed(self.block(1152,128,2,True))[0][1], "REJECT")
            before = decoder.feed(self.block(1280,1024,3))
            self.assertTrue(all(r[1] == "REJECT" for r in before))
            self.assertEqual(decoder.feed(self.block(2304,128,4))[0][1], "OPEN")
            with self.assertRaises(ValueError):
                decoder.feed(self.block(2432,128,5,clock="different"))

    def test_future_packet_suffix_ignored(self):
        def sample(data):
            decoder = ReplayDecoder(None, dict(cued="slow"), [1024])
            with patch.object(p, "predict", return_value={"slow": np.array([[.7,.1,.2]])}) as f:
                decoder.feed(data)
                return f.call_args.args[1]
        clean, shifted = self.block(0,1200,1), self.block(0,1200,1)
        shifted.data[4,1024:] = 3
        np.testing.assert_array_equal(sample(clean), sample(shifted))
