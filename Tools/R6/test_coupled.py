import unittest, tempfile
from pathlib import Path
import numpy as np
from coupled import Arm, run, scene, andy


class Dynamics(unittest.TestCase):
    def test_free(self):
        p = Arm("none")
        p.q[1] = np.pi / 2
        self.assertGreater(p.terms(p.q, p.omega)[2][1], 0)
        e = p.energy()
        for k in range(60):
            p.advance(k, p.rest, np.zeros(2), p.q.copy())
            self.assertLessEqual(p.energy(), e + 1e-8)
            e = p.energy()
        self.assertLess(p.q[1], np.pi / 2)
        self.assertFalse(p.stop)

    def test_protections(self):
        for f in (
            "zero",
            "reverse",
            "cancel",
            "delay",
            "jam",
            "axis",
            "sensor",
            "move",
        ):
            t = []
            r = run(scene(71001), fault=f, trace=t)
            self.assertFalse(r["ok"])
            self.assertFalse(t[-1]["aid"].any())
            self.assertLessEqual(r["peak"], 2)
            self.assertLessEqual(r["aid"], 10)
            if f == "cancel":
                self.assertEqual(r["latency"], 0)
            if f == "zero":
                self.assertEqual(r["aid"], 0)

    def test_contract(self):
        with tempfile.TemporaryDirectory() as d:
            f = Path(d) / "reviewed.csv"
            f.write_text("subject,target,passive,lift_s\na,A,0,2\na,A,1,1\na,B,0,3\n")
            self.assertEqual(
                andy(f), [dict(lift_s=-1, shoulder_deg=None, trunk_m=None)]
            )
