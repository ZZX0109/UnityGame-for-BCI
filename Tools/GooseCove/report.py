"""Summarize legacy and current Goose Cove events by round without mixing input modes."""
import argparse
import csv
import json
import math
import re
import sys
from collections import Counter
from round_trace import STORES, Trace

COUNTS = ("tracking_lost", "timeout", "auto_return", "opening_observed", "support_lost", "near_retry")
COLUMNS = ("round", "input", "seed", "outcome", "first_attempt_s", "elapsed_s",
           "groups", "attempts", "stores", "undos", "hints", "interruptions",
           *COUNTS[:3], "level", "side", "goal", "policy", "source", "left_stores", "right_stores",
           "assisted_retry", *COUNTS[3:], "purpose", "end_reason", "build_guid")
GEOMETRY = ("reach", "spacing", "scale", "lift", "near", "far", "ceiling", "limitX", "belowEyes")
SETTINGS = ("seed", "input", "source", "side", "level", "goal", "policy", *GEOMETRY)


def configuration(row, n):
    mode = row["input"]
    if type(row.get("assistedRetry", False)) is not bool:
        raise ValueError(f"Line {n}: invalid recovery setting")
    if mode not in ("ControllerRay", "Mouse", "PinchPractice", "ExternalHold"):
        raise ValueError(f"Line {n}: unknown input")
    # Old logs identified neither the course nor the controller hand.
    new = {"level", "goal", "policy", "source", "side"}
    if not new.intersection(row):
        row.update(level=0, side="Either", goal=6, policy="Classic", source=mode)
        return False
    if not new.issubset(row):
        raise ValueError(f"Line {n}: missing course fields")
    level, goal, policy = row["level"], row["goal"], row["policy"]
    if (type(level) is not int or type(goal) is not int or level not in range(4) or
            goal != (2 * level if level else 6) or policy not in ("Classic", "Fixed", "Adaptive") or
            (policy == "Classic") != (level == 0) or row["side"] not in ("Either", "Left", "Right") or
            (row["source"] != mode and not (mode == "ExternalHold" and row["source"] == "W02"))):
        raise ValueError(f"Line {n}: invalid course")
    for key in GEOMETRY:
        if type(row.get(key)) not in (float, int) or not math.isfinite(row[key]):
            raise ValueError(f"Line {n}: invalid {key}")
    return True


def report(lines):
    sessions = {}
    for n, raw in enumerate(lines, start=1):
        row = json.loads(raw)
        if row.get("schema") not in ("goose-cove/1", "goose-cove/2"):
            raise ValueError(f"Line {n}: unexpected schema")
        strict = row["schema"] == "goose-cove/2"
        if strict:
            if not all(k in row for k in ("purpose", "buildGuid", "endReason", "epoch", "id", "hand",
                                          "ticket", "peakRise", "largestGap", "assistedRetry", "level", "lift")):
                raise ValueError(f"Line {n}: incomplete trial evidence")
        elif any(k in row for k in ("purpose", "serial", "endReason", "buildGuid")):
            raise ValueError(f"Line {n}: legacy record cannot assert a purpose")
        action, key = row["action"], row["round"]
        if not isinstance(key, str) or not re.fullmatch(r"[A-Za-z0-9_]{1,64}", key):
            raise ValueError(f"Line {n}: invalid round id")
        for name in ("seed", "groups", "slots", "stores", "undos", "attempts", "hints", "interruptions"):
            if type(row.get(name)) is not int or (name != "seed" and row[name] < 0):
                raise ValueError(f"Line {n}: invalid {name}")
        versioned = configuration(row, n)
        if action == "start":
            if key in sessions:
                raise ValueError(f"Line {n}: duplicate round")
            sessions[key] = dict(first=None, counts=Counter(), row=row, won=None, ended=False,
                                 sides=Counter(), versioned=versioned, trace=Trace() if strict else None)
        if key not in sessions:
            raise ValueError(f"Line {n}: missing start")
        current = sessions[key]
        previous = current["row"]
        if previous.get("assistedRetry") != row.get("assistedRetry"):
            raise ValueError(f"Line {n}: recovery setting changed")
        if action == "near_retry" and not row.get("assistedRetry"):
            raise ValueError(f"Line {n}: unmarked assistance")
        if current["ended"] or current["versioned"] != versioned or any(
                row.get(k) != previous.get(k) for k in (*SETTINGS, "schema", "purpose", "buildGuid")):
            raise ValueError(f"Line {n}: configuration changed or round ended")
        t = row["seconds"]
        if type(t) not in (int, float) or not math.isfinite(t) or t < 0 or t < previous["seconds"]:
            raise ValueError(f"Line {n}: invalid timestamp")
        if (row["groups"] > row["goal"] or row["slots"] not in range(8) or
                row["stores"] - row["undos"] != row["groups"] * 3 + row["slots"] or
                row["stores"] > row["attempts"]):
            raise ValueError(f"Line {n}: inconsistent tray")
        if versioned:
            if (row["stores"] != previous["stores"] + int(action in STORES) or
                    row["groups"] != previous["groups"] + int(action in ("Matched", "Won")) or
                    row["undos"] != previous["undos"] + int(action == "undo") or
                    (action == "start" and any(row[k] for k in ("stores", "undos", "attempts", "hints", "interruptions"))) or
                    (current["counts"]["setup_blocked"] and row["attempts"])):
                raise ValueError(f"Line {n}: inconsistent event totals")
            if action in STORES or action == "held":
                hand = row.get("hand")
                valid = (-1,) if row["input"] == "Mouse" else (0, 1)
                if (type(hand) is not int or hand not in valid or
                        row["side"] == "Left" and hand != 0 or row["side"] == "Right" and hand != 1):
                    raise ValueError(f"Line {n}: invalid side")
                if action in STORES:
                    current["sides"][hand] += 1
        if current["first"] is None and action in ("held", "Stored", "Matched"):
            current["first"] = t
        if action == "Won":
            if row["groups"] != row["goal"] or row["slots"] or current["won"] is not None:
                raise ValueError(f"Line {n}: invalid win")
            current["won"] = row
        if action == "round_end":
            current["ended"] = True
        if strict:
            current["trace"].step(row, previous, n)
        current["counts"][action] += 1
        current["row"] = row

    for key, session in sessions.items():
        row = session["won"] or session["row"]
        status = "won" if session["won"] else "reset" if session["ended"] else "unfinished"
        if session["trace"] is not None and not session["ended"]:
            status = "unfinished"
        if session["counts"]["setup_blocked"]:
            status = "blocked"
        sided = session["versioned"] and row["input"] != "Mouse"
        yield {**{k: row[k] for k in COLUMNS if k in row}, "round": key,
               "first_attempt_s": session["first"], "elapsed_s": row["seconds"],
               "outcome": status, **{k: session["counts"][k] for k in COUNTS},
               "assisted_retry": row.get("assistedRetry", False),
               "purpose": row.get("purpose", "Legacy"), "end_reason": session["row"].get("endReason", ""),
               "build_guid": row.get("buildGuid", ""),
               "left_stores": session["sides"][0] if sided else None,
               "right_stores": session["sides"][1] if sided else None}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("ndjson")
    args = parser.parse_args()
    with open(args.ndjson, encoding="utf-8-sig") as stream:
        writer = csv.DictWriter(sys.stdout, fieldnames=COLUMNS)
        writer.writeheader()
        writer.writerows(report(stream))
