"""Offline measurements and next-trial previews. Inputs must pass the R4 audit."""
import csv
import json
import math
from collections import Counter, defaultdict
from pathlib import Path
from random import Random
from statistics import mean, median, pstdev

if __package__:
    from .report import audit_streams, rows, require
else:
    from report import audit_streams, rows, require


def trajectory(runs, dt, tau_ms=0):
    """Do not join different holds, gaps, hands or objects. Time is in seconds."""
    decay = math.exp(-1000*dt/tau_ms) if tau_ms else 0
    path = straight = elapsed = jerk2 = error2 = points = derivatives = 0
    for segment in runs:
        if len(segment)<2:
            continue
        previous = start = segment[0][1:]
        positions = [previous]
        for sample in segment[1:]:
            current = tuple(decay*a+(1-decay)*b for a,b in zip(previous,sample[1:]))
            path += math.dist(previous,current)
            error2 += math.dist(current,sample[1:])**2
            elapsed += dt
            previous = current
            positions.append(current)
        straight += math.dist(start,previous)
        points += len(positions)
        for a,b,c,d in zip(positions,positions[1:],positions[2:],positions[3:]):
            jerk2 += sum((w-3*z+3*y-x)**2 for x,y,z,w in zip(a,b,c,d))
            derivatives += 1
    return dict(tau_ms=tau_ms, length_mm=round(path*1000,3) if points else None,
                efficiency=round(straight/path,5) if path else None,
                speed_mm_s=round(1000*path/elapsed,3) if elapsed else None,
                jerk_rms_m_s3=round(math.sqrt(jerk2/derivatives)/dt**3,3) if derivatives else None,
                shift_rms_mm=round(math.sqrt(error2/points)*1000,4) if points else None)


def hold_windows(events, tool, last_step):
    """Each fixed step belongs to at most one holder of an object. Stop is exclusive."""
    tracked = "wait_v" in events[0]
    windows, active = [], {}
    for row in events:
        obj, kind = row["object_id"], row["event"]
        if row["module"]!="O" or obj==tool or not obj:
            continue
        if kind=="grab":
            window = dict(id=obj,side=row["side"],owner=row.get("owner"),start=row["step"],
                          stop=last_step+1,held_until=last_step+1,outcome="unfinished",samples=0,
                          departure_missing_steps=0 if "departure_gap_v" in events[0] else None,
                          retained_missing_steps=0 if "hold_gap_v" in events[0] else None,
                          waits=[],cancelled=0 if tracked else None,pending_open_step=None)
            active[obj] = window
            windows.append(window)
        elif kind=="hold_gap":
            active[obj]["retained_missing_steps"] += row["step"]-row["previous_step"]-1
        elif kind=="opening_wait":
            active[obj]["waits"].append(row["step"])
            if row["step"]==last_step:
                active[obj]["pending_open_step"] = row["wait_since"]
        elif kind=="opening_cancelled":
            active[obj]["cancelled"] += 1
        elif kind=="motion":
            active[obj]["samples"] += 1
        elif kind in ("release","lost","slip") and obj in active:
            window = active.pop(obj)
            if "last_hold_step" in row:
                window["departure_missing_steps"] = row["step"]-row["last_hold_step"]-1
            window.update(stop=row.get("open_request_step") or row["step"],held_until=row["step"],
                          outcome="handoff" if row.get("handoff_to") else kind)
    enabled = "motion_v" in events[0]
    for window in windows:
        # The final, confirmed release already cuts off the sampling interval.
        # Subtract only observed waits before that cutoff, never a guessed gap.
        waits = window.pop("waits")
        window["wait_steps"] = len(waits) if tracked else None
        expected = window["stop"]-window["start"]-sum(t<window["stop"] for t in waits)
        window["coverage"] = window["samples"]/expected if enabled and expected else None
        window["expected"] = expected if enabled else None
        if not enabled:
            window["samples"] = None
        else:
            require(0<=window["samples"]<=expected, "motion outside hold")
    return windows


