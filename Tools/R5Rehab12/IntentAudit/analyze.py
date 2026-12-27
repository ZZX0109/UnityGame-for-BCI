"""Offline scoring only. This module never feeds references back to the controller."""
from collections import Counter
from math import ceil
from statistics import median

from capture import BASE, R4, require

SUBJECTS = tuple(range(5000, 5048))
CONDITIONS = ("fixed50", "off", "centered", "stop_probe")


def reference_at(ms):
    # Read the reference for the LAST sample of a trailing 1 s window [ms-1000, ms).
    if 1000 < ms <= 3000:
        return "CLOSE"
    if 4000 < ms <= 6000:
        return "OPEN"
    return "REST"


def transition_window(ms):
    return any(ms-1000 < edge < ms for edge in (1000, 3000, 4000, 6000))


def action_list(row):
    return [e for e in row["trace"] if e["adopted"]]


def aligned(row):
    actions = action_list(row)
    return (row["outcome"] == "placed" and [p["command"] for p in actions] == ["CLOSE", "OPEN"]
            and all(p["command"] == reference_at(p["ms"]) for p in actions))


def contacts(row):
    return [e for e in row["trace"] if e["result"] == "cylinder_contact"]


def category(row):
    """Classify the final outcome, never the first temporary placement."""
    if row["outcome"] == "placed":
        return "matched" if aligned(row) else "misphased_placement"
    if row["outcome"] == "rejected_during_grip":
        return "holding_reject"
    require(row["outcome"] == "no_placement", "unknown trial outcome")
    if not action_list(row):
        return "no_closure"
    if not contacts(row):
        return "no_contact"
    return "incomplete_after_contact"


def validate_trial(row):
    events = row["trace"]
    require(events, "empty trial")
    end = row["terminal_ms"]
    stop = row["injected"]
    require(row["stop_ms"] == 6201 and 1000 <= end <= 6000 and events[-1]["ms"] == end, "clock bounds")
    require([e["ms"] for e in events] == list(range(1000, end+1, 200)) + ([end] if stop else []),
            "missing or duplicated decision")
    require(row["decisions"] == len(events) - int(stop), "heartbeat counted")
    require(row["actions"] == len(action_list(row)), "action count")
    require(row["rejects"] == sum(e["command"] == "REJECT" for e in events), "reject count")
    require(stop == (row["outcome"] == "STOP") and (not stop or row["variant"] == "stop_probe"),
            "probe leaked")
    require(abs(row["offset_mm"]) <= 25, "offset range")
    expected = row["offset_mm"] * (1 if row["variant"] == "off" else .5)
    require(row["residual_mm"] == expected, "assist or residual mismatch")
    held = False
    for i, e in enumerate(events):
        ms = e["ms"]
        require(e["seq"] * 100 == ms == e["frame"] * 25 == e["applied_ms"], "logical clock")
        require(e["held_before"] == held, "contact discontinuity")
        held = e["held_after"]
        terminal = i == len(events) - 1
        require((e["state"] in ("stopped", "complete")) == terminal, "event after terminal")
        if e["command"] == "STOP":
            require(stop and terminal and not e["adopted"] and not held, "action after STOP")
            continue
        require(e["prediction"] in ("OPEN", "CLOSE", "REST") and 0 <= e["score"] <= 1,
                "unknown prediction")
        require(e["command"] == (e["prediction"] if e["score"] >= .60 else "REJECT"),
                "gate drift")
        if not e["adopted"] and not terminal:
            require(held == e["held_before"], "silent hold transition")
        if e["adopted"]:
            require(e["command"] in ("CLOSE", "OPEN") and 1300 <= ms < 5800, "out-of-window action")
            if e["command"] == "CLOSE":
                require(held == (abs(expected) <= 10), "contact tolerance")
                require((e["result"] == "cylinder_contact") == held, "false contact event")
            else:
                require(not held, "open did not release")
        if e["held_before"] and e["command"] == "REJECT":
            require(terminal and row["outcome"] == "rejected_during_grip" and not held,
                    "holding rejection did not latch")
    final = events[-1]
    result = row["outcome"]
    if result == "placed":
        require(end == 6000 and final["placed"] and not held and final["state"] == "complete"
                and any(e["adopted"] and e["command"] == "OPEN" and e["held_before"]
                        for e in events), "false placement")
    elif result == "no_placement":
        require(end == 6000 and not final["placed"], "wrong timeout")
    elif result == "rejected_during_grip":
        require(final["command"] == "REJECT" and final["held_before"], "wrong rejection reason")
    else:
        require(stop and final["command"] == "STOP", "unrecognized terminal signal")


def source_signature(event):
    return tuple(event[k] for k in ("seq", "ms", "command", "prediction", "score"))


def validate_pairs(rows):
    by_id = {}
    for trial in rows:
        validate_trial(trial)
        s = trial["subject"]
        group = by_id.setdefault(s, {})
        require(trial["variant"] not in group, "duplicate arm")
        group[trial["variant"]] = trial
    require(set(by_id) == set(SUBJECTS), "subject set")
    for s, group in by_id.items():
        require(set(group) == set(CONDITIONS), "missing arm")
        ref = group["fixed50"]
        longest = max(group.values(), key=lambda x: len(x["trace"]))["trace"]
        for name, row in group.items():
            require(row["offset_mm"] == (0 if name == "centered" else ref["offset_mm"]),
                    f"unpaired offset: {s}")
            for observed, expected in zip(row["trace"], longest):
                if observed["command"] != "STOP":
                    require(source_signature(observed) == source_signature(expected),
                            f"unpaired prediction: {s}")
        probe = group["stop_probe"]
        actual = contacts(ref)
        require(probe["injected"] == bool(actual), "stop eligibility")
        if actual:
            require(probe["terminal_ms"] == actual[0]["ms"] + 100, "wrong STOP timing")
            require(len(action_list(probe)) == 1, "post-STOP action")
        else:
            require(probe["trace"] == ref["trace"], "untargeted probe changed stream")
    return by_id


