import unittest
from dexterity import run, GOAL


class Dexterity(unittest.TestCase):
    def test_tasks(self):
        for kind in GOAL:
            for side in ["R", "L"]:
                for angle in [-60, 45, 90]:
                    with self.subTest(kind=kind, side=side, angle=angle):
                        self.assertEqual(
                            run(kind, side=side, initial=angle).frames[-1]["outcome"],
                            "success",
                        )
                        self.assertFalse(
                            run(kind, "wrist", side=side, initial=angle).frames[-1][
                                "outcome"
                            ]
                            == "success"
                        )

    def test_abort(self):
        for kind in GOAL:
            for case in [
                "cross",
                "jump",
                "no_thumb",
                "delay",
                "table",
                "slick",
                "loss",
            ]:
                self.assertTrue(run(kind, case).stopped)
            self.assertEqual(run(kind).frames[-1]["outcome"], "success")

    def test_thumb(self):
        tr = run("key", "static")
        self.assertFalse(tr.stopped)
        self.assertIn("thumb", tr.frames[-1]["state"]["contacts"])
        self.assertNotEqual(tr.frames[-1]["outcome"], "success")
        self.assertTrue(run("key", "no_thumb").stopped)

    def test_invalid_physics_stops(self):
        from dexterity import Palm, drive

        p = Palm()
        self.assertEqual(drive(p, 0, mass=0), "STOP")
        self.assertFalse(p.score())

    def test_independent_reading(self):
        from palm_feedback import correction, measure

        self.assertIsNone(correction(float("nan"), 45))
        self.assertEqual(correction(-90, 45), 2)
        for kind in ["key", "coin", "pen"]:
            row = measure(300, kind)
            self.assertEqual(row["scored"][0]["aid"], 0)
            self.assertTrue(all(v["aid"] <= 24 for v in row["scored"]))
