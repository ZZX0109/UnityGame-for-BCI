"""Reconstruct base-arm trials from evidence, plus negative cases. Standard library only."""
import copy
import csv
import json
import unittest
from collections import Counter, defaultdict

from analyze import (SUBJECTS, aligned, arm_summary, category, reference_at, transition_window,
                     validate_trial)
from audit import EVIDENCE
from capture import REFERENCE


def read_rows(name):
    with (EVIDENCE / name).open(encoding="utf-8", newline="") as source:
        return list(csv.DictReader(source))


def reconstruct(cases, decisions):
    records = defaultdict(list)
    for d in decisions:
        records[int(d["subject"])].append(dict(
            seq=int(d["seq"]), ms=int(d["sample_ms"]), applied_ms=int(d["applied_ms"]),
            frame=int(d["frame"]), command=d["command"], prediction=d["prediction"],
            score=float(d["score"]), adopted=d["adopted"] == "1", held_before=d["holding_before"] == "1",
            held_after=d["holding_after"] == "1", state=d["state"], result=d["event"]))
    trials = {}
    for c in cases:
        s = int(c["subject"])
        for e in records[s]:
            e["placed"] = e["result"] == "placed"
        trials[s] = dict(
            subject=s, variant="fixed50", terminal_ms=int(c["end_ms"]), stop_ms=int(c["source_stop_ms"]),
            decisions=int(c["decisions"]), actions=len([x for x in c["action_ms"].split("|") if x]),
            rejects=int(c["rejects"]), outcome=c["outcome"], offset_mm=int(c["offset_mm"]),
            residual_mm=float(c["residual_mm"]), injected=False, trace=records[s])
    return trials


class AuditTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.cases = read_rows("cases.csv")
        cls.decisions = read_rows("decisions.csv")
        cls.runs = reconstruct(cls.cases, cls.decisions)
        cls.summary = json.loads((EVIDENCE / "summary.json").read_text(encoding="utf-8"))

    def test_all_r51_outcomes(self):
        self.assertEqual([int(r["subject"]) for r in self.cases], list(SUBJECTS))
        for r in self.runs.values():
            validate_trial(r)
        aggregate = arm_summary(list(self.runs.values()))
        self.assertEqual(aggregate, self.summary["arms"]["fixed50"])
        old = json.loads(REFERENCE.read_text(encoding="utf-8"))["duration_study"]
        self.assertEqual(old["extended_raw_grip_fixed50"]["outcomes"], aggregate["outcomes"])
        self.assertEqual(aggregate["matched"], [5005, 5041])

    def test_offline_chart_data(self):
        source = (EVIDENCE / "index.html").read_text(encoding="utf-8")
        payload = source.split('<script id="evidence" type="application/json">')[1].split('</script>')[0]
        rows = json.loads(payload)
        self.assertEqual([x["subject"] for x in rows], list(SUBJECTS))
        for x in rows:
            trial = self.runs[x["subject"]]
            self.assertEqual(category(trial), x["group"])
            self.assertEqual(x["steps"], [[r["ms"], r["command"], r["prediction"], round(r["score"], 6),
                                           int(r["adopted"]), int(r["held_after"])] for r in trial["trace"]])

    def test_groups(self):
        self.assertEqual(Counter(c["group"] for c in self.cases), dict(
            holding_reject=34, no_contact=9, no_closure=2, misphased_placement=1, matched=2))
        for c in self.cases:
            self.assertEqual(category(self.runs[int(c["subject"])]), c["group"])
        self.assertEqual(self.summary["stop_probe"], {"eligible": 37, "latched": 37})
        self.assertEqual(sum(bool(r["stop_probe_ms"]) for r in self.cases), 37)

    def test_last_sample_clock(self):
        self.assertEqual([reference_at(t) for t in (1000, 1004, 3000, 3004, 4000, 4004, 6000)],
                         ["REST", "CLOSE", "CLOSE", "REST", "REST", "OPEN", "OPEN"])
        self.assertEqual([transition_window(t) for t in (3000, 3004, 3400, 4000)],
                         [False, True, True, False])
        for d in self.decisions:
            self.assertEqual(d["reference"], reference_at(int(d["sample_ms"])))
            self.assertEqual(int(d["mixed"]), transition_window(int(d["sample_ms"])))

    def test_placement_is_not_sufficient(self):
        early = self.runs[5015]
        self.assertEqual(early["outcome"], "placed")
        self.assertFalse(aligned(early))
        repeated = self.runs[5014]
        self.assertTrue(any(t["result"] == "placed" for t in repeated["trace"]))
        self.assertEqual(category(repeated), "holding_reject")

    def test_offset_edge(self):
        self.assertEqual(self.runs[5002]["residual_mm"], 10)
        self.assertEqual(self.runs[5010]["residual_mm"], -10.5)
        self.assertEqual(category(self.runs[5010]), "no_contact")
        bad = copy.deepcopy(self.runs[5002])
        bad.update(offset_mm=21, residual_mm=10.5)
        with self.assertRaisesRegex(ValueError, "contact tolerance"):
            validate_trial(bad)

    def test_rejection_risk_denominators(self):
        at_risk = [d for d in self.decisions if d["holding_before"] == "1"]
        mixed = [d for d in at_risk if d["mixed"] == "1"]
        self.assertEqual(len(at_risk), 274)
        self.assertEqual(len(mixed), 90)
        self.assertEqual(sum(d["command"] == "REJECT" for d in mixed), 24)
        self.assertEqual(sum(d["command"] == "REJECT" for d in at_risk), 34)

    def test_decision_duplicate(self):
        row = copy.deepcopy(self.runs[5005])
        row["trace"].insert(2, row["trace"][1])
        with self.assertRaisesRegex(ValueError, "duplicated"):
            validate_trial(row)

    def test_clock_drift(self):
        row = copy.deepcopy(self.runs[5005])
        row["trace"][4]["frame"] += 1
        with self.assertRaisesRegex(ValueError, "logical clock"):
            validate_trial(row)

    def test_rejection_cannot_be_promoted(self):
        row = copy.deepcopy(self.runs[5000])
        row["trace"][-1]["score"] = .99
        with self.assertRaisesRegex(ValueError, "gate drift"):
            validate_trial(row)

    def test_after_stop(self):
        row = copy.deepcopy(self.runs[5000])
        row["trace"][5]["state"] = "stopped"
        with self.assertRaisesRegex(ValueError, "event after terminal"):
            validate_trial(row)


if __name__ == "__main__":
    unittest.main()
