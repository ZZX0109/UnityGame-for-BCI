import unittest
from dashboard import report, summarize


def case():
    t = dict(run=1,build="v1",mode="assessment",hand=1,policy="baseline",task="normal",complete=True,
             abort=None,assistance="independent",sha256="a"*64,id=601,attempt=1,
             frames=[dict(dt=.02,valid=x) for x in (True,False,False,True)],events=[],
             activeMs=40,staticMs=20,hold=dict(slipP95Mm=None),
             quality=dict(verified=True,carry=1,broken=0,unexpected=0,late=0,open=0,neverReleased=0,unknown=0))
    return dict(schema="grip-transfer/1",source="synthetic/test",rules=dict(schema="pour-transfer-rules/1"),
                trials=[t],missing=[dict(run=2,build="v1",mode="assessment",hand=1,policy="baseline",
                                         task="normal",missing="absent")])


class Dashboard(unittest.TestCase):
    def test_missing(self):
        rows=report([case()],None)["rows"]
        self.assertEqual((rows[0]["elapsed"],rows[0]["losses"]),(80,1))
        s=summarize(rows)
        self.assertEqual((s["completed"],s["missing"]),(1,dict(absent=1)))
        self.assertIsNone(s["medianRetries"])

    def test_abort(self):
        doc=case()
        t=doc["trials"][0]
        t.update(complete=False,abort="interrupted")
        t["quality"].update(verified=False,unknown=1)
        rows=report([doc],None)["rows"]
        self.assertIsNone(rows[0]["broken"])
        self.assertEqual(summarize(rows)["failures"],dict(interrupted=1))

    def test_compare(self):
        b=case()
        b["trials"][0].update(build="v2",sha256="b"*64,activeMs=30,retries=1)
        pairs=report([case(),b],["v1","v2"])["comparisons"]
        self.assertEqual([p["delta"]["medianActiveMs"] for p in pairs],[-10,None])
        self.assertIsNone(pairs[0]["delta"]["medianRetries"])
        self.assertEqual(report([],["x","y"])["comparisons"],[])

    def test_refuse(self):
        with self.assertRaises(ValueError):
            report([case(),case()],None)
        d=case()
        d["trials"][0]["build"]="unknown"
        with self.assertRaises(ValueError):
            report([d],None)
