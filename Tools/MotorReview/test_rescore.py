import unittest
from rescore import score, review, demo


class Evaluation(unittest.TestCase):
    def test_reject(self):
        m = review(demo())["metrics"]
        self.assertEqual(m["matrix"], [[0,1,0,0],[0,1,0,0],[0,0,0,1]])
        self.assertEqual(m["classes"]["CLOSE"]["f1"], 0)
        self.assertEqual(m["classes"]["OPEN"]["f1"], 2/3)
        self.assertEqual((m["accuracy_all"], m["accuracy_accepted"], m["coverage"]), (1/3, .5, 2/3))

    def test_none(self):
        d = score(list("ab"), ["a"], [None], 10, True)
        self.assertIsNone(d["accuracy_accepted"])
        self.assertIsNone(d["bits_min"])
        self.assertIsNone(d["classes"]["b"]["f1"])
        self.assertEqual(d["accuracy_all"], 0)
        self.assertIsNone(score("ab",[],[])["coverage"])

    def test_itr(self):
        self.assertEqual(score("ab","ab","ab",60,True)["bits_min"], 2)
        for y,t,s in [("ab",0,True), ("ab",1,False), ("ba",1,True), (["a",None],1,True)]:
            self.assertIsNone(score("ab","ab",y,t,s)["bits_min"])

    def test_overlap(self):
        for change in ("domain", "split", "extra", "missing", "duplicate", "itr"):
            d = demo()
            if change == "domain":
                d["source"] = "history61"
            elif change == "split":
                d["splits"]["train"] = ["seed42"]
            elif change == "extra":
                d["decisions"][0]["target"] = "OPEN"
            elif change == "missing":
                d["references"].pop()
            elif change == "duplicate":
                d["decisions"].append(d["decisions"][0])
            else:
                d["assume_symmetric"] = True
            with self.assertRaises(ValueError):
                review(d)

    def test_async(self):
        r = review(dict(demo(), source="history61", hz=512, channels=61, mode="async"))
        self.assertEqual((r["false_active_windows"], r["idle_windows"]), (1,1))
        self.assertIsNone(r["metrics"]["bits_min"])
