"""Shared cued and continuous metrics; only complete run histories are scored."""
from collections import Counter
import math
import statistics

from .state_machine import ACTIVE, CLOSE, LABELS, OPEN, REJECT, REST


def percentile(values, q):
    values = sorted(float(v) for v in values)
    if not values:
        return None
    if len(values) == 1:
        return values[0]
    position = (len(values) - 1) * q
    lo = int(math.floor(position))
    hi = int(math.ceil(position))
    return values[lo] + (values[hi] - values[lo]) * (position - lo)


def cue_metrics(actual, command, direct=None):
    if len(actual) != len(command) or not actual:
        raise ValueError("invalid cued inputs")
    if direct is not None and len(direct) != len(actual):
        raise ValueError("invalid direction inputs")
    matrix = [[0] * 4 for _ in range(3)]
    for truth, prediction in zip(actual, command):
        if truth not in (CLOSE, OPEN, REST) or prediction not in range(4):
            raise ValueError("invalid label")
        matrix[truth][prediction] += 1
    n = len(actual)
    rejected = sum(row[REJECT] for row in matrix)
    correct = sum(matrix[i][i] for i in range(3))
    recalls = [matrix[i][i] / sum(matrix[i]) for i in range(3) if sum(matrix[i])]
    motion = [i for i, value in enumerate(actual) if value != REST]
    return {
        "n": n,
        "correct": correct,
        "accuracy": correct / n,
        "balanced_accuracy": statistics.mean(recalls),
        "rejected": rejected,
        "coverage": (n - rejected) / n,
        "accepted_accuracy": correct / (n - rejected) if n > rejected else None,
        "open_correct": matrix[OPEN][OPEN],
        "close_correct": matrix[CLOSE][CLOSE],
        "cross": matrix[OPEN][CLOSE] + matrix[CLOSE][OPEN],
        "rest_active": matrix[REST][CLOSE] + matrix[REST][OPEN],
        "matrix": matrix,
        "direct_correct": (sum(direct[i] == actual[i] for i in motion)
                           if direct is not None else None),
        "direct_n": len(motion) if direct is not None else 0,
    }


