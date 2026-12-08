from __future__ import annotations

import gzip
import importlib.util
import json
import math
from pathlib import Path
import tempfile
import unittest


MODULE_PATH = Path(__file__).with_name("analyze_control_bone_response_matrix.py")
SPEC = importlib.util.spec_from_file_location("control_bone_response_matrix", MODULE_PATH)
ANALYZER = importlib.util.module_from_spec(SPEC)
assert SPEC.loader is not None
SPEC.loader.exec_module(ANALYZER)


def make_metadata(side: str, bone_path: str, explicit: bool = True) -> dict:
    return {
        "side": side,
        "bonePaths": [bone_path],
        "targetBonePaths": [bone_path] if side == "Left" else [],
        "bilateralCrossTalkBonePaths": [bone_path],
        "controlBindings": [{"control": 0, "bonePath": bone_path}] if side == "Left" else [],
        "boneCount": 1,
        "baselineRouteAvailable": explicit,
        "baselineRouteSource": "Manual",
        "baselineRouteSourceId": "matrix-test",
        "baselineRouteEpoch": 1,
        "baselineRouteRevision": 1,
        "baselineAppliedControls20Available": explicit,
        "baselineAppliedControls20": [0.0] * 20,
        "baselineBoneLocalRotationsAvailable": explicit,
        "baselineBoneLocalRotationCoordinateFrame": "local",
        "baselineBoneLocalRotationsXyzw": [0.0, 0.0, 0.0, 1.0],
        "boneWristLocalPositionCoordinateFrame": "wrist-local; Unity units",
        "baselineBoneWristLocalPositionValid": [True],
        "baselineBoneWristLocalPositionsUnityUnits": [0.0, 0.0, 0.0],
    }


def make_sample(side: str, revision: int, controls: list[float], rotation: list[float], position: list[float]) -> dict:
    return {
        "side": side,
        "routed": True,
        "source": "Manual",
        "sourceId": "matrix-test",
        "epoch": 1,
        "revision": revision,
        "routedEpoch": 1,
        "routedRevision": revision,
        "appliedControls20": controls,
        "boneLocalRotationsXyzw": rotation,
        "boneWristLocalPositionValid": [True],
        "boneWristLocalPositionsUnityUnits": position,
    }


def write_trace(path: Path, off_target_value: float = 0.0, opposite_advanced: bool = False) -> None:
    baseline = [0.0] * 20
    stimulus = [0.0] * 20
    stimulus[0] = 1.0
    stimulus[1] = off_target_value
    angle = math.radians(15.0)
    rotated = [0.0, 0.0, math.sin(angle), math.cos(angle)]
    right_baseline = make_sample(
        "Right", 1, baseline, [0.0, 0.0, 0.0, 1.0], [0.0, 0.0, 0.0],
    )
    right_stimulus = make_sample(
        "Right", 2 if opposite_advanced else 1, baseline,
        [0.0, 0.0, 0.0, 1.0], [0.0, 0.0, 0.0],
    )
    document = {
        "schema": "neuralife.anatomical-hand.motion-trace.v2",
        "trialId": "synthetic-matrix-test",
        "targetedSide": "Left",
        "targetedControlChannel": 0,
        "sides": [
            make_metadata("Left", "left/thumb", explicit=True),
            make_metadata("Right", "right/thumb", explicit=True),
        ],
        "frames": [
            {
                "left": make_sample("Left", 1, baseline, [0.0, 0.0, 0.0, 1.0], [0.0, 0.0, 0.0]),
                "right": right_baseline,
            },
            {
                "left": make_sample("Left", 2, stimulus, rotated, [0.1, 0.0, 0.0]),
                "right": right_stimulus,
            },
        ],
    }
    with gzip.open(path, "wb") as stream:
        stream.write(json.dumps(document).encode("utf-8"))


class ControlBoneResponseMatrixTests(unittest.TestCase):
    def test_explicit_v2_baseline_reports_actual_rotation_and_position(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "explicit-v2.json.gz"
            write_trace(path)
            trial, cells = ANALYZER.analyze_trace(path, 1e-4)

        self.assertEqual(trial["status"], "explicit-baseline-isolated")
        self.assertTrue(trial["independentlyVerifiableBaseline"])
        self.assertTrue(trial["isolatedSingleChannelStimulus"])
        self.assertTrue(trial["oppositeRouteStayedAtBaseline"])
        self.assertTrue(trial["oppositeHandControlsStayedWithinTolerance"])
        self.assertEqual(trial["responseFrameCount"], 1)
        left = next(row for row in cells if row["responseSide"] == "Left")
        right = next(row for row in cells if row["responseSide"] == "Right")
        self.assertAlmostEqual(left["peakLocalRotationDeltaDeg"], 30.0, places=5)
        self.assertAlmostEqual(left["peakWristLocalPositionDisplacementUnityUnits"], 0.1, places=6)
        self.assertAlmostEqual(right["peakLocalRotationDeltaDeg"], 0.0, places=6)
        self.assertAlmostEqual(right["peakWristLocalPositionDisplacementUnityUnits"], 0.0, places=6)

    def test_off_target_control_change_disqualifies_isolated_trial(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "leaky-v2.json.gz"
            write_trace(path, off_target_value=0.2)
            trial, _ = ANALYZER.analyze_trace(path, 1e-4)

        self.assertEqual(trial["status"], "non-isolated-or-no-stimulus")
        self.assertFalse(trial["isolatedSingleChannelStimulus"])
        self.assertAlmostEqual(trial["maxOffTargetControlLeakNormalized"], 0.2, places=6)

    def test_opposite_side_route_change_disqualifies_unilateral_trial(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "bilateral-route-change-v2.json.gz"
            write_trace(path, opposite_advanced=True)
            trial, _ = ANALYZER.analyze_trace(path, 1e-4)

        self.assertFalse(trial["oppositeRouteStayedAtBaseline"])
        self.assertFalse(trial["isolatedSingleChannelStimulus"])
        self.assertEqual(trial["status"], "non-isolated-or-no-stimulus")


if __name__ == "__main__":
    unittest.main()
