#!/usr/bin/env python3
"""Build an actual-transform control-to-bone response matrix from motion traces.

The matrix is descriptive evidence. It reports observed bone-local rotation and
wrist-local position excursions for one routed control stimulus. It does not
apply pass/fail thresholds or claim anatomical independence.
"""

from __future__ import annotations

import argparse
import csv
import gzip
import hashlib
import json
import math
from pathlib import Path
from statistics import median
from typing import Any


CHANNEL_COUNT = 20
SIDE_NAMES = ("Left", "Right")
FRAME_KEYS = {"Left": "left", "Right": "right"}
SUPPORTED_SCHEMAS = {
    "neuralife.anatomical-hand.motion-trace.v1",
    "neuralife.anatomical-hand.motion-trace.v2",
    "neuralife.anatomical-hand.motion-trace.v3",
}
NUMERIC_EPSILON = 1e-6


class TraceError(ValueError):
    """Raised when a trace cannot support a defensible matrix row."""


def sha256_bytes(value: bytes) -> str:
    return hashlib.sha256(value).hexdigest()


def finite_vector(values: Any, count: int) -> bool:
    return (
        isinstance(values, list)
        and len(values) == count
        and all(isinstance(value, (int, float)) and math.isfinite(float(value)) for value in values)
    )


def quaternion_angle_degrees(first: list[float], second: list[float]) -> float | None:
    if not finite_vector(first, 4) or not finite_vector(second, 4):
        return None
    first_norm = math.sqrt(sum(float(value) ** 2 for value in first))
    second_norm = math.sqrt(sum(float(value) ** 2 for value in second))
    if first_norm <= NUMERIC_EPSILON or second_norm <= NUMERIC_EPSILON:
        return None
    dot = abs(sum(float(a) * float(b) for a, b in zip(first, second)) / (first_norm * second_norm))
    return math.degrees(2.0 * math.acos(min(1.0, max(0.0, dot))))


def vector_distance(first: list[float], second: list[float]) -> float | None:
    if not finite_vector(first, 3) or not finite_vector(second, 3):
        return None
    return math.sqrt(sum((float(a) - float(b)) ** 2 for a, b in zip(first, second)))


def load_trace(path: Path) -> tuple[dict[str, Any], str, str]:
    try:
        with gzip.open(path, "rb") as stream:
            raw = stream.read()
        document = json.loads(raw.decode("utf-8"))
    except (OSError, UnicodeDecodeError, json.JSONDecodeError) as error:
        raise TraceError(f"cannot read compressed JSON trace: {error}") from error
    if not isinstance(document, dict) or document.get("schema") not in SUPPORTED_SCHEMAS:
        raise TraceError("unsupported motion trace schema")
    if not isinstance(document.get("frames"), list) or not document["frames"]:
        raise TraceError("trace has no frames")
    return document, sha256_bytes(path.read_bytes()), sha256_bytes(raw)


def side_metadata_by_name(document: dict[str, Any]) -> dict[str, dict[str, Any]]:
    values = document.get("sides")
    if not isinstance(values, list):
        raise TraceError("trace side metadata is missing")
    result = {
        str(value.get("side")): value
        for value in values
        if isinstance(value, dict) and value.get("side") in SIDE_NAMES
    }
    if set(result) != set(SIDE_NAMES):
        raise TraceError("trace must contain Left and Right side metadata")
    return result


def baseline_route(metadata: dict[str, Any], first_sample: dict[str, Any]) -> tuple[dict[str, Any], bool]:
    if metadata.get("baselineRouteAvailable"):
        route = {
            "source": metadata.get("baselineRouteSource"),
            "sourceId": metadata.get("baselineRouteSourceId") or "",
            "epoch": metadata.get("baselineRouteEpoch"),
            "revision": metadata.get("baselineRouteRevision"),
        }
        if route["source"] is not None and route["epoch"] is not None and route["revision"] is not None:
            return route, True
    route = {
        "source": first_sample.get("source"),
        "sourceId": first_sample.get("sourceId") or "",
        "epoch": first_sample.get("epoch"),
        "revision": first_sample.get("revision"),
    }
    return route, False


def route_advanced(sample: dict[str, Any], baseline: dict[str, Any]) -> bool:
    try:
        epoch = int(sample.get("epoch", -1))
        revision = int(sample.get("revision", -1))
        routed_epoch = int(sample.get("routedEpoch", -1))
        routed_revision = int(sample.get("routedRevision", -1))
        baseline_epoch = int(baseline.get("epoch", -2))
        baseline_revision = int(baseline.get("revision", -2))
    except (TypeError, ValueError):
        return False
    return (
        bool(sample.get("routed"))
        and sample.get("source") == baseline.get("source")
        and (sample.get("sourceId") or "") == (baseline.get("sourceId") or "")
        and epoch == baseline_epoch
        and routed_epoch == epoch
        and routed_revision == revision
        and revision > baseline_revision
    )


