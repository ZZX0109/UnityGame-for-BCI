import csv
from contextlib import redirect_stdout
import io
import json
from pathlib import Path
import tempfile
import unittest

from review import arm, checks, export, first_release, game, metric, stability, transfer
from run_checks import classify, run


class Tests(unittest.TestCase):
    def setUp(self):
        t = tempfile.TemporaryDirectory()
        self.addCleanup(t.cleanup)
        self.root = Path(t.name)
        self.input = self.root/"case.json"

    def write(self, doc):
        self.input.write_text(json.dumps(doc), encoding="utf-8")
        return self.input

    def test_unobserved_distinct_no_identifier_export(self):
        rows = [dict(source="synthetic/test", attempt=1, mode=1, id=i, status=s,
                     firstRelease=None, warnings=["missing_steps"], session="sensitive_text")
                for i, s in enumerate(("never_held", "release_not_observed"))]
        g, = first_release(self.write(rows))
        self.assertEqual([m["value"] for m in g["values"]], [2, 0, 1, 1, 2, 2])
        out = self.root/"out"
        export(out, [g])
        for f in out.iterdir():
            self.assertNotIn("sensitive_text", f.read_text(encoding="utf-8"))
        with self.assertRaises(FileExistsError):
            export(out, [g])
        with self.assertRaises(ValueError):
            list(first_release(self.write(rows*2)))

    def test_release_shape(self):
        for s, r in [("observed", None), ("never_held", {}), ("bad", None)]:
            row = dict(source="synthetic/test", attempt=2, mode=1, id=2, status=s,
                       firstRelease=r, warnings=[], session="S1")
            with self.assertRaises(ValueError):
                list(first_release(self.write([row])))

    def test_window_denominator_and_quality(self):
        h = dict(hand=0, windows=4, unknown=1, unscorable=1, carry=1, broken=0,
                 missedAcquire=1, avoid=0, falseGrab=0, open=1, late=1, neverReleased=1, openP95Ms=None)
        d = dict(schema="grip-stability/1", source="synthetic/test", labels="synthetic",
                 policy="baseline", lateThresholdMs=120, hands=[h])
        g, = stability(self.write(d))
        a = g["values"]
        self.assertEqual([v["value"] for v in a[:4]], [0, 100, None, 100])
        self.assertEqual(a[2]["total"], 0)
        for change in (dict(broken=1), dict(openP95Ms=0), dict(unknown=0), dict(hand=2)):
            with self.assertRaises(ValueError):
                list(stability(self.write(dict(d, hands=[dict(h, **change)]))))

    def games(self, *entries):
        row = dict(round="r", input="ExternalHold", source="W02", outcome="won", level=1, goal=2,
                   side="Right", policy="Fixed", groups=2, attempts=6, elapsed_s=40, hints=0,
                   undos=0, tracking_lost=0, auto_return=0)
        with self.input.open("w", encoding="utf-8", newline="") as f:
            w = csv.DictWriter(f, fieldnames=row.keys())
            w.writeheader()
            w.writerows(dict(row, **e) for e in entries)
        return list(game(self.input, "synthetic"))

    def test_game_purpose_and_build(self):
        row=dict(round="a", input="ExternalHold", source="W02", outcome="won", level=3, goal=6,
                 side="Right", policy="Fixed",groups=6,attempts=18,elapsed_s=40,hints=0,undos=0,
                 tracking_lost=0,auto_return=0,near_retry=0,assisted_retry=False,purpose="Assessment",
                 end_reason="won",build_guid="a"*32)
        def read_games(*rows):
            with self.input.open("w",encoding="utf8",newline="") as f:
                w=csv.DictWriter(f,fieldnames=row.keys())
                w.writeheader()
                w.writerows(rows)
            return list(game(self.input,"device"))
        full=dict(row,round="b",groups=0,attempts=7,end_reason="tray_full",outcome="reset")
        games_out=read_games(row,full,dict(row,round="c",purpose="Practice"),dict(row,round="d",build_guid="b"*32))
        self.assertEqual(len(games_out),3)
        mixed=next(g for g in games_out if g["values"][0]["total"]==2)
        self.assertIn("独立评测",mixed["title"])
        self.assertEqual(mixed["values"][0]["value"],50)
        self.assertEqual([m["value"] for m in mixed["values"][4:6]],[0,1])
        for bad in (dict(hints=1),dict(undos=1),dict(near_retry=1),dict(build_guid=""),dict(end_reason=""),
                    dict(side="Either"),dict(purpose="Legacy"),dict(assisted_retry=True),dict(build_guid="0"*32)):
            with self.assertRaises(ValueError):
                read_games(dict(row,**bad))

    def test_game_stratification(self):
        out = self.games({}, dict(round="reset", outcome="reset", groups=0, elapsed_s=1),
                         dict(round="left", side="Left"), dict(round="other", source="ExternalHold"))
        self.assertEqual(len(out), 3)
        r = next(g for g in out if g["values"][0]["total"] == 2)
        self.assertEqual(r["values"][0]["value"], 50)
        self.assertEqual(r["values"][2]["value"], 40)
        self.assertIsNone(self.games(dict(outcome="unfinished", groups=0))[0]["values"][2]["value"])

    def test_blocked(self):
        r, = self.games(dict(groups=0, attempts=0, outcome="blocked"))
        self.assertIsNone(r["values"][0]["value"])
        self.assertEqual(r["values"][1]["value"], 1)
        with self.assertRaises(ValueError):
            self.games(dict(groups=0, attempts=1, outcome="blocked"))

    def test_game_reject_inconsistent(self):
        for change in (dict(elapsed_s="NaN"), dict(source="W02", input="Mouse"), dict(goal=3),
                       dict(groups=1), dict(level=0), dict(tracking_lost=-1)):
            with self.assertRaises(ValueError):
                self.games(change)
        with self.assertRaises(ValueError):
            self.games({}, {})

    def test_legacy_game(self):
        self.input.write_text("round,input,outcome,groups,elapsed_s,hints,undos,tracking_lost,auto_return\n"
                              "r1,Mouse,won,6,10.1,1,0,0,0\n", encoding="utf-8")
        r, = game(self.input, "editor")
        self.assertIn("经典", r["title"])
        with self.assertRaises(ValueError):
            list(game(self.input, None))

    def test_transfer_completion_required(self):
        d = dict(schema="goose-cup-comparison/1", settings=dict(side="Left", source="XRHands/inferred"),
                 training=dict(source="W02", side="Left"),
                 before=dict(outcome="transported", first_s=dict(transport=4.0)),
                 after=dict(outcome="unassessable"), transport_after_minus_before_s=None)
        g, = transfer(self.write(d))
        self.assertIsNone(g["values"][-1]["value"])
        d["transport_after_minus_before_s"] = -1
        with self.assertRaises(ValueError):
            list(transfer(self.write(d)))
        d["after"] = dict(outcome="transported", first_s=dict(transport=3.0))
        g, = transfer(self.write(d))
        self.assertEqual(g["values"][-1]["value"], -1)
        d["training"]["side"] = "Right"
        with self.assertRaises(ValueError):
            list(transfer(self.write(d)))

    def test_grip_modes_are_not_pooled(self):
        row = dict(mode=0, attempt=1, id=2, warnings=[], status="never_held", firstRelease=None,
                   source="Unity/batch-simulation")
        groups = list(first_release(self.write([dict(row, session="A", gripPolicy="baseline"),
                                                dict(row, session="B", gripPolicy="pour_guard_1")])))
        self.assertEqual(len(groups), 2)

    def test_load_delta_and_residual(self):
        r = dict(t_s=0, residual_nm=[.05]*7, balanced=True, feasible=True, support_n=4,
                 required_nm=[-4]*7, unassisted_nm=[6]*7)
        d = dict(model="arm7/1", side=2, origin="synthetic", rows=[r])
        base, effect = arm(self.write(d))
        self.assertEqual(base["values"][0]["value"], 0)
        self.assertEqual(effect["values"][0]["value"], -2)
        for change in (dict(rows=[r, r]), dict(rows=[dict(r, balanced=False)]),
                       dict(origin="recording", mode="preview"), dict(rows=[dict(r, required_nm=[1])])):
            with self.assertRaises(ValueError):
                list(arm(self.write(dict(d, **change))))

    def test_no_silent_skips(self):
        self.assertEqual(classify("arm-python", 0, "Ran 1 test\nOK"), "passed")
        for s in ("", "Ran 0 tests", "Ran 2 tests\nOK (skipped=1)"):
            self.assertEqual(classify("arm-python", 0, s), "incomplete")
        self.assertEqual(classify("game-rules", 0, "# tests 10\n# skipped 1"), "incomplete")
        self.assertEqual(classify("game-rules", 1, ""), "failed")
        with redirect_stdout(io.StringIO()):
            result = run("demo", self.root, ["missing-command-local-902"], 2)
        self.assertEqual(result["status"], "incomplete")

    def test_summary_safety(self):
        with self.assertRaises(ValueError):
            metric("x", 1, denominator=0)
        for key in ("=unsafe", "</script>", "+sum", "name,1"):
            with self.assertRaises(ValueError):
                list(checks(self.write(dict(schema="rehab-checks/1", results=[
                    dict(status="passed", seconds=1, name=key)]))))


if __name__ == "__main__":
    unittest.main()
