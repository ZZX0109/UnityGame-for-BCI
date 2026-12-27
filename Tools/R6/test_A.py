import unittest
import numpy as np
from emg import demo, stream, synthetic, fit_fixture, feature, Window
from trial import replay, Trial


class Signals(unittest.TestCase):
    def test_hand(self):
        f = list(replay(demo().frames))
        self.assertGreater(max(x["state"]["closure"] for x in f), 0.8)
        self.assertLess(f[-1]["state"]["closure"], 0.05)
        gap = demo(True)
        self.assertFalse(gap.frames[-1]["valid"])
        self.assertEqual(
            gap.frames[-1]["state"]["closure"], gap.frames[-2]["state"]["closure"]
        )
        with self.assertRaises(RuntimeError):
            gap.log(2000, {})
        self.assertTrue(demo().frames[0]["valid"])

    def test_mask_and_future(self):
        m = fit_fixture()
        r = synthetic()
        a = list(stream(r, m))
        r.y[:] = 0
        self.assertEqual(a, list(stream(r, m)))
        r.x[1051:] = 0
        self.assertEqual(
            [v for v in a if v[0] <= 1050], [v for v in stream(r, m) if v[0] <= 1050]
        )

    def test_faults(self):
        for tick in [9, 10, 31]:
            w = Window()
            w.feed(10, np.ones(8))
            self.assertIsInstance(w.feed(tick, np.ones(8)), str)
            self.assertIsNone(w.feed(40, np.ones(8)))
        r = synthetic()
        r.x[700:1000, 3] = 1
        self.assertTrue(
            any("stop" in o for i, o in stream(r, fit_fixture()) if 700 < i <= 1000)
        )
        with self.assertRaises(ValueError):
            fit_fixture().infer(np.zeros((1, 84)))

    def test_convention(self):
        np.testing.assert_allclose(feature(np.array([[3.0], [5.0]])), [1, 1, 2])
        np.testing.assert_allclose(feature(np.array([[3.0], [3.0]])), 0)

    def test_replay(self):
        rows = demo().frames
        rows[1]["source"] = "different"
        with self.assertRaises(ValueError):
            list(replay(rows))
        tr = Trial("A", "bad")
        self.assertIsNone(tr.log(1, dict(x=np.nan), action="grip")["accepted_action"])

    def test_anti_replay_after_rollback(self):
        w = Window()
        w.feed(100, np.ones(8))
        self.assertIsInstance(w.feed(99, np.ones(8)), str)
        self.assertIsInstance(w.feed(100, np.ones(8)), str)
        self.assertIsNone(w.feed(101, np.ones(8)))

    def test_log_rejects_disguised_invalid_frame(self):
        rows = demo().frames
        rows[-1].update(valid=False, accepted_action="close")
        with self.assertRaises(ValueError):
            list(replay(rows))
