import hashlib
import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from cup_transfer import compare, evaluate
from test_courses import round_events


def rows(at=3):
    for step in range(1, 6):
        yield json.dumps(dict(schema="bare-check/2", phase="FixedUpdate", objectId=601, step=step,
                              t=step*.02+.005, sampleTime=step*.02, epoch=1, valid=True, side="Left",
                              source="XRHands"))
        yield json.dumps(dict(schema="cup-motion/1", step=step, owner=-1 if step == 1 else 0,
                              source="XRHands/inferred", lift=.012, travel=.05 if step >= at else 0,
                              state="free" if step == 1 else "transported" if step >= at else "lifted", left=3))


class CupTransfer(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.doc = {"schema": "goose-cup-pair/1"}
        for key, lines in (("before", rows(4)), ("after", rows()), ("training", round_events("test"))):
            data = "\n".join(lines).encode()
            (self.root / key).write_bytes(data)
            self.doc[key] = dict(file=key, sha256=hashlib.sha256(data).hexdigest())
            if key == "training":
                self.doc[key].update(round="test")
            else:
                self.doc[key].update(protocol="cup-601-v1", build="b"*40, setup="chairA", calibration="c1",
                                     side="Left", source="XRHands/inferred", prompted=False, assisted=False,
                                     physics_dt_s=.02, first_step=1, last_step=5)

    def test_transfer(self):
        result = compare(self.doc, self.root)
        self.assertAlmostEqual(result["transport_after_minus_before_s"], -.02)
        self.assertEqual(result["training"]["source"], "W02")

    def test_mismatches(self):
        for changed in (dict(prompted=True), dict(assisted=True), dict(build="a"*40), dict(last_step=6),
                        dict(setup="chairB"), dict(sha256="a"*64), dict(side="Right"), self.doc["before"]):
            doc = {**self.doc, "after": {**self.doc["after"], **changed}}
            with self.assertRaises(ValueError):
                compare(doc, self.root)

    def test_noncompletion_and_insufficient_observation(self):
        trial = self.doc["before"]
        x = evaluate(rows(6), trial)
        self.assertEqual(x["outcome"], "not_transported")
        self.assertIsNone(x["first_s"]["transport"])
        for incomplete in (list(rows())[1:], list(rows())[:-1]):
            self.assertEqual(evaluate(incomplete, trial)["outcome"], "unassessable")
        for i, change in ((0, dict(valid=False)), (3, dict(owner=1)), (3, dict(left=1)),
                          (4, dict(epoch=2)), (5, dict(state="held"))):
            data = list(rows())
            data[i] = json.dumps(dict(json.loads(data[i]), **change))
            self.assertEqual(evaluate(data, trial)["outcome"], "unassessable")
