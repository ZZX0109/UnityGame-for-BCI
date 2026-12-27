import json
import hashlib
import tempfile
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from report import report
from pairs import compare, select
from device_trials import summarize


def round_events(key, duration=12, **extra):
    row = dict(schema="goose-cove/1", input="ExternalHold", round=key, seed=53, groups=0, slots=0,
               stores=0, undos=0, attempts=0, hints=0, interruptions=0, hand=-1, side="Left",
               level=1, goal=2, source="W02", policy="Fixed", reach=.46, spacing=.101, lift=.025,
               near=.17, far=.65, ceiling=.17, limitX=.34, belowEyes=.32, scale=.084)
    row.update(extra)
    yield json.dumps(dict(row, action="start", seconds=0))
    for i in range(6):
        row.update(attempts=i+1, hand=0)
        yield json.dumps(dict(row, action="held", seconds=duration * (2*i+1)/12))
        row.update(stores=i+1, groups=(i+1)//3, slots=(i+1)%3)
        action = "Won" if i == 5 else "Matched" if i == 2 else "Stored"
        yield json.dumps(dict(row, action=action, seconds=duration * (2*i+2)/12))


class CourseTests(unittest.TestCase):
    def test_short_course_and_paired_deltas(self):
        a, b = select(round_events("before"), "before"), select(round_events("after", 6), "after")
        self.assertEqual((a[1]["goal"], a[1]["left_stores"], a[1]["right_stores"]), (2, 6, 0))
        self.assertEqual(compare(a, b)["after_minus_before"]["elapsed_s"], -6)

    def test_incompatible_trials(self):
        before = select(round_events("a"), "a")
        for changed in (dict(reach=.44), dict(seed=55), dict(source="ExternalHold"),
                        dict(policy="Adaptive"), dict(side="Either")):
            with self.assertRaises(ValueError):
                compare(before, select(round_events("b", **changed), "b"))
        with self.assertRaises(ValueError):
            compare(before, before)

    def test_no_assisted_or_partial_pairs(self):
        rows = list(round_events("a"))
        for action in ("hint_request", "tracking_lost", "paused", "timeout"):
            unwanted = json.dumps(dict(json.loads(rows[1]), action=action))
            with self.assertRaises(ValueError):
                select(rows[:2] + [unwanted] + rows[2:], "a")
        with self.assertRaises(ValueError):
            select(rows[:-1], "a")

    def test_detect_side_or_geometry_change_and_missing_store(self):
        rows = list(round_events("a"))
        for changed in (dict(hand=1), dict(spacing=.12), dict(goal=6), dict(source="Mouse")):
            with self.assertRaises(ValueError):
                list(report(rows[:1] + [json.dumps(dict(json.loads(rows[1]), **changed))] + rows[2:]))
        with self.assertRaises(ValueError):
            list(report(rows[:2] + rows[3:]))

    def test_assisted_retry_and_device_mapping(self):
        rows = list(round_events("test", assistedRetry=True))
        retry = json.dumps(dict(json.loads(rows[0]), action="near_retry", swapId=4))
        rows.insert(1, retry)
        with self.assertRaises(ValueError):
            select(rows, "test")
        payload = "\n".join(rows).encode()
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "test").write_bytes(payload)
            record = dict(file="test", sha256=hashlib.sha256(payload).hexdigest())
            doc = dict(schema="goose-device/1", build="f"*40, posture="seated",
                       model="synthetic", firmware="fixture", logs=[record])
            index = summarize(doc, root)
            self.assertEqual(index["rounds"][0]["near_retry"], 1)
            self.assertEqual(index["rounds"][0]["assisted_retry"], True)
            self.assertEqual(sum(s["evidence"] == "missing" for s in index["matrix"]), 5)
            self.assertEqual(index["matrix"][4]["rounds"], ["test"])
            with self.assertRaises(ValueError):
                summarize(dict(doc, logs=[record, record]), root)
            (root / "test").write_bytes(payload + b" ")
            with self.assertRaises(ValueError):
                summarize(doc, root)

    def test_blocked_has_no_success(self):
        first = next(round_events("a"))
        blocked = json.dumps(dict(json.loads(first), action="setup_blocked"))
        row, = report([first, blocked])
        self.assertEqual(row["outcome"], "blocked")
        with self.assertRaises(ValueError):
            list(report([first, blocked] + list(round_events("a"))[1:]))


if __name__ == "__main__":
    unittest.main()
