import json
import unittest

from review06 import summarize
from series06 import verify_baseline
from inhand_steps import motion, check_snapshot


class PalmMotion(unittest.TestCase):
    @staticmethod
    def record(i, x, generation=1, counted=True):
        return dict(scenario_id="test", fixed_step_index=i, object_id=101, has_owner=True,
                    stage_index=1, binding_generation=generation, manipulation_counted=counted,
                    actual_palm_relative_position_m=dict(x=x,y=0,z=0),
                    actual_palm_relative_rotation_xyzw=dict(x=0,y=0,z=0,w=(-1)**i))

    def test_credit_conflicts_count_records_once_and_keep_unknowns(self):
        from inhand_steps import credit_conflicts
        row = dict(step="1", record="1", faceGapMm="", vertexGapMm="1", bound="True",
                   active="7", requested="7", tablePairIgnored="True", tableOverlapMm="0")
        rows = [row, dict(row, step="2", faceGapMm="-1"), dict(row, step="3", tableOverlapMm=".1"),
                dict(row, step="4", record="2", active="3", tableOverlapMm="", tablePairIgnored=""),
                dict(row, step="5", record="3", vertexGapMm="-3")]
        records = [self.record(i, 0, counted=i < 3) for i in range(1, 4)]
        self.assertEqual(credit_conflicts(rows, records), dict(creditedWithOverlap=1,
                         creditedWithSkinOverlap=1, creditedWithTableOverlap=1,
                         creditedWithoutFullSupport=1, creditedMissingTableEvidence=1,
                         creditedIgnoringTable=1, firstConflictStep="2", conflictingCredits=2))

    def test_cylinder_face_inside_despite_positive_vertex_gap(self):
        from inhand_steps import cylinder_faces, credit_conflicts
        row = dict(step="1", record="1", faceGapMm="", vertexGapMm=".1", bound="True",
                   active="7", requested="7", cylinderFaceInside="True")
        self.assertEqual(cylinder_faces([{}])["cylinderFaceInsideSteps"], "")
        self.assertEqual(cylinder_faces([row])["cylinderFaceOnlySteps"], 1)
        self.assertEqual(credit_conflicts([row], [self.record(1,0)])["creditedWithSkinOverlap"], 1)
        with self.assertRaises(ValueError):
            cylinder_faces([dict(row, cylinderFaceInside="invalid")])

    def test_support_plane_is_not_finite_table_contact(self):
        from inhand_steps import table_contact
        old = dict(tableGapMm="-2")
        self.assertEqual(table_contact([old])["tableOverlapSteps"], "")
        edge = dict(old, tableOverlapMm="0", tablePairIgnored="False")
        buried = dict(old, tableOverlapMm="1.7", tablePairIgnored="True")
        self.assertEqual(table_contact([old, edge, buried]), dict(tablePlaneSamples=3,
                         belowPlaneSteps=3, tablePlaneMinMm=-2, tablePairSamples=2,
                         tableOverlapSteps=1, tablePeakOverlapMm=1.7, tableIgnoredSteps=1))
        for bad in (dict(tableOverlapMm="nan"), dict(tablePairIgnored=""), dict(tableOverlapMm="-1")):
            with self.assertRaises(ValueError):
                table_contact([{**buried, **bad}])

    def test_vertex_region_is_not_triangle_or_requested_contact(self):
        from inhand_steps import vertex_regions
        old = dict(step="1", faceGapMm="-2", vertexGapMm="0", requested="3")
        self.assertEqual(vertex_regions([old])["nonDistalDeepestSteps"], "")
        row = dict(old, nearestVertex="0", distalFinger="1")
        rows = [row, dict(row, step="2", vertexGapMm="-1"),
                dict(row, step="3", vertexGapMm="-3", distalFinger="-1"),
                dict(row, step="4", vertexGapMm="-2", distalFinger="3")]
        self.assertEqual(vertex_regions(rows), dict(firstVertexInside="2", worstVertex=0,
                         worstRegion="nonDistal", nonDistalDeepestSteps=1, unrequestedDeepestSteps=1))
        with self.assertRaises(ValueError):
            vertex_regions([dict(row, distalFinger="5")])

    def test_snapshot_join_rejects_stale_contact_without_masking_executor_lag(self):
        record = dict(phase="hold", object_id=303, has_owner=True, binding_generation=2,
                      active_finger_mask=7, requested_finger_mask=7)
        row = dict(step="11", record="2", phase="hold", object="303", owned="True",
                   bound="False", generation="2", active="7", requested="7")
        stream = [record] * 4
        self.assertEqual(check_snapshot(row, stream, 1), 2)
        self.assertEqual(check_snapshot(row, stream, 2), 2)
        for change in [dict(record="4"), dict(record="1"), dict(active="3"),
                       dict(owned="False"), dict(generation="1")]:
            with self.assertRaises(ValueError):
                check_snapshot(dict(row, **change), stream, 2)

    def test_no_credit_for_rebinding_or_excluded_motion(self):
        r = self.record
        rows = [r(1, 0), r(2, .001), r(3, 1, 2), r(4, 2, 2, False), r(5, 3, 2)]
        out = motion(rows,"test")
        self.assertAlmostEqual(out["contiguousPalmMm"], 1)
        self.assertEqual(out["contiguousPalmDeg"], 0)
        self.assertIsNone(motion(rows[:1],"test")["contiguousPalmMm"])
        for invalid in (rows[1:], [dict(rows[0],has_owner=False)], [dict(rows[0],scenario_id="other")]):
            with self.assertRaises(ValueError):
                motion(invalid, "test")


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
