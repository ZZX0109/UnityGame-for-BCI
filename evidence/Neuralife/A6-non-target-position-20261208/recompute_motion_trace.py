#!/usr/bin/env python3
"""Independently recompute wrist-local non-target bone displacement from a trace."""

from __future__ import annotations

import argparse
import gzip
import hashlib
import json
import math
from pathlib import Path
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
        }

    if row_mismatch_count:
        failures.append(f"{row_mismatch_count} per-frame metric rows failed recomputation")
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
