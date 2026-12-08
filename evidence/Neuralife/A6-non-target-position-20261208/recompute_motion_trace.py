#!/usr/bin/env python3
"""Independently recompute recorded metrics from a bilateral motion trace."""

from __future__ import annotations

import argparse
import gzip
import hashlib
import json
import math
from pathlib import Path
import struct
from typing import Any


def sha256_file(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def finite_xyz(values: list[float], offset: int) -> bool:
    return all(math.isfinite(float(values[offset + axis])) for axis in range(3))


def position_displacement_rms(
    baseline: list[float],
    baseline_valid: list[bool],
    current: list[float],
    current_valid: list[bool],
    excluded_indices: set[int],
) -> tuple[float, int]:
    bone_count = len(baseline_valid)
    if len(baseline) != bone_count * 3:
        raise ValueError("baseline position array shape does not match validity mask")
    if len(current) != bone_count * 3 or len(current_valid) != bone_count:
        raise ValueError("frame position array shape does not match baseline")

    squared_sum = 0.0
    denominator = 0
    for index in range(bone_count):
        if index in excluded_indices or not baseline_valid[index] or not current_valid[index]:
            continue
        offset = index * 3
        if not finite_xyz(baseline, offset) or not finite_xyz(current, offset):
            continue
        dx = float(current[offset]) - float(baseline[offset])
        dy = float(current[offset + 1]) - float(baseline[offset + 1])
        dz = float(current[offset + 2]) - float(baseline[offset + 2])
        squared_distance = dx * dx + dy * dy + dz * dz
        if not math.isfinite(squared_distance):
            continue
        squared_sum += squared_distance
        denominator += 1

    if denominator == 0:
        return 0.0, 0
    return math.sqrt(squared_sum / denominator), denominator


def float32(value: float) -> float:
    return struct.unpack("<f", struct.pack("<f", value))[0]


def control_error_by_channel(target: list[float], actual: list[float]) -> list[float]:
    if len(target) != 20 or len(actual) != 20:
        return []
    errors = [0.0] * 20
    for index, (target_value, actual_value) in enumerate(zip(target, actual)):
        difference = float32(float(target_value) - float(actual_value))
        if math.isfinite(difference):
            errors[index] = difference
    return errors


def control_error_rms(target: list[float], actual: list[float]) -> tuple[bool, float, int]:
    if len(target) != 20 or len(actual) != 20:
        return False, 0.0, 0
    squared_sum = 0.0
    denominator = 0
    for target_value, actual_value in zip(target, actual):
        difference = float32(float(target_value) - float(actual_value))
        if not math.isfinite(difference):
            continue
        squared_sum += float32(difference * difference)
        denominator += 1
    if denominator == 0:
        return False, 0.0, 0
    return True, float32(math.sqrt(squared_sum / denominator)), denominator


def quaternion_angle_degrees(first: list[float], second: list[float]) -> float | None:
    if len(first) != 4 or len(second) != 4:
        return None
    if not all(math.isfinite(float(value)) for value in first + second):
        return None
    dot = abs(sum(float(a) * float(b) for a, b in zip(first, second)))
    if not math.isfinite(dot):
        return None
    radians = float32(math.acos(min(dot, 1.0)))
    return float32(float32(radians * 2.0) * float32(57.29578))


def local_rotation_rms(
    baseline: list[float],
    current: list[float],
    bone_paths: list[str],
    selected_paths: set[str],
    include_selected: bool,
) -> tuple[bool, float, int]:
    bone_count = len(bone_paths)
    if len(baseline) != bone_count * 4 or len(current) != bone_count * 4:
        return False, 0.0, 0
    squared_sum = 0.0
    denominator = 0
    for index, path in enumerate(bone_paths):
        if (path in selected_paths) != include_selected:
            continue
        offset = index * 4
        angle = quaternion_angle_degrees(
            baseline[offset:offset + 4], current[offset:offset + 4]
        )
        if angle is None or not math.isfinite(angle):
            continue
        squared_sum += float32(angle * angle)
        denominator += 1
    if denominator == 0:
        return False, 0.0, 0
    return True, float32(math.sqrt(squared_sum / denominator)), denominator


def control_rate(
    previous: list[float], current: list[float], delta_seconds: float
) -> tuple[bool, float, int, list[float], list[bool]]:
    if len(previous) != 20 or len(current) != 20 or not math.isfinite(delta_seconds) or delta_seconds <= 0:
        return False, 0.0, 0, [0.0] * 20, [False] * 20
    rates = [0.0] * 20
    valid = [False] * 20
    squared_sum = 0.0
    denominator = 0
    for channel, (previous_value, current_value) in enumerate(zip(previous, current)):
        difference = float32(float(current_value) - float(previous_value))
        rate = difference / delta_seconds
        rate_channel = float32(rate)
        if not math.isfinite(rate) or not math.isfinite(rate_channel):
            continue
        rates[channel] = rate_channel
        valid[channel] = True
        squared_sum += rate * rate
        denominator += 1
    if denominator == 0:
        return False, 0.0, 0, rates, valid
    return True, float32(math.sqrt(squared_sum / denominator)), denominator, rates, valid


def control_jitter_proxy(
    previous_rates: list[float],
    previous_valid: list[bool],
    previous_delta: float,
    current_rates: list[float],
    current_valid: list[bool],
    current_delta: float,
) -> tuple[bool, float, int]:
    midpoint_interval = previous_delta + current_delta
    if not math.isfinite(midpoint_interval) or midpoint_interval <= 0:
        return False, 0.0, 0
    squared_sum = 0.0
    denominator = 0
    for index in range(20):
        if not previous_valid[index] or not current_valid[index]:
            continue
        difference = float32(current_rates[index] - previous_rates[index])
        if not math.isfinite(difference):
            continue
        acceleration = 2.0 * difference / midpoint_interval
        if not math.isfinite(acceleration):
            continue
        squared_sum += acceleration * acceleration
        denominator += 1
    if denominator == 0:
        return False, 0.0, 0
    return True, float32(math.sqrt(squared_sum / denominator)), denominator


def compare_control_metric(
    sample: dict[str, Any],
    valid_field: str,
    denominator_field: str,
    value_field: str,
    computed_valid: bool,
    computed_denominator: int,
    computed_value: float,
    tolerance: float,
) -> tuple[bool, float]:
    recorded_value = float(sample[value_field])
    difference = abs(computed_value - recorded_value)
    matches = (
        bool(sample[valid_field]) == computed_valid
        and int(sample[denominator_field]) == computed_denominator
        and difference <= tolerance
    )
    return matches, difference


def route_baseline_available(metadata: dict[str, Any]) -> bool:
    return (
        bool(metadata.get("baselineRouteAvailable"))
        and "baselineRouteSource" in metadata
        and "baselineRouteSourceId" in metadata
        and "baselineRouteEpoch" in metadata
        and "baselineRouteRevision" in metadata
    )


def route_is_baseline(sample: dict[str, Any], metadata: dict[str, Any]) -> bool:
    return (
        bool(sample.get("routed"))
        and sample.get("source") == metadata.get("baselineRouteSource")
        and (sample.get("sourceId") or "") == (metadata.get("baselineRouteSourceId") or "")
        and int(sample.get("epoch", -1)) == int(metadata.get("baselineRouteEpoch", -2))
        and int(sample.get("revision", -1)) == int(metadata.get("baselineRouteRevision", -2))
        and int(sample.get("routedEpoch", -1)) == int(sample.get("epoch", -2))
        and int(sample.get("routedRevision", -1)) == int(sample.get("revision", -2))
    )


def target_route_advanced(sample: dict[str, Any], metadata: dict[str, Any]) -> bool:
    return (
        bool(sample.get("routed"))
        and sample.get("source") in {"Manual", "Replay"}
        and sample.get("source") == metadata.get("baselineRouteSource")
        and (sample.get("sourceId") or "") == (metadata.get("baselineRouteSourceId") or "")
        and int(sample.get("epoch", -1)) == int(metadata.get("baselineRouteEpoch", -2))
        and int(sample.get("routedEpoch", -1)) == int(sample.get("epoch", -2))
        and int(sample.get("routedRevision", -1)) == int(sample.get("revision", -2))
        and int(sample.get("revision", -1)) > int(metadata.get("baselineRouteRevision", -2))
    )


def recompute(trace_path: Path, integrity_path: Path) -> dict[str, Any]:
    integrity = json.loads(integrity_path.read_text(encoding="utf-8"))
    archive_sha = sha256_file(trace_path)
    failures: list[str] = []
    if archive_sha != integrity.get("archiveSha256"):
        failures.append("compressed archive SHA256 differs from integrity receipt")
    if trace_path.stat().st_size != integrity.get("archiveBytes"):
        failures.append("compressed archive byte count differs from integrity receipt")

    with gzip.open(trace_path, "rb") as stream:
        uncompressed = stream.read()
    uncompressed_sha = hashlib.sha256(uncompressed).hexdigest()
    if uncompressed_sha != integrity.get("uncompressedJsonSha256"):
        failures.append("decompressed JSON SHA256 differs from integrity receipt")
    if len(uncompressed) != integrity.get("uncompressedJsonBytes"):
        failures.append("decompressed JSON byte count differs from integrity receipt")

    document = json.loads(uncompressed)
    if document.get("schema") not in {
        "neuralife.anatomical-hand.motion-trace.v1",
        "neuralife.anatomical-hand.motion-trace.v2",
    }:
        failures.append("trace schema is not a supported Neuralife motion trace version")
    frames = document.get("frames")
    if not isinstance(frames, list) or not frames:
        raise ValueError("trace has no frames")
    if len(frames) != integrity.get("frameCount"):
        failures.append("frame count differs from integrity receipt")

    metadata_by_side = {entry["side"].lower(): entry for entry in document["sides"]}
    summaries: dict[str, Any] = {}
    max_numeric_error = 0.0
    row_mismatch_count = 0
    baseline_metric_mismatch_count = 0
    not_recomputed_metrics: set[str] = set()
    recomputed_metric_names = {
        "nonTargetBonePositionDisplacementRmsUnityUnits",
        "controlErrorRmsNormalized",
        "controlSlewRateRmsNormalizedPerSecond",
        "controlJitterRmsNormalizedPerSecond",
        "controlJitterProxyRmsNormalizedPerSecond2",
        "controlErrorByChannel20",
    }
    tolerance = 1e-6
    control_metric_fields = {
        "controlError": ("controlErrorValid", "controlErrorDenominator", "controlErrorRmsNormalized", 1e-6),
        "controlSlewRate": ("controlSlewRateValid", "controlSlewRateDenominator", "controlSlewRateRmsNormalizedPerSecond", 1e-5),
        "legacyControlJitterRate": ("controlJitterValid", "controlJitterDenominator", "controlJitterRmsNormalizedPerSecond", 1e-5),
        "controlJitterProxy": ("controlJitterProxyValid", "controlJitterProxyDenominator", "controlJitterProxyRmsNormalizedPerSecond2", 1e-3),
    }
    control_metric_mismatch_count = 0
    targeted_side_name = str(document.get("targetedSide", "Left")).lower()
    target_metadata = metadata_by_side.get(targeted_side_name, {})
    target_baseline_rotations = target_metadata.get("baselineBoneLocalRotationsXyzw", [])
    target_baseline_rotations_available = (
        bool(target_metadata.get("baselineBoneLocalRotationsAvailable"))
        and len(target_baseline_rotations) == int(target_metadata.get("boneCount", 0)) * 4
    )
    target_route_baseline_available = route_baseline_available(target_metadata)

    for side_name in ("left", "right"):
        metadata = metadata_by_side[side_name]
        paths = metadata["bonePaths"]
        bone_count = int(metadata["boneCount"])
        if len(paths) != bone_count:
            failures.append(f"{side_name}: bone path count differs from boneCount")
        target_paths = set(metadata["targetBonePaths"])
        missing_target_paths = target_paths.difference(paths)
        if missing_target_paths:
            failures.append(
                f"{side_name}: {len(missing_target_paths)} target bone paths are absent from bonePaths"
            )
        excluded_indices = {
            index for index, bone_path in enumerate(paths)
            if bone_path in target_paths
        }
        baseline = metadata["baselineBoneWristLocalPositionsUnityUnits"]
        baseline_valid = metadata["baselineBoneWristLocalPositionValid"]
        baseline_rotations = metadata.get("baselineBoneLocalRotationsXyzw", [])
        baseline_rotations_available = (
            bool(metadata.get("baselineBoneLocalRotationsAvailable"))
            and len(baseline_rotations) == bone_count * 4
        )
        baseline_controls = metadata.get("baselineAppliedControls20", [])
        baseline_controls_available = (
            bool(metadata.get("baselineAppliedControls20Available"))
            and len(baseline_controls) == 20
        )
        baseline_route_is_available = route_baseline_available(metadata)
        if len(baseline_valid) != bone_count:
            failures.append(f"{side_name}: baseline validity count differs from boneCount")
        rows: list[dict[str, Any]] = []
        side_mismatch_count = 0
        side_control_metrics = {
            name: {"rowsCompared": 0, "mismatchCount": 0, "maxAbsoluteDifference": 0.0}
            for name in (*control_metric_fields, "controlErrorByChannel20")
        }
        side_baseline_metrics = {
            name: {"rowsCompared": 0, "mismatchCount": 0, "maxAbsoluteDifference": 0.0}
            for name in (
                "targetBoneRotationDeltaRmsDeg",
                "nonTargetBoneRotationDeltaRmsDeg",
                "oppositeHandControlDeviationRmsNormalized",
                "oppositeHandBoneCrossTalkRotationRmsDeg",
            )
        }
        if not baseline_rotations_available:
            not_recomputed_metrics.update((
                "targetBoneRotationDeltaRmsDeg",
                "nonTargetBoneRotationDeltaRmsDeg",
            ))
        else:
            recomputed_metric_names.update((
                "targetBoneRotationDeltaRmsDeg",
                "nonTargetBoneRotationDeltaRmsDeg",
            ))
        if side_name != targeted_side_name and not baseline_controls_available:
            not_recomputed_metrics.add("oppositeHandControlDeviationRmsNormalized")
        elif side_name != targeted_side_name:
            recomputed_metric_names.add("oppositeHandControlDeviationRmsNormalized")
        if not (baseline_route_is_available and baseline_rotations_available and
                target_route_baseline_available and target_baseline_rotations_available):
            not_recomputed_metrics.add("oppositeHandBoneCrossTalkRotationRmsDeg")
        else:
            recomputed_metric_names.add("oppositeHandBoneCrossTalkRotationRmsDeg")
        previous_sample: dict[str, Any] | None = None
        previous_observed_time: float | None = None
        previous_rate_available = False
        previous_rates = [0.0] * 20
        previous_rate_valid = [False] * 20
        previous_rate_delta = 0.0
        for frame in frames:
            sample = frame[side_name]
            computed_rms, computed_denominator = position_displacement_rms(
                baseline,
                baseline_valid,
                sample["boneWristLocalPositionsUnityUnits"],
                sample["boneWristLocalPositionValid"],
                excluded_indices,
            )
            recorded_rms = float(sample["nonTargetBonePositionDisplacementRmsUnityUnits"])
            recorded_denominator = int(sample["nonTargetBonePositionDisplacementDenominator"])
            recorded_valid = bool(sample["nonTargetBonePositionDisplacementValid"])
            numeric_error = abs(computed_rms - recorded_rms)
            max_numeric_error = max(max_numeric_error, numeric_error)
            matches = (
                recorded_denominator == computed_denominator
                and recorded_valid == (computed_denominator > 0)
                and numeric_error <= tolerance
            )
            if not matches:
                row_mismatch_count += 1
                side_mismatch_count += 1
                if len(failures) < 24:
                    failures.append(
                        f"{side_name} frame {frame.get('frameIndex')}: "
                        f"recomputed ({computed_rms:.12g}, n={computed_denominator}) "
                        f"vs recorded ({recorded_rms:.12g}, n={recorded_denominator})"
                    )

            routed = bool(sample["routed"])
            applied = sample["appliedControls20"]
            composed = sample["composedControls20"]
            if routed:
                error_valid, error_rms, error_denominator = control_error_rms(composed, applied)
            else:
                error_valid, error_rms, error_denominator = False, 0.0, 0

            observed_time = float(frame["observedRealtimeS"])
            delta_seconds = (
                observed_time - previous_observed_time
                if previous_observed_time is not None else 0.0
            )
            same_source_epoch = (
                routed and previous_sample is not None
                and bool(previous_sample["routed"])
                and int(sample["epoch"]) == int(previous_sample["epoch"])
                and sample["source"] == previous_sample["source"]
                and (sample.get("sourceId") or "") == (previous_sample.get("sourceId") or "")
            )
            if same_source_epoch:
                rate_valid, rate_rms, rate_denominator, current_rates, current_rate_valid = control_rate(
                    previous_sample["appliedControls20"], applied, delta_seconds
                )
            else:
                rate_valid, rate_rms, rate_denominator = False, 0.0, 0
                current_rates, current_rate_valid = [0.0] * 20, [False] * 20

            if rate_valid and previous_rate_available:
                jitter_valid, jitter_rms, jitter_denominator = control_jitter_proxy(
                    previous_rates, previous_rate_valid, previous_rate_delta,
                    current_rates, current_rate_valid, delta_seconds,
                )
            else:
                jitter_valid, jitter_rms, jitter_denominator = False, 0.0, 0

            computed_control_metrics = {
                "controlError": (error_valid, error_denominator, error_rms),
                "controlSlewRate": (rate_valid, rate_denominator, rate_rms),
                "legacyControlJitterRate": (rate_valid, rate_denominator, rate_rms),
                "controlJitterProxy": (jitter_valid, jitter_denominator, jitter_rms),
            }
            for metric_name, computed in computed_control_metrics.items():
                valid_field, denominator_field, value_field, base_tolerance = control_metric_fields[metric_name]
                allowed_error = max(base_tolerance, abs(computed[2]) * 1e-6)
                metric_matches, absolute_difference = compare_control_metric(
                    sample, valid_field, denominator_field, value_field,
                    computed[0], computed[1], computed[2], allowed_error,
                )
                metric_summary = side_control_metrics[metric_name]
                metric_summary["rowsCompared"] += 1
                metric_summary["maxAbsoluteDifference"] = max(
                    metric_summary["maxAbsoluteDifference"], absolute_difference
                )
                if not metric_matches:
                    metric_summary["mismatchCount"] += 1
                    control_metric_mismatch_count += 1
                    if len(failures) < 24:
                        failures.append(
                            f"{side_name} frame {frame.get('frameIndex')} {metric_name}: "
                            f"recomputed ({computed[2]:.12g}, n={computed[1]}, valid={computed[0]}) "
                            f"vs recorded ({sample[value_field]:.12g}, n={sample[denominator_field]}, valid={sample[valid_field]})"
                        )

            recorded_channel_errors = sample.get("controlErrorByChannel20", [])
            computed_channel_errors = (
                control_error_by_channel(composed, applied)
                if routed else [0.0] * 20
            )
            vector_difference = (
                max((abs(float(a) - float(b)) for a, b in zip(
                    computed_channel_errors, recorded_channel_errors)), default=0.0)
                if len(recorded_channel_errors) == 20 else math.inf
            )
            vector_matches = (
                len(computed_channel_errors) == len(recorded_channel_errors) == 20
                and vector_difference <= 1e-6
            )
            vector_summary = side_control_metrics["controlErrorByChannel20"]
            vector_summary["rowsCompared"] += 1
            vector_summary["maxAbsoluteDifference"] = max(
                vector_summary["maxAbsoluteDifference"], vector_difference
            )
            if not vector_matches:
                vector_summary["mismatchCount"] += 1
                control_metric_mismatch_count += 1
                if len(failures) < 24:
                    failures.append(
                        f"{side_name} frame {frame.get('frameIndex')} controlErrorByChannel20: "
                        f"maximum absolute vector difference {vector_difference:.12g}"
                    )

            if baseline_rotations_available:
                computed_rotations = {
                    "targetBoneRotationDeltaRmsDeg": local_rotation_rms(
                        baseline_rotations, sample["boneLocalRotationsXyzw"],
                        paths, target_paths, True,
                    ),
                    "nonTargetBoneRotationDeltaRmsDeg": local_rotation_rms(
                        baseline_rotations, sample["boneLocalRotationsXyzw"],
                        paths, target_paths, False,
                    ),
                }
                rotation_fields = {
                    "targetBoneRotationDeltaRmsDeg": (
                        "targetBoneRotationValid", "targetBoneRotationDenominator",
                        "targetBoneRotationDeltaRmsDeg",
                    ),
                    "nonTargetBoneRotationDeltaRmsDeg": (
                        "nonTargetBoneRotationValid", "nonTargetBoneRotationDenominator",
                        "nonTargetBoneRotationDeltaRmsDeg",
                    ),
                }
                for metric_name, computed in computed_rotations.items():
                    valid_field, denominator_field, value_field = rotation_fields[metric_name]
                    matches, difference = compare_control_metric(
                        sample, valid_field, denominator_field, value_field,
                        computed[0], computed[2], computed[1], 1e-3,
                    )
                    metric_summary = side_baseline_metrics[metric_name]
                    metric_summary["rowsCompared"] += 1
                    metric_summary["maxAbsoluteDifference"] = max(
                        metric_summary["maxAbsoluteDifference"], difference
                    )
                    if not matches:
                        metric_summary["mismatchCount"] += 1
                        baseline_metric_mismatch_count += 1
                        if len(failures) < 24:
                            failures.append(
                                f"{side_name} frame {frame.get('frameIndex')} {metric_name}: "
                                f"recomputed ({computed[1]:.12g}, n={computed[2]}, valid={computed[0]}) "
                                f"vs recorded ({sample[value_field]:.12g}, n={sample[denominator_field]}, valid={sample[valid_field]})"
                            )

            if side_name == targeted_side_name:
                computed_deviation = (False, 0.0, 0)
            elif baseline_controls_available:
                computed_deviation = control_error_rms(baseline_controls, applied)
            else:
                computed_deviation = None
            if computed_deviation is not None:
                matches, difference = compare_control_metric(
                    sample,
                    "oppositeHandControlDeviationValid",
                    "oppositeHandControlDeviationDenominator",
                    "oppositeHandControlDeviationRmsNormalized",
                    computed_deviation[0], computed_deviation[2], computed_deviation[1], 1e-6,
                )
                metric_summary = side_baseline_metrics[
                    "oppositeHandControlDeviationRmsNormalized"
                ]
                metric_summary["rowsCompared"] += 1
                metric_summary["maxAbsoluteDifference"] = max(
                    metric_summary["maxAbsoluteDifference"], difference
                )
                if not matches:
                    metric_summary["mismatchCount"] += 1
                    baseline_metric_mismatch_count += 1
                    if len(failures) < 24:
                        failures.append(
                            f"{side_name} frame {frame.get('frameIndex')} oppositeHandControlDeviation: "
                            f"recomputed ({computed_deviation[1]:.12g}, n={computed_deviation[2]}, valid={computed_deviation[0]}) "
                            f"vs recorded ({sample['oppositeHandControlDeviationRmsNormalized']:.12g}, "
                            f"n={sample['oppositeHandControlDeviationDenominator']}, "
                            f"valid={sample['oppositeHandControlDeviationValid']})"
                        )

            cross_talk_inputs_available = (
                baseline_route_is_available and baseline_rotations_available
                and target_route_baseline_available and target_baseline_rotations_available
            )
            if cross_talk_inputs_available:
                if side_name == targeted_side_name:
                    computed_cross_talk = (False, 0.0, 0)
                else:
                    target_sample = frame[targeted_side_name]
                    cross_talk_paths = set(metadata.get("bilateralCrossTalkBonePaths", []))
                    opposite_stayed = route_is_baseline(sample, metadata)
                    target_advanced = target_route_advanced(target_sample, target_metadata)
                    if opposite_stayed and target_advanced:
                        computed_cross_talk = local_rotation_rms(
                            baseline_rotations, sample["boneLocalRotationsXyzw"],
                            paths, cross_talk_paths, True,
                        )
                    else:
                        computed_cross_talk = (False, 0.0, 0)
                matches, difference = compare_control_metric(
                    sample,
                    "oppositeHandBoneCrossTalkValid",
                    "oppositeHandBoneCrossTalkDenominator",
                    "oppositeHandBoneCrossTalkRotationRmsDeg",
                    computed_cross_talk[0], computed_cross_talk[2], computed_cross_talk[1], 1e-3,
                )
                metric_summary = side_baseline_metrics[
                    "oppositeHandBoneCrossTalkRotationRmsDeg"
                ]
                metric_summary["rowsCompared"] += 1
                metric_summary["maxAbsoluteDifference"] = max(
                    metric_summary["maxAbsoluteDifference"], difference
                )
                if not matches:
                    metric_summary["mismatchCount"] += 1
                    baseline_metric_mismatch_count += 1
                    if len(failures) < 24:
                        failures.append(
                            f"{side_name} frame {frame.get('frameIndex')} oppositeHandBoneCrossTalk: "
                            f"recomputed ({computed_cross_talk[1]:.12g}, n={computed_cross_talk[2]}, valid={computed_cross_talk[0]}) "
                            f"vs recorded ({sample['oppositeHandBoneCrossTalkRotationRmsDeg']:.12g}, "
                            f"n={sample['oppositeHandBoneCrossTalkDenominator']}, "
                            f"valid={sample['oppositeHandBoneCrossTalkValid']})"
                        )

            if rate_valid:
                previous_rates = current_rates
                previous_rate_valid = current_rate_valid
                previous_rate_delta = delta_seconds
                previous_rate_available = True
            else:
                previous_rates = [0.0] * 20
                previous_rate_valid = [False] * 20
                previous_rate_delta = 0.0
                previous_rate_available = False
            previous_sample = sample
            previous_observed_time = observed_time

            rows.append({
                "frameIndex": int(frame["frameIndex"]),
                "rmsUnityUnits": computed_rms,
                "denominator": computed_denominator,
            })

        peak = max(rows, key=lambda row: row["rmsUnityUnits"])
        last = rows[-1]
        integrity_side = integrity[side_name]
        receipt_matches_last = (
            last["denominator"] == integrity_side["nonTargetDenominator"]
            and abs(last["rmsUnityUnits"] - integrity_side[
                "nonTargetPositionDisplacementRmsUnityUnits"
            ]) <= tolerance
        )
        summaries[side_name] = {
            "boneCount": bone_count,
            "baselineAppliedControls20Available": baseline_controls_available,
            "baselineBoneLocalRotationsAvailable": baseline_rotations_available,
            "baselineRouteAvailable": baseline_route_is_available,
            "targetBoneCountExcluded": len(excluded_indices),
            "nonTargetDenominatorLastFrame": last["denominator"],
            "nonTargetRmsLastFrameUnityUnits": last["rmsUnityUnits"],
            "nonTargetRmsPeakFrameIndex": peak["frameIndex"],
            "nonTargetRmsPeakUnityUnits": peak["rmsUnityUnits"],
            "integrityReceiptMatchesLastFrame": receipt_matches_last,
            "perFrameMetricMismatchCount": side_mismatch_count,
            "allFrameRowsMatch": side_mismatch_count == 0,
            "controlMetrics": side_control_metrics,
            "baselineMetrics": side_baseline_metrics,
        }

    for frame in frames:
        for side_name in ("left", "right"):
            sample = frame[side_name]
            if sample.get("wristPoseErrorAvailable"):
                not_recomputed_metrics.add("wristPoseErrorMagnitudeM/wristRotationErrorDeg")
            if sample.get("manualSynergyOutputErrorValid"):
                not_recomputed_metrics.add("manualSynergyOutputErrorRmsNormalized")
            if sample.get("trackedJointValidity26Available"):
                not_recomputed_metrics.add("trackedJointValidityRatio")
            if sample.get("trackingRecoveryMetricAvailable"):
                not_recomputed_metrics.add("trackingRecoveryDurationObservedS")
            if sample.get("fingertipTargetsAvailable") or sample.get("ikResultAvailable"):
                not_recomputed_metrics.add("fingertipSolverAndActualResiduals")
    if document.get("replayTimingSamples"):
        not_recomputed_metrics.update((
            "replayTimingSamples.submissionLatenessS",
            "replayTimingSamples.bilateralRouteLatenessS",
        ))

    if row_mismatch_count:
        failures.append(f"{row_mismatch_count} per-frame metric rows failed recomputation")
    if control_metric_mismatch_count:
        failures.append(f"{control_metric_mismatch_count} control metric rows failed recomputation")
    if baseline_metric_mismatch_count:
        failures.append(f"{baseline_metric_mismatch_count} baseline-derived metric rows failed recomputation")
    return {
        "schema": "neuralife.a6.independent-motion-trace-recompute.v1",
        "traceFileName": trace_path.name,
        "archiveSha256": archive_sha,
        "uncompressedJsonSha256": uncompressed_sha,
        "frameCount": len(frames),
        "coordinateFrame": integrity.get("coordinateFrame"),
        "unit": integrity.get("unit"),
        "sourceScope": document.get("measurementLayer"),
        "metric": "sqrt(sum squared wrist-local bone-origin displacement / finite non-target denominator)",
        "rmsToleranceUnityUnits": tolerance,
        "maxPerFrameRmsDifferenceUnityUnits": max_numeric_error,
        "perFrameMetricMismatchCount": row_mismatch_count,
        "controlMetricMismatchCount": control_metric_mismatch_count,
        "baselineMetricMismatchCount": baseline_metric_mismatch_count,
        "sides": summaries,
        "independentMetricCoverage": {
            "recomputed": sorted(recomputed_metric_names),
            "notRecomputed": sorted(not_recomputed_metrics),
            "complete": not not_recomputed_metrics,
        },
        "failures": failures,
        "recomputationPassed": not failures,
    }


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("trace_gz", type=Path, help="compressed motion-trace JSON")
    parser.add_argument("--integrity", type=Path, help="integrity receipt (defaults beside trace)")
    parser.add_argument("--output", type=Path, help="output JSON (defaults beside trace)")
    args = parser.parse_args()
    integrity_path = args.integrity or args.trace_gz.with_name("motion-trace.integrity.json")
    output_path = args.output or args.trace_gz.with_name("motion-trace.independent-recompute.json")
    report = recompute(args.trace_gz, integrity_path)
    output_path.write_text(json.dumps(report, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    print(json.dumps(report, indent=2, sort_keys=True))
    return 0 if report["recomputationPassed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
