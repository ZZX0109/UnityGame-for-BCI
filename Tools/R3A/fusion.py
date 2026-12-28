"""Preview-only causal gate: no truth, grip, object ownership or post-action features."""
from math import dist
from .contract import aligned, audit, key, point

DWELL = 800_000
FRESH = 150_000
RESET = {"lost","stop","focus_lost","disconnect","clock_jump","restart","tracking_lost","gap"}


def approach(rows, target, t, hand):
    # At the CLOSE edge, require two earlier fresh positions in the same frame.
    wrist = [p for p in rows if p["hand"]==hand and p["t_us"] < t
             and p["t_us"] >= t-250_000 and p.get("point")=="wrist"]
    if len(wrist)<2:
        return "missing_approach"
    a,b = wrist[-2:]
    goal = b.get("targets_m",{}).get(target)
    if (not point(goal) or not all(p["valid"] and point(p.get("p_m")) for p in (a,b))
            or not a.get("frame") or a["frame"]!=b.get("frame") or a["stream"]!=b["stream"]
            or not 0 < b["t_us"]-a["t_us"] <= FRESH or t-b["t_us"]>FRESH):
        return "unknown_approach"
    if dist(b["p_m"],goal) >= dist(a["p_m"],goal):
        return "moving_away"
    return None


def run(rows,mode="EG"):
    if mode not in ("E","G","EG","EGH"):
        raise ValueError("unknown mode")
    flags = audit(rows)
    relevant = [r for r in rows if r["kind"] == "event" and r["name"] in RESET
                or r["kind"]=="intent" and "E" in mode
                or r["kind"]=="gaze" and "G" in mode
                or r["kind"]=="motion" and "H" in mode and r.get("point")=="wrist"]
    if not relevant:
        return []
    result=[]
    stream="preview_"+mode
    def emit(src, t, cmd, reason, target=None, gaze=None, state="cancelled"):
        ref = [list(key(src))]
        if gaze and gaze is not src:
            ref.append(list(key(gaze)))
        seq=len(result)
        result.append(dict(v="r3/1",session=src["session"],trial=src["trial"],seq=seq,
            t_us=t,clock=src["clock"],stream=stream,source=src["source"],nature="estimated",
            assist=src["assist"],hand=src["hand"],valid=state!="cancelled",kind="decision",
            preview_only=True,decision_id=f'{src["session"]}/{src["trial"]}/{mode}/{seq}',
            command=cmd,reason=reason,model=src.get("model") or "dwell",mode=mode,
            target_id=target,score=src.get("score"),ref=ref,state=state,
            candidate_us=src["t_us"],raw_time=src.get("raw_time",src["t_us"]),
            raw_unit=src.get("raw_unit","us"),raw_clock=src.get("raw_clock",src["clock"]),
            alignment="same_clock" if aligned(relevant) else "unaligned"))
    # Trial boundary is an explicit reset. Never join different sessions by timestamp.
    illegal = next((f for r in relevant for f in flags.get(key(r),())
                    if f in ("sequence_reversal","clock_backwards")),None)
    if len({(r["session"],r["trial"]) for r in relevant})!=1:
        illegal="session_changed"
    # Unsynchronised sources may still be inspected in isolation on their own clock.
    local_only=(mode in ("E","G") and len({(r["stream"],r["clock"],r["source"]) for r in relevant})==1
                and relevant[0]["clock"].lower() not in ("unknown","unmapped","unsynced"))
    if not aligned(relevant) and not local_only:
        illegal="clock_unmapped"
    if illegal:
        emit(relevant[0],relevant[0]["t_us"],"REJECT",illegal)
        return result
    target = last = entered = pending = None
    held = consumed = False
    history=[]
    def cancel(t,reason,trigger=None):
        nonlocal pending
        if pending is not None:
            emit(pending,t,"REJECT",reason,target,trigger)
            pending=None
    for r in sorted(relevant,key=lambda r:r["t_us"]):
        t=r["t_us"]
        kind=r["kind"]
        if pending and t-pending["t_us"]>FRESH:
            cancel(pending["t_us"]+FRESH,"expired")
        if last is not None and t-last>FRESH:
            cancel(t,"stale_gaze")
            last=entered=target=None
            consumed=False
        if key(r) in flags or kind=="event":
            why=flags.get(key(r),[r.get("name")])[0]
            cancel(t,why,r)
            if kind=="intent":
                emit(r,t,"REJECT",why)
            last=entered=target=None
            history.clear()
            held=consumed=False
            continue
        if kind=="motion":
            history.append(r)
            continue
        if kind=="gaze":
            hit=r.get("target_id")
            if not hit or target!=hit:
                cancel(t,"target_changed" if hit else "no_target",r)
                target=hit or None
                entered=t
                consumed=False
            if target is None:
                last=None
                continue
            if last is not None and t<=last:
                cancel(t,"stale_gaze")
                continue
            last=t
            if not consumed and t-entered>=DWELL:
                if mode=="G":
                    emit(r,t,"SELECT","dwell",target,state="selected")
                    consumed=True
                elif pending and t>pending["t_us"]:
                    emit(pending,t,"CLOSE","same_target",target,r,"confirmed")
                    pending=None
                    consumed=True
            continue
        cmd=r["command"]
        if cmd!="CLOSE":
            if cmd=="HOLD":
                emit(r,t,"HOLD","no_new_edge",target,state="held")
            else:
                cancel(t,cmd.lower(),r)
                held=consumed=False
                emit(r,t,cmd,cmd.lower(),state="cancelled" if cmd in ("REJECT","STOP") else "idle")
                if cmd=="STOP":
                    target=last=entered=None
                    history.clear()
            continue
        if held:
            emit(r,t,"REJECT","duplicate_close",target)
            continue
        held=True
        if mode=="E":
            emit(r,t,cmd,"action_only",state="requested")
            continue
        reason = ("no_target" if not target or last is None else
                  "already_confirmed" if consumed else
                  "target_conflict" if r.get("target_id") not in (None,target) else
                  approach(history,target,t,r["hand"]) if mode=="EGH" else None)
        if reason:
            emit(r,t,"REJECT",reason,target)
        else:
            pending=r
            emit(r,t,"PENDING","waiting_new_gaze",target,state="waiting")
    if pending:
        cancel(max(r["t_us"] for r in relevant),"stream_ended")
    return result


def outcome(rows):
    decisions=run(rows)
    ok=[r for r in decisions if r["state"]=="confirmed"]
    return dict(confirmed_count=len(ok),target_id=ok[0]["target_id"] if ok else None,
                confirmed_us=ok[0]["t_us"] if ok else None,preview_only=True,
                reason=ok[0]["reason"] if ok else decisions[-1]["reason"] if decisions else "no_close")
