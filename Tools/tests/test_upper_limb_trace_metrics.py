import sys
import json
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from analyze_upper_limb_trace import analyze_file, analyze_records  # noqa: E402


IDENTITY = {"x": 0.0, "y": 0.0, "z": 0.0, "w": 1.0}


def frame(side, timestamp, *, elbow_x=0.1, fk_elbow_x=0.1, wrist_x=0.0,
          input_flex=0.0, epoch=1):
    shoulder = {"x": 0.0, "y": 0.0, "z": 0.0}
    elbow = {"x": elbow_x, "y": 0.3, "z": 0.0}
    wrist = {"x": wrist_x, "y": 0.6, "z": 0.0}
    fk_elbow = {"x": fk_elbow_x, "y": 0.3, "z": 0.0}
    return {
        "recordType": "upper_limb_motion_frame", "schemaVersion": 4,
        "side": side, "epoch": epoch, "revision": 1, "timestampS": timestamp,
        "isValid": True, "hasKinematicReferencePose": True,
        "provenance": 2, "sourceId": "unit-test-simulation", "originalSourceId": "sensor-source",
        "shoulderPositionBodyM": shoulder, "elbowPositionBodyM": elbow,
        "wristPositionBodyM": wrist, "handPositionBodyM": {"x": 0.0, "y": 0.66, "z": 0.0},
        "kinematicShoulderPositionBodyM": shoulder,
        "kinematicElbowPositionBodyM": fk_elbow,
        "kinematicWristPositionBodyM": wrist,
        "shoulderRotationBody": IDENTITY, "elbowRotationBody": IDENTITY,
        "wristRotationBody": IDENTITY, "handRotationBody": IDENTITY,
        "kinematicUpperArmRotationBody": IDENTITY,
        "kinematicForearmRotationBody": IDENTITY,
        "kinematicWristRotationBody": IDENTITY,
        "calibratedUpperArmLengthM": 0.32,
        "calibratedForearmLengthM": 0.31,
        "hasEndEffectorTarget": True, "requestedWristBodyM": wrist,
        "requestedWristRotationBody": IDENTITY,
        "hasSpatialTarget": True, "spatialTargetDistanceM": 0.012,
        "userInputAngles": {"shoulderFlexionDeg": input_flex},
    }


class UpperLimbTraceMetricsTests(unittest.TestCase):
    def test_fk_residuals_lengths_connection_and_targets(self):
        sample = frame(1, 0.0, elbow_x=0.10, fk_elbow_x=0.11)
        report = analyze_records([sample], trace_sha256="abc", source_commit="deadbeef")
        left = report["sides"]["left"]
        self.assertEqual(report["traceSha256"], "abc")
        self.assertEqual(report["sourceCommit"], "deadbeef")
        self.assertAlmostEqual(left["positionResidualM"]["elbow"]["max"], 0.01)
        self.assertAlmostEqual(left["segmentLengthDriftM"]["upperArm"]["max"],
                               (0.3 ** 2 + 0.1 ** 2) ** 0.5 - 0.32)
        self.assertAlmostEqual(left["wristHandOffsetM"]["mean"], 0.06)
        self.assertEqual(left["targetErrors"]["requestedWristPositionToActualWristM"]["max"], 0.0)
        self.assertEqual(left["spatialTargetDistanceM"]["mean"], 0.012)
        self.assertFalse(report["clinicalThresholdsApplied"])

    def test_branch_disagreement_and_opposite_side_displacement_are_reported(self):
        rows = [
            frame(1, 0.0, input_flex=0),
            frame(2, 0.0, elbow_x=0.1, wrist_x=0.0),
            frame(1, 1.0, input_flex=25),
            frame(2, 1.0, elbow_x=0.2, wrist_x=0.1),
            frame(1, 2.0, input_flex=25, elbow_x=-0.1, fk_elbow_x=0.1),
            frame(2, 2.0, elbow_x=0.2, wrist_x=0.1),
        ]
        report = analyze_records(rows)
        left = report["sides"]["left"]
        self.assertEqual(left["elbowBranch"]["actualVsFkMismatchSampleCount"], 1)
        self.assertEqual(left["elbowBranch"]["mismatchStateTransitionCount"], 1)
        observed = report["observedOppositeSideMovement"]["left"]
        self.assertEqual(observed["sourceInputChangeCount"], 1)
        self.assertEqual(observed["pairedIntervalCount"], 1)
        self.assertAlmostEqual(observed["observedOppositeWristDisplacementM"]["max"], 0.1)
        self.assertEqual(left["timing"]["positiveIntervalCount"], 2)
        self.assertEqual(left["wristDynamics"]["linearSpeedMPerS"]["max"], 0.0)

    def test_recovery_latency_and_unmatched_events(self):
        reject = {"recordType": "upper_limb_control_event", "eventKind": 2,
                  "side": 1, "timestampS": 1.0}
        recover = {"recordType": "upper_limb_control_event", "eventKind": 3,
                   "side": 1, "timestampS": 1.4}
        unmatched = {"recordType": "upper_limb_control_event", "eventKind": 3,
                     "side": 2, "timestampS": 2.0}
        report = analyze_records([reject, recover, unmatched])
        left = report["inputFaultRecovery"]["bySide"]["left"]
        self.assertAlmostEqual(left["recoveryLatencyS"]["mean"], 0.4)
        self.assertEqual(left["unmatchedRejectionCount"], 0)
        self.assertEqual(report["inputFaultRecovery"]["bySide"]["right"]["unmatchedRecoveryCount"], 1)

    def test_invalid_and_malformed_samples_are_counted(self):
        invalid = frame(1, 1.0)
        invalid["isValid"] = False
        malformed = [{"line": 8, "error": "invalid JSON"}]
        report = analyze_records([invalid], malformed_lines=malformed)
        self.assertEqual(report["recordCounts"]["malformedLines"], 1)
        self.assertEqual(report["invalidSampleReasonCounts"]["frame_marked_invalid"], 1)
        self.assertEqual(report["sides"]["left"]["validMotionFrameCount"], 0)

    def test_analyze_file_hashes_trace_and_counts_malformed_json_line(self):
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / "trace.ndjson"
            valid = json.dumps(frame(1, 0.0))
            path.write_text(valid + "\n{broken json\n", encoding="utf-8")
            report = analyze_file(path)
        self.assertEqual(len(report["traceSha256"]), 64)
        self.assertEqual(report["recordCounts"]["malformedLines"], 1)
        self.assertEqual(report["recordCounts"]["motionFrames"], 1)
        self.assertEqual(report["malformedLineDetails"][0]["line"], 2)

    def test_nonfinite_sample_is_excluded_and_duplicate_time_is_reported(self):
        first = frame(1, 1.0)
        duplicate = frame(1, 1.0)
        nonfinite = frame(1, 2.0)
        nonfinite["wristPositionBodyM"]["x"] = float("nan")
        report = analyze_records([first, duplicate, nonfinite])
        left = report["sides"]["left"]
        self.assertEqual(left["validMotionFrameCount"], 2)
        self.assertEqual(left["timing"]["nonmonotonicOrDuplicateIntervalCount"], 1)
        self.assertEqual(report["invalidSampleReasonCounts"]["invalid_wristPositionBodyM"], 1)


if __name__ == "__main__":
    unittest.main()
