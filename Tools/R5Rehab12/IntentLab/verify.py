"""Standalone integrity check on the synthetic aggregate. Does not replace a rerun."""
import json
import math
from pathlib import Path
import sys


def check(ok, why):
    if not ok:
        raise ValueError(why)


def validate(report):
    check(report["version"] == 2 and report["scope"] == "synthetic_only", "provenance")
    check(report["r4"] == "c0df6f24f4b0a9e9574c9973389dc5d15b23fec6", "gate revision")
    split = report["train"] + report["calibration"] + report["holdout"]
    check(len(split) == len(set(split)) == 48, "split collision")
    check(len(report["holdout"]) == 24 and report["calibration_n"] == 1872, "cohort sizes")
    second = report["duration_holdout"]
    check(second == list(range(5000, 5048)) and not set(second).intersection(split), "second cohort")
    check(.2 <= report["temperature"] <= 8., "temperature")
    check(report["faults"] == {"flat_c3": ["flat_channel", 2200], "nan_c4": ["invalid_signal", 1204],
                               "lost_sample": ["invalid_signal", 1204]}, "quality fail-stop")
    denominators = []
    for key in ("raw", "temperature", "persistent"):
        value = report["continuous"][key]
        matrix = value["matrix"]
        check(len(matrix) == 3 and all(len(r) == 4 and min(r) >= 0 for r in matrix), "matrix")
        counts = [sum(r) for r in matrix]
        denominators.append(counts)
        check(sum(counts) == value["n"] == 3744, "sample counts")
        check(sum(r[i] for i, r in enumerate(matrix)) == value["correct"], "correct")
        check(sum(r[-1] for r in matrix) == value["rejected"] == value["n"] - value["accepted"], "reject")
        check(value["rest_ms"] == 200 * counts[2], "rest denominator")
        check(value["idle_close"] <= value["idle_onsets"] <= sum(matrix[2][:2]), "rest edges")
        check(round(60000 * value["idle_onsets"] / value["rest_ms"], 5) == value["idle_onsets_per_min"],
              "rate")
        if key != "persistent":
            cal = value["calibration"]
            check(all(math.isfinite(cal[k]) and cal[k] >= 0 for k in ("nll", "brier", "ece10")), "scores")
            check(sum(b[1] for b in cal["bins"]) == value["n"], "reliability bins")
            ece = sum(abs(n * avg - correct) for _, n, correct, avg in cal["bins"]) / value["n"]
            check(abs(ece - cal["ece10"]) < .000002, "ECE")
    check(all(d == denominators[0] for d in denominators), "not paired")
    check(set(report["paired_intervals"]) == {"temperature_minus_raw", "persistent_minus_temperature"},
          "missing paired contrasts")
    for comparison in report["paired_intervals"].values():
        check(set(comparison) == {"correct_fraction", "rejected_fraction", "idle_onsets_per_min"}, "CI")
        for low, high in comparison.values():
            check(math.isfinite(low) and low <= high and math.isfinite(high), "CI endpoints")
    pairs = report["timing"]
    check(set(pairs) == {"normal", "idle", "idle_error", "loss", "duplicate", "reorder", "old_session",
                         "delay", "silence", "stop_with_close", "stop_while_holding", "wrong_hand",
                         "bad_signal"}, "fault set")
    check(sum(r["off"]["n"] for r in pairs.values()) == report["timing_pairs"] == 1664, "pair count")
    reason = {
        "bad_signal": "signal_lost", "wrong_hand": "identity", "old_session": "identity",
        "reorder": "sequence_or_clock", "duplicate": "sequence_or_clock", "loss": "sequence_or_clock",
        "silence": "signal_timeout", "delay": "signal_timeout", "stop_with_close": "STOP",
        "stop_while_holding": "STOP", "idle": "no_placement",
    }
    for case, pair in pairs.items():
        for side in ("off", "fixed50"):
            run = pair[side]
            check(sum(run["outcomes"].values()) == run["n"] == 128, case)
            if case in reason:
                check(run["outcomes"] == {reason[case]: 128}, "stop reason " + case)
                check(run["complete"] == 0, "fault completion " + case)
            if case in ("idle", "stop_with_close"):
                check(run["actions"] == 0, case)
            if case == "stop_while_holding":
                check(run["actions"] == 128, case)
        check(pair["off"]["closes"] == pair["fixed50"]["closes"], "false control path " + case)
    check(pairs["normal"] == pairs["idle_error"], "scoring label leak")
    trials = report["eeg_trials"]
    for policy in ("raw", "temperature"):
        for kind in ("grip", "rest"):
            trial = trials[policy + "_" + kind]
            for side in ("off", "fixed50"):
                check(sum(trial[side]["outcomes"].values()) == trial[side]["n"] == 24, "EEG trial")
            if kind == "grip":
                check(len(trial["failed_fixed50"]) + trial["fixed50"]["complete"] == 24, "failure IDs")
            else:
                check(len(trial["false_starts_fixed50"]) == trial["fixed50"]["closes"], "false start IDs")

    duration = report["duration_study"]
    check(len(duration) == 16, "duration arms")
    for kind in ("rest", "grip"):
        for policy in ("raw", "temperature"):
            for arm in ("off", "fixed50"):
                for schedule in ("default", "extended"):
                    cell = duration[f"{schedule}_{policy}_{kind}_{arm}"]
                    result = cell["outcomes"]
                    check(result["n"] == sum(result["outcomes"].values()) == 48, "duration denominator")
                    check(len(cell["matched"]) <= result["complete"], "reference match")
                    check(set(cell["matched"] + cell["idle_incidents"]).issubset(second), "new cohort IDs")
                    check(cell["swapped_matches"] == 0, "invalid evaluation")
                    if kind == "rest":
                        check(len(cell["idle_incidents"]) <= result["closes"], "rest incidents")
                    if schedule == "default":
                        check(not cell["matched"], "scored before the OPEN stimulus")


if __name__ == "__main__":
    validate(json.loads(Path(sys.argv[1]).read_text(encoding="utf-8")))
    print("Aggregate checks passed. No replay in verify-only mode.")
