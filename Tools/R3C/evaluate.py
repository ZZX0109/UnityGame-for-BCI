"""Four-way locked comparisons on identical frozen Ofner score streams."""
from collections import defaultdict
import time

import numpy as np

from Tools.R3A import pair_eval as pair
from Tools.R3A import pair_policy as legacy

from .data import expected_summary, trial_dicts
from .direction import smooth_direction
from .metrics import continuous_metrics, cue_metrics
from .state_machine import ACTIVE, CausalController, LABELS, Policy, REST


def _policy_commands(record, policy, original=False):
    table = record["stream"]
    raw = legacy.baseline(table) if original else legacy.fused_stream(table)
    confidence = legacy.smooth(table["aligned"], .45).max(axis=1)
    controller = CausalController(policy)
    return np.asarray(controller.run(record["grid"], raw, confidence), dtype=int)


def predict_record(record, method, policy=None, cue_direction=None, stream_direction=None):
    """Return cued and continuous decisions without reference labels in inference."""
    if method == "original":
        cue, activity, direction = pair.reference_cue(record["cue"])
        stream = legacy.baseline(record["stream"])
    elif method == "upstream":
        cue, activity, direction = legacy.fused_cue(record["cue"])
        stream = legacy.fused_stream(record["stream"])
    elif method == "original_detection":
        cue, activity, direction = pair.reference_cue(record["cue"])
        stream = _policy_commands(record, policy, original=True)
    elif method in ("detection", "detection_single"):
        cue, activity, direction = legacy.fused_cue(record["cue"])
        stream = _policy_commands(record, policy)
    elif method in ("direction", "both", "original_direction"):
        base_cue, activity, _ = legacy.fused_cue(record["cue"])
        direction = cue_direction.predict_open(record["cue_raw"])
        cue = np.where(base_cue < 2, direction >= .5, 2).astype(int)
        base_stream = (legacy.baseline(record["stream"])
                       if method == "original_direction" else legacy.fused_stream(record["stream"]))
        if method == "both":
            base_stream = _policy_commands(record, policy)
        stream_score = smooth_direction(stream_direction.predict_open(record["stream_raw"]))
        stream = np.where(base_stream < 2, stream_score >= .5, base_stream).astype(int)
    else:
        raise ValueError(f"unknown method: {method}")
    return {
        "cue": np.asarray(cue, dtype=int),
        "activity": np.asarray(activity, dtype=float),
        "direction": np.asarray(direction, dtype=float),
        "stream": np.asarray(stream, dtype=int),
    }


def combine_stream(parts):
    details = [dict(row) for _, rows in parts for row in rows]
    results = [result for result, _ in parts]
    motion = [row for row in details if row["actual"] != REST]
    latencies = [row["first_hit_ms"] for row in motion if row["hit"]]
    sum_keys = (
        "n", "rest_n", "rest_scored_s", "rest_entries", "rest_affected",
        "rest_active_s", "rest_carry_in", "rest_retrigger_after_reject",
        "rest_direction_flips", "open_hit", "close_hit", "hits", "correct_start",
        "opposite", "clean", "open_clean", "close_clean", "correct_hops",
        "missed", "effective_s", "valid_hops",
    )
    result = {key: sum(part[key] for part in results) for key in sum_keys}
    result.update({
        "missed_trials": [row["trial"] for row in motion if not row["hit"]],
        "latency_n": len(latencies),
        "latency_median_ms": (float(np.median(latencies)) if latencies else None),
        "latency_p95_ms": (float(np.percentile(latencies, 95)) if latencies else None),
    })
    return result, details


