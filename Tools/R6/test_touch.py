import unittest
import numpy as np
from pages import sweep_hit, turn
from cloth_hole import pass_button


class TouchTests(unittest.TestCase):
    def test_sorted_by_collision(self):
        top = np.array([0.006, 0.004, 0])
        bottom = np.zeros(3)
        for corners in [[top, bottom], [bottom, top]]:
            i, hit = sweep_hit(corners, bottom)
            self.assertIs(corners[i], top)
            self.assertLessEqual(np.linalg.norm(top - hit), 0.012)
        self.assertIsNone(sweep_hit([top + 0.1], bottom)[0])

    def test_retry_and_loss(self):
        opts = dict(material_contact=True, sweep=True)
        self.assertTrue(turn(105005 + 203, **opts)["double"])
        r = turn(105005 + 203, **opts, retry=True)
        self.assertTrue(r["ok"] and not r["double"])
        self.assertLessEqual(r["retries"], 2)
        self.assertTrue(turn(105005 + 203, **opts, retry=True, loss=84)["stop"])

    def test_coast(self):
        for d in (0.009, -0.009):
            v = pass_button(d, responsive=True, coast=True)
            self.assertLessEqual(v["aid"], 0.006001)
            self.assertFalse(
                pass_button(d, "late_loss", responsive=True, coast=True)["ok"]
            )

    def test_button(self):
        self.assertFalse(pass_button(0.006)["ok"])
        for offset in (0.006, -0.006):
            r = pass_button(offset, responsive=True)
            self.assertTrue(r["ok"])
            self.assertLessEqual(r["max_strain"], 0.10)
            self.assertLessEqual(r["peak"], 0.003)
        for fault in ["partial", "support", "late_loss", "reverse"]:
            self.assertFalse(pass_button(0.006, fault, responsive=True)["ok"])
        self.assertFalse(pass_button(0.03, responsive=True)["ok"])