def coverage(windows, enabled, tracked):
    status, samples, expected = "off", None, None
    if enabled:
        expected = sum(w["expected"] for w in windows)
        samples = sum(w["samples"] for w in windows)
        status = ("no_hold" if not expected else "missing" if not samples else
                  "complete" if samples==expected else "partial")
    deltas = Counter()
    for w in windows:
        deltas[w["start"]] += 1
        deltas[w["held_until"]] -= 1
    active = peak = 0
    for tick in sorted(deltas):
        active += deltas[tick]
        peak = max(active,peak)
    return dict(motion_status=status,motion_samples=samples,motion_expected=expected,
                simultaneous_peak=peak,
                cancelled_openings=sum(w["cancelled"] for w in windows) if tracked else None,
                pending_openings=sum(w["pending_open_step"] is not None for w in windows) if tracked else None,
                motion_coverage=samples/expected if expected else None,
                unfinished_holds=sum(w["outcome"]=="unfinished" for w in windows),
                handoffs=sum(w["outcome"]=="handoff" for w in windows))


def measure(folder):
    # Audit exactly the two in-memory streams used for analysis.
    events = list(rows(folder/"events.jsonl",False))
    hints = list(rows(folder/"feedback.jsonl",True))
    result = audit_streams(iter(events),iter(hints),rejection_limit=0)
    start = events[0]
    tool = start.get("jaw_tool",0)
    dt = start["fixed_dt_s"]
    objects = sorted({a["object_id"] for a in result["acquisitions"] if a["object_id"]!=tool})
    summaries = result["object_summaries"]
    windows = hold_windows(events,tool,result["last_step"])
    capture = coverage(windows,"motion_v" in start,"wait_v" in start)
    # A disabled trajectory cannot make a known interruption eligible.
    capture["retained_missing_steps"] = (sum(w["retained_missing_steps"] for w in windows)
                                         if "hold_gap_v" in start else None)
    capture["departure_missing_steps"] = (sum(w["departure_missing_steps"] for w in windows)
                                          if "departure_gap_v" in start else None)
    # Keep handle interruptions out of object counts without clearing the
    # training exclusion. A hand change can invalidate both on the same step.
    gaps = {(d["step"],d["object_id"],d["side"]):d for d in result["departures"] or []
            if d["reason"]=="sample_gap"}
    capture["gap_departures"] = (sum(obj!=tool for _,obj,_ in gaps)
                                 if result["departures"] is not None else None)
    capture["handle_gap_departures"] = (sum(obj==tool for _,obj,_ in gaps)
                                        if tool and result["departures"] is not None else None)
    usable = (result["status"]=="ended" and result["stop_reason"]=="Manual" and
              bool(objects) and not capture["unfinished_holds"])
    drops = sum(r["drops"] for r in summaries if r["object_id"]!=tool) if summaries else None
    depths = [s["peak_m"] for s in summaries or [] if s["peak_m"] is not None and s["object_id"]!=tool]
    timing = [r["open_delay_ms"] for r in result["departures"] or [] if r["open_delay_ms"] is not None and r["object_id"]!=tool]
    # One jaw loss produces both a tool edge and a matching object edge.
    # Keep both in the audit but show one physical loss on the timeline.
    jaw_losses = {(d["step"],d["object_id"],d["side"]) for d in result["tool_detachments"] or []
                  if d["outcome"]=="lost"}
    track, segments, timeline = {}, [], []
    for event in events:
        obj = event["object_id"]
        kind = event["event"]
        if kind=="motion":
            if obj==tool:
                continue
            prev = track.get(obj)
            if not prev or prev["points"][-1][0]+1!=event["step"]:
                prev = dict(id=obj,side=event["side"],points=[])
                track[obj] = prev
                segments.append(prev)
            prev["points"].append([event[k] for k in ("step","x_m","y_m","z_m")])
        elif kind in ("hold_gap","opening_wait","opening_cancelled","grab","lift","release","lost","slip","placed","clamp","unclamp","slip_warning","rejected"):
            if (event["module"]=="O" and kind in ("lost","slip") and
                    (event["step"],obj,event["side"]) in jaw_losses):
                continue
            if kind=="opening_wait" and event["step"]!=event["wait_since"]:
                continue
            if kind in ("hold_gap","grab","lost","release","slip"):
                track.pop(obj,None)
            if kind=="release" and event.get("handoff_to"):
                kind="handoff"
            entry = dict(t=event["step"],id=obj,event=kind,side=event["side"],reason=event.get("reason"))
            key = event["step"],obj,event["side"]
            if kind=="lost" and key in gaps:
                if key in jaw_losses:
                    entry["tool_reason"] = entry["reason"]
                entry.update(reason="sample_gap",missing_steps=gaps[key]["missing_steps"])
            timeline.append(entry)
    zones = defaultdict(list)
    for h in hints:
        if h["event"]=="observation" and h["valid"] and h["proxy"] is not None:
            zones[(h["side"],h["zone"])].append(h["proxy"])
    matrix = [[round(mean(zones[(side,z)]),4) if zones[(side,z)] else None for z in range(8)]
              for side in ("left","right")]
    metrics = dict(trial_id=result["trial_id"],source=result["source"],clock=result["clock"],
                   condition=result["condition"],build=result["build"],layout=result["layout"],
                   seed=result["seed"],status=result["status"],stop_reason=result["stop_reason"],
                   usable=usable,tool=tool,dt=dt,steps=result["last_step"],
                   duration_s=round(dt*result["last_step"],4),acquired=len(objects),
                   placed=len(result["placed"]),drops=drops,wrong=result["last_totals"]["wrong"],
                   placed_fraction=len(result["placed"])/len(objects) if usable else None,
                   peak_mm=round(max(depths)*1000,4) if depths else None,
                   open_delay_ms=median(timing) if timing else None)
    metrics.update(capture)
    causes = Counter(gaps.get((r["step"],r["object_id"],r["side"]),r)["reason"]
                     for r in result["tool_detachments"] or [] if r["outcome"]=="lost")
    causes.update(r["reason"] for r in result["departures"] or []
                  if r["reason"] and r["previous_owner"]!=3 and r["object_id"]!=tool)
    roster = [r["id"] for r in start.get("settle_rules",[]) if r["id"]!=tool]
    actors = sorted({(a["object_id"],a["side"]) for a in result["acquisitions"] if a["object_id"]!=tool})
    return dict(metrics=metrics, holds=windows, actors=actors, roster=roster, targets=objects, segments=segments, timeline=timeline, zones=matrix,
                causes=dict(causes), departures=result["departures"], tool_detachments=result["tool_detachments"])


