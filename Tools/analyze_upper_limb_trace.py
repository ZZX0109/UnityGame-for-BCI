#!/usr/bin/env python3
"""Summarize Neuralife upper-limb NDJSON motion traces.

This tool reports software-model diagnostics only. It applies no clinical or
human-performance pass/fail thresholds and does not turn simulated samples into
measured device or participant data.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import math
import statistics
import sys
from collections import Counter, defaultdict
from pathlib import Path
from typing import Any, Iterable


PROVENANCE = {
    0: "Unknown", 1: "Preset", 2: "Simulated", 3: "Replay",
    4: "DeviceEstimate", 5: "SensorMeasured", 6: "KinematicInference",
    7: "Assistance",
}
SIDE_NAMES = {1: "left", 2: "right"}
POSITION_FIELDS = (
    ("shoulder", "shoulderPositionBodyM", "kinematicShoulderPositionBodyM"),
    ("elbow", "elbowPositionBodyM", "kinematicElbowPositionBodyM"),
    ("wrist", "wristPositionBodyM", "kinematicWristPositionBodyM"),
)
ROTATION_FIELDS = (
    ("shoulder", "shoulderRotationBody", "kinematicUpperArmRotationBody"),
    ("elbow", "elbowRotationBody", "kinematicForearmRotationBody"),
    ("wrist", "wristRotationBody", "kinematicWristRotationBody"),
)


def number(value: Any) -> float | None:
    if isinstance(value, bool) or not isinstance(value, (int, float)):
        return None
    result = float(value)
    return result if math.isfinite(result) else None


def vector(value: Any) -> tuple[float, float, float] | None:
    if not isinstance(value, dict):
        return None
    components = tuple(number(value.get(k)) for k in ("x", "y", "z"))
    return components if all(v is not None for v in components) else None  # type: ignore[return-value]


def quaternion(value: Any) -> tuple[float, float, float, float] | None:
    if not isinstance(value, dict):
        return None
    components = tuple(number(value.get(k)) for k in ("x", "y", "z", "w"))
    if not all(v is not None for v in components):
        return None
    q = components  # type: ignore[assignment]
    magnitude = math.sqrt(sum(v * v for v in q))
    if magnitude <= 1e-12:
        return None
    return tuple(v / magnitude for v in q)  # type: ignore[return-value]


def distance(a: tuple[float, ...], b: tuple[float, ...]) -> float:
    return math.sqrt(sum((x - y) ** 2 for x, y in zip(a, b)))


def quaternion_angle_deg(a: Any, b: Any) -> float | None:
    qa, qb = quaternion(a), quaternion(b)
    if qa is None or qb is None:
        return None
    dot = min(1.0, abs(sum(x * y for x, y in zip(qa, qb))))
    return math.degrees(2.0 * math.acos(dot))


def summarize(values: Iterable[float]) -> dict[str, float | int] | None:
    data = sorted(v for v in values if math.isfinite(v))
    if not data:
        return None

    def percentile(fraction: float) -> float:
        index = (len(data) - 1) * fraction
        low = int(index)
        high = min(low + 1, len(data) - 1)
        return data[low] + (data[high] - data[low]) * (index - low)

    return {
        "count": len(data), "min": data[0], "mean": statistics.fmean(data),
        "median": statistics.median(data), "p95": percentile(0.95),
        "max": data[-1], "rms": math.sqrt(statistics.fmean(v * v for v in data)),
        "stddev": statistics.pstdev(data),
    }


def project_elbow_radial(shoulder: tuple[float, ...], elbow: tuple[float, ...],
                         wrist: tuple[float, ...]) -> tuple[float, ...] | None:
    axis = tuple(w - s for s, w in zip(shoulder, wrist))
    axis_len = math.sqrt(sum(v * v for v in axis))
    if axis_len <= 1e-9:
        return None
    axis = tuple(v / axis_len for v in axis)
    bend = tuple(e - s for s, e in zip(shoulder, elbow))
    along = sum(v * a for v, a in zip(bend, axis))
    radial = tuple(v - along * a for v, a in zip(bend, axis))
    if math.sqrt(sum(v * v for v in radial)) <= 1e-9:
        return None
    return radial


def _valid_motion_frame(record: dict[str, Any]) -> tuple[bool, list[str]]:
    issues: list[str] = []
    if number(record.get("timestampS")) is None:
        issues.append("nonfinite_timestamp")
    if record.get("side") not in (1, 2):
        issues.append("invalid_side")
    if record.get("isValid") is False:
        issues.append("frame_marked_invalid")
    for _, actual, _ in POSITION_FIELDS:
        if vector(record.get(actual)) is None:
            issues.append("invalid_" + actual)
    for _, actual, _ in ROTATION_FIELDS:
        if quaternion(record.get(actual)) is None:
            issues.append("invalid_" + actual)
    return not issues, issues


def _side_metrics(frames: list[dict[str, Any]], singular_band_m: float) -> dict[str, Any]:
    result: dict[str, Any] = {
        "motionFrameCount": len(frames),
        "validMotionFrameCount": 0,
        "schemaVersions": dict(sorted(Counter(str(f.get("schemaVersion", "unknown")) for f in frames).items())),
        "provenanceCounts": {}, "sourceIdCounts": {}, "originalSourceIdCounts": {},
        "fkReferenceFrameCount": 0, "positionResidualM": {},
        "orientationResidualDeg": {}, "segmentLengthM": {},
        "segmentLengthDriftM": {}, "wristHandOffsetM": None,
        "wristHandRelativeAngleDeg": None, "targetErrors": {},
        "spatialTargetDistanceM": None, "timing": {}, "wristDynamics": {},
        "elbowBranch": {},
    }
    prov, sources, original_sources = Counter(), Counter(), Counter()
    valid: list[dict[str, Any]] = []
    invalid_reasons = Counter()
    for f in frames:
        p = f.get("provenance")
        if isinstance(p, int):
            prov[PROVENANCE.get(p, f"UnknownEnum({p})")] += 1
        if isinstance(f.get("sourceId"), str) and f["sourceId"]:
            sources[f["sourceId"]] += 1
        if isinstance(f.get("originalSourceId"), str) and f["originalSourceId"]:
            original_sources[f["originalSourceId"]] += 1
        ok, issues = _valid_motion_frame(f)
        if ok:
            valid.append(f)
        else:
            invalid_reasons.update(issues)
    result["validMotionFrameCount"] = len(valid)
    result["invalidSampleReasons"] = dict(sorted(invalid_reasons.items()))
    result["provenanceCounts"] = dict(sorted(prov.items()))
    result["sourceIdCounts"] = dict(sorted(sources.items()))
    result["originalSourceIdCounts"] = dict(sorted(original_sources.items()))

    position_errors: dict[str, list[float]] = defaultdict(list)
    orientation_errors: dict[str, list[float]] = defaultdict(list)
    lengths: dict[str, list[float]] = defaultdict(list)
    length_drifts: dict[str, list[float]] = defaultdict(list)
    connection_lengths: list[float] = []
    connection_angles: list[float] = []
    target_position_errors: list[float] = []
    target_orientation_errors: list[float] = []
    spatial_distances: list[float] = []
    branch_mismatch: list[int] = []
    branch_mismatch_transitions = 0
    prior_mismatch: bool | None = None

    for f in valid:
        if f.get("hasKinematicReferencePose") is True:
            result["fkReferenceFrameCount"] += 1
            for name, actual_key, expected_key in POSITION_FIELDS:
                a, e = vector(f.get(actual_key)), vector(f.get(expected_key))
                if a is not None and e is not None:
                    position_errors[name].append(distance(a, e))
            for name, actual_key, expected_key in ROTATION_FIELDS:
                angle = quaternion_angle_deg(f.get(actual_key), f.get(expected_key))
                if angle is not None:
                    orientation_errors[name].append(angle)

            shoulder = vector(f.get("shoulderPositionBodyM"))
            elbow = vector(f.get("elbowPositionBodyM"))
            wrist = vector(f.get("wristPositionBodyM"))
            fk_shoulder = vector(f.get("kinematicShoulderPositionBodyM"))
            fk_elbow = vector(f.get("kinematicElbowPositionBodyM"))
            fk_wrist = vector(f.get("kinematicWristPositionBodyM"))
            upper_cal = number(f.get("calibratedUpperArmLengthM"))
            fore_cal = number(f.get("calibratedForearmLengthM"))
            if shoulder and elbow:
                actual_len = distance(shoulder, elbow)
                lengths["upperArm"].append(actual_len)
                if upper_cal is not None:
                    length_drifts["upperArm"].append(actual_len - upper_cal)
            if elbow and wrist:
                actual_len = distance(elbow, wrist)
                lengths["forearm"].append(actual_len)
                if fore_cal is not None:
                    length_drifts["forearm"].append(actual_len - fore_cal)
            if fk_shoulder and fk_elbow and upper_cal is not None:
                lengths["fkUpperArm"].append(distance(fk_shoulder, fk_elbow))
                length_drifts["fkUpperArm"].append(distance(fk_shoulder, fk_elbow) - upper_cal)
            if fk_elbow and fk_wrist and fore_cal is not None:
                lengths["fkForearm"].append(distance(fk_elbow, fk_wrist))
                length_drifts["fkForearm"].append(distance(fk_elbow, fk_wrist) - fore_cal)

            actual_radial = project_elbow_radial(shoulder, elbow, wrist) if shoulder and elbow and wrist else None
            fk_radial = project_elbow_radial(fk_shoulder, fk_elbow, fk_wrist) if fk_shoulder and fk_elbow and fk_wrist else None
            if actual_radial is not None and fk_radial is not None:
                bend_len = math.sqrt(sum(v * v for v in actual_radial))
                fk_bend_len = math.sqrt(sum(v * v for v in fk_radial))
                if min(bend_len, fk_bend_len) < singular_band_m:
                    prior_mismatch = None
                else:
                    mismatch = sum(a * b for a, b in zip(actual_radial, fk_radial)) < 0.0
                    branch_mismatch.append(int(mismatch))
                    if prior_mismatch is not None and mismatch != prior_mismatch:
                        branch_mismatch_transitions += 1
                    prior_mismatch = mismatch
            else:
                prior_mismatch = None
        else:
            prior_mismatch = None

        wrist = vector(f.get("wristPositionBodyM"))
        hand = vector(f.get("handPositionBodyM"))
        if wrist and hand:
            connection_lengths.append(distance(wrist, hand))
        angle = quaternion_angle_deg(f.get("wristRotationBody"), f.get("handRotationBody"))
        if angle is not None:
            connection_angles.append(angle)

        if f.get("hasEndEffectorTarget") is True:
            target = vector(f.get("requestedWristBodyM"))
            if target and wrist:
                target_position_errors.append(distance(target, wrist))
            target_angle = quaternion_angle_deg(f.get("requestedWristRotationBody"), f.get("wristRotationBody"))
            if target_angle is not None:
                target_orientation_errors.append(target_angle)
        if f.get("hasSpatialTarget") is True:
            target_dist = number(f.get("spatialTargetDistanceM"))
            if target_dist is not None:
                spatial_distances.append(target_dist)

    result["positionResidualM"] = {k: summarize(v) for k, v in position_errors.items()}
    result["orientationResidualDeg"] = {k: summarize(v) for k, v in orientation_errors.items()}
    result["segmentLengthM"] = {k: summarize(v) for k, v in lengths.items()}
    result["segmentLengthDriftM"] = {k: summarize(v) for k, v in length_drifts.items()}
    result["wristHandOffsetM"] = summarize(connection_lengths)
    result["wristHandRelativeAngleDeg"] = summarize(connection_angles)
    result["targetErrors"] = {
        "requestedWristPositionToActualWristM": summarize(target_position_errors),
        "requestedWristOrientationToActualWristDeg": summarize(target_orientation_errors),
    }
    result["spatialTargetDistanceM"] = summarize(spatial_distances)
    mismatch_count = sum(branch_mismatch)
    result["elbowBranch"] = {
        "definition": "Project elbow radial from shoulder-wrist axis; mismatch means actual and FK radial vectors have negative dot product.",
        "singularBandM": singular_band_m,
        "evaluatedSampleCount": len(branch_mismatch),
        "singularOrUnavailableSampleCount": max(0, result["fkReferenceFrameCount"] - len(branch_mismatch)),
        "actualVsFkMismatchSampleCount": mismatch_count,
        "actualVsFkMismatchFraction": (mismatch_count / len(branch_mismatch)) if branch_mismatch else None,
        "mismatchStateTransitionCount": branch_mismatch_transitions,
        "interpretation": "Diagnostic branch disagreement; state transitions are potential flip indicators, not verified anatomical flips.",
    }

    # Keep file order for detecting nonmonotonic timestamps; calculate rates only
    # across positive intervals in the same epoch.
    intervals, interval_jitter, linear_speed, linear_accel = [], [], [], []
    angular_speed, angular_accel = [], []
    previous = None
    previous_velocity = None
    previous_angular_velocity = None
    previous_mid_time = None
    nonmonotonic = 0
    for f in valid:
        t = number(f.get("timestampS"))
        pos = vector(f.get("wristPositionBodyM"))
        rot = quaternion(f.get("wristRotationBody"))
        if t is None or pos is None or rot is None:
            continue
        if previous is not None and f.get("epoch") == previous.get("epoch"):
            dt = t - previous["_t"]
            if dt <= 0:
                nonmonotonic += 1
            else:
                intervals.append(dt)
                pv = vector(previous.get("wristPositionBodyM"))
                pr = quaternion(previous.get("wristRotationBody"))
                if pv is not None and pr is not None:
                    velocity = tuple((p - q) / dt for p, q in zip(pos, pv))
                    speed = math.sqrt(sum(v * v for v in velocity))
                    linear_speed.append(speed)
                    angle = quaternion_angle_deg(f.get("wristRotationBody"), previous.get("wristRotationBody"))
                    omega = angle / dt if angle is not None else None
                    if previous_velocity is not None and previous_mid_time is not None:
                        accel_dt = (t + previous["_t"]) * 0.5 - previous_mid_time
                        if accel_dt > 0:
                            accel = tuple((v - old) / accel_dt for v, old in zip(velocity, previous_velocity))
                            linear_accel.append(math.sqrt(sum(v * v for v in accel)))
                            if omega is not None and previous_angular_velocity is not None:
                                angular_accel.append(abs(omega - previous_angular_velocity) / accel_dt)
                    if omega is not None:
                        angular_speed.append(omega)
                        previous_angular_velocity = omega
                    else:
                        previous_angular_velocity = None
                    previous_velocity = velocity
                    previous_mid_time = (t + previous["_t"]) * 0.5
        previous = dict(f)
        previous["_t"] = t
    median_dt = statistics.median(intervals) if intervals else None
    if median_dt is not None:
        interval_jitter = [abs(dt - median_dt) for dt in intervals]
    result["timing"] = {
        "positiveIntervalCount": len(intervals), "nonmonotonicOrDuplicateIntervalCount": nonmonotonic,
        "intervalS": summarize(intervals), "absoluteDeviationFromMedianIntervalS": summarize(interval_jitter),
        "intervalCv": (statistics.pstdev(intervals) / statistics.fmean(intervals)) if intervals and statistics.fmean(intervals) else None,
    }
    result["wristDynamics"] = {
        "linearSpeedMPerS": summarize(linear_speed),
        "linearAccelerationMPerS2": summarize(linear_accel),
        "angularSpeedDegPerS": summarize(angular_speed),
        "angularAccelerationDegPerS2": summarize(angular_accel),
    }
    return result


def _input_change_degrees(a: Any, b: Any) -> float | None:
    if not isinstance(a, dict) or not isinstance(b, dict):
        return None
    values = []
    for key in set(a) | set(b):
        x, y = number(a.get(key, 0.0)), number(b.get(key, 0.0))
        if x is None or y is None:
            return None
        values.append((x - y) ** 2)
    return math.sqrt(sum(values)) if values else 0.0


def _nearest_frame(frames: list[dict[str, Any]], timestamp: float) -> dict[str, Any] | None:
    return min(frames, key=lambda f: abs(float(f["timestampS"]) - timestamp)) if frames else None


def _opposite_side_motion(frames_by_side: dict[int, list[dict[str, Any]]]) -> dict[str, Any]:
    output: dict[str, Any] = {}
    for source_side, other_side in ((1, 2), (2, 1)):
        source = frames_by_side.get(source_side, [])
        other = frames_by_side.get(other_side, [])
        movements, timing_offsets, source_changes = [], [], 0
        for prior, current in zip(source, source[1:]):
            change = _input_change_degrees(prior.get("userInputAngles"), current.get("userInputAngles"))
            if change is None or change <= 0.01:
                continue
            source_changes += 1
            t0, t1 = number(prior.get("timestampS")), number(current.get("timestampS"))
            if t0 is None or t1 is None:
                continue
            before, after = _nearest_frame(other, t0), _nearest_frame(other, t1)
            if before is None or after is None or before is after:
                continue
            p0, p1 = vector(before.get("elbowPositionBodyM")), vector(after.get("elbowPositionBodyM"))
            w0, w1 = vector(before.get("wristPositionBodyM")), vector(after.get("wristPositionBodyM"))
            angle_e = quaternion_angle_deg(before.get("elbowRotationBody"), after.get("elbowRotationBody"))
            angle_w = quaternion_angle_deg(before.get("wristRotationBody"), after.get("wristRotationBody"))
            if p0 and p1 and w0 and w1:
                movements.append({
                    "elbowDisplacementM": distance(p0, p1), "wristDisplacementM": distance(w0, w1),
                    "elbowRotationChangeDeg": angle_e, "wristRotationChangeDeg": angle_w,
                })
                timing_offsets.extend((abs(float(before["timestampS"]) - t0), abs(float(after["timestampS"]) - t1)))
        output[SIDE_NAMES[source_side]] = {
            "sourceInputChangeCount": source_changes,
            "pairedIntervalCount": len(movements),
            "observedOppositeElbowDisplacementM": summarize(m["elbowDisplacementM"] for m in movements),
            "observedOppositeWristDisplacementM": summarize(m["wristDisplacementM"] for m in movements),
            "observedOppositeElbowRotationChangeDeg": summarize(m["elbowRotationChangeDeg"] for m in movements if m["elbowRotationChangeDeg"] is not None),
            "observedOppositeWristRotationChangeDeg": summarize(m["wristRotationChangeDeg"] for m in movements if m["wristRotationChangeDeg"] is not None),
            "nearestSampleOffsetS": summarize(timing_offsets),
            "interpretation": "Coincident opposite-side displacement near a source-side userInputAngles change; this does not by itself establish unintended coupling.",
        }
    return output


def _event_metrics(events: list[dict[str, Any]]) -> dict[str, Any]:
    pending: dict[int, list[float]] = defaultdict(list)
    rejected, recovered, latencies = Counter(), Counter(), defaultdict(list)
    unmatched_recoveries = Counter()
    invalid_event_times = 0
    for event in sorted(events, key=lambda e: number(e.get("timestampS")) if number(e.get("timestampS")) is not None else float("inf")):
        kind = event.get("eventKind")
        if isinstance(kind, str):
            kind = {"InputRejected": 2, "InputRecovered": 3}.get(kind, kind)
        side = event.get("side") if event.get("side") in (0, 1, 2) else 0
        t = number(event.get("timestampS"))
        if t is None:
            invalid_event_times += 1
            continue
        if kind == 2:
            rejected[side] += 1
            pending[side].append(t)
        elif kind == 3:
            recovered[side] += 1
            if pending[side]:
                latency = t - pending[side].pop(0)
                if latency >= 0:
                    latencies[side].append(latency)
            else:
                unmatched_recoveries[side] += 1
    sides = set(rejected) | set(recovered) | set(pending) | set(unmatched_recoveries)
    names = {0: "unspecified", 1: "left", 2: "right"}
    return {
        "eventCount": len(events), "invalidEventTimestampCount": invalid_event_times,
        "bySide": {
            names[s]: {
                "inputRejectedCount": rejected[s], "inputRecoveredCount": recovered[s],
                "recoveryLatencyS": summarize(latencies[s]),
                "unmatchedRejectionCount": len(pending[s]), "unmatchedRecoveryCount": unmatched_recoveries[s],
            } for s in sorted(sides)
        },
    }


def analyze_records(records: list[dict[str, Any]], *, trace_sha256: str | None = None,
                    source_commit: str | None = None, malformed_lines: list[dict[str, Any]] | None = None,
                    singular_band_m: float = 0.005) -> dict[str, Any]:
    frames_by_side: dict[int, list[dict[str, Any]]] = {1: [], 2: []}
    events, unknown_records = [], Counter()
    invalid_samples = Counter()
    all_frames = 0
    for index, record in enumerate(records, 1):
        if not isinstance(record, dict):
            unknown_records["non_object"] += 1
            continue
        record_type = record.get("recordType")
        if record_type == "upper_limb_motion_frame":
            all_frames += 1
            side = record.get("side")
            ok, issues = _valid_motion_frame(record)
            if not ok:
                invalid_samples.update(issues)
            if side in (1, 2):
                copy = dict(record)
                copy["_line"] = index
                frames_by_side[side].append(copy)
        elif record_type == "upper_limb_control_event":
            events.append(record)
        else:
            unknown_records[str(record_type or "missing_recordType")] += 1

    for side in (1, 2):
        frames_by_side[side].sort(key=lambda f: f["_line"])
    return {
        "schemaVersion": 1,
        "analysis": "Neuralife upper-limb software trace diagnostics",
        "provenanceScope": "Reported provenance/source metadata is preserved; simulated/replayed values are not sensor-measured evidence.",
        "clinicalThresholdsApplied": False,
        "humanOrDeviceValidationClaimed": False,
        "sourceCommit": source_commit,
        "traceSha256": trace_sha256,
        "recordCounts": {
            "totalRecords": len(records), "motionFrames": all_frames,
            "controlEvents": len(events), "unknownRecords": dict(sorted(unknown_records.items())),
            "malformedLines": len(malformed_lines or []),
        },
        "malformedLineDetails": malformed_lines or [],
        "invalidSampleReasonCounts": dict(sorted(invalid_samples.items())),
        "sides": {SIDE_NAMES[s]: _side_metrics(frames_by_side[s], singular_band_m) for s in (1, 2)},
        "observedOppositeSideMovement": _opposite_side_motion(frames_by_side),
        "inputFaultRecovery": _event_metrics(events),
        "metricNotes": {
            "segmentLengthDriftM": "Measured body-space bone endpoint distance minus the frame's calibrated segment length; FK reference segment results are reported separately.",
            "wristHandOffsetM": "Observed wrist-to-hand transform-origin separation, not a residual against an unavailable calibrated palm attachment target.",
            "oppositeSideMovement": "Nearest timestamp pairing around a source side's userInputAngles change; timing offsets are reported and no coupling threshold is applied.",
            "elbowBranch": "Software-model comparison to the frame FK reference; singular samples inside the configurable band are omitted.",
        },
    }


def analyze_file(path: Path, *, source_commit: str | None = None,
                 singular_band_m: float = 0.005) -> dict[str, Any]:
    digest = hashlib.sha256()
    records, malformed = [], []
    with path.open("rb") as stream:
        for line_number, raw in enumerate(stream, 1):
            digest.update(raw)
            if not raw.strip():
                continue
            try:
                records.append(json.loads(raw))
            except (UnicodeDecodeError, json.JSONDecodeError) as exc:
                malformed.append({"line": line_number, "error": str(exc)})
    return analyze_records(records, trace_sha256=digest.hexdigest(), source_commit=source_commit,
                           malformed_lines=malformed, singular_band_m=singular_band_m)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--trace", required=True, type=Path, help="Input upper-limb NDJSON trace")
    parser.add_argument("--output", type=Path, help="Write JSON summary to this path (default: stdout)")
    parser.add_argument("--source-commit", help="Source revision used to produce the trace")
    parser.add_argument("--singular-band-m", type=float, default=0.005,
                        help="Minimum elbow radial magnitude for branch diagnostics (default: 0.005 m)")
    args = parser.parse_args(argv)
    if not math.isfinite(args.singular_band_m) or args.singular_band_m < 0:
        parser.error("--singular-band-m must be finite and nonnegative")
    if not args.trace.is_file():
        parser.error(f"trace file does not exist: {args.trace}")
    report = analyze_file(args.trace, source_commit=args.source_commit, singular_band_m=args.singular_band_m)
    rendered = json.dumps(report, indent=2, sort_keys=True, allow_nan=False) + "\n"
    if args.output:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(rendered, encoding="utf-8")
    else:
        sys.stdout.write(rendered)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
