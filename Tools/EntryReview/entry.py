"""Independent checklist and normalized host-event audit. Never launches or controls a host."""
import argparse
from collections import Counter
import csv
import hashlib
import json
import math
from pathlib import Path
import re

GAMES = ("pointer", "rhythm", "traffic", "hanoi", "claw", "luban", "sokoban")


def require(condition, msg="invalid host record"):
    if not condition:
        raise ValueError(msg)


def inventory(file, revision):
    require(re.fullmatch("[0-9a-f]{40}", revision))
    with file.open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream))
    require(len(rows) == 61 and {r["case_id"] for r in rows} == {f"V5-{i:03d}" for i in range(1,62)})
    require({r["module"] for r in rows} == {*GAMES, "repo", "all", "release"})
    cases = []
    for row in rows:
        require(row["status"] in ("PASS","FAIL","NOT_TESTED","BLOCKED") and row["priority"] in ("P0","P1","P2"))
        require(row["status"] != "PASS" or row["actual_evidence"].strip())
        cases.append(dict(case=row["case_id"], module=row["module"], priority=row["priority"],
                          check=row["check"], required=row["evidence_required"],
                          previous=row["status"], previous_reference=row["actual_evidence"],
                          rerun="NOT_TESTED", new_evidence=None, owner=None))
    return dict(revision=revision, sha256=hashlib.sha256(file.read_bytes()).hexdigest(),
                previous=dict(Counter(r["previous"] for r in cases)),
                pending_p0=sum(r["previous"] != "PASS" and r["priority"] == "P0" for r in cases),
                cases=cases)


def number(x):
    require(type(x) in (float,int) and math.isfinite(x))
    return x


def point(x):
    require(isinstance(x, list) and len(x) == 2)
    return tuple(number(i) for i in x)


