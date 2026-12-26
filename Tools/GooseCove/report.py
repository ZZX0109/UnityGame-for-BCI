"""Summarize local goose-cove/1 events by round without mixing input modes."""
import argparse
import csv
import json
import math
import re
import sys
from collections import Counter

COLUMNS = ("round", "input", "seed", "outcome", "first_attempt_s", "elapsed_s",
           "groups", "attempts", "stores", "undos", "hints", "interruptions",
           "tracking_lost", "timeout", "auto_return")


def report(lines):
    sessions = {}
    for n, raw in enumerate(lines, start=1):
        row = json.loads(raw)
        if row.get("schema") != "goose-cove/1":
            raise ValueError(f"Line {n}: unexpected schema")
        action, key = row["action"], row["round"]
        if not isinstance(key, str) or not re.fullmatch(r"[A-Za-z0-9_]{1,64}", key):
            raise ValueError(f"Line {n}: invalid round id")
        for name in ("seed", "groups", "slots", "stores", "undos", "attempts", "hints", "interruptions"):
            if type(row.get(name)) is not int or (name != "seed" and row[name] < 0):
                raise ValueError(f"Line {n}: invalid {name}")
        if action == "start":
            if key in sessions:
                raise ValueError(f"Line {n}: duplicate round")
            if row["input"] not in ("ControllerRay", "Mouse", "PinchPractice", "ExternalHold"):
                raise ValueError(f"Line {n}: unknown input")
            sessions[key] = dict(first=None, counts=Counter(), row=row, won=None, ended=False)
        if key not in sessions:
            raise ValueError(f"Line {n}: missing start")
        current = sessions[key]
        previous = current["row"]
        if previous["input"] != row["input"] or row["seed"] != previous["seed"]:
            raise ValueError(f"Line {n}: configuration changed")
        t = row["seconds"]
        if not math.isfinite(t) or t < 0 or t < previous["seconds"]:
            raise ValueError(f"Line {n}: invalid timestamp")
        if (row["groups"] not in range(7) or row["slots"] not in range(8) or
                row["stores"] - row["undos"] != row["groups"]*3 + row["slots"]):
            raise ValueError(f"Line {n}: inconsistent tray")
        if current["first"] is None and action in ("held", "Stored", "Matched"):
            current["first"] = t
        if action == "Won":
            if row["groups"] != 6 or row["slots"] or current["won"] is not None:
                raise ValueError(f"Line {n}: invalid win")
            current["won"] = row
        if action == "round_end":
            current["ended"] = True
        current["counts"][action] += 1
        current["row"] = row

    for key, session in sessions.items():
        row = session["won"] or session["row"]
        status = "won" if session["won"] else "reset" if session["ended"] else "unfinished"
        yield {**{k: row[k] for k in COLUMNS if k in row}, "round": key,
               "first_attempt_s": session["first"], "elapsed_s": row["seconds"],
               "outcome": status, **{k: session["counts"][k] for k in COLUMNS[-3:]}}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("ndjson")
    args = parser.parse_args()
    with open(args.ndjson, encoding="utf-8-sig") as stream:
        writer = csv.DictWriter(sys.stdout, fieldnames=COLUMNS)
        writer.writeheader()
        writer.writerows(report(stream))
