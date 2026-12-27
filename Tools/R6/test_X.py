import unittest
from links import x01


class Links(unittest.TestCase):
    def test_door(self):
        self.assertEqual(x01().frames[-1]["outcome"], "success")
        for case in ["loss", "rest"]:
            tr = x01(case)
            self.assertFalse(any(f["state"]["unlocked"] for f in tr.frames))
            self.assertEqual(tr.stopped, case == "loss")

    def test_key(self):
        from links import x02

        for i in range(3):
            tr = x02(seed=i)
            self.assertEqual(tr.frames[-1]["outcome"], "success")
            self.assertEqual(len(set(r["object_id"] for r in tr.frames)), 1)
            self.assertEqual(
                tr.frames[31]["state"]["relative"],
                tr.frames[32]["state"]["key"]["angle"],
            )
        for case in ["offset", "drop"]:
            self.assertFalse(x02(case).frames[-1]["outcome"] == "success")

    def test_cut(self):
        from links import x03

        self.assertEqual(x03().frames[-1]["outcome"], "success")
        for case in ["back", "support", "cross"]:
            self.assertFalse(x03(case).frames[-1]["outcome"] == "success")
