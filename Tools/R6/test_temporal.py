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

    def test_sources(self):
        for label in [1, 2, -1]:
            v = door(
                [(t, label if t >= 1000 else 1) for t in range(200, 2200, 50)],
                expected=label == 2,
            )
            self.assertFalse(v["false_unlock"])
            self.assertEqual(v["ok"], label == 2)
        self.assertFalse(door([(t, 2) for t in range(200, 2200, 50)], 0.025)["ok"])
