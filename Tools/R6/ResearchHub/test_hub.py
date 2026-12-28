import json
import unittest
import tempfile
from pathlib import Path
import hub


class HubTests(unittest.TestCase):
    def test_groups(self):
        tasks = hub.catalog()
        self.assertEqual(len({x['code'] for x in tasks}), 26)
        self.assertEqual(len({x['branch'] for x in tasks}), 4)
        self.assertEqual(sum(x['separate'] for x in tasks), 2)
        for task in tasks:
            self.assertIn(task['sha'], task['url'])
            self.assertEqual(len(task['sha']), 40)

    def test_report(self):
        report = hub.payload()
        self.assertEqual(len(report['motion']), 9)
        self.assertTrue(any(v['action']=='STOP' for v in report['signals']))
        self.assertTrue(report['grip']['events'])
        self.assertEqual(hub.build(report), (hub.HERE/hub.TITLE).read_text(encoding='utf8'))

    def test_import_preserves_breaks(self):
        frames = hub.grip.demo_frames()
        del frames[38]  # 40 ms is under the time limit, but a sequence number is absent.
        with tempfile.TemporaryDirectory() as tmp:
            source = Path(tmp) / "r6.jsonl"
            source.write_text("\n".join(map(json.dumps, frames)), encoding="utf8")
            report = hub.payload(source)
        self.assertTrue(report["custom"])
        self.assertEqual(report["grip"]["series"][38]["break_before"], "sample_gap")
        bursts = [e for e in report["grip"]["episodes"] if e["reason"] == "penetration_over_3mm"]
        self.assertEqual([e["duration_ms"] for e in bursts], [0, 0])
        self.assertFalse(any(e["sustained"] for e in bursts))

    def test_comparison_panels(self):
        report = hub.payload()
        for case in report["motion"]:
            partial = case["dropout"]
            end = case["series"][-1]["t_ms"]
            self.assertEqual(partial["coverage_pct"], round(100 * (end - 200) / end, 4))
            self.assertEqual([(s["start_ms"], s["end_ms"]) for s in partial["segments"]],
                             [(0, 700), (900, end)])
            self.assertIn("SPARC (无量纲)", case["metrics"])
        actions = [(r["t_ms"], r["action"]) for r in report["confirmed"] if r["action"] != "NONE"]
        self.assertEqual(actions, [(100, "CLOSE"), (150, "CLOSE"), (371, "STOP"),
                                   (500, "CLOSE"), (550, "STOP")])

    def test_noise_probe_is_paired_and_non_destructive(self):
        case = hub.motion.simulate("baseline")
        original = json.dumps(case)
        probe = hub.noise_probe(case)
        self.assertEqual(original, json.dumps(case))
        self.assertEqual(probe, hub.noise_probe(case))
        self.assertEqual(len(set(probe["seeds"])), 3)
        self.assertEqual(len(probe["rows"]), 6)
        for row in probe["rows"]:
            self.assertEqual(row["n"], 3)
            self.assertEqual(row["clean"], case["metrics"][row["metric"]])
            self.assertGreaterEqual(row["max_abs_delta"], row["median_abs_delta"])
            self.assertGreaterEqual(row["median_abs_delta"], 0)
        self.assertNotEqual(probe["rows"][0]["median_abs_delta"], probe["rows"][3]["median_abs_delta"])

    def test_json_boundary(self):
        raw = {"a": "</script><script>alert(1)</script>"}
        page = hub.build(raw)
        embedded = page.split('type="application/json">',1)[1].split('</script>',1)[0]
        self.assertEqual(json.loads(embedded), raw)

if __name__ == "__main__":
    unittest.main()
