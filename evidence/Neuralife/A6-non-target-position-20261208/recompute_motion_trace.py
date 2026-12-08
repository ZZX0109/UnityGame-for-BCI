#!/usr/bin/env python3
"""Independently recompute motion-quality metrics from a bilateral trace."""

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
    if document.get("schema") != "neuralife.anatomical-hand.motion-trace.v1":
        failures.append("trace schema is not neuralife.anatomical-hand.motion-trace.v1")
    frames = document.get("frames")
    if not isinstance(frames, list) or not frames:
        raise ValueError("trace has no frames")
    if len(frames) != integrity.get("frameCount"):
        failures.append("frame count differs from integrity receipt")

    metadata_by_side = {entry["side"].lower(): entry for entry in document["sides"]}
    summaries: dict[str, Any] = {}
    max_numeric_error = 0.0
    row_mismatch_count = 0
    tolerance = 1e-6
    control_metric_fields = {
        "controlError": ("controlErrorValid", "controlErrorDenominator", "controlErrorRmsNormalized", 1e-6),
        "controlSlewRate": ("controlSlewRateValid", "controlSlewRateDenominator", "controlSlewRateRmsNormalizedPerSecond", 1e-5),
        "legacyControlJitterRate": ("controlJitterValid", "controlJitterDenominator", "controlJitterRmsNormalizedPerSecond", 1e-5),
        "controlJitterProxy": ("controlJitterProxyValid", "controlJitterProxyDenominator", "controlJitterProxyRmsNormalizedPerSecond2", 1e-3),
    }
    control_metric_mismatch_count = 0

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
        if len(baseline_valid) != bone_count:
            failures.append(f"{side_name}: baseline validity count differs from boneCount")
        rows: list[dict[str, Any]] = []
        side_mismatch_count = 0
        side_control_metrics = {
            name: {"rowsCompared": 0, "mismatchCount": 0, "maxAbsoluteDifference": 0.0}
            for name in control_metric_fields
        }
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
            "targetBoneCountExcluded": len(excluded_indices),
            "nonTargetDenominatorLastFrame": last["denominator"],
            "nonTargetRmsLastFrameUnityUnits": last["rmsUnityUnits"],
            "nonTargetRmsPeakFrameIndex": peak["frameIndex"],
            "nonTargetRmsPeakUnityUnits": peak["rmsUnityUnits"],
            "integrityReceiptMatchesLastFrame": receipt_matches_last,
            "perFrameMetricMismatchCount": side_mismatch_count,
            "allFrameRowsMatch": side_mismatch_count == 0,
            "controlMetrics": side_control_metrics,
        }

    if row_mismatch_count:
        failures.append(f"{row_mismatch_count} per-frame metric rows failed recomputation")
    if control_metric_mismatch_count:
        failures.append(f"{control_metric_mismatch_count} control metric rows failed recomputation")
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
        "sides": summaries,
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
