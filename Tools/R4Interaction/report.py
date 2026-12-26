"""Audit a single NL-OTH trial from disk. No recovery by reordering an individual stream."""
import argparse
from collections import Counter
import json
import math
from pathlib import Path

EVENTS = {
    "O": set("touch push grab lift release placed slip lost reset rejected".split()),
    "T": set("tool_grab tool_open tip_contact clamp tool_lift unclamp tool_release lost reset rejected".split()),
    "H": set("observation request simulated driver_ack unsupported driver_refused cooldown refused".split()),
}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def rows(path, feedback):
    previous = 0
    for line_no, text in enumerate(path.read_text(encoding="utf-8-sig").splitlines(), 1):
        where = f"{path.name} line {line_no}"
        row = json.loads(text, parse_constant=lambda x: require(False, f"{where} {x}"))
        require(row["schema"] == "nl-lab/1" and row["module"] in EVENTS, where)
        require((row["module"] == "H") == feedback, where + " wrong stream")
        require(row["event"] in EVENTS[row["module"]], where + " unknown event")
        for key in ("seq", "step", "t_us", "object_id", "tool_id"):
            require(type(row[key]) is int and row[key] >= 0, f"{where} {key}")
        require(row["seq"] > previous, where + " duplicate / reordered")
        previous = row["seq"]
        require(row["side"] in {"left", "right", "none"}, where + " side")
        require(type(row["valid"]) is bool and type(row["assisted"]) is bool, where + " flags")
        yield row


def audit(folder):
    main = list(rows(folder/"events.jsonl", False))
    feedback = list(rows(folder/"feedback.jsonl", True))
    require(bool(main), "empty trial")
    start = main[0]
    require(start["event"] == "reset" and start["reason"] == "start" and start["step"] == 0, "missing start")
    require(start["trial_id"] and start["layout"] and start["condition"] and type(start["seed"]) is int,
            "incomplete trial metadata")
    dt = start["fixed_dt_s"]
    require(0 < dt < 1 and start["source"] in ("synthetic", "live", "replay"), "clock/source")
    require(start["input"] != "simulated" or start["source"] == "synthetic", "simulated provenance")
    seen, pending, placed, grabbed, released, lifted = {}, set(), set(), set(), set(), set()
    clamp, last_step = 0, -1
    counts = Counter()
    for row in sorted(main+feedback, key=lambda r:r["seq"]):
        seq, step, obj, event = row["seq"], row["step"], row["object_id"], row["event"]
        require(seq == len(seen)+1 and step >= last_step, f"gap or reversal at {seq}")
        require(all(row[k] == start[k] for k in ("trial_id","clock","source")), "mixed trial")
        require(abs(row["t_us"]-round(dt*step*1e6)) <= 1, f"time mismatch at {seq}")
        last_step = step
        seen[seq] = row
        counts[row["module"]+"."+event] += 1
        if row["module"] == "H":
            require(row["measurement"] is None and row["latency_us"] is None, "unverified force or latency")
            if event == "observation":
                proxy = row["proxy"]
                require((row["valid"] and proxy is not None and math.isfinite(proxy) and 0 <= proxy <= 1)
                        or (not row["valid"] and proxy is None), "proxy validity")
                continue
            ref = row["source_seq"]
            anchor = seen.get(ref)
            require(anchor and anchor["event"] == "observation" and anchor["valid"] and
                    all(anchor[k] == row[k] for k in ("step","object_id","tool_id","side","zone","reason")),
                    "orphan feedback")
            require(0 <= row["amplitude"] <= .451, "intensity")
            if event == "request":
                require(ref not in pending, "duplicate request")
                pending.add(ref)
            else:
                require(ref in pending, "missing request")
                pending.remove(ref)
                require(event != "simulated" or start["condition"] == "Fake", "false simulated receipt")
                require(event != "driver_ack" or start["condition"] == "Controller", "false driver receipt")
        elif row["module"] == "T":
            require(row["tool_id"] > 0 and row["gap_mm"] >= 0, "tool metadata")
            if event == "clamp":
                require(not clamp and obj > 0 and obj == row["left_tip"] == row["right_tip"]
                        and row["clamp_owner"] == obj and row["handle_owner"] in (1,2), "invalid clamp")
                clamp = obj
            elif event in {"unclamp", "lost", "reset"}:
                if event == "unclamp":
                    require(obj == clamp and clamp > 0 and row["handle_owner"] in (1,2), "invalid unclamp")
                clamp = 0
        elif event == "grab":
            require(obj > 0 and obj not in grabbed, "duplicate drive")
            grabbed.add(obj)
            released.discard(obj)
            lifted.discard(obj)
        elif event == "lift":
            require(obj in grabbed, "unowned lift")
            lifted.add(obj)
        elif event in {"release","lost","slip"}:
            if event == "lost" and obj == 0:
                continue
            require(obj in grabbed, "unowned release")
            grabbed.remove(obj)
            if event == "release":
                released.add(obj)
        elif event == "placed":
            require(obj in released and obj in lifted and obj not in placed and obj != clamp, "invalid score")
            placed.add(obj)
    require(not pending, "unmatched requests")
    require(start["condition"] != "Off" or not feedback, "silent mode generated feedback")
    return dict(trial_id=start["trial_id"], build=start.get("build"), source=start["source"],
                condition=start["condition"], layout=start["layout"], seed=start["seed"], clock=start["clock"],
                placed=sorted(placed), active_clamp=clamp, events=dict(counts),
                rejected=[(r["step"],r.get("reason")) for r in main if not r["valid"]])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    args = parser.parse_args()
    print(json.dumps(audit(args.folder), ensure_ascii=False, indent=2))
