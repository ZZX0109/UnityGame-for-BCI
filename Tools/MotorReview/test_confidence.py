import unittest
from confidence import evaluate


def example():
    return dict(schema="confidence-series/1",origin="fixture",labels=["A","B"],truth=["A","B"],
                threshold=.6,methods={"first":{"predicted":["A","A"],"confidence":[.6,.7]}})


class ConfidenceTests(unittest.TestCase):
    def test_absent_predictions(self):
        summary=evaluate(example())["methods"]["first"]["all_windows"]
        self.assertEqual(summary["macro_f1"],1/3)
        self.assertEqual(summary["balanced_accuracy"],.5)
        self.assertEqual(summary["coverage"],1)

    def test_all_abstained(self):
        report=evaluate(dict(example(),threshold=.8))["methods"]["first"]
        self.assertIsNone(report["accepted_only"]["macro_f1"])
        self.assertEqual(report["all_windows"]["macro_f1"],0)
        self.assertEqual(report["all_windows"]["balanced_accuracy"],0)
        self.assertEqual(report["all_windows"]["rejected"],2)

    def test_tail_coverage(self):
        doc=example()
        doc["methods"]["first"]["confidence"]=[.8,.59]
        result=evaluate(doc)["methods"]["first"]
        self.assertEqual(result["all_windows"]["coverage"],.5)
        self.assertEqual(result["accepted_only"]["macro_f1"],1)
        self.assertEqual(result["all_windows"]["macro_f1"],.5)

    def test_zero_seconds(self):
        doc=dict(example(),elapsed_s=0,symmetric=True)
        doc["methods"]["first"]["predicted"]=["A","B"]
        self.assertIsNone(evaluate(doc)["methods"]["first"]["all_windows"]["bits_min"])
        doc["elapsed_s"]=60
        self.assertEqual(evaluate(doc)["methods"]["first"]["all_windows"]["bits_min"],2)

    def test_truncation_or_nonfinite(self):
        for confidences in ([1],[.6,True],[0,float("nan")],[.8,2]):
            doc=example()
            doc["methods"]["first"]["confidence"]=confidences
            with self.assertRaises(ValueError):
                evaluate(doc)