def route_stayed_at_baseline(sample: dict[str, Any], baseline: dict[str, Any]) -> bool:
    try:
        epoch = int(sample.get("epoch", -1))
        revision = int(sample.get("revision", -1))
        routed_epoch = int(sample.get("routedEpoch", -1))
        routed_revision = int(sample.get("routedRevision", -1))
        baseline_epoch = int(baseline.get("epoch", -2))
        baseline_revision = int(baseline.get("revision", -2))
    except (TypeError, ValueError):
        return False
    return (
        bool(sample.get("routed"))
        and sample.get("source") == baseline.get("source")
        and (sample.get("sourceId") or "") == (baseline.get("sourceId") or "")
        and epoch == baseline_epoch
        and revision == baseline_revision
        and routed_epoch == epoch
        and routed_revision == revision
    )


def baseline_controls(metadata: dict[str, Any], first_sample: dict[str, Any]) -> tuple[list[float], bool]:
    if metadata.get("baselineAppliedControls20Available") and finite_vector(
        metadata.get("baselineAppliedControls20"), CHANNEL_COUNT
    ):
        return [float(value) for value in metadata["baselineAppliedControls20"]], True
    values = first_sample.get("appliedControls20")
    if finite_vector(values, CHANNEL_COUNT):
        return [float(value) for value in values], False
    raise TraceError("target-side baseline controls are unavailable")


def baseline_rotations(
    metadata: dict[str, Any], first_sample: dict[str, Any], bone_count: int
) -> tuple[list[float] | None, bool]:
    values = metadata.get("baselineBoneLocalRotationsXyzw")
    if metadata.get("baselineBoneLocalRotationsAvailable") and finite_vector(values, bone_count * 4):
        return [float(value) for value in values], True
    values = first_sample.get("boneLocalRotationsXyzw")
    if finite_vector(values, bone_count * 4):
        return [float(value) for value in values], False
    return None, False


def baseline_positions(
    metadata: dict[str, Any], first_sample: dict[str, Any], bone_count: int
) -> tuple[list[float] | None, list[bool] | None, bool]:
    values = metadata.get("baselineBoneWristLocalPositionsUnityUnits")
    validity = metadata.get("baselineBoneWristLocalPositionValid")
    if finite_vector(values, bone_count * 3) and isinstance(validity, list) and len(validity) == bone_count:
        return [float(value) for value in values], [bool(value) for value in validity], True
    values = first_sample.get("boneWristLocalPositionsUnityUnits")
    validity = first_sample.get("boneWristLocalPositionValid")
    if finite_vector(values, bone_count * 3) and isinstance(validity, list) and len(validity) == bone_count:
        return [float(value) for value in values], [bool(value) for value in validity], False
    return None, None, False


def valid_v3_position_path_metadata(metadata: dict[str, Any]) -> bool:
    bone_paths = metadata.get("bonePaths")
    expected_paths = metadata.get("expectedPositionMotionBonePaths")
    bone_count = metadata.get("boneCount")
    return (
        type(bone_count) is int
        and isinstance(bone_paths, list)
        and len(bone_paths) == bone_count
        and all(isinstance(value, str) and value for value in bone_paths)
        and len(set(bone_paths)) == len(bone_paths)
        and isinstance(expected_paths, list)
        and all(isinstance(value, str) and value for value in expected_paths)
        and len(set(expected_paths)) == len(expected_paths)
        and set(expected_paths).issubset(set(bone_paths))
    )


