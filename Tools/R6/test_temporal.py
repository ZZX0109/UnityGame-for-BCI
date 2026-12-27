import unittest
import numpy as np
from temporal import gate, door
from emg import Window


class Temporal(unittest.TestCase):
    def test_resets(self):
        class M:
            def infer(self, x):
                return np.array(x), np.repeat(0.94, len(x))

        r = dict(x=[1, 2, 1, 2, 2, 2, 2, 2, 7, 1], ok=[1, 1, 1, 1, 1, 0, 1, 1, 1, 1])
        self.assertEqual(list(gate(r, M())), [1, 0, 1, 0, 2, 0, 0, 2, 7, 1])
        w = Window()
        for i in range(50):
            self.assertIsNone(w.feed(i, np.ones(8)))
        self.assertIsInstance(w.feed(49, np.ones(8)), str)
        for t in range(50, 250):
            self.assertIsNone(w.feed(t, np.ones(8)))
        self.assertEqual(w.feed(250, np.ones(8)), "flat_or_sparse")

    def test_clock(self):
        self.assertEqual(door([])["reason"], "no_samples")
        for bad in (1000, 950, float("nan"), 1250):
            with self.subTest(ms=bad):
                self.assertEqual(door([(1000, 2), (bad, 2)])["reason"], "signal_loss")

    def test_network_contract(self):
        from intent_net import train, select, Decoder
        from types import SimpleNamespace
        from sklearn.preprocessing import StandardScaler
        import io, csv

        with self.assertRaises(ValueError):
            train([dict(person=31, session=1)] * 48)
        with self.assertRaises(ValueError):
            select([dict(person=31)] * 60)
        rng = np.random.default_rng(984)
        x = rng.normal(size=(3, 24))
        z = StandardScaler().fit(x)
        h = SimpleNamespace(
            coefs_=[rng.normal(size=(24, 48)), rng.normal(size=(48, 7))],
            intercepts_=[np.zeros(48), np.ones(7)],
        )
        net = Decoder(z, [h])
        np.testing.assert_allclose(net.logits(x[:1]), net.logits(x)[:1])
        np.testing.assert_array_equal(net.infer(x)[0], Decoder(z, [h, h]).infer(x)[0])
        buf = io.StringIO()
        net.write(csv.writer(buf))
        self.assertEqual(buf.getvalue().splitlines()[0], "r61.local.relu,48")

    def test_stream(self):
        from temporal import monitored
        from unlock import trial, scenario

        # No action after a short pulse, a late flat channel or a recording ending.
        seq = [(t, 2) for t in range(200, 1250, 50)]
        self.assertNotIn("close", monitored(seq[:4]).values())
        for samples in [seq, seq + [(1250, -1)], seq + [(1500, 2)], seq + [(1250, 1)]]:
            events = monitored(samples)
            self.assertEqual(list(events.values()), ["close", "invalid"])
            trace = []
            r = trial(scenario(71004), signals=events, trace=trace)
            self.assertFalse(r["ok"])
            self.assertIsNone(trace[-1]["action"])
            self.assertFalse(trace[-1]["state"]["owner"])
        self.assertEqual(monitored(seq + [(1250, -1)])[163], "invalid")
        self.assertEqual(monitored(seq + [(1500, 2)])[164], "invalid")
        full = [(t, 2) for t in range(200, 6480, 50)]
        result = trial(scenario(71004), signals=monitored(full))
        self.assertTrue(result["ok"])

    def test_isolated_pick_clock(self):
        from temporal import monitored
        from unlock import trial, scenario

        seq = [(t, 2) for t in range(200, 4250, 50)]
        self.assertEqual(monitored(seq, pickup=True)[310], "open")
        self.assertFalse("open" in monitored(seq).values())
        for last in (1, -1):
            self.assertEqual(
                monitored(seq[:-1] + [(4200, last)], pickup=True)[310], "invalid"
            )
        self.assertFalse("open" in monitored(seq[:-2], pickup=True).values())
        self.assertTrue(
            trial(scenario(71004), task="X05", signals=monitored(seq, pickup=True))[
                "ok"
            ]
        )
        self.assertFalse(
            trial(scenario(71004), signals=monitored(seq, pickup=True))["ok"]
        )

    def test_sources(self):
        for label in [1, 2, -1]:
            v = door(
                [(t, label if t >= 1000 else 1) for t in range(200, 2200, 50)],
                expected=label == 2,
            )
            self.assertFalse(v["false_unlock"])
            self.assertEqual(v["ok"], label == 2)
        self.assertFalse(door([(t, 2) for t in range(200, 2200, 50)], 0.025)["ok"])