def audit(doc):
    require(doc["schema"] == "host-trace/1" and doc["module"] in GAMES)
    game = doc["module"]
    require(doc["source"] in ("fixture","export") and type(doc["seed"]) is int)
    active = paused = ended = held = finished = False
    active_ms = last = 0
    inputs, issues, times, timings, errors = set(), [], [], [], []
    stats = Counter()
    mode = direction = hazard = hold_start = None
    stack = []
    require(isinstance(doc["events"],list) and doc["events"])
    for i, e in enumerate(doc["events"], 1):
        t, kind, source = e["ms"], e["event"], e["input"]
        require(type(t) is int and t >= last and source in ("mouse","keyboard","host","bci","system"))
        if active and not paused:
            active_ms += t-last
        last = t
        def flag(why):
            issues.append(dict(row=i, ms=t, reason=why))
        if ended:
            flag("after_end")
        elif kind == "start":
            if active or (game == "pointer" and source != "mouse"):
                flag("start_rejected")
                continue
            mode = e.get("mode", game)
            if game == "pointer":
                require(mode in ("aim","pursuit"))
            active = True
        elif not active:
            flag("before_start")
        elif kind in ("cancel","finish"):
            ended = True
            finished = kind == "finish"
            if kind == "cancel":
                stats["awards"] = 0
            if held:
                stats["unfinished_holds"] += 1
        elif kind in ("pause","blur","resume"):
            paused = kind != "resume"
            direction = None
        elif paused:
            if kind == "up" and game == "rhythm":
                held = False
                stats["cancelled_holds"] += 1
            else:
                flag("during_pause")
        else:
            if source != "system":
                inputs.add(source)
            if game == "pointer" and kind in ("shot","sample"):
                require(all(type(e[key]) is int and e[key] >= 0 for key in ("draw_frame","input_frame")))
                if (kind == "shot") != (mode == "aim") or e["draw_frame"] != e["input_frame"]:
                    flag("wrong_mode_or_frame")
                    continue
                scale = number(e["scale"])
                require(scale > 0)
                pixel, origin = point(e["screen_px"]), point(e["origin_px"])
                local = [(a-b)/scale for a,b in zip(pixel,origin)]
                delta = math.dist(local, point(e["drawn_logical"]))
                errors.append(delta)
                if delta > 2:
                    flag("alignment")
                stats[kind] += 1
            elif game == "rhythm" and kind in ("down","up"):
                if (kind == "down") == held:
                    flag("duplicate_edge")
                    continue
                held = not held
                if held:
                    hold_start = active_ms
                else:
                    duration = active_ms-hold_start
                    times.append(duration)
                    require(number(doc["hold_ms"]) > 0)
                    stats["short" if duration < doc["hold_ms"] else "full"] += 1
            elif game == "traffic" and kind in ("direction","withdraw","hazard","position","gaze"):
                if kind == "direction":
                    direction = e["direction"]
                    require(direction in (-1,1))
                elif kind == "withdraw":
                    direction = None
                elif kind == "hazard":
                    if hazard is not None:
                        flag("unresolved_hazard")
                    hazard = active_ms
                elif kind == "gaze":
                    if e["sensor"] == "eye" and e["valid"] is True:
                        stats["eye_hits"] += int(e["on_target"] is True)
                        stats["eye_samples"] += 1
                    else:
                        stats["gaze_unknown"] += 1
                else:
                    step = number(e["delta"])
                    if step and (not direction or direction*step < 0):
                        flag("movement_after_stop")
                    if hazard is not None and not step:
                        timings.append(active_ms-hazard)
                        hazard = None
                    a,b = point(e["player"]),point(e["vehicle"])
                    require(a[0] < a[1] and b[0] < b[1] and type(e["same_lane"]) is bool)
                    stats["collision_samples"] += int(e["same_lane"] and max(a[0],b[0]) < min(a[1],b[1]))
                    stats["goal_samples"] += int(e["at_goal"] is True)
            elif game == "claw" and kind in ("preview","confirm"):
                if kind == "preview":
                    if "error" in e or "result" in e:
                        flag("early_disclosure")
                elif stats["confirmed"]:
                    flag("duplicate_confirm")
                else:
                    stats["confirmed"] = 1
                    stats["awards"] = int(e["hit"] is True)
            elif game in ("sokoban","hanoi","luban") and kind in ("move","undo","reset"):
                before, after = e["before"], e["after"]
                if before != (stack[-1] if stack else doc["initial"]):
                    flag("discontinuity")
                    continue
                if kind == "reset":
                    stack.clear()
                elif kind == "undo":
                    if stack:
                        stack.pop()
                        stats["undos"] += 1
                    else:
                        stats["empty_undo"] += 1
                elif e["legal"] is True and before != after:
                    stack.append(after)
                    stats["moves"] += 1
                else:
                    stats["refused"] += 1
                if after != (stack[-1] if stack else doc["initial"]):
                    flag("illegal_progress")
            else:
                flag("unsupported_event")
    input_type = "mixed" if len(inputs)>1 else next(iter(inputs), "none")
    return dict(module=game, mode=mode, source=doc["source"], seed=doc["seed"], input=input_type,
                ended=ended, eligible_bci=finished and hazard is None and input_type=="bci"
                and doc["source"]=="export" and not issues and not held and not paused,
                active_ms=active_ms, counters=dict(stats), hold_ms=times,
                alignment_error=errors, hazard_stop_ms=timings, open_hazard=hazard is not None,
                eye_hits=stats["eye_hits"] if stats["eye_samples"] else None, issues=issues)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    choice = p.add_mutually_exclusive_group(required=True)
    choice.add_argument("--matrix", type=Path)
    choice.add_argument("--trace", type=Path)
    p.add_argument("--revision")
    p.add_argument("--out", type=Path, required=True)
    a = p.parse_args()
    if a.matrix and not a.revision:
        p.error("--matrix requires --revision")
    data = inventory(a.matrix, a.revision) if a.matrix else audit(json.loads(a.trace.read_bytes()))
    with a.out.open("x", encoding="utf-8") as f:
        json.dump(data, f, indent=2, ensure_ascii=False, allow_nan=False)


if __name__ == "__main__":
    main()
