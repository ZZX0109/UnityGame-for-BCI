import unittest, numpy as np
from rigid import Rigid, transport, setup, rolling, pads, probes


class Force(unittest.TestCase):
    def test_dynamic(self):
        t = []
        a = transport(setup(71004), "adaptive", 0.18, t)
        self.assertTrue(a["ok"])
        for s in t:
            for c in s["contacts"]:
                if "force" not in c:
                    continue
                f, n = c["force"], c["normal"]
                self.assertGreaterEqual(f @ n, -1e-9)
                self.assertLessEqual(f @ n, s["max_fn"] + 1e-8)
                self.assertLessEqual(
                    np.linalg.norm(f - n * (f @ n)), 0.18 * (f @ n) + 1e-8
                )
        for f in ("loss", "air"):
            self.assertTrue(transport(setup(71004), "adaptive", 0.52, fault=f)["drop"])
        t = []
        self.assertTrue(transport(setup(71004), "adaptive", 0.52, t, "handover")["ok"])
        self.assertNotEqual(t[32]["owner"], t[33]["owner"])
        self.assertFalse(transport(setup(71001), "adaptive", 0.04)["ok"])

    def test_reserve(self):
        from pressure import scored

        s = setup(71009)
        self.assertGreater(scored(s, "adaptive", 0.18)["slip_mm"], 8)
        r = scored(s, "reserve", 0.18)
        self.assertTrue(r["ok"])
        self.assertLessEqual(r["peak_normal_N"], 9.6000001)
        self.assertFalse(scored(s, "reserve", 0.04)["ok"])
        for fault in ("air", "loss"):
            self.assertFalse(scored(s, "reserve", 0.18, fault)["ok"])

    def test_single(self):
        b = Rigid()
        j = pads(b.p, 0, b.r, "key")
        j[4, 0] += 1
        for _ in range(8):
            b.step({"R": (j, 1.0)})
        self.assertFalse(b.owner or b.extra)
        b.step({}, cancel=True)
        b.step({"R": (j, 1.0)})
        self.assertEqual(b.steps, 8)
        b = Rigid()
        j = pads(b.p, 0, b.r, "key", mode="pinch")
        b.step({"R": (j, 1.0)})
        p = probes(b.graph, b.m, b.mu, 4.8)
        self.assertTrue(p["load"] < 0.01 and p["+3"] > 0.08)
        for _ in range(3):
            b.step({"R": (pads(b.p, 0, b.r, "key", squeeze=0.004), 1.0)})
        self.assertEqual(b.reason, "sustained_penetration")

    def test_roll(self):
        self.assertEqual(rolling(71000, "manual"), rolling(71000, "hint"))
        self.assertTrue(rolling(71000, "plan")["ok"])
        t = []
        r = rolling(71000, "plan", loss=range(15, 22), kind="coin", trace=t)
        self.assertTrue(r["peak_deg"] <= 2 and r["travel_mm"] >= 25)
        self.assertFalse(any(x["delta"] for x in t[15:22]))
