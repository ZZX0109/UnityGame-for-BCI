import unittest
import numpy as np
from exo import Plant, MODES, TARGETS, simulate


class Exo(unittest.TestCase):
    def test_energy(self):
        p = Plant(mode="none")
        for i in range(20):
            p.step(i, p.rest, np.zeros(2))
        self.assertEqual(p.energy(), 0)
        p.q[1] += 0.3
        for i in range(20, 100):
            prev = p.energy()
            p.step(i, p.rest, np.zeros(2))
            self.assertLessEqual(p.energy(), prev + 1e-9)
        self.assertTrue(p.q[1] < p.rest[1] + 0.3)

    def test_safety(self):
        for fault in [
            "axis",
            "side",
            "delay",
            "loss",
            "cancel",
            "jam",
            "sensor",
            "reverse",
            "jump",
            "far",
        ]:
            tr, r = simulate(fault=fault)
            self.assertTrue(tr.stopped)
            self.assertEqual(tr.frames[-1]["state"]["assist_Nm"], [0, 0])
            if fault == "cancel":
                self.assertEqual(r["latency"], 7)
        p = Plant()
        p.step(0, p.rest, np.zeros(2), valid=False)
        self.assertFalse(p.step(1, p.rest, np.ones(2)))
        self.assertTrue(simulate(record=False)[1]["ok"])

    def test_paired(self):
        for task in TARGETS:
            trials = [simulate(m, task) for m in MODES[:3]]
            self.assertTrue(all(x[1]["ok"] for x in trials[1:]))
            for frames in zip(*[t.frames for t, _ in trials]):
                self.assertTrue(
                    all(
                        f["state"]["preset_Nm"] == frames[0]["state"]["preset_Nm"]
                        for f in frames
                    )
                )
            self.assertEqual(trials[0][1]["work_J"], [0, 0])
            self.assertLessEqual(trials[2][1]["peak"], 2)
        self.assertFalse(simulate("teach", record=False)[1]["ok"])

    def test_rate(self):
        p = Plant()
        for i in range(40):
            old = p.aid.copy()
            p.step(i, p.rest + 0.45, np.ones(2))
            self.assertLessEqual(max(abs(p.aid - old)), 0.0600001)
        self.assertTrue(p.work[0] > 0)

    def test_feedback_shape(self):
        for field in ("goal", "intent", "sensor"):
            p = Plant()
            args = dict(goal=p.rest, intent=np.zeros(2), sensor=p.q)
            args[field] = np.array([0.1])
            self.assertFalse(p.step(0, **args))
            self.assertEqual(p.stop, "shape")
            self.assertFalse(np.any(p.aid))
