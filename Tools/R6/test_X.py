import unittest
from links import x01


class Links(unittest.TestCase):
    def test_door(self):
        self.assertEqual(x01().frames[-1]["outcome"], "success")
        for case in ["loss", "rest"]:
            tr = x01(case)
            self.assertFalse(any(f["state"]["unlocked"] for f in tr.frames))
            self.assertEqual(tr.stopped, case == "loss")
