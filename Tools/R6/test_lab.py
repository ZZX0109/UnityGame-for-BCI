import unittest
from lab import Lab, NAMES
from trial import replay


class Controls(unittest.TestCase):
    def test_all(self):
        for m, names in NAMES.items():
            for task in names:
                with self.subTest(task=task):
                    lab = Lab(m, task)
                    lab.step({})
                    self.assertFalse(lab.step(dict(cancel=True))["valid"])
                    with self.assertRaises(ValueError):
                        lab.step({})
                    for _ in range(2):
                        lab = Lab(m, task)
                        for i in range(350):
                            lab.step({})
                            if lab.finished or lab.tr.stopped:
                                break
                        self.assertTrue(lab.finished and not lab.tr.stopped)
                        self.assertEqual(len(list(replay(lab.tr.frames))), lab.k)

    def test_recompute(self):
        from lab import rerun

        for m in NAMES:
            bench = Lab(m, side="L")
            for _ in range(4):
                bench.step({})
            bench.step({"valid": False})
            if m == "B":
                self.assertIsNone(bench.obj.owner)
            if m == "D":
                self.assertFalse(bench.obj.graph)
            self.assertEqual(bench.tr.frames, rerun(bench.tr.frames).frames)
            bench.tr.frames[1]["state"]["unexpected"] = 1
            with self.assertRaises(ValueError):
                rerun(bench.tr.frames)