def recompute_v3_non_target_position_metric(
    frames: list[dict[str, Any]], target_side: str, metadata: dict[str, Any]
) -> dict[str, Any]:
    bone_paths = metadata.get("bonePaths")
    expected_paths = metadata.get("expectedPositionMotionBonePaths")
    bone_count = metadata.get("boneCount", 0)
    baseline = metadata.get("baselineBoneWristLocalPositionsUnityUnits")
    baseline_valid = metadata.get("baselineBoneWristLocalPositionValid")
    if (
        not valid_v3_position_path_metadata(metadata)
        or not finite_vector(baseline, bone_count * 3)
        or not isinstance(baseline_valid, list)
        or len(baseline_valid) != bone_count
        or not all(isinstance(value, bool) for value in baseline_valid)
    ):
        return {"status": "unavailable", "reason": "schema-v3 position baseline or expected paths are incomplete"}

    excluded = set(expected_paths)
    checked_frames = 0
    unavailable_frames = 0
    invalid_frames = 0
    denominator_mismatches = 0
    rms_mismatches = 0
    max_rms_error = 0.0
    max_denominator = 0
    for frame in frames:
        sample = frame.get(FRAME_KEYS[target_side])
        if not isinstance(sample, dict) or sample.get("nonTargetBonePositionDisplacementValid") is not True:
            unavailable_frames += 1
            continue

        current = sample.get("boneWristLocalPositionsUnityUnits")
        current_valid = sample.get("boneWristLocalPositionValid")
        if (
            not finite_vector(current, bone_count * 3)
            or not isinstance(current_valid, list)
            or len(current_valid) != bone_count
            or not all(isinstance(value, bool) for value in current_valid)
        ):
            invalid_frames += 1
            continue

        squared_total = 0.0
        denominator = 0
        for index, bone_path in enumerate(bone_paths):
            if bone_path in excluded or not baseline_valid[index] or not current_valid[index]:
                continue
            offset = index * 3
            distance = vector_distance(
                baseline[offset:offset + 3], current[offset:offset + 3]
            )
            if distance is None:
                continue
            squared_total += distance * distance
            denominator += 1

        if denominator == 0:
            invalid_frames += 1
            continue

        recomputed_rms = math.sqrt(squared_total / denominator)
        exported_denominator = sample.get("nonTargetBonePositionDisplacementDenominator")
        exported_rms = sample.get("nonTargetBonePositionDisplacementRmsUnityUnits")
        if type(exported_denominator) is not int or exported_denominator != denominator:
            denominator_mismatches += 1
        if type(exported_rms) not in (int, float) or not math.isfinite(float(exported_rms)):
            rms_mismatches += 1
        else:
            error = abs(recomputed_rms - float(exported_rms))
            max_rms_error = max(max_rms_error, error)
            if error > 1e-6:
                rms_mismatches += 1
        max_denominator = max(max_denominator, denominator)
        checked_frames += 1

    status = (
        "unavailable"
        if checked_frames == 0
        else "mismatch"
        if denominator_mismatches or rms_mismatches or invalid_frames
        else "partial"
        if unavailable_frames
        else "verified"
    )
    return {
        "status": status,
        "coordinateFrame": metadata.get("boneWristLocalPositionCoordinateFrame", "unknown"),
        "unit": "Unity units; no metres conversion inferred",
        "expectedPositionMotionBoneCount": len(excluded),
        "maximumNonTargetBoneCount": max(0, bone_count - len(excluded)),
        "checkedFrames": checked_frames,
        "unavailableFrames": unavailable_frames,
        "invalidFrames": invalid_frames,
        "denominatorMismatchFrames": denominator_mismatches,
        "rmsMismatchFrames": rms_mismatches,
        "maxRmsAbsoluteErrorUnityUnits": max_rms_error,
        "maximumObservedDenominator": max_denominator,
    }


