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

    def test_seated(self):
        from links import x04

        self.assertTrue(x04("axis").stopped and x04("far").stopped)
        self.assertEqual(x04("chest").frames[-1]["outcome"], "degraded")
        self.assertEqual(x04().frames[-1]["outcome"], "success")
        self.assertEqual(x04(mode="fixed").frames[-1]["outcome"], "success")
        self.assertEqual(x04(baseline=True).frames[-1]["outcome"], "failed")

    def test_pick(self):
        from links import x05

        for case in [
            "early",
            "loss",
            "lost_wrist",
            "cancel_reach",
            "cancel_grip",
            "cancel_roll",
            "cancel_release",
        ]:
            tr = x05(case)
            self.assertTrue(tr.stopped, case)
            self.assertIsNone(tr.frames[-1]["accepted_action"])
            if case.startswith("cancel"):
                self.assertEqual(tr.frames[-1]["reason"], "cancel", case)
        tr = x05()
        self.assertEqual(tr.frames[-1]["outcome"], "success")
        self.assertEqual(
            set(f["state"]["phase"] for f in tr.frames),
            {"reach", "grip", "roll", "release", "done"},
        )
        self.assertNotEqual(x05(baseline=True).frames[-1]["outcome"], "success")
