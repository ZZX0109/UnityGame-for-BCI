"""Join only explicitly linked attempts. Hazard onsets use independent simulation-time labels."""
import argparse
import json
import re
from pathlib import Path

from entry import require, number
from street import street
from acceptance import checked, digest


def paired(events, signals, marks=()):
    require(events and signals, "Empty street stream")
    key = (events[0].get("runId"), events[0]["scenarioId"])
    require(isinstance(key[0], str) and re.fullmatch("[0-9a-f]{32}", key[0]) and int(key[0], 16),
            "Need the shared run ID, not a timestamp match")
    for rows, mode in ((events, "event"), (signals, "research")):
        require(all((r.get("runId"), r["scenarioId"]) == key for r in rows), "Different run or scenario")
        require(street(rows)["stream"] == mode, "Wrong stream")
    require(events[0]["sessionId"] != signals[0]["sessionId"], "Expected independent files")
    starts = {}
    for row in events:
        if row["eventName"] == "AttemptStarted":
            a = row["attempt"]
            require(a > 0 and a not in starts, "Duplicate attempt")
            starts[a] = round(1000 * row["simulationSeconds"])
    require(starts and all(r["attempt"] in starts and
            round(r["simulationSeconds"]*1000) >= starts[r["attempt"]] for r in signals), "No matching start")
    labels = {}
    for mark in marks:
        require((mark["runId"], mark["scenarioId"]) == key, "Label run mismatch")
        a, onset = mark["attempt"], mark["onsetMs"]
        require(type(a) is int and a in starts and type(onset) is int and onset >= starts[a]
                and re.fullmatch("[0-9a-f]{64}", mark["evidenceSha256"]), "Invalid independent onset")
        labels.setdefault(a, []).append(mark)
    attempts = []
    for a, start in starts.items():
        rows = [r for r in signals if r["attempt"] == a]
        channel = street(rows)["attempts"][0] if rows else None
        moves = []
        walking = pending = None
        active = False
        for r in events:
            if r["attempt"] != a:
                continue
            event, t = r["eventName"], round(1000*number(r["simulationSeconds"]))
            if event == "AttemptStarted":
                active = True
            if not active:
                continue
            if event == "MotionStarted":
                walking, pending = t, None
            elif event == "InputWithdrawn" and walking is not None:
                pending = (walking, t)
                walking = None
            elif event == "MotionStopped" and pending is not None:
                moves.append(dict(start_ms=pending[0], withdraw_ms=pending[1], stop_ms=t))
                pending = None
            elif event in ("MotionInterrupted", "Paused", "SegmentStarted", "SegmentCompleted",
                           "Collision", "AttemptResult", "ReturnedToMenu"):
                walking = pending = None
        observations = []
        used = set()
        for mark in labels.get(a, []):
            onset = mark["onsetMs"]
            matches = [i for i, m in enumerate(moves) if m["start_ms"] <= onset < m["withdraw_ms"]]
            require(len(matches) <= 1 and not used.intersection(matches), "Ambiguous onset mapping")
            used.update(matches)
            hit = moves[matches[0]] if matches else None
            observations.append(dict(onset_ms=onset, evidence_sha256=mark["evidenceSha256"],
                                     withdrawal_ms=hit["withdraw_ms"] if hit else None,
                                     stopped_ms=hit["stop_ms"] if hit else None,
                                     hazard_stop_ms=hit["stop_ms"]-onset if hit else None))
        attempts.append(dict(attempt=a, start_ms=start, research=channel, stops=moves,
                             annotated=observations, hazard_stop_ms=[r["hazard_stop_ms"] for r in observations
                             if r["hazard_stop_ms"] is not None] or None))
    return dict(run_id=key[0], scenario=key[1], attempts=attempts, device_acceptance="NOT_TESTED")


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("root", type=Path)
    cli.add_argument("events")
    cli.add_argument("research")
    cli.add_argument("--marks")
    args = cli.parse_args()
    files = [checked(args.root, n) for n in (args.events, args.research, args.marks) if n]
    streams = [[json.loads(line) for line in f.read_text(encoding="utf-8-sig").splitlines()] for f in files]
    print(json.dumps(dict(sha256=[digest(f) for f in files], **paired(*streams)), indent=2, allow_nan=False))
