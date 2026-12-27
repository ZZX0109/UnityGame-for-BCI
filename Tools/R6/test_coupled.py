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

    def test_settlement(self):
        s = scene(71001)
        agent = Arm("settle")
        goal = agent.q + 0.12
        for k in range(9):
            agent.advance(k, goal + k * 0.002, np.ones(2) * 0.3, agent.q.copy())
            self.assertFalse(agent.bias.any())
        self.assertTrue(run(s, "settle")["ok"])
        for fault in (
            "zero",
            "reverse",
            "cancel",
            "delay",
            "jam",
            "axis",
            "sensor",
            "move",
        ):
            trace = []
            self.assertFalse(run(s, "settle", fault, trace)["ok"])
            self.assertFalse(trace[-1]["aid"].any())

    def test_joint_residual(self):
        for i in (82068, 82070):
            self.assertFalse(run(scene(i), "settle")["ok"])
            v = run(scene(i), "fast")
            self.assertTrue(v["ok"])
            self.assertLessEqual(v["peak"], 2)
        for fault in (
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
            self.assertFalse(run(scene(71001), "fast", fault, t)["ok"])
            self.assertFalse(t[-1]["aid"].any())

    def test_bias_control(self):
        s = scene(71001)
        self.assertFalse(run(s)["ok"])
        self.assertTrue(run(s, "trim")["ok"])
        for fault in (
            "zero",
            "reverse",
            "jam",
            "cancel",
            "delay",
            "axis",
            "sensor",
            "move",
        ):
            t = []
            v = run(s, "trim", fault, trace=t)
            self.assertFalse(v["ok"])
            self.assertFalse(t[-1]["aid"].any())
            self.assertEqual(v["early"], 0)
            self.assertLessEqual(v["peak"], 2)
            self.assertLessEqual(v["aid"], 10)
        a = Arm("trim")
        for _ in range(60):
            a.control(a.q + 0.15, np.ones(2))
        self.assertTrue(a.bias.any())
        a.control(a.q + 0.15, np.zeros(2))
        self.assertFalse(a.bias.any() or a.aid.any())

    def test_contract(self):
        with tempfile.TemporaryDirectory() as d:
            f = Path(d) / "reviewed.csv"
            f.write_text("subject,target,passive,lift_s\na,A,0,2\na,A,1,1\na,B,0,3\n")
            self.assertEqual(
                andy(f), [dict(lift_s=-1, shoulder_deg=None, trunk_m=None)]
            )