def analyze_trace(path: Path, control_isolation_tolerance: float) -> tuple[dict[str, Any], list[dict[str, Any]]]:
    document, archive_sha, json_sha = load_trace(path)
    schema = str(document["schema"])
    target_side = document.get("targetedSide")
    channel = document.get("targetedControlChannel")
    if target_side not in SIDE_NAMES or not isinstance(channel, int) or not 0 <= channel < CHANNEL_COUNT:
        raise TraceError("targeted side or control channel is invalid")

    metadata = side_metadata_by_name(document)
    frames = document["frames"]
    first_frame = frames[0]
    first_samples = {side: first_frame.get(FRAME_KEYS[side]) for side in SIDE_NAMES}
    if any(not isinstance(first_samples[side], dict) for side in SIDE_NAMES):
        raise TraceError("first frame must contain both side readbacks")

    target_meta = metadata[target_side]
    target_first = first_samples[target_side]
    controls, _ = baseline_controls(target_meta, target_first)
    route, _ = baseline_route(target_meta, target_first)
    side_baselines = {}
    for side in SIDE_NAMES:
        side_controls, controls_explicit = baseline_controls(metadata[side], first_samples[side])
        side_route, route_explicit = baseline_route(metadata[side], first_samples[side])
        side_baselines[side] = {
            "controls": side_controls,
            "controlsExplicit": controls_explicit,
            "route": side_route,
            "routeExplicit": route_explicit,
        }
    target_paths = target_meta.get("bonePaths")
    if not isinstance(target_paths, list) or not target_paths or not all(isinstance(item, str) for item in target_paths):
        raise TraceError(f"{target_side} bone path list is missing")
    target_bone_count = int(target_meta.get("boneCount", len(target_paths)))
    if target_bone_count != len(target_paths):
        raise TraceError(f"{target_side} bone path count does not match boneCount")

    route_frames: list[dict[str, Any]] = []
    changed_indices: list[int] = []
    invalid_control_frames = 0
    off_target_max_by_channel = [0.0] * CHANNEL_COUNT
    for index, frame in enumerate(frames):
        sample = frame.get(FRAME_KEYS[target_side]) if isinstance(frame, dict) else None
        if not isinstance(sample, dict) or not route_advanced(sample, route):
            continue
        values = sample.get("appliedControls20")
        if not finite_vector(values, CHANNEL_COUNT):
            invalid_control_frames += 1
            continue
        numeric = [float(value) for value in values]
        target_delta = numeric[channel] - controls[channel]
        route_frames.append({"frameIndex": index, "frame": frame, "sample": sample, "controls": numeric})
        if abs(target_delta) > NUMERIC_EPSILON:
            changed_indices.append(len(route_frames) - 1)

    if changed_indices:
        response_frames = route_frames[changed_indices[0]:]
    else:
        response_frames = []

    target_excursion = 0.0
    for item in response_frames:
        numeric = item["controls"]
        target_excursion = max(target_excursion, abs(numeric[channel] - controls[channel]))
        for other_channel, value in enumerate(numeric):
            if other_channel == channel:
                continue
            off_target_max_by_channel[other_channel] = max(
                off_target_max_by_channel[other_channel], abs(value - controls[other_channel])
            )
    off_target_leak = max(
        (value for index, value in enumerate(off_target_max_by_channel) if index != channel),
        default=0.0,
    )
    opposite_side = "Right" if target_side == "Left" else "Left"
    opposite_state = side_baselines[opposite_side]
    opposite_route_unchanged = bool(response_frames)
    opposite_control_deviation = 0.0
    opposite_controls_valid = bool(response_frames)
    for item in response_frames:
        sample = item["frame"].get(FRAME_KEYS[opposite_side], {})
        opposite_route_unchanged = opposite_route_unchanged and route_stayed_at_baseline(
            sample, opposite_state["route"]
        )
        values = sample.get("appliedControls20") if isinstance(sample, dict) else None
        if not finite_vector(values, CHANNEL_COUNT):
            opposite_controls_valid = False
            continue
        opposite_control_deviation = max(
            opposite_control_deviation,
            max(abs(float(value) - opposite_state["controls"][index]) for index, value in enumerate(values)),
        )
    opposite_stayed_at_baseline = (
        opposite_route_unchanged
        and opposite_controls_valid
        and opposite_control_deviation <= control_isolation_tolerance
    )
    isolated = (
        bool(response_frames)
        and target_excursion > NUMERIC_EPSILON
        and off_target_leak <= control_isolation_tolerance
        and opposite_stayed_at_baseline
    )

    def complete_explicit_baseline(side_meta: dict[str, Any]) -> bool:
        bone_count = int(side_meta.get("boneCount", 0))
        return (
            bool(side_meta.get("baselineRouteAvailable"))
            and bool(side_meta.get("baselineAppliedControls20Available"))
            and finite_vector(side_meta.get("baselineAppliedControls20"), CHANNEL_COUNT)
            and bool(side_meta.get("baselineBoneLocalRotationsAvailable"))
            and finite_vector(side_meta.get("baselineBoneLocalRotationsXyzw"), bone_count * 4)
            and finite_vector(side_meta.get("baselineBoneWristLocalPositionsUnityUnits"), bone_count * 3)
            and isinstance(side_meta.get("baselineBoneWristLocalPositionValid"), list)
            and len(side_meta["baselineBoneWristLocalPositionValid"]) == bone_count
            and all(isinstance(value, bool) for value in side_meta["baselineBoneWristLocalPositionValid"])
        )

    direct_paths = {
        item["bonePath"] for item in target_meta.get("controlBindings", [])
        if isinstance(item, dict) and int(item.get("control", -1)) == channel and isinstance(item.get("bonePath"), str)
    }
    if not direct_paths:
        direct_paths = {
            item for item in target_meta.get("targetBonePaths", [])
            if isinstance(item, str)
        }

    is_explicit_schema = schema.endswith((".v2", ".v3"))
    v3_position_paths_valid = True
    if schema.endswith(".v3"):
        v3_position_paths_valid = (
            all(valid_v3_position_path_metadata(metadata[side]) for side in SIDE_NAMES)
            and bool(direct_paths)
            and direct_paths.issubset(set(target_meta["expectedPositionMotionBonePaths"]))
        )

    explicit_evidence = (
        is_explicit_schema
        and (not schema.endswith(".v3") or v3_position_paths_valid)
        and all(complete_explicit_baseline(metadata[side]) for side in SIDE_NAMES)
        and all(side_baselines[side]["routeExplicit"] and side_baselines[side]["controlsExplicit"] for side in SIDE_NAMES)
    )
    explicit_rotation = bool(target_meta.get("baselineBoneLocalRotationsAvailable")) and finite_vector(
        target_meta.get("baselineBoneLocalRotationsXyzw"), target_bone_count * 4
    )
    explicit_position = finite_vector(
        target_meta.get("baselineBoneWristLocalPositionsUnityUnits"), target_bone_count * 3
    ) and isinstance(target_meta.get("baselineBoneWristLocalPositionValid"), list) and len(
        target_meta["baselineBoneWristLocalPositionValid"]
    ) == target_bone_count
    schema_baseline_label = "schema-v3" if schema.endswith(".v3") else "schema-v2"
    baseline_trust = f"{schema_baseline_label}-explicit" if explicit_evidence else "legacy-or-partial-baseline"
    non_target_position_recompute = (
        recompute_v3_non_target_position_metric(frames, target_side, target_meta)
        if schema.endswith(".v3")
        else {"status": "not-applicable"}
    )

    status = (
        "explicit-baseline-isolated"
        if explicit_evidence and isolated
        else "invalid-v3-target-chain-metadata"
        if schema.endswith(".v3") and not v3_position_paths_valid
        else "legacy-diagnostic"
        if isolated
        else "non-isolated-or-no-stimulus"
    )

    trial = {
        "traceFile": path.name,
        "archiveSha256": archive_sha,
        "uncompressedJsonSha256": json_sha,
        "trialId": document.get("trialId"),
        "schema": schema,
        "targetSide": target_side,
        "targetControlChannel": channel,
        "status": status,
        "independentlyVerifiableBaseline": explicit_evidence,
        "isolatedSingleChannelStimulus": isolated,
        "baselineTrust": baseline_trust,
        "routeFramesAfterBaseline": len(route_frames),
        "responseFrameCount": len(response_frames),
        "invalidControlFrames": invalid_control_frames,
        "peakTargetControlExcursionNormalized": target_excursion if response_frames else None,
        "maxOffTargetControlLeakNormalized": off_target_leak if response_frames else None,
        "oppositeRouteStayedAtBaseline": opposite_route_unchanged,
        "oppositeHandControlDeviationMaximumNormalized": opposite_control_deviation if response_frames and opposite_controls_valid else None,
        "oppositeHandControlsStayedWithinTolerance": opposite_controls_valid and opposite_control_deviation <= control_isolation_tolerance,
        "offTargetLeakByChannel": {
            str(index): value for index, value in enumerate(off_target_max_by_channel) if index != channel
        },
        "controlIsolationToleranceNormalized": control_isolation_tolerance,
        "responseDefinition": "peak excursion from trace-start baseline over routed frames after first target-channel change",
        "rotationUnit": "degrees; each bone's local rotation frame",
        "positionUnit": "Unity units; each bone origin in that side's current wrist-local frame",
        "rotationBaselineSource": f"{schema_baseline_label}-explicit" if explicit_rotation else "first-frame-diagnostic",
        "positionBaselineSource": f"{schema_baseline_label}-explicit" if explicit_position else "first-frame-diagnostic",
        "nonTargetPositionMetricRecompute": non_target_position_recompute,
    }

    cell_rows: list[dict[str, Any]] = []
    for response_side in SIDE_NAMES:
        side_meta = metadata[response_side]
        paths = side_meta.get("bonePaths")
        if not isinstance(paths, list) or not paths or not all(isinstance(item, str) for item in paths):
            continue
        bone_count = len(paths)
        first_sample = first_samples[response_side]
        rotations, rotation_explicit = baseline_rotations(side_meta, first_sample, bone_count)
        positions, position_valid, position_explicit = baseline_positions(side_meta, first_sample, bone_count)
        rotation_source = f"{schema_baseline_label}-explicit" if rotation_explicit else "first-frame-diagnostic"
        pos_frame = side_meta.get("boneWristLocalPositionCoordinateFrame", "unknown")
        opposite = response_side != target_side
        opposite_expected = set(
            item for item in side_meta.get("bilateralCrossTalkBonePaths", []) if isinstance(item, str)
        ) if opposite else set()
        expected_target_motion = set(
            item for item in target_meta.get("expectedPositionMotionBonePaths", []) if isinstance(item, str)
        ) if schema.endswith(".v3") and response_side == target_side else set()

        for bone_index, bone_path in enumerate(paths):
            peak_rotation = None
            peak_position = None
            valid_rotation_frames = 0
            valid_position_frames = 0
            if rotations is not None:
                offset = bone_index * 4
                baseline_rotation = rotations[offset:offset + 4]
                for item in response_frames:
                    sample = item["frame"].get(FRAME_KEYS[response_side], {})
                    current = sample.get("boneLocalRotationsXyzw")
                    if not finite_vector(current, bone_count * 4):
                        continue
                    delta = quaternion_angle_degrees(baseline_rotation, current[offset:offset + 4])
                    if delta is None:
                        continue
                    valid_rotation_frames += 1
                    peak_rotation = delta if peak_rotation is None else max(peak_rotation, delta)

            if positions is not None and position_valid is not None and position_valid[bone_index]:
                offset = bone_index * 3
                baseline_position = positions[offset:offset + 3]
                for item in response_frames:
                    sample = item["frame"].get(FRAME_KEYS[response_side], {})
                    current = sample.get("boneWristLocalPositionsUnityUnits")
                    current_valid = sample.get("boneWristLocalPositionValid")
                    if not finite_vector(current, bone_count * 3) or not isinstance(current_valid, list) or len(current_valid) != bone_count or not current_valid[bone_index]:
                        continue
                    delta = vector_distance(baseline_position, current[offset:offset + 3])
                    if delta is None:
                        continue
                    valid_position_frames += 1
                    peak_position = delta if peak_position is None else max(peak_position, delta)

            relationship = (
                "direct-control-binding"
                if response_side == target_side and bone_path in direct_paths
                else "expected-target-chain-motion"
                if response_side == target_side and bone_path in expected_target_motion
                else "mapped-opposite-side-cross-talk"
                if opposite and bone_path in opposite_expected
                else "other-bone"
            )
            row = {
                "traceFile": path.name,
                "trialId": document.get("trialId"),
                "targetSide": target_side,
                "targetControlChannel": channel,
                "trialStatus": status,
                "baselineTrust": baseline_trust,
                "isolatedSingleChannelStimulus": isolated,
                "responseSide": response_side,
                "bonePath": bone_path,
                "relationship": relationship,
                "peakTargetControlExcursionNormalized": target_excursion if response_frames else None,
                "maxOffTargetControlLeakNormalized": off_target_leak if response_frames else None,
                "peakLocalRotationDeltaDeg": peak_rotation,
                "peakLocalRotationDeltaDegPerControlUnit": peak_rotation / target_excursion if peak_rotation is not None and target_excursion > NUMERIC_EPSILON else None,
                "validRotationFrames": valid_rotation_frames,
                "rotationBaselineSource": rotation_source,
                "peakWristLocalPositionDisplacementUnityUnits": peak_position,
                "peakWristLocalPositionDisplacementUnityUnitsPerControlUnit": peak_position / target_excursion if peak_position is not None and target_excursion > NUMERIC_EPSILON else None,
                "validPositionFrames": valid_position_frames,
                "positionBaselineSource": f"{schema_baseline_label}-explicit" if position_explicit else "first-frame-diagnostic",
                "nonTargetPositionMetricRecomputeStatus": non_target_position_recompute["status"],
                "positionCoordinateFrame": pos_frame,
            }
            cell_rows.append(row)
    return trial, cell_rows