def arm_summary(rows):
    actions = [a for row in rows for a in action_list(row)]
    placed = [r["subject"] for r in rows if r["outcome"] == "placed"]
    delays = sorted(a["applied_ms"] - a["ms"] for a in actions)

    def percentile(p):
        return delays[ceil(len(delays) * p) - 1] if delays else None

    return {
        "outcomes": {
            "n": len(rows), "complete": len(placed),
            "actions": len(actions), "closes": sum(a["command"] == "CLOSE" for a in actions),
            "outcomes": dict(Counter(row["outcome"] for row in rows)),
            "p50_ms": percentile(.5), "p95_ms": percentile(.95)
        },
        "matched": [r["subject"] for r in rows if aligned(r)],
        "placed_ids": placed, "trials_with_contact": sum(bool(contacts(r)) for r in rows),
        "groups": dict(Counter(category(r) for r in rows)),
    }


def text_times(events):
    return "|".join(str(e["ms"]) for e in events)


def actions_text(events):
    return "|".join(f'{a["command"]}@{a["ms"]}' for a in events)


def case(group):
    baseline = group["fixed50"]
    actions = action_list(baseline)
    rejects = [e for e in baseline["trace"] if e["command"] == "REJECT"]
    last = baseline["trace"][-1]
    return {
        "subject": baseline["subject"],
        "first_decision_ms": baseline["trace"][0]["ms"],
        "source_stop_ms": baseline["stop_ms"],
        "offset_mm": baseline["offset_mm"], "residual_mm": baseline["residual_mm"],
        "action_ms": actions_text(actions),
        "off_phase_ms": actions_text([a for a in actions if a["command"] != reference_at(a["ms"])]),
        "contact_ms": text_times(contacts(baseline)),
        "release_ms": text_times([a for a in actions if a["result"] == "placed"]),
        "decisions": baseline["decisions"], "reject_ms": text_times(rejects),
        "rejects": baseline["rejects"], "end_ms": last["ms"], "end_frame": last["frame"],
        "end_prediction": last["prediction"], "end_score": f'{last["score"]:.6f}',
        "end_command": last["command"], "reference_at_end": reference_at(last["ms"]),
        "outcome": baseline["outcome"], "placed": int(baseline["outcome"] == "placed"),
        "matched": int(aligned(baseline)), "group": category(baseline),
        "off_group": category(group["off"]), "centered_group": category(group["centered"]),
        "stop_probe_ms": group["stop_probe"]["terminal_ms"] if group["stop_probe"]["injected"] else None,
    }


def evidence(rows, reference):
    by_id = validate_pairs(rows)
    baseline = [by_id[s]["fixed50"] for s in SUBJECTS]
    arms = {mode: arm_summary([by_id[s][mode] for s in SUBJECTS])
            for mode in ("fixed50", "off", "centered")}
    for key in ("fixed50", "off"):
        previous = reference["duration_study"]["extended_raw_grip_" + key]
        for field in ("outcomes", "matched"):
            require(arms[key][field] == previous[field], f"R5.1 aggregate mismatch: {key} {field}")
    cases = [case(by_id[s]) for s in SUBJECTS]
    decisions = []
    for r in baseline:
        for e in r["trace"]:
            decisions.append({"subject": r["subject"], "seq": e["seq"], "sample_ms": e["ms"],
                              "applied_ms": e["applied_ms"], "frame": e["frame"],
                              "reference": reference_at(e["ms"]), "mixed": int(transition_window(e["ms"])),
                              "prediction": e["prediction"], "score": f'{e["score"]:.9f}',
                              "command": e["command"], "adopted": int(e["adopted"]),
                              "holding_before": int(e["held_before"]), "holding_after": int(e["held_after"]),
                              "event": e["result"], "state": e["state"]})
    terminal = [r["trace"][-1] for r in baseline if category(r) == "holding_reject"]
    hold_risk = [e for r in baseline for e in r["trace"] if e["held_before"]]
    probe_count = sum(g["stop_probe"]["injected"] for g in by_id.values())
    placements = [a for r in baseline for a in action_list(r) if a["result"] == "placed"]
    summary = {
        "baseline": BASE, "gate": R4, "source": "synthetic_only", "scope": "duration_grip_raw",
        "arms": arms, "stop_probe": {"eligible": probe_count, "latched": sum(
            g["stop_probe"]["outcome"] == "STOP" for g in by_id.values())},
        "observed_decisions": len(decisions), "rejected": sum(c["rejects"] for c in cases),
        "contact_releases": len(placements),
        "off_phase_actions": sum(d["adopted"] and d["command"] != d["reference"] for d in decisions),
        "no_contact_group_after_centering": dict(Counter(
            c["centered_group"] for c in cases if c["group"] == "no_contact"
        )),
        "holding_reject": {
            "n": len(terminal),
            "time_ms": dict(sorted(Counter(str(e["ms"]) for e in terminal).items())),
            "reference": dict(Counter(reference_at(e["ms"]) for e in terminal)),
            "top_prediction": dict(Counter(e["prediction"] for e in terminal)),
            "median_score": round(median(e["score"] for e in terminal), 6),
            "mixed_windows": sum(transition_window(e["ms"]) for e in terminal),
            "at_risk_3400ms": sum(e["ms"] == 3400 for e in hold_risk),
            "at_risk_mixed": sum(transition_window(e["ms"]) for e in hold_risk),
            "at_risk_total": len(hold_risk),
        }
    }
    return cases, decisions, summary
