import unittest
import numpy as np
from soft import Net, simulate, motion


class Soft(unittest.TestCase):
    def test_all(self):
        for name in ["sponge", "towel", "page", "rope"]:
            with self.subTest(name=name):
                self.assertTrue(simulate(name, record=False)[1]["ok"])
                tr, out = simulate(name, True)
                self.assertTrue(tr.stopped and not out["pins"] and not out["ok"])
                self.assertTrue(simulate(name, record=False)[1]["ok"])

    def test_pins(self):
        n = Net("rope")
        self.assertFalse(n.grip("L", 0, np.ones(3)))
        n.step(**motion(n, 0))
        n.step(dict(L=n.x[0] - [0.02, 0, 0], R=n.x[-1] + [0.02, 0, 0]))
        self.assertTrue(np.any(n.lam))
        n.clear()
        self.assertFalse(n.lam.any() or n.pins)
        self.assertTrue(n.grip("L", 0, n.x[0]))
        self.assertFalse(n.step(dict(L=n.x[0] + [0.3, 0, 0])))
        self.assertFalse(n.pins)

    def test_contacts(self):
        n = Net()
        self.assertTrue(
            n.step(
                capsules=[([0.04, 0.07, 0], [0.04, 0.07, 0.09], 0.018)],
                palm=(0.045, 0.061, 0.045),
            )
        )
        self.assertTrue(n.state()["compression"] > 0.003)
        self.assertFalse(n.step(depth=np.nan))
        self.assertTrue((n.volume() > 0).all())

    def test_material(self):
        errors = [
            simulate(material=i, record=False)[1]["compression"] for i in range(3)
        ]
        self.assertTrue(errors[0] < errors[1] < errors[2])

    def test_two_corner_fold(self):
        import fold

        tr, out = fold.run()
        self.assertTrue(out["ok"])
        self.assertEqual(tr.frames[-1]["state"]["pins"], [])
        self.assertTrue(fold.run(True)[0].stopped)


class Book(unittest.TestCase):
    def test_pick_and_release(self):
        from pages import turn

        outcomes = [turn(seed) for seed in range(400, 406)]
        self.assertTrue(any(r["ok"] for r in outcomes))
        self.assertTrue(all(not r["pins"] for r in outcomes))
        self.assertTrue(any(turn(seed, False)["double"] for seed in range(400, 406)))
        lost = turn(400, loss=14)
        self.assertTrue(lost["stop"] and not lost["ok"] and not lost["pins"])