def summarize_coverage(trials: list[dict[str, Any]]) -> list[dict[str, Any]]:
    coverage = []
    for side in SIDE_NAMES:
        for channel in range(CHANNEL_COUNT):
            matching = [
                trial for trial in trials
                if trial.get("targetSide") == side and trial.get("targetControlChannel") == channel
            ]
            explicit = [trial for trial in matching if trial.get("status") == "explicit-baseline-isolated"]
            legacy = [trial for trial in matching if trial.get("status") == "legacy-diagnostic"]
            invalid = [
                trial for trial in matching
                if trial.get("status") not in {"explicit-baseline-isolated", "legacy-diagnostic"}
            ]
            status = (
                "explicit-baseline-isolated"
                if explicit
                else "legacy-diagnostic"
                if legacy
                else "invalid-or-non-isolated"
                if invalid
                else "missing"
            )
            coverage.append({
                "targetSide": side,
                "targetControlChannel": channel,
                "status": status,
                "traceCount": len(matching),
                "explicitBaselineIsolatedTraceCount": len(explicit),
                "legacyDiagnosticTraceCount": len(legacy),
                "invalidOrNonIsolatedTraceCount": len(invalid),
            })
    return coverage


def aggregate_cells(cells: list[dict[str, Any]]) -> list[dict[str, Any]]:
    grouped: dict[tuple[Any, ...], list[dict[str, Any]]] = {}
    for cell in cells:
        key = (
            cell["targetSide"], cell["targetControlChannel"], cell["responseSide"],
            cell["bonePath"], cell["relationship"],
        )
        grouped.setdefault(key, []).append(cell)

    result = []
    metric_fields = (
        "peakLocalRotationDeltaDeg",
        "peakLocalRotationDeltaDegPerControlUnit",
        "peakWristLocalPositionDisplacementUnityUnits",
        "peakWristLocalPositionDisplacementUnityUnitsPerControlUnit",
        "peakTargetControlExcursionNormalized",
    )
    for key, rows in sorted(grouped.items()):
        explicit = [row for row in rows if row["trialStatus"] == "explicit-baseline-isolated"]
        legacy = [row for row in rows if row["trialStatus"] == "legacy-diagnostic"]
        summary: dict[str, Any] = {
            "targetSide": key[0],
            "targetControlChannel": key[1],
            "responseSide": key[2],
            "bonePath": key[3],
            "relationship": key[4],
            "traceCount": len(rows),
            "explicitBaselineIsolatedTraceCount": len(explicit),
            "legacyDiagnosticTraceCount": len(legacy),
            "maxOffTargetControlLeakNormalized": max(
                (float(row["maxOffTargetControlLeakNormalized"]) for row in rows if row["maxOffTargetControlLeakNormalized"] is not None),
                default=None,
            ),
        }
        for field in metric_fields:
            explicit_values = [float(row[field]) for row in explicit if row[field] is not None]
            legacy_values = [float(row[field]) for row in legacy if row[field] is not None]
            summary["median_" + field] = median(explicit_values) if explicit_values else None
            summary["legacyDiagnosticMedian_" + field] = median(legacy_values) if legacy_values else None
        summary["validRotationFrames"] = sum(int(row["validRotationFrames"]) for row in rows)
        summary["validPositionFrames"] = sum(int(row["validPositionFrames"]) for row in rows)
        summary["matrixEvidenceStatus"] = (
            "explicit-baseline-isolated"
            if explicit
            else "legacy-diagnostic"
            if legacy
            else "non-isolated-or-no-stimulus"
        )
        result.append(summary)
    return result