def continuous_metrics(samples, commands, trials, fs=512, hop=128):
    """Score (0.5, 2.5] seconds after each cue on the full decision history.

    A rising edge is REST/REJECT -> action. Carry-in remains active exposure but
    is not a new start. Every labelled segment must contain exactly eight hops.
    """
    if len(samples) != len(commands) or len(samples) == 0:
        raise ValueError("invalid trace")
    frames = []
    previous = REST
    for index, (sample, command) in enumerate(zip(samples, commands)):
        if command not in range(4):
            raise ValueError("invalid command")
        if index and sample != samples[index - 1] + hop:
            raise ValueError("trace must be complete and contiguous")
        rise = previous in (REST, REJECT) and command in ACTIVE
        carry = previous in ACTIVE
        frames.append((sample, command, previous, rise, carry))
        previous = command
    details = []
    for trial in trials:
        cue = int(trial["sample"])
        truth = trial["actual"]
        if isinstance(truth, str):
            truth = LABELS.index(truth)
        segment = [row for row in frames if cue + fs // 2 < row[0] <= cue + 5 * fs // 2]
        if len(segment) != 8 or any(b[0] - a[0] != hop for a, b in zip(segment, segment[1:])):
            raise ValueError("incomplete exposure")
        hits = [row[0] for row in segment if row[1] == truth]
        rises = [row for row in segment if row[3]]
        active = [row for row in segment if row[1] in ACTIVE]
        wrong = [row for row in active if row[1] != truth]
        previous_reject = False
        retrigger = 0
        seen_start = False
        flips = 0
        last_action = None
        for row in segment:
            new_start = row[3] and row[4] is False
            if new_start and previous_reject and seen_start:
                retrigger += 1
            if new_start:
                seen_start = True
            if row[1] in ACTIVE and last_action is not None and row[1] != last_action:
                flips += 1
            if row[1] in ACTIVE:
                last_action = row[1]
            else:
                last_action = None
            previous_reject = row[1] == REJECT
        details.append({
            "trial": str(trial.get("trial", len(details))),
            "actual": int(truth),
            "active_hops": len(active),
            "active_s": len(active) * hop / fs,
            "affected": bool(active),
            "carry_in": segment[0][4],
            "entries": len(rises),
            "correct_hops": len(hits),
            "hit": bool(hits),
            "correct_start": any(row[1] == truth for row in rises),
            "opposite": bool(wrong) if truth in ACTIVE else False,
            "clean": bool(hits) and not wrong if truth in ACTIVE else False,
            "first_hit_ms": ((hits[0] - cue) * 1000 / fs) if hits else None,
            "retrigger_after_reject": retrigger,
            "direction_flips": flips,
            "commands": "|".join(LABELS[row[1]] for row in segment),
        })
    rest = [row for row in details if row["actual"] == REST]
    motion = [row for row in details if row["actual"] != REST]
    latencies = [row["first_hit_ms"] for row in motion if row["hit"]]
    missed = [row["trial"] for row in motion if not row["hit"]]
    result = {
        "n": len(details),
        "rest_n": len(rest),
        "rest_scored_s": len(rest) * 2.0,
        "rest_entries": sum(row["entries"] for row in rest),
        "rest_affected": sum(row["affected"] for row in rest),
        "rest_active_s": sum(row["active_s"] for row in rest),
        "rest_carry_in": sum(row["carry_in"] for row in rest),
        "rest_retrigger_after_reject": sum(row["retrigger_after_reject"] for row in rest),
        "rest_direction_flips": sum(row["direction_flips"] for row in rest),
        "open_hit": sum(row["hit"] for row in motion if row["actual"] == OPEN),
        "close_hit": sum(row["hit"] for row in motion if row["actual"] == CLOSE),
        "hits": sum(row["hit"] for row in motion),
        "correct_start": sum(row["correct_start"] for row in motion),
        "opposite": sum(row["opposite"] for row in motion),
        "clean": sum(row["clean"] for row in motion),
        "open_clean": sum(row["clean"] for row in motion if row["actual"] == OPEN),
        "close_clean": sum(row["clean"] for row in motion if row["actual"] == CLOSE),
        "correct_hops": sum(row["correct_hops"] for row in motion),
        "missed": len(missed),
        "missed_trials": missed,
        "latency_n": len(latencies),
        "latency_median_ms": statistics.median(latencies) if latencies else None,
        "latency_p95_ms": percentile(latencies, .95),
        "effective_s": len(samples) * hop / fs,
        "valid_hops": len(samples),
    }
    return result, details


def paired_bootstrap(base_by_subject, candidate_by_subject, iterations=10000, seed=20261222):
    """Subject-paired percentile interval; never treats overlapping hops as independent."""
    import numpy as np

    subjects = sorted(set(base_by_subject) & set(candidate_by_subject))
    if not subjects or set(base_by_subject) != set(candidate_by_subject):
        raise ValueError("paired subjects differ")
    observed = sum(candidate_by_subject.values()) - sum(base_by_subject.values())
    rng = np.random.default_rng(seed)
    values = np.array([candidate_by_subject[s] - base_by_subject[s] for s in subjects], dtype=float)
    draws = values[rng.integers(0, len(subjects), size=(iterations, len(subjects)))].sum(axis=1)
    return {
        "subjects": len(subjects),
        "iterations": iterations,
        "seed": seed,
        "difference": observed,
        "ci95": [float(v) for v in np.percentile(draws, [2.5, 97.5])],
        "improved_subjects": int((values > 0).sum()),
        "worsened_subjects": int((values < 0).sum()),
        "unchanged_subjects": int((values == 0).sum()),
        "max_regression": float(values.min()),
        "leave_one_out": {
            str(s): float(observed - delta) for s, delta in zip(subjects, values)
        },
    }
