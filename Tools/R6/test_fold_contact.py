import unittest
import numpy as np
from fold_contact import Pair, Surface, fold


class FoldTests(unittest.TestCase):
    def test_release(self):
        sheet = Surface()
        pair = Pair(sheet, 0.55, 0.5, True, True)
        goals = [sheet.x[k].copy() for k in pair.corners]
        self.assertTrue(pair.step(goals, [True, True], True))
        self.assertTrue(all(j.contacts for j in pair.jaws))
        self.assertFalse(sheet.pins)
        goals[0][0] = float("nan")
        self.assertFalse(pair.step(goals, [True, True], True))
        for jaw in pair.jaws:
            self.assertFalse(
                jaw.anchors or jaw.force.any() or jaw.closed or jaw.contacts
            )
        self.assertFalse(pair.step([np.zeros(3)] * 2, [False] * 2, True))

    def test_friction(self):
        result = fold()
        self.assertTrue(result["ok"] and result["cleared"])
        self.assertEqual(result["steps"], 160)
        self.assertLess(result["residual"], 1e-10)
        self.assertLessEqual(result["normal"], 0.5 + 1e-10)
        self.assertLessEqual(result["shear"], 0.55 + 1e-10)
        self.assertFalse(fold("zero")["ok"])