def write_csv(path: Path, rows: list[dict[str, Any]], fieldnames: list[str]) -> None:
    with path.open("w", newline="", encoding="utf-8") as stream:
        writer = csv.DictWriter(stream, fieldnames=fieldnames, extrasaction="ignore")
        writer.writeheader()
        writer.writerows(rows)


def expand_inputs(paths: list[Path]) -> list[Path]:
    expanded: list[Path] = []
    for path in paths:
        if path.is_dir():
            expanded.extend(sorted(path.rglob("*.json.gz")))
        else:
            expanded.append(path)
    unique = {path.resolve(): path for path in expanded}
    return list(unique.values())


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("traces", nargs="+", type=Path, help="motion-trace .json.gz files or directories")
    parser.add_argument("--output-dir", type=Path, default=Path.cwd(), help="directory for JSON and CSV reports")
    parser.add_argument(
        "--control-isolation-tolerance",
        type=float,
        default=1e-4,
        help="maximum allowed deviation in other normalized channels; this is a numerical isolation tolerance, not a behavioral pass threshold",
    )
    args = parser.parse_args()
    if not math.isfinite(args.control_isolation_tolerance) or args.control_isolation_tolerance < 0:
        parser.error("--control-isolation-tolerance must be finite and non-negative")

    input_paths = expand_inputs(args.traces)
    if not input_paths:
        parser.error("no compressed motion traces were found")
    args.output_dir.mkdir(parents=True, exist_ok=True)

    trials: list[dict[str, Any]] = []
    cells: list[dict[str, Any]] = []
    errors: list[dict[str, str]] = []
    for path in input_paths:
        try:
            trial, trace_cells = analyze_trace(path, args.control_isolation_tolerance)
            trials.append(trial)
            cells.extend(trace_cells)
        except (TraceError, OSError, ValueError, TypeError) as error:
            errors.append({"traceFile": path.name, "error": str(error)})

    coverage = summarize_coverage(trials)
    matrix = aggregate_cells(cells)
    explicit_coverage_count = sum(row["explicitBaselineIsolatedTraceCount"] > 0 for row in coverage)
    legacy_coverage_count = sum(row["legacyDiagnosticTraceCount"] > 0 for row in coverage)
    report = {
        "schema": "neuralife.control-bone-response-matrix.v1",
        "description": "Actual Elena Transform readback excursions from routed, isolated control stimuli.",
        "interpretationLimit": "Trace coverage and measured response magnitudes do not establish acceptable independence. No anatomical pass thresholds are defined here; expected physiological coupling must be reviewed against controlBindings and bilateralCrossTalkBonePaths.",
        "responseDefinition": "Per bone, peak change from trace-start baseline across routed frames after the first target-channel change; values are also divided by peak target-control excursion for scale comparison.",
        "rotationDefinition": "Quaternion geodesic angle in degrees in each bone's local rotation frame.",
        "positionDefinition": "Euclidean bone-origin displacement in Unity units in that side's current FirstPersonWrist-local frame.",
        "controlIsolationToleranceNormalized": args.control_isolation_tolerance,
        "expectedTargetSideChannelTrials": len(SIDE_NAMES) * CHANNEL_COUNT,
        "inputTraceCount": len(input_paths),
        "usableTraceCount": len(trials),
        "explicitBaselineIsolatedSideChannelCount": explicit_coverage_count,
        "legacyDiagnosticSideChannelCount": legacy_coverage_count,
        "explicitCoverageComplete": explicit_coverage_count == len(SIDE_NAMES) * CHANNEL_COUNT,
        "behavioralIndependenceStatus": "not_judged",
        "channelCoverage": coverage,
        "responseMatrix": matrix,
        "trials": trials,
        "errors": errors,
    }
    json_path = args.output_dir / "control-bone-response-matrix.json"
    matrix_path = args.output_dir / "control-bone-response-matrix.csv"
    trial_cells_path = args.output_dir / "control-bone-response-trials.csv"
    coverage_path = args.output_dir / "control-channel-coverage.csv"
    json_path.write_text(json.dumps(report, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    matrix_fields = [
        "targetSide", "targetControlChannel", "responseSide", "bonePath", "relationship",
        "traceCount", "explicitBaselineIsolatedTraceCount", "legacyDiagnosticTraceCount",
        "matrixEvidenceStatus", "maxOffTargetControlLeakNormalized", "validRotationFrames", "validPositionFrames",
    ]
    for field in (
        "peakLocalRotationDeltaDeg",
        "peakLocalRotationDeltaDegPerControlUnit",
        "peakWristLocalPositionDisplacementUnityUnits",
        "peakWristLocalPositionDisplacementUnityUnitsPerControlUnit",
        "peakTargetControlExcursionNormalized",
    ):
        matrix_fields.extend(("median_" + field, "legacyDiagnosticMedian_" + field))
    write_csv(matrix_path, matrix, matrix_fields)
    write_csv(trial_cells_path, cells, [
        "traceFile", "trialId", "targetSide", "targetControlChannel", "trialStatus", "baselineTrust",
        "isolatedSingleChannelStimulus", "responseSide", "bonePath", "relationship",
        "peakTargetControlExcursionNormalized", "maxOffTargetControlLeakNormalized",
        "peakLocalRotationDeltaDeg", "peakLocalRotationDeltaDegPerControlUnit", "validRotationFrames",
        "rotationBaselineSource", "peakWristLocalPositionDisplacementUnityUnits",
        "peakWristLocalPositionDisplacementUnityUnitsPerControlUnit", "validPositionFrames",
        "positionBaselineSource", "positionCoordinateFrame", "nonTargetPositionMetricRecomputeStatus",
    ])
    write_csv(coverage_path, coverage, [
        "targetSide", "targetControlChannel", "status", "traceCount",
        "explicitBaselineIsolatedTraceCount", "legacyDiagnosticTraceCount", "invalidOrNonIsolatedTraceCount",
    ])
    print(json.dumps({
        "report": str(json_path),
        "matrixCsv": str(matrix_path),
        "coverageCsv": str(coverage_path),
        "trialCellsCsv": str(trial_cells_path),
        "inputTraceCount": len(input_paths),
        "usableTraceCount": len(trials),
        "explicitBaselineIsolatedSideChannelCount": explicit_coverage_count,
        "legacyDiagnosticSideChannelCount": legacy_coverage_count,
        "explicitCoverageComplete": report["explicitCoverageComplete"],
        "errors": errors,
    }, indent=2, sort_keys=True))
    return 0 if not errors else 1


if __name__ == "__main__":
    raise SystemExit(main())