def plan(prior, seed, tool, roster):
    """Synthetic practice references only. A decision uses completed prior trials only."""
    recent = prior[-3:]
    actions = [2,6,12]
    direction = 0
    if len(recent)==3:
        if all(r["placed_fraction"]==1 and not r["drops"] and r["wrong"]==0 for r in recent):
            direction = 1
        elif sum(r["drops"]>0 or r["placed_fraction"]<.6 for r in recent)>=2:
            direction = -1
    tau = {-1:80,0:40,1:20}[direction]
    count = len(roster)
    size = count if tool or count not in actions else actions[max(0,min(2,actions.index(count)+direction))]
    ids = list(roster) if size==count else list(range(101,101+size))
    Random(seed+len(prior)).shuffle(ids)
    return dict(evidence=len(recent),level_change=direction,reference_order=ids,tau_ms=tau)


def analyse(folders):
    batch, seen, history, durations = [], set(), defaultdict(list), defaultdict(list)
    for folder in folders:
        trial = measure(Path(folder))
        m = trial["metrics"]
        require(m["trial_id"] not in seen, "duplicate trial or snapshot from same trial")
        seen.add(m["trial_id"])
        # Do not pool trials with different rosters, clock, source or cue condition.
        group = tuple(m[k] for k in ("source","clock","build","tool","condition","layout","seed","dt"))
        # Same-step acquisition order depends on scene enumeration. Use only
        # the initial grip(s) to select a prior before observing the next move.
        by_step = defaultdict(list)
        for hold in trial["holds"]:
            by_step[hold["start"]].append((hold["id"],hold["side"],hold["owner"]))
        route = tuple(tuple(sorted(grips)) for grips in by_step.values())
        group += (tuple(sorted(trial["roster"])),m["motion_status"]!="off")
        prior = history[group+route[:1]]
        # Elapsed-time comparisons also require the same handoff direction
        # and target order. Never treat a partial path as a full-trial metric.
        matched = durations[group+route]
        runs = [seg["points"] for seg in trial["segments"]] if m["motion_status"]=="complete" and m["usable"] else []
        counts = len(trial["roster"])
        before = plan(prior,m["seed"],m["tool"],trial["roster"])
        trial["comparison"] = {name:trajectory(runs,m["dt"],tau)
                               for name,tau in (("off",0),("fixed",40),("adaptive",before["tau_ms"]))}
        m.update(trial["comparison"]["off"])
        m["training_eligible"] = bool(m["usable"] and counts and m["acquired"]==counts
                and m["wrong"] is not None and m["drops"] is not None and not m["unfinished_holds"]
                and not m["retained_missing_steps"] and not m["gap_departures"] and not m["handle_gap_departures"]
                and m["motion_status"] in ("complete","off"))
        if m["training_eligible"]:
            prior.append(m)
            if m["placed_fraction"]==1:
                matched.append(m["duration_s"])
        trial["next"] = plan(prior,m["seed"],m["tool"],trial["roster"]) if counts and route else None
        times = matched[-6:]
        trial["trend"] = dict(matches=len(matched), durations_s=times,
            duration_cv=round(pstdev(times)/mean(times),4) if len(times)>=3 and mean(times)>0 else None,
            duration_ratio=round(median(times[3:])/median(times[:3]),4)
                if len(times)==6 and median(times[:3]) else None)
        batch.append(trial)
    require(batch, "no trials selected")
    return batch


