import unittest
from lab import Lab, NAMES
from trial import replay


class Controls(unittest.TestCase):
    def test_all(self):
        for m, names in NAMES.items():
            for task in names:
                with self.subTest(task=task):
                    l = Lab(m, task)
                    l.step({})
                    self.assertFalse(l.step(dict(cancel=True))["valid"])
                    with self.assertRaises(ValueError):
                        l.step({})
                    for _ in range(2):
                        l = Lab(m, task)
                        for i in range(350):
                            l.step({})
                            if l.finished or l.tr.stopped:
                                break
                        self.assertTrue(l.finished and not l.tr.stopped)
                        self.assertEqual(len(list(replay(l.tr.frames))), l.k)
