"""本文件全部输入均为人工构造。"""
import csv
import json
from pathlib import Path
import tempfile
import unittest
from grip_review import run


def frame(step, owner, reason="", **extra):
    row = dict(schema="tracked-training/1", source="synthetic/test", step=step,
               attempt=1, mode=0, id=601, epoch=0, owner=owner, secondHolder=-1,
               stale=False, scorePaused=False, trackedLeft=True, trackedRight=True,
               anchorDriftMm=2, observedAt=step * .02, releaseReason=reason)
    row.update(extra)
    return row


def synthetic():
    return [
        {"schema":"training-perf/1"},
        frame(1, -1), frame(2, 0, grip="Held", support=3),
        frame(3, 0, grip="Recovering", scorePaused=True, support=0),
        frame(4, 0, grip="Held", support=3),
        frame(5, -1, "spring_drift", anchorDriftMm=28),
        frame(5, -1, "spring_drift", anchorDriftMm=28),
        frame(6, -1, "spring_drift"), frame(7, 1), frame(8, -1, "opened"),
        frame(9, 0), frame(10, -1, "tracking_lost", trackedLeft=False, leftGapMm=9999),
        frame(11, 0, id=602), frame(12, 1, id=602), frame(13, -1, id=602),
        frame(14, 0, id=603, secondHolder=1, mode=4),
        frame(15, 1, id=603, secondHolder=0, mode=4), frame(16, -1, id=603, mode=4),
        frame(17, 1, attempt=2), frame(19, -1, "support_timeout", attempt=2),
    ]


def write(path, rows):
    path.write_text("".join(json.dumps(r)+"\n" for r in rows), encoding="utf-8")


class Tests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.p = Path(tmp.name)
        self.log = self.p/"input.ndjson"
        self.out = self.p/"review"

    def read(self, name="events"):
        with (self.out/(name+".csv")).open(encoding="utf-8-sig") as fp:
            return list(csv.DictReader(fp))

    def test_examples(self):
        write(self.log, synthetic())
        self.assertEqual(run([self.log], self.out), (6, 1))
        rows=self.read()
        self.assertEqual([r["物理步"] for r in rows], ["5","8","10","12","13","16"])
        self.assertEqual(rows[0]["解除帧原因"],"spring_drift")
        self.assertEqual(rows[3]["事件"],"仍有手持有")
        self.assertEqual(rows[4]["解除帧原因"],"")
        self.assertEqual(rows[5]["原持有手"],"左右")
        self.assertEqual(self.read("quality")[0]["去重行"],"1")
        ctx = [r for r in self.read("context") if r["相对步"]=="0"]
        self.assertEqual(len(ctx),6)
        self.assertEqual(ctx[2]["leftGapMm"],"")
        self.assertEqual(len(self.read("summary")),6)
        results = json.loads((self.out/"first-release.json").read_text(encoding="utf-8"))
        self.assertEqual(len(results), 4)
        first = [x["firstRelease"] for x in results]
        self.assertEqual([x and x["step"] for x in first], [5, 13, 16, None])
        self.assertEqual([x["contextEvent"] for x in first[:3]], [1, 5, 6])
        self.assertEqual(first[0]["releaseReason"], "spring_drift")
        self.assertEqual(first[0]["anchorDriftMm"], 28)
        self.assertIsNone(first[1]["releaseReason"])
        self.assertEqual((first[2]["owner"], first[2]["secondHolder"]), (1, 0))
        self.assertEqual(results[-1]["status"], "release_not_observed")
        self.assertEqual(results[-1]["warnings"], ["missing_steps"])

    def test_missing_context_and_distinct_sources(self):
        write(self.log, [frame(1,-1), frame(2,0,source="XRHands/inferred"),
                         frame(4,0,source="XRHands/inferred"),
                         frame(5,-1,"new_reason",epoch=1,trackedLeft=False,source="XRHands/inferred")])
        run([self.log], self.out)
        empty, found = json.loads((self.out/"first-release.json").read_text())
        self.assertEqual(empty["status"], "never_held")
        self.assertIsNone(empty["firstRelease"])
        self.assertEqual(found["firstRelease"]["releaseReason"], "new_reason")
        self.assertEqual(found["firstRelease"]["warnings"], ["earlier_gap","epoch_change","left_untracked"])
        self.assertEqual([r["相对步"] for r in self.read("context")], ["-1","0"])

    def test_keep_policy_boundary(self):
        write(self.log, [frame(1, 0, gripPolicy="baseline"), frame(2, -1, gripPolicy="pour_guard_1")])
        with self.assertRaises(ValueError):
            run([self.log], self.out)
        write(self.log, [frame(1, 0, gripPolicy="pour_guard_1"), frame(2, -1, gripPolicy="pour_guard_1"),
                         frame(1, -1, id=602)])
        run([self.log], self.out)
        groups = json.loads((self.out/"first-release.json").read_text(encoding="utf-8"))
        self.assertEqual([g["gripPolicy"] for g in groups], ["pour_guard_1", None])

    def test_field_whitelist(self):
        write(self.log, [frame(1,0),frame(2,-1,patient="privateText")])
        run([self.log], self.out)
        for f in self.out.iterdir():
            self.assertNotIn("privateText",f.read_text(encoding="utf-8"))

    def test_rejects_malformed_diagnostics(self):
        for mistyped in (dict(releaseReason="free text"), dict(source=[]), dict(grip={}),
                          dict(physicsDt=float('nan')), dict(leftSequence="3"), dict(leftDigitMm=["abc"]),
                          dict(schema="tracked-training/2")):
            write(self.log, [frame(1,0), frame(2,-1,**mistyped)])
            with self.assertRaises(ValueError):
                run([self.log], self.out)
            self.assertFalse(self.out.exists())

    def test_separate_sessions_attempts_and_objects(self):
        b=self.p/"b.ndjson"
        write(self.log,[frame(1,0),frame(2,-1,id=602),frame(2,-1,attempt=2)])
        write(b,[frame(2,-1)])
        self.assertEqual(run([self.log,b],self.out),(0,0))

    def test_repeated_loss_and_no_backfill(self):
        write(self.log,[frame(1,0),frame(2,-1),frame(3,-1,"opened"),frame(4,0),
                        frame(5,-1,"support_timeout")])
        self.assertEqual(run([self.log],self.out),(2,0))
        self.assertEqual([r["解除帧原因"] for r in self.read()],["","support_timeout"])

    def test_boundaries(self):
        write(self.log,[frame(1,0),frame(2,-1,"tracking_lost",epoch=1)])
        run([self.log], self.out)
        self.assertTrue(self.read()[0]["边界"])
        with self.assertRaises(FileExistsError):
            run([self.log], self.out)

    def test_rejects_legacy_and_disorder(self):
        for rows in ([{"schema":"cup-motion/1"}], [{"schema":"tracked-training/1","owner":0}],
                     [frame(1,0),frame(1,1)], [frame(2,0), frame(1,-1)]):
            write(self.log, rows)
            with self.assertRaises(ValueError):
                run([self.log],self.out)
            self.assertFalse(self.out.exists())


if __name__=="__main__":
    unittest.main()
