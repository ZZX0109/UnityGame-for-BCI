"""Pre-registered R07-08 search. This module never opens R09-10."""
import copy
import csv
import json
from pathlib import Path

import numpy as np

from Tools.R3A.contract import fresh, sha, write_json
from Tools.R3A.experiment import VAL

from .data import PEOPLE, check_frozen_root, data_fingerprint, load_oof, load_split
from .direction import DirectionConfig, DirectionFusion, calibration_metrics
from .evaluate import by_subject, score_records, verify_historical
from .metrics import paired_bootstrap
from .state_machine import Policy


def direction_grid():
    return [DirectionConfig(c=c, personal_weight=weight, features=features)
            for features in ("primary", "compact")
            for c in (.01, .05, .2, 1.0)
            for weight in (0., .25, .5, .75, 1.)]


def policy_grid():
    return [Policy(enter_threshold=enter, hold_threshold=hold,
                   enter_streak=streak, exit_streak=exit_streak,
                   name=f"e{enter:.3f}_h{hold:.3f}_n{streak}_x{exit_streak}")
            for enter in (.375, .425, .475, .525)
            for hold in (.325, .375)
            for streak in (1, 2)
            for exit_streak in (1, 2)]


def fit_direction(oof, records, config, cache):
    cue_models, stream_models = {}, {}
    for subject in PEOPLE:
        for kind, dest in (("cue", cue_models), ("stream", stream_models)):
            key = (config.c, config.features, kind, subject)
            if key not in cache:
                cache[key] = DirectionFusion(config, kind).fit(oof, subject)
            model = copy.copy(cache[key])
            model.config = config
            dest[subject] = model
    return cue_models, stream_models


def flatten(group, metrics, config):
    return {
        "group": group,
        "config": json.dumps(config, sort_keys=True),
        **{f"cue_{key}": value for key, value in metrics["cue"].items()
           if key != "matrix"},
        **{f"trace_{key}": value for key, value in metrics["trace"].items()
           if key != "missed_trials"},
    }


def direction_eligible(metrics, reference):
    candidate, base = metrics["cue"], reference["cue"]
    return (candidate["direct_correct"] > base["direct_correct"]
            and candidate["open_correct"] >= base["open_correct"]
            and candidate["close_correct"] >= base["close_correct"]
            and candidate["cross"] <= base["cross"]
            and candidate["rejected"] == base["rejected"]
            and candidate["rest_active"] == base["rest_active"])


def trace_guard(metrics, reference):
    candidate, base = metrics["trace"], reference["trace"]
    failures = []
    for key in ("rest_affected", "rest_entries"):
        if not candidate[key] < base[key]:
            failures.append(f"{key}_not_reduced")
    for key in ("rest_active_s", "opposite", "rest_direction_flips",
                "rest_retrigger_after_reject"):
        if candidate[key] > base[key]:
            failures.append(f"{key}_increased")
    for key in ("open_hit", "close_hit", "correct_start", "clean"):
        if candidate[key] < base[key]:
            failures.append(f"{key}_decreased")
    delay_cost = (candidate["latency_p95_ms"] is not None
                  and base["latency_p95_ms"] is not None
                  and candidate["latency_p95_ms"] > base["latency_p95_ms"] + 250)
    return not failures, delay_cost, failures


def model_fingerprints(cue_models, stream_models):
    return {f"S{subject:02}": {"cue": cue_models[subject].fingerprint(),
                               "stream": stream_models[subject].fingerprint()}
            for subject in PEOPLE}


