"""Generate review pages with deterministic synthetic cues. Never load participant data."""
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import uhd_report as report
import uhd_score as uhd


def create_fixture(root, split):
    folder = root/"UHD"/split
    folder.mkdir(parents=True)
    preds, refs = [], []
    for run in uhd.RUNS[split]:
        for i in range(25):
            sample = 2400+i*4900
            row = dict(subject="S2", run=run, seq=i+1, trial_id=f"S2-R{run:02}-{i+1:03}",
                       cue_sample=sample, stop_sample_exclusive=sample+1800)
            cue = uhd.FINGERS[i%5]
            refs.append(dict(row, cue=cue))
            predicted = dict(selected=cue if i%3 == 1 else uhd.FINGERS[(i+1)%5],
                             broadband=cue if i%4 else "little", precue="thumb")
            prob = {m: [.62 if f == answer else .095 for f in uhd.FINGERS]
                    for m, answer in predicted.items()}
            preds.append(dict(row, predictions=predicted, probabilities=prob))
    for name, rows in (("predictions", preds), ("reference", list(reversed(refs)))):
        (folder/f"{name}.jsonl").write_text("".join(json.dumps(r)+"\n" for r in rows), encoding="utf-8")
    uhd.score(root/"UHD", split)
    return folder


def create_mi(root, selected="spatial", group=1):
    folder = root/"Scalp"/f"group{group}"/"test"
    folder.mkdir(parents=True)
    methods = {name: dict(n=150, correct=hits, hits_per_subject=[20, hits-20], accuracy=hits/150,
                          p_greater=.19) for name, hits in ((selected, 39), ("relative_bands", 36), ("precue", 29))}
    subjects = ["sub-05", "sub-08"] if group == 1 else ["sub-09", "sub-12"]
    info = dict(subjects=subjects, selected=selected, baseline="relative_bands", methods=methods)
    path = folder/"scores.json"
    path.write_text(json.dumps(info), encoding="utf-8")
    return path


def embedded(page):
    source = page.read_text(encoding="utf-8")
    return json.loads(re.search(r'<script id="data" type="application/json">(.*?)</script>', source)[1])


