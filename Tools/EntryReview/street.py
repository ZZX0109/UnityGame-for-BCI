"""Read one Unity StreetCrossing event or research JSONL file. Never infer gaze from head pose."""
import argparse
from collections import Counter
import json
from pathlib import Path
import re

from acceptance import checked, digest
from entry import number, require


def street(stream):
    sessions = set()
    kind = None
    attempts = []
    count = Counter()
    last = -1
    current = None
    for row_no, row in enumerate(stream, 1):
        sessions.add((row["sessionId"], row["scenarioId"]))
        require(len(sessions) == 1 and all(isinstance(s, str) and s for s in next(iter(sessions))),
                "Keep event and research sessions separate")
        require(("signal" in row) != ("eventName" in row), "Ambiguous record")
        mode = "research" if "signal" in row else "event"
        require(kind in (None, mode), "Do not join the two independent clocks")
        kind = mode
        attempt, t = row["attempt"], number(row["simulationSeconds"])
        require(type(attempt) is int and attempt >= 0 and t >= 0)
        action = row.get("eventName")
        if current is None or attempt != current["attempt"] or action == "AttemptStarted":
            current = dict(attempt=attempt, seed=None, timeline=[], gaze_absent_ms=[],
                           eye_samples=0, eye_hits=None, hazard_stop_ms=None)
            attempts.append(current)
            last, gap, hazard, withdrawal = -1, None, None, None
        require(t >= last, f"Clock reset without attempt boundary at row {row_no}")
        last, ms = t, round(t*1000)
        if mode == "research":
            signal = row["signal"]
            require(signal in ("eye-gaze", "camera-orientation", "bci"))
            require(type(row["measured"]) is bool)
            if signal == "eye-gaze":
                live = row["measured"] and row["source"] not in ("", "none", "player-camera")
                if not live:
                    count["eye_absent"] += 1
                    if gap is None:
                        gap = [ms, None]
                        current["gaze_absent_ms"].append(gap)
                elif row["note"]:
                    # Registration writes an availability row, even for a live tracker.
                    count["eye_metadata"] += 1
                else:
                    require(isinstance(row["source"], str) and row["unit"] == "deg")
                    number(row["yawDeg"])
                    number(row["pitchDeg"])
                    if gap is not None:
                        gap[1] = ms
                        gap = None
                    current["eye_samples"] += 1
                    count["eye_samples"] += 1
            else:
                count[signal + ("_measured" if row["measured"] else "_absent")] += 1
        else:
            if action == "AttemptStarted":
                found = re.search(r"(?:^|;)seed=(-?[0-9]+)(?:;|$)", row["detail"])
                if found:
                    current["seed"] = int(found[1])
            # The original build only has warning/contact/goal events. Explicit
            # onset, withdrawal and physical stop must come from instrumentation.
            if action in ("VehicleConflictAtEntry", "NearMiss", "Collision", "CrossingEnd",
                          "AttemptResult", "HazardOnset", "InputWithdrawn", "MotionStopped"):
                count[action] += 1
                current["timeline"].append(dict(event=action, ms=ms))
                if action == "HazardOnset":
                    require(hazard is None, "Overlapping hazards require distinct identifiers")
                    hazard = ms
                elif action == "InputWithdrawn" and hazard is not None:
                    withdrawal = ms
                elif action == "MotionStopped" and withdrawal is not None:
                    if current["hazard_stop_ms"] is None:
                        current["hazard_stop_ms"] = []
                    current["hazard_stop_ms"].append(ms-hazard)
                    hazard = withdrawal = None
            if hazard is not None:
                current["open_hazard"] = True
            elif action == "MotionStopped":
                current["open_hazard"] = False
    require(kind, "Empty log")
    return dict(stream=kind, counters=dict(count), attempts=attempts, device_acceptance="NOT_TESTED")


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("root", type=Path)
    cli.add_argument("name")
    args = cli.parse_args()
    path = checked(args.root, args.name)
    with path.open(encoding="utf-8-sig") as f:
        report = street(json.loads(line) for line in f)
    print(json.dumps(dict(sha256=digest(path), **report), allow_nan=False, indent=2))