def search(root, out):
    root = Path(root)
    check_frozen_root(root)
    out = fresh(out)
    records = load_split(root, VAL)
    verify_historical(records, VAL, root)
    oof = load_oof(root)
    original, _, _ = score_records(records, "original")
    upstream, upstream_cue, _ = score_records(records, "upstream")
    write_json(out / "baselines.json", {"original": original, "upstream": upstream})
    movement_truth = np.asarray([row["actual"] != 2 for row in upstream_cue], dtype=float)
    movement_score = np.asarray([row["movement"] for row in upstream_cue])
    calibration = {"upstream_movement": calibration_metrics(movement_score, movement_truth)}

    rows = []
    direction_results = {}
    fitted = {}
    cache = {}
    for index, config in enumerate(direction_grid()):
        cue_models, stream_models = fit_direction(oof, records, config, cache)
        metrics, cue_rows, _ = score_records(
            records, "direction", cue_models=cue_models, stream_models=stream_models)
        active = [i for i, row in enumerate(cue_rows) if row["actual"] != 2]
        cal = calibration_metrics(
            [cue_rows[i]["open_given_motion"] for i in active],
            [cue_rows[i]["actual"] == 1 for i in active])
        name = f"D{index:02d}"
        serial = config.to_dict()
        rows.append({"candidate": name, **flatten("direction", metrics, serial),
                     "direction_brier": cal["brier"], "direction_ece10": cal["ece10"],
                     "eligible": direction_eligible(metrics, upstream)})
        direction_results[name] = {"config": serial, "metrics": metrics, "calibration": cal}
        fitted[name] = (cue_models, stream_models)
        print("direction", name, metrics["cue"]["direct_correct"], cal["brier"], flush=True)

    eligible = [name for name, result in direction_results.items()
                if direction_eligible(result["metrics"], upstream)]
    if eligible:
        chosen_direction = max(
            eligible,
            key=lambda name: (
                direction_results[name]["metrics"]["cue"]["direct_correct"],
                min(direction_results[name]["metrics"]["cue"]["open_correct"],
                    direction_results[name]["metrics"]["cue"]["close_correct"]),
                -direction_results[name]["metrics"]["cue"]["cross"],
                -direction_results[name]["calibration"]["brier"],
                -direction_results[name]["config"]["personal_weight"],
            ))
        chosen_config = DirectionConfig(**direction_results[chosen_direction]["config"])
        cue_models, stream_models = fitted[chosen_direction]
        direction_metrics, _, _ = score_records(
            records, "direction", cue_models=cue_models, stream_models=stream_models)
        weights = model_fingerprints(cue_models, stream_models)
    else:
        chosen_direction = None
        chosen_config = None
        cue_models = stream_models = None
        direction_metrics = upstream
        weights = None

    baseline_trace = upstream["trace"]
    policy_results = {}
    for index, policy in enumerate(policy_grid()):
        for method in ("original_detection", "detection", "detection_single", "both"):
            if method == "both" and chosen_direction is None:
                continue
            actual_policy = policy
            if method == "detection_single":
                actual_policy = Policy(**{**policy.to_dict(), "mode": "single",
                                          "name": policy.name + "_single"})
            metrics, _, _ = score_records(
                records, method, actual_policy,
                cue_models=cue_models, stream_models=stream_models)
            passed, delay_cost, failures = trace_guard(metrics, upstream)
            name = f"P{index:02d}_{method}"
            policy_results[name] = {
                "method": method, "policy": actual_policy.to_dict(), "metrics": metrics,
                "passed": passed, "delay_cost": delay_cost, "failures": failures,
            }
            rows.append({"candidate": name, **flatten(method, metrics, actual_policy.to_dict()),
                         "direction_brier": "", "direction_ece10": "", "eligible": passed})
        print("policy", index, policy.name, flush=True)

    safe = [name for name, result in policy_results.items()
            if result["passed"] and result["method"] in ("detection", "both")]
    if safe:
        chosen_policy_name = min(safe, key=lambda name: (
            policy_results[name]["metrics"]["trace"]["rest_affected"],
            policy_results[name]["metrics"]["trace"]["rest_entries"],
            -policy_results[name]["metrics"]["trace"]["clean"],
            -policy_results[name]["metrics"]["trace"]["correct_start"],
            policy_results[name]["metrics"]["trace"]["rest_active_s"],
            policy_results[name]["metrics"]["trace"]["opposite"],
            policy_results[name]["metrics"]["trace"]["latency_p95_ms"] or 1e9,
        ))
        chosen = policy_results[chosen_policy_name]
        primary_method = chosen["method"]
        primary_policy = chosen["policy"]
    else:
        chosen_policy_name = None
        primary_method = "upstream"
        primary_policy = None

    selection = {
        "schema": "R3C.1",
        "stage": "validation_selection",
        "base_commit": "b85b5a7444626b720f655940af14c8d78920bcfc",
        "data_fingerprint": data_fingerprint(root),
        "splits": {"train": [1, 2, 3, 4, 5, 6], "validation": [7, 8], "test": [9, 10]},
        "seed": 20261222,
        "direction_candidate": chosen_direction,
        "direction_config": chosen_config.to_dict() if chosen_config else None,
        "direction_validation": direction_metrics,
        "direction_weight_sha256": weights,
        "continuous_candidate": chosen_policy_name,
        "continuous_policy": primary_policy,
        "primary_method": primary_method,
        "guard_against": "upstream",
        "delay_cost_limit_ms": 250,
        "test_opened": False,
    }
    write_json(out / "selection.json", selection)
    write_json(out / "direction-results.json", direction_results)
    write_json(out / "policy-results.json", policy_results)
    write_json(out / "calibration.json", calibration)
    if rows:
        fields = list(dict.fromkeys(key for row in rows for key in row))
        with (out / "search.csv").open("w", encoding="utf8", newline="") as handle:
            writer = csv.DictWriter(handle, fieldnames=fields)
            writer.writeheader()
            writer.writerows(rows)
    print("SELECTED", json.dumps(selection, ensure_ascii=False), flush=True)
    return selection