class TestUhdReport(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)

    def test_pilot_includes_all_errors_and_reads_only_selected_split(self):
        create_fixture(self.root, "pilot")
        (self.root/"UHD"/"test").mkdir()
        (self.root/"UHD"/"test"/"predictions.jsonl").write_text("malformed", encoding="utf-8")
        path = report.build(self.root, "pilot")
        self.assertEqual(path.name, "pilot.html")
        self.assertFalse((self.root/"index.html").exists())
        content = embedded(path)
        self.assertEqual(len(content["trials"]), 25)
        self.assertIsNone(content["mi"])
        self.assertEqual(content["trials"][0]["cue"], "thumb")
        self.assertEqual(content["trials"][0]["predictions"]["selected"], "index")
        self.assertEqual(content["scores"]["models"]["selected"]["errors"], 17)
        self.assertEqual(len(content["trials"][0]["probabilities"]["precue"]), 5)
        source = path.read_text(encoding="utf-8")
        self.assertNotIn(report.TOKEN, source)
        self.assertNotRegex(source, r"(https?://|fetch\(|XMLHttpRequest|<script src=)")
        ids = re.findall(r'\bid="(\w+)"', source)
        self.assertEqual(len(ids), len(set(ids)))
        self.assertTrue({"model", "trialSelect", "previous", "next", "play", "scrub", "phase",
                         "trialId", "trials", "cue", "prediction", "status", "probabilities",
                         "confusion", "mi"}.issubset(ids))

    def test_holdout_fixture_and_separate_mi(self):
        create_fixture(self.root, "test")
        create_mi(self.root)
        path = report.build(self.root, "test")
        self.assertEqual(path.name, "index.html")
        data = embedded(path)
        self.assertEqual(data["scores"]["n"], 50)
        self.assertEqual(data["trials"][-1]["trial_id"], "S2-R10-025")
        self.assertEqual(data["mi"]["methods"]["spatial"]["n"], 150)
        self.assertEqual(data["mi"]["subjects"], ["sub-05", "sub-08"])
        self.assertIsNone(data["mi2"])
        with self.assertRaises(ValueError):
            report.build(self.root, "validation")

    def test_development_is_separate_from_pilot_and_final(self):
        create_fixture(self.root, "development")
        path = report.build(self.root, "development")
        self.assertEqual(path.name, "development.html")
        data = embedded(path)
        self.assertEqual(data["scores"]["runs"], [7])
        self.assertEqual(data["trials"][0]["trial_id"], "S2-R07-001")
        self.assertFalse((self.root/"index.html").exists())
        self.assertFalse((self.root/"pilot.html").exists())

    def test_optional_second_group_validated_independently(self):
        create_fixture(self.root, "pilot")
        first = create_mi(self.root, "fusion")
        second = create_mi(self.root, "fusion", group=2)
        payload = embedded(report.build(self.root, "pilot"))
        self.assertEqual(payload["mi"]["subjects"], ["sub-05", "sub-08"])
        self.assertEqual(payload["mi2"]["subjects"], ["sub-09", "sub-12"])
        self.assertEqual(payload["mi2"]["methods"]["fusion"]["n"], 150)
        self.assertEqual(payload["scores"]["n"], 25)
        second.write_bytes(first.read_bytes())
        with self.assertRaisesRegex(ValueError, "group 2"):
            report.build(self.root, "pilot")

    def test_confirmation_accounts_for_exclusions_and_requires_frozen_method(self):
        create_fixture(self.root, "test")
        folder = self.root/"Scalp"/"confirmation"
        folder.mkdir(parents=True)
        path = folder/"scores.json"
        subjects = [f"sub-{n:02}" for n in range(13, 21) if n != 18]
        methods = {name: dict(n=525, correct=105, hits_per_subject=[15]*7,
                              accuracy=.2, p_greater=.5)
                   for name in ("spatial", "broadband", "precue")}
        data = dict(subjects=subjects, methods=methods, selected="spatial",
                    excluded={"sub-18": {"reason": "Incomplete R01"}})
        path.write_text(json.dumps(data), encoding="utf8")
        result = embedded(report.build(self.root, "test"))
        self.assertIsNone(result["mi2"])
        self.assertEqual(result["mi3"]["subjects"], subjects)
        self.assertEqual(result["mi3"]["baseline"], "broadband")
        for altered in (dict(excluded={}), dict(selected="fusion")):
            path.write_text(json.dumps(data | altered), encoding="utf8")
            with self.assertRaisesRegex(ValueError, "analysis"):
                report.mi_summary(self.root, 3)

    def test_reject_stale_counts_changed_input_and_no_partial_writes(self):
        folder = create_fixture(self.root, "pilot")
        score_file = folder/"scores.json"
        original = score_file.read_bytes()
        scores = json.loads(original)
        scores["models"]["selected"]["recall"]["thumb"] = .123
        score_file.write_text(json.dumps(scores), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "recomputation"):
            report.build(self.root, "pilot")
        self.assertFalse((self.root/"pilot.html").exists())
        score_file.write_bytes(original)
        (folder/"predictions.jsonl").write_bytes((folder/"predictions.jsonl").read_bytes().replace(b"{", b"{ ", 1))
        with self.assertRaisesRegex(ValueError, "recomputation"):
            report.build(self.root, "pilot")

    def test_mi_inconsistent_malformed_and_script_injection(self):
        create_fixture(self.root, "pilot")
        marker = "</script><script>alert('unsafe')</script>"
        path = create_mi(self.root, marker)
        page = report.build(self.root, "pilot")
        self.assertNotIn(marker, page.read_text(encoding="utf-8"))
        self.assertEqual(embedded(page)["mi"]["selected"], marker)
        data = json.loads(path.read_text(encoding="utf-8"))
        data["methods"]["precue"]["n"] += 1
        path.write_text(json.dumps(data), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "OpenNeuro"):
            report.build(self.root, "pilot")
        path.write_text('{"n":1,"n":2}', encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "Duplicate"):
            report.build(self.root, "pilot")

    @unittest.skipUnless(shutil.which("node"), "Optional JavaScript syntax check")
    def test_javascript_parses(self):
        script = report.TEMPLATE.read_text(encoding="utf-8").split("<script>")[1].split("</script>")[0]
        subprocess.run([shutil.which("node"), "--check", "-"], input=script, check=True, encoding="utf-8")
