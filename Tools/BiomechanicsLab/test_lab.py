import json
import tempfile
import unittest
from pathlib import Path

from elbow import Arm
from lab import main, sweep
from test_motion import write_samples, frame


class Report(unittest.TestCase):
    def test_corner_study(self):
        a = sweep(Arm(), .5, 10)
        self.assertEqual(len(a["cases"]), 64)
        self.assertEqual(len(a["rows"]), 90)
        self.assertEqual(a["lower_absolute_demand"], "far")
        self.assertEqual(sweep(Arm(), .5, 26)["lower_absolute_demand"], "unstable_or_tied")
        self.assertEqual(sweep(Arm(), .5, 35)["lower_absolute_demand"], "near")
        self.assertEqual(sweep(Arm(), 100, 5)["lower_absolute_demand"], "unbalanced")

    def test_report_and_missing_loads(self):
        with tempfile.TemporaryDirectory() as directory:
            p = Path(directory)
            f = frame(1)
            f["sourceId"] = "PRIVATE-SOURCE"
            motion, _ = write_samples(p, [f])
            main(["--out", str(p/"trace"), "trace", str(motion)])
            html = (p/"trace/index.html").read_text(encoding="utf-8")
            self.assertNotIn("PRIVATE-SOURCE", html)
            self.assertNotIn("__LAB_DATA__", html)
            self.assertNotIn("https://", html)
            data = json.loads((p/"trace/results.json").read_text(encoding="utf-8"))
            self.assertEqual(data["exclusions"]["unknown_load"], 1)
            self.assertIsNone(data["rows"][0]["required_nm"])

    def test_reproducibility(self):
        with tempfile.TemporaryDirectory() as directory:
            a, b = Path(directory)/"a", Path(directory)/"b"
            for d in [a, b]:
                main(["--out", str(d), "demo"])
            self.assertEqual((a/"results.json").read_bytes(), (b/"results.json").read_bytes())
