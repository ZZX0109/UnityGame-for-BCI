"""All input poses are synthetic. No headsets, network calls or Unity required."""
from copy import deepcopy
import unittest

from hand_debugger import demo, replay, render


class ReplayTests(unittest.TestCase):
    def test_anomalies(self):
        recording = list(demo())
        original = deepcopy(recording)
        data = replay(recording)
        self.assertEqual(original, recording)
        self.assertEqual(data["firstAlert"], 103)
        self.assertEqual(data["summary"]["Left"]["usableDepths"], 11)
        self.assertEqual(data["summary"]["Right"]["usableDepths"], 11)
        self.assertEqual(data["summary"]["Left"]["anomalies"]["输入序号重复"], 1)
        self.assertEqual(data["summary"]["Right"]["anomalies"]["原点矩阵变化"], 1)
        self.assertIsNone(data["frames"][3]["hands"]["Left"]["layers"]["tracked"][10])
        hidden = data["frames"][8]["hands"]["Right"]
        self.assertEqual(hidden["depth"], [None]*3)
        self.assertTrue(all(p is None for p in hidden["layers"]["model"]))
        self.assertEqual(data["frames"][0]["hands"]["Left"]["correction"][5], 4)

    def test_mixed_records_and_metadata_exclusion(self):
        rows = list(demo())
        for r in rows:
            r.update(device="sensitive", session="private-trial", patient="not-allowed")
        rows.insert(0, {"schema": "tracked-training/1"})
        html = render(replay(rows))
        for term in ("sensitive", "private-trial", "not-allowed", "/*DATA*/null"):
            self.assertNotIn(term, html)
        self.assertIn("default-src 'none'", html)
        self.assertIn('"firstAlert":103', html)

    def test_rejects_bad_inputs(self):
        for change in ({"units":"mm"}, {"time":float("inf")}, {"side":"unknown"},
                       {"valid":[True]}, {"modelVisible":0}, {"source":"different"}):
            rows = list(demo())
            rows[-1].update(change)
            with self.assertRaises(ValueError):
                replay(rows)
        with self.assertRaises(ValueError):
            replay(list(demo()) * 2)
        with self.assertRaises(ValueError):
            replay([{"schema":"tracked-training/1"}])

    def test_absent_hand_and_missing_rotation(self):
        row = next(demo())
        del row["tracked"][0]["rotation"]
        data = replay([row])
        self.assertIsNone(data["frames"][0]["hands"]["Left"]["axes"])
        self.assertEqual(data["summary"]["Right"]["absent"], 1)
        self.assertIsNone(data["summary"]["Right"]["afterP95Mm"])


if __name__ == "__main__":
    unittest.main()
