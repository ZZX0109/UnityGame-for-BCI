"""Verify offline Miller ECoG reporting with synthetic, locally scored exports."""
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(Path(__file__).resolve().parent))
from flex_report import generate
from flex_score import score
from test_flex_score import fixture


class TestFlexReport(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        rows = fixture()
        rows[1]["ref"][4] = None
        rows[1]["raw"][4] = 1.25
        self.path = self.root / "bp" / "test.jsonl"
        self.path.parent.mkdir()
        self.path.write_text("".join(json.dumps(r) + "\n" for r in rows), encoding="utf-8")
        self.output = self.root / "index.html"

    def test_self_contained_report_preserves_gaps_clocks_and_raw_values(self):
        second = self.root / "cc" / "test.jsonl"
        second.parent.mkdir()
        second.write_bytes(self.path.read_bytes())
        expected = score(self.root)
        self.assertEqual(generate(self.root), self.output)
        html = self.output.read_text(encoding="utf-8")
        for note in ("颅内 ECoG", "头皮 EEG", "首秒结束", "不参与连续屈伸估计",
                     "Kai J. Miller (2019)", "https://purl.stanford.edu/zk881ps0522",
                     "https://creativecommons.org/licenses/by-sa/4.0/"):
            self.assertIn(note, html)
        for token in ("__FLEX_DATA__", "<script src=", "<link ", "fetch("):
            self.assertNotIn(token, html)
        payload = html.split('id="payload">', 1)[1].split("</script>", 1)[0]
        data = json.loads(payload)
        self.assertEqual(data["pooled"], expected["pooled"])
        self.assertEqual(data["by_record"], expected["by_record"])
        self.assertEqual((data["slots"], data["step_ms"]), (16, 125))
        self.assertEqual(list(data["records"]), ["bp", "cc"])
        trials = data["records"]["bp"]
        self.assertEqual([t["trial"] for t in trials], list(range(121, 151)))
        self.assertEqual((trials[1]["cue"], trials[1]["predicted"], trials[1]["base_predicted"]),
                         (2, 2, 1))
        frames = trials[0]["frames"]
        self.assertEqual(len(frames), 16)
        self.assertEqual(frames[1]["stop"] - frames[0]["stop"], 125)
        self.assertEqual(frames[1]["raw"][4], 1.25)
        self.assertEqual([f["ref"][4] for f in frames[:3]], [0., None, 0.])
        self.assertNotIn("predicted", frames[1])

    def test_changed_or_missing_export_does_not_replace_existing_report(self):
        score(self.root)
        generate(self.root)
        original = self.output.read_bytes()
        self.path.write_bytes(self.path.read_bytes() + b"\n")
        with self.assertRaisesRegex(ValueError, "changed test records"):
            generate(self.root)
        self.path.unlink()
        with self.assertRaisesRegex(ValueError, "missing"):
            generate(self.root)
        self.assertEqual(self.output.read_bytes(), original)

    def test_reject_wrong_modality_or_rewritten_scores(self):
        saved = score(self.root)
        for field in ("modality", "pooled", "by_record"):
            with self.subTest(field=field):
                bad = saved | {field: "EEG" if field == "modality" else {}}
                (self.root / "scores.json").write_text(json.dumps(bad), encoding="utf-8")
                with self.assertRaises(ValueError):
                    generate(self.root)
        self.assertFalse(self.output.exists())

    def test_locked_record_cannot_disappear_even_if_rescored(self):
        score(self.root)
        lock = dict(modality="ECoG", test=[121, 150], qualified={"bp": "", "cc": ""})
        (self.root / "lock.json").write_text(json.dumps(lock), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "locked selection"):
            score(self.root)
        with self.assertRaisesRegex(ValueError, "locked selection"):
            generate(self.root)
        self.assertFalse(self.output.exists())


if __name__ == "__main__":
    unittest.main()
