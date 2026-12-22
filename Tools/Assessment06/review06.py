"""Local, anonymous assessment/06.1 audit. No inferred patient or device scores."""
import argparse
import json
import math
from collections import Counter, defaultdict
from pathlib import Path


def summarize(lines):
    trials = defaultdict(list)
    for line in lines:
        row = json.loads(line)
        if row["schema"] != "assessment/06.1" or row["autonomous"]:
            raise ValueError("Unexpected schema or unsupported voluntary score")
        key = (row["session"], row["trial"])
        values = trials[key]
        if (row["seq"] != len(values) + 1 or not math.isfinite(row["time"]) or
                not values and row["phase"] != "Ready" or
                values and (values[-1]["phase"] == "End" or row["time"] < values[-1]["time"])):
            raise ValueError(f"Broken sequence {key}")
        if values and any(row[f] != values[0][f] for f in
                          ("source", "assistance", "hand", "task", "lane", "slot", "build", "device", "retry")):
            raise ValueError(f"Trial identity changed {key}")
        values.append(row)
    attempts = []
    groups = defaultdict(Counter)
    for (session, trial), rows in trials.items():
        end = rows[-1]
        phases = Counter(r["phase"] for r in rows)
        closed = end["phase"] == "End"
        quality = end["quality"] if closed else "Incomplete"
        objects = [r["objectId"] for r in rows if r["phase"] == "Placed"]
        if len(objects) != len(set(objects)):
            raise ValueError("Duplicate object credit")
        if closed and quality == "Pass":
            task = end["task"]
            transfer = ("Acquired", "Hold", "Lift", "Move", "Release", "Placed")
            if task in ("Cup", "Cylinder", "Blocks"):
                if not objects or (task != "Blocks" and len(objects) != 1):
                    raise ValueError("Missing or repeated placement")
                for obj in objects:
                    stages = iter(r["phase"] for r in rows if r["objectId"] == obj)
                    if not obj or not all(stage in stages for stage in transfer):
                        raise ValueError("Unsupported object transfer")
                required = ("Cue", *transfer)
            else:
                required = {"Touch": ("Cue", "Reach", "Contact", "Return"),
                            "Pour": ("Cue", "Hold", "Move", "Upright")}[task]
            events = iter(r["phase"] for r in rows)
            if phases["TrackingLost"] or not all(phase in events for phase in required):
                raise ValueError("Unsupported success")
            if end["task"] == "Blocks" and end["validCount"] != len(objects):
                raise ValueError("Incorrect block count")
        channel = "/".join(end[k] for k in ("task", "hand", "source", "lane", "assistance"))
        if end["lane"] == "Highlight":
            channel += "/" + (end["gazeSource"] if end["highlightShown"] else "NotDelivered")
        stats = groups[channel]
        stats["attempts"] += 1
        stats[quality] += 1
        stats["valid"] += int(quality == "Pass")
        stats["missingEye"] += int(end.get("gazeSource") != "OpenXREye")
        stats["firstLookNotObserved"] += int(not phases["FirstLook"])
        stats["validItems"] += end.get("validCount", 0) if quality == "Pass" else 0
        for code in ("WrongLook", "WrongHand", "WrongObject", "EmptyGrip", "Slip", "Drop",
                     "MultiGrip", "Divider", "TrackingLost", "TrackingRecovered", "Recovered",
                     "PourInterrupted", "LookWithoutHold"):
            stats[code] += phases[code]
        stats["Timeout"] += int(closed and end["detail"] == "Timeout")
        stats["retried"] += int(end["retry"] > 0)
        stats["interrupted"] += int(quality in ("Interrupted", "Incomplete"))
        depth = {}
        for r in rows:
            if r["phase"] != "Depth":
                continue
            for field in ("beforeMm", "afterMm"):
                name = "/".join([r["observedHand"], r["role"], field])
                item = depth.setdefault(name, dict(peakMm=None, seconds=0., longestS=0.,
                                                   missing=0, last=-1, run=0., samples=0))
                if r["step"] <= item["last"]:
                    raise ValueError("Duplicate or reversed depth step")
                if r["step"] != item["last"] + 1:
                    item["run"] = 0.
                item["last"] = r["step"]
                if not r[field]:
                    item["missing"] += 1
                    item["run"] = 0.
                    continue
                mm, dt = float(r[field]), float(r["fixedSeconds"])
                if not math.isfinite(mm) or not 0 < dt < 1:
                    raise ValueError("Invalid depth or duration")
                item["samples"] += 1
                item["peakMm"] = max(item["peakMm"] or 0., -mm)
                item["run"] = item["run"] + dt if mm < 0 else 0.
                item["seconds"] += dt if mm < 0 else 0.
                item["longestS"] = max(item["longestS"], item["run"])
        for item in depth.values():
            del item["run"], item["last"]
            if not item["samples"]:
                item["seconds"] = item["longestS"] = None
        attempts.append(dict(session=session, trial=trial, slot=end["slot"], channel=channel,
                             quality=quality, events=phases, penetration=depth,
                             build=end["build"], device=end["device"], highlightShown=end.get("highlightShown"),
                             completedObjects=objects, result=end["detail"] if closed else None,
                             firstLookS=next((r["elapsed"] for r in rows if r["phase"] == "FirstLook"), None),
                             receivedMl=end["receivedMl"] or None, spilledMl=end["spilledMl"] or None,
                             bothSeconds=end["bothSeconds"] or None))
    return dict(groups=groups, trials=attempts, autonomousScore=None)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("events", type=Path)
    parser.add_argument("--glove-result", type=Path, help="Optional PracticeLog result.json, separate summary only")
    args = parser.parse_args()
    with args.events.open(encoding="utf-8-sig") as stream:
        result = summarize(stream)
    if args.glove_result:
        glove = json.loads(args.glove_result.read_text(encoding="utf-8-sig"))
        if not {"attempts", "interruptions", "count"} <= glove.keys():
            raise ValueError("Not a PracticeLog result")
        result["gloveSeparate"] = {k: glove.get(k) for k in
                                   ("attempts", "count", "interruptions", "exclusion", "independence")}
    print(json.dumps(result, indent=2, ensure_ascii=False, allow_nan=False))


if __name__ == "__main__":
    main()
