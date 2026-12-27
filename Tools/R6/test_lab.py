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
