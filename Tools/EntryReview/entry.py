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


CHANNELS = ("mouse", "keyboard", "host", "bci", "unknown")


def provenance(samples, declared=None):
    """Observed spans only. Gaps, pauses and intervals after the last sample are not imputed."""
    require(declared is None or declared in CHANNELS)
    spans, seen = [], set()
    previous = -1
    split = False
    for ms, channel in samples:
        require(type(ms) is int and ms >= previous and (channel is None or channel in CHANNELS))
        previous = ms
        if channel is None:  # pause or focus boundary
            split = True
            continue
        if split or not spans or spans[-1]["channel"] != channel:
            spans.append(dict(channel=channel, first_ms=ms, last_ms=ms, samples=0))
        spans[-1]["last_ms"] = ms
        spans[-1]["samples"] += 1
        seen.add(channel)
        split = False
    takeover = "mouse" in seen and (declared == "bci" or "bci" in seen)
    return dict(group="mixed" if len(seen) > 1 or takeover else next(iter(seen), "none"),
                mouse_takeover=takeover, unknown="unknown" in seen, spans=spans)


def audit(doc):
    require(doc["schema"] == "host-trace/1" and doc["module"] in GAMES)
    game = doc["module"]
    require(doc["source"] in ("fixture","export") and type(doc["seed"]) is int)
    active = paused = ended = held = finished = False
    active_ms = last = 0
    samples, issues, times, timings, errors = [], [], [], [], []
    timeline, invalid_gaze = [], []
    withdrawn = gaze_gap = island = None
    rearm = False
    require(doc.get("pause_policy", "freeze") in ("freeze","release"))
    stats = Counter()
    mode = direction = hazard = hold_start = None
    stack = []
    require(isinstance(doc["events"],list) and doc["events"])
    for i, e in enumerate(doc["events"], 1):
        t, kind, source = e["ms"], e["event"], e["input"]
        require(type(t) is int and t >= last and source in (*CHANNELS, "system"))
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
            if paused == (kind != "resume"):
                flag("duplicate_pause_boundary")
            samples.append((active_ms, None))
            paused = kind != "resume"
            if game == "rhythm" and held and paused and doc.get("pause_policy") == "release":
                held = False
                rearm = True
                stats["cancelled_holds"] += 1
            direction = None
        elif paused:
            if kind == "up" and game == "rhythm" and (held or rearm):
                if rearm:
                    stats["orphan_release"] += 1
                    continue
                held = False
                stats["cancelled_holds"] += 1
            else:
                flag("during_pause")
        else:
            is_input = kind in ("shot","sample","down","up","direction","withdraw",
                                "confirm","move","undo","reset")
            if is_input:
                samples.append((active_ms, "unknown" if source == "system" else source))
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
                if rearm and kind == "up":
                    stats["orphan_release"] += 1
                    continue
                rearm = False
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
            elif game == "traffic" and kind in ("direction","withdraw","hazard","position","gaze","island_enter","island_exit"):
                if kind != "position" and kind != "gaze":
                    timeline.append(dict(event=kind,ms=active_ms))
                if kind == "island_enter":
                    if island is not None:
                        flag("duplicate_island")
                    island = active_ms
                elif kind == "island_exit":
                    if island is None or direction is None:
                        flag("bad_island_resume")
                    else:
                        stats["island_wait_ms"] += active_ms-island
                        stats["island_resumes"] += 1
                    island = None
                elif kind == "direction":
                    if withdrawn is not None:
                        flag("direction_before_stop_evidence")
                        withdrawn = None
                    direction = e["direction"]
                    require(type(direction) is int and direction in (-1,1))
                elif kind == "withdraw":
                    direction = None
                    withdrawn = active_ms
                elif kind == "hazard":
                    if hazard is not None:
                        flag("unresolved_hazard")
                    hazard = active_ms
                elif kind == "gaze":
                    if e["sensor"] == "eye" and e["valid"] is True:
                        if gaze_gap is not None:
                            invalid_gaze.append([gaze_gap, active_ms])
                            gaze_gap = None
                        require(type(e["on_target"]) is bool)
                        stats["eye_hits"] += int(e["on_target"] is True)
                        stats["eye_samples"] += 1
                    else:
                        if gaze_gap is None:
                            gaze_gap = active_ms
                        stats["gaze_unknown"] += 1
                else:
                    step = number(e["delta"])
                    if step and (not direction or direction*step < 0):
                        flag("movement_after_stop")
                    if not step and withdrawn is not None:
                        timeline.append(dict(event="stop", ms=active_ms, withdraw_stop_ms=active_ms-withdrawn))
                        if hazard is not None and withdrawn >= hazard:
                            timings.append(active_ms-hazard)
                            hazard = None
                        withdrawn = None
                    a,b = point(e["player"]),point(e["vehicle"])
                    require(a[0] < a[1] and b[0] < b[1] and type(e["same_lane"]) is bool)
                    collision = e["same_lane"] and max(a[0],b[0]) < min(a[1],b[1])
                    if collision:
                        timeline.append(dict(event="collision_sample", ms=active_ms))
                        if island is not None:
                            flag("island_collision")
                    stats["collision_samples"] += int(collision)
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
    if withdrawn is not None:
        issues.append(dict(row=i, ms=last, reason="missing_stop_evidence"))
    if gaze_gap is not None:
        invalid_gaze.append([gaze_gap, active_ms])
    channels = provenance(samples, doc.get("declared_input"))
    input_type = channels["group"]
    return dict(module=game, mode=mode, source=doc["source"], seed=doc["seed"], input=input_type,
                channels=channels, timeline=timeline, invalid_gaze_ms=invalid_gaze,
                ended=ended, eligible_bci=finished and withdrawn is None and hazard is None and input_type=="bci"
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