def write_tables(batch, destination):
    destination.mkdir(parents=True,exist_ok=False)
    (destination/"study.json").write_text(json.dumps(batch,ensure_ascii=False,allow_nan=False,indent=2),encoding="utf-8")
    with (destination/"metrics.csv").open("w",newline="",encoding="utf-8-sig") as output:
        writer = csv.DictWriter(output,fieldnames=list(batch[0]["metrics"]))
        writer.writeheader()
        for trial in batch:
            writer.writerow({k:("'"+v if isinstance(v,str) and v.lstrip().startswith(("=","+","-","@")) else v)
                             for k,v in trial["metrics"].items()})


def render(batch):
    template = Path(__file__).with_name("study.html").read_text(encoding="utf-8")
    payload = json.dumps(batch,ensure_ascii=False,allow_nan=False,separators=(",",":"))
    return template.replace("@@TRIALS@@",payload.replace("<","\\u003c").replace(">","\\u003e").replace("&","\\u0026"))


def main():
    import argparse
    import subprocess
    import tempfile
    cli = argparse.ArgumentParser(description="Audit trial directories in the given order and write a local offline study")
    cli.add_argument("folders",nargs="*",type=Path)
    cli.add_argument("--out",type=Path,required=True,help="new directory only")
    demo = cli.add_mutually_exclusive_group()
    for flag,desc in (("--demo","generate and audit eight synthetic C# trials"),
                      ("--exchange-demo","audit ten synthetic handoffs and motion gaps"),
                      ("--concurrent-demo","review simultaneous holds and cancelled openings"),
                      ("--gap-demo","review a retained hold after missed steps"),
                      ("--jaw-gap-demo","compare repeated jaw gaps, handle changes and re-grips"),
                      ("--jaw-demo","compare jaw reservations during handle exchanges"),
                      ("--swap-demo","compare repeated exchanges with missing steps on one cup")):
        demo.add_argument(flag,dest="demo",action="store_const",const=flag,help=desc)
    args = cli.parse_args()
    if bool(args.folders)==bool(args.demo):
        cli.error("supply ordered trial directories or a demo flag")
    try:
        if args.demo:
            flag = "--study-demo" if args.demo=="--demo" else args.demo
            with tempfile.TemporaryDirectory() as d:
                project = Path(__file__).with_name("Check.csproj")
                subprocess.run(["dotnet","run","--project",str(project),"--",flag,d],check=True)
                batch = analyse(p.parent for p in sorted(Path(d).glob("*/*/events.jsonl")))
        else:
            batch = analyse(args.folders)
        page = render(batch)
        write_tables(batch,args.out)
        (args.out/"index.html").write_text(page,encoding="utf-8")
        print(args.out/"index.html")
    except (ValueError, OSError, TypeError, KeyError, OverflowError) as exc:
        cli.error(str(exc))


if __name__=="__main__":
    main()
