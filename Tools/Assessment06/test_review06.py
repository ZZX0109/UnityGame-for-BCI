import json
import unittest

from review06 import summarize
from series06 import verify_baseline


class CylinderIdentity(unittest.TestCase):
    def test_same_trial_different_labels(self):
        item = dict(diameter="60", repeat="1", hand="Left")
        start = dict(slot=6, hand="Left", task="Cylinder", lane="Unassisted",
                     assistance="None", source="Simulation", phase="Ready")
        cue = dict(start, phase="Cue", detail="diameterMm=60;heightMm=100")
        gain = dict(start, phase="ManualFlexionProfile", detail="relative3")
        self.assertEqual(verify_baseline(item, [start, gain, cue]), "relative3")
        self.assertEqual(verify_baseline(item, [start, cue]), "legacy-or-linear")
        for change in [dict(slot=7), dict(detail="diameterMm=600"), dict(hand="Right"),
                       dict(source="Device"), dict(phase="PracticeCurl"), dict(phase="Lift"),
                       dict(assistance="Assisted")]:
            with self.subTest(change=change), self.assertRaises(ValueError):
                verify_baseline(item, [start, dict(cue, **change)])
        with self.assertRaises(ValueError):
            verify_baseline(item, [start, cue, gain])


def records(events, lane="Unassisted"):
    for i, event in enumerate(events, 1):
        yield json.dumps(dict(schema="assessment/06.1", session="synthetic", trial=1,
                              slot=1, retry=0, task="Touch", lane=lane, hand="Left",
                              source="Simulation", assistance="None", device="fixture",
                              build="fixture", autonomous=False, seq=i, time=i,
                              elapsed=i-1, receivedMl="", spilledMl="", bothSeconds="", **event))


class ReviewTests(unittest.TestCase):
    def test_partial_record_has_no_implicit_success(self):
        report=summarize(records([dict(phase="Ready")]))
        self.assertIsNone(report["autonomousScore"])
        self.assertEqual(report["trials"][0]["quality"], "Incomplete")
        self.assertIsNone(report["trials"][0]["firstLookS"])

    def test_forged_success_and_duplicate_credit(self):
        for rows in ([dict(phase="Ready"), dict(phase="End", detail="Returned",quality="Pass")],
                     [dict(phase="Ready")] + [dict(phase="Placed",objectId=601)]*2):
            with self.assertRaises(ValueError):
                summarize(records(rows))

    def test_depth_gaps_do_not_bridge(self):
        events=[dict(phase="Ready")]
        for index, value in enumerate(["-.7","-.4","","-.3"]):
            events.append(dict(phase="Depth", observedHand="Left",role="Owner",step=index,
                               beforeMm=value,afterMm=".1",fixedSeconds=.02))
        depth=summarize(records(events))["trials"][0]["penetration"]
        pre=depth["Left/Owner/beforeMm"]
        self.assertAlmostEqual(pre["longestS"],.04)
        self.assertAlmostEqual(pre["seconds"],.06)
        self.assertEqual(pre["missing"],1)
        self.assertEqual(depth["Left/Owner/afterMm"]["peakMm"],0)
