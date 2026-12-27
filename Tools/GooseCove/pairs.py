"""Compare two explicitly selected, matched Goose Cove rounds. Local engineering use."""
import argparse
import json
from report import report, SETTINGS


def select(lines, key):
    chosen = [raw for raw in lines if json.loads(raw)["round"] == key]
    if not chosen:
        raise ValueError("Round id not found")
    summary, = report(chosen)
    if summary["purpose"] == "Practice":
        raise ValueError("Practice cannot enter an assessment comparison")
    start = json.loads(chosen[0])
    if not all(k in start for k in SETTINGS) or start["policy"] != "Fixed":
        raise ValueError("A fixed and fully documented course is required")
    if start["side"] == "Either" or start["input"] == "Mouse":
        raise ValueError("Select one hand and a tracked input")
    if summary["outcome"] != "won":
        raise ValueError("Report unfinished or blocked rounds separately")
    for raw in chosen:
        event = json.loads(raw)
        action = event["action"]
        if action == "Won":
            break
        if action == "center" and event["attempts"]:
            raise ValueError("Cannot recenter during a matched round")
        if action in {"tracking_lost", "tracking_changed", "timeout", "paused", "focus_lost", "disabled",
                      "stale_or_owner_changed", "unconfirmed_entry_or_stale", "invalid_pose", "hint_request"}:
            raise ValueError("Unassisted uninterrupted rounds only")
    if summary["assisted_retry"] or summary["near_retry"]:
        raise ValueError("Assisted recovery cannot enter an unassisted pair")
    if summary["hints"]:
        raise ValueError("Hints are not allowed")
    settings = {k: start[k] for k in SETTINGS}
    settings.update(purpose=summary["purpose"], build_guid=summary["build_guid"])
    return settings, summary


def compare(before, after):
    config, a = before
    other, b = after
    if a["round"] == b["round"] or other != config:
        raise ValueError("Choose distinct rounds with matching side, input, geometry, seed and level")
    metrics = ("elapsed_s", "first_attempt_s", "attempts", "interruptions", "undos", "auto_return")
    return {"schema": "goose-pair/1", "settings": config, "before": a, "after": b,
            "after_minus_before": {k: b[k] - a[k] for k in metrics}}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("before", "before_id", "after", "after_id"):
        parser.add_argument(name)
    args = parser.parse_args()
    with open(args.before, encoding="utf-8-sig") as f, open(args.after, encoding="utf-8-sig") as g:
        print(json.dumps(compare(select(f, args.before_id), select(g, args.after_id)), indent=2, allow_nan=False))