def score_records(records, method, policy=None, cue_models=None, stream_models=None):
    cue_rows, parts = [], []
    onset_ms = []
    for record in records:
        subject = record["subject"]
        prediction = predict_record(
            record, method, policy,
            cue_models.get(subject) if cue_models else None,
            stream_models.get(subject) if stream_models else None,
        )
        actual = record["y"]
        direct = (prediction["direction"] >= .5).astype(int)
        for trial, truth, command, activity, direction, routed in zip(
                record["trials"], actual, prediction["cue"], prediction["activity"],
                prediction["direction"], direct, strict=True):
            cue_rows.append({
                "subject": subject, "run": record["run"], "trial": trial.trial_id,
                "sample": trial.sample + 1280, "actual": int(truth),
                "command": int(command), "direct": int(routed),
                "movement": float(activity), "open_given_motion": float(direction),
                "reject_reason": ("below_threshold" if command == 3 else ""),
                "source_sha256": record["source_sha256"],
            })
        started = time.perf_counter_ns()
        # Timing covers one complete causal controller step on the actual score grid.
        if method in ("detection", "detection_single", "both", "original_detection"):
            raw = (legacy.baseline(record["stream"]) if method == "original_detection"
                   else legacy.fused_stream(record["stream"]))
            confidence = legacy.smooth(record["stream"]["aligned"], .45).max(axis=1)
            controller = CausalController(policy)
            for sample, command, score in zip(record["grid"], raw, confidence):
                before = time.perf_counter_ns()
                controller.step(int(sample), int(command), float(score))
                onset_ms.append((time.perf_counter_ns() - before) / 1e6)
        else:
            # Comparable no-state baseline step cost (array indexing and output lookup).
            for command in prediction["stream"]:
                before = time.perf_counter_ns()
                _ = LABELS[int(command)]
                onset_ms.append((time.perf_counter_ns() - before) / 1e6)
        result, details = continuous_metrics(
            record["grid"], prediction["stream"], trial_dicts(record))
        details = [dict(row, subject=subject, run=record["run"],
                        source_sha256=record["source_sha256"]) for row in details]
        parts.append((result, details))
    trace, stream_rows = combine_stream(parts)
    cue = cue_metrics(
        [row["actual"] for row in cue_rows], [row["command"] for row in cue_rows],
        [row["direct"] for row in cue_rows])
    if onset_ms:
        trace["step_median_ms"] = float(np.median(onset_ms))
        trace["step_p95_ms"] = float(np.percentile(onset_ms, 95))
    return {"cue": cue, "trace": trace}, cue_rows, stream_rows


def by_subject(records, method, **kwargs):
    result = {}
    for subject in sorted({r["subject"] for r in records}):
        subset = [r for r in records if r["subject"] == subject]
        result[subject] = score_records(subset, method, **kwargs)[0]
    return result


def verify_historical(records, split, root):
    """Fail closed if the unified evaluator changes the frozen historical baseline."""
    expected = expected_summary(root, split)["all"]
    for method, old_name in (("original", "aligned"), ("upstream", "fused")):
        actual, _, _ = score_records(records, method)
        old = expected[old_name]
        cue_keys = {
            "n": "n", "correct": "correct", "rejected": "rejected",
            "open_correct": "open_tp", "close_correct": "close_tp",
            "cross": "cross", "rest_active": "rest_active", "direct_correct": "direct",
        }
        trace_keys = {
            "rest_entries": "entries", "rest_affected": "rest_trials_active",
            "open_hit": "OPEN_hit", "close_hit": "CLOSE_hit", "hits": "hits",
            "correct_start": "correct_start", "opposite": "opposite", "clean": "clean",
            "correct_hops": "correct_hops", "rest_scored_s": "rest_s",
        }
        for new_key, old_key in {**cue_keys, **trace_keys}.items():
            group = "cue" if new_key in cue_keys else "trace"
            if actual[group][new_key] != old[group][old_key]:
                raise AssertionError(
                    f"historical mismatch {method}.{group}.{new_key}: "
                    f"{actual[group][new_key]} != {old[group][old_key]}")
        rest_hops = round(actual["trace"]["rest_active_s"] * 4)
        if rest_hops != old["trace"]["rest_hops"]:
            raise AssertionError("historical rest activity mismatch")
    return True
