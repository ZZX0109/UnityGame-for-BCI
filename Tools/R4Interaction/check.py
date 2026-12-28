"""Offline suite. Requires .NET 8, Python 3.9+, git and the reviewed base commit."""
import argparse
import csv
import json
from pathlib import Path
import subprocess
import sys
import tempfile

from kitchen import run as kitchen
from report import audit, audit_streams, audit_timeline, require

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]


def check_failed_trial(folder):
    """Preserve a legitimate failed attempt, reject success after an interruption."""
    path = folder/"events.jsonl"
    original = path.read_text()
    events = list(map(json.loads,original.splitlines()))
    detachment = next(row for row in events if row["event"] == "unclamp")
    end = next(row for row in events if row["event"] == "release")
    placed = events.pop()
    require(placed["event"] == "placed", "unexpected fixture order")
    lost = dict(detachment,event="lost",reason="joint_lost",valid=False)

    def verify(data, reject=False):
        path.write_text("\n".join(map(json.dumps,data)))
        try:
            outcome = audit(folder)
        except ValueError:
            if reject:
                return
            raise
        require(not reject, "reported plate success after grip interruption")
        require(not outcome["placed"] and outcome["active_clamp"] == 0 and
                outcome["rejected"] == [(lost["step"], "joint_lost")], "lost failure evidence")

    try:
        interrupted = [lost if row is detachment else row for row in events]
        verify([dict(row,event="slip") if row is end else row for row in interrupted])
        verify(interrupted+[placed], reject=True)
        release = dict(detachment,event="tool_release",handle_owner=0,object_id=0,
                       reason="release",seq=placed["seq"])
        verify(events+[release,dict(placed,seq=placed["seq"]+1)], reject=True)
    finally:
        path.write_text(original)


def check_study(root):
    from study import analyse, write_tables
    folders = [p.parent for p in sorted(root.glob("*/*/events.jsonl"))]
    batch = analyse(folders)
    require(len(batch)==8 and [r["metrics"]["placed"] for r in batch]==[1,2,2,2,2,1,2,2], "changed study score")
    require(all(len(r["segments"])==2 and r["metrics"]["efficiency"]<1 and r["zones"][1][6] is None
                and r["comparison"]["fixed"]["shift_rms_mm"]>0 for r in batch), "motion or missing evidence")
    require(batch[4]["comparison"]["adaptive"]["tau_ms"]==20 and batch[-1]["trend"]["matches"]==6
            and batch[-1]["trend"]["duration_ratio"]>1, "unresponsive adaptive comparison or matched trend")
    require(analyse(folders[:3])==batch[:3], "future trial changed the prefix")
    try:
        analyse(folders[:1]*2)
    except ValueError as exc:
        require("duplicate trial" in str(exc), "unexpected duplicate error")
    else:
        raise AssertionError("duplicate trial counted twice")
    write_tables(batch,root/"results")
    require(json.loads((root/"results"/"study.json").read_text(encoding="utf-8"))[0]["metrics"]==batch[0]["metrics"],
            "export mismatch")
    for folder in folders:
        events = list(map(json.loads,(folder/"events.jsonl").read_text().splitlines()))
        feedback = list(map(json.loads,(folder/"feedback.jsonl").read_text().splitlines()))
        motion = next(e for e in events if e["event"]=="motion")
        for key,value in (("side","none"),("owner",3),("x_m",None),("y_m",True),("tool_id",301)):
            try:
                audit_streams(iter([dict(e,**{key:value}) if e is motion else e for e in events]),iter(feedback))
            except ValueError as exc:
                require("motion" in str(exc), "unexpected motion failure")
            else:
                raise AssertionError("corrupt motion sample accepted")
    print("PASS 8 study trials and 40 invalid motion samples rejected")


def check_study_exchanges(root):
    from study import analyse
    paths = sorted(root.glob("*/*/events.jsonl"))
    batch = analyse(path.parent for path in paths)
    require(len(batch)==10, "missing exchange studies")
    metrics = [trial["metrics"] for trial in batch]
    require([m["placed"] for m in metrics]==[1]*9+[0] and all(m["handoffs"]==1 for m in metrics),
            "sampling changed the scored result")
    require(all(len(t["holds"])==2 and t["holds"][0]["stop"]==t["holds"][1]["start"]==7
                and t["holds"][0]["side"]!=t["holds"][1]["side"]
                and sum(e["event"]=="handoff" for e in t["timeline"])==1 for t in batch),
            "giver and receiver intervals not disjoint")
    require([t["trend"]["matches"] for t in batch]==[1,2,3,1,4,4,4,4,1,4]
            and [t["comparison"]["adaptive"]["tau_ms"] for t in batch[:5]]==[40,40,40,40,20],
            "reversed hands, capture mode or incomplete runs affected history")
    require([m["motion_coverage"] for m in metrics]==[1]*5+[.75,.5,0,None,1] and
            all(m["length_mm"]==100 and m["motion_expected"]==12 and m["open_delay_ms"]==40
                for m in metrics[:5]), "release delay treated as missing, or handoff joined")
    require([m["motion_status"] for m in metrics[5:9]]==["partial","partial","missing","off"]
            and metrics[8]["motion_samples"] is None and metrics[9]["unfinished_holds"]==1
            and [m["training_eligible"] for m in metrics]==[True]*5+[False]*3+[True,False],
            "incomplete trial used as training evidence")
    require([len(t["segments"]) for t in batch[5:9]]==[3,1,0,0] and
            all(v["length_mm"] is None and v["efficiency"] is None
                for t in batch[5:9] for v in t["comparison"].values()), "partial path treated as a full trial")
    for path in paths[:5]:
        data = list(map(json.loads,path.read_text().splitlines()))
        # All three requests overlap a real position emitted for the same hold.
        for tick in (8,10,12):
            bad = [dict(row,open_request_step=tick) if row["event"]=="release" and row["step"]==15
                   else row for row in data]
            try:
                audit_streams(iter(bad), iter([]))
            except ValueError as exc:
                require("motion during opening" in str(exc), "unexpected overlap failure")
            else:
                raise AssertionError("accepted motion during opening")
    print("PASS 10 study exchanges with gaps and reversed holders, 15 overlapping openings rejected")



def check_repeated_exchanges(root):
    from study import analyse
    trials = list(root.glob("*/*/events.jsonl"))
    require(len(trials)==48, "missing repeated exchanges")
    rejected = paired = 0
    for path in trials:
        first, reverse, capture, pending, mode = path.parents[1].name.split("-")
        first = int(first)
        trial = analyse([path.parent])[0]
        m = trial["metrics"]
        require(m["handoffs"]==4 and m["drops"]==m["gap_departures"]==2 and
                m["simultaneous_peak"]==2 and m["cancelled_openings"]==m["pending_openings"]==0,
                "gap or wait counted as handoff")
        require(m["retained_missing_steps"]==2 and m["departure_missing_steps"]==5 and
                not m["training_eligible"] and not trial["next"]["evidence"] and
                m["placed"]=={"stop":0,"early":1,"carry":2}[mode] and
                (m["placed_fraction"] is None)==(mode=="stop"), "borrowed carry or training history")
        holds = [w for w in trial["holds"] if w["id"]==101]
        require([w["owner"] for w in holds]==[first,3-first,first,3-first] and
                [w["departure_missing_steps"] for w in holds]==[0,2,3,0] and
                [w["retained_missing_steps"] for w in holds]==[1,0,1,0],
                "gap assigned to receiver")
        require(all(w["departure_missing_steps"]==w["retained_missing_steps"]==0
                    for w in trial["holds"] if w["id"]==102), "unrelated cup charged")
        if capture=="True":
            require(m["motion_expected"]-m["motion_samples"]==7 and m["motion_status"]=="partial",
                    "motion gap bridged or double counted")
        else:
            require(m["motion_status"]=="off" and m["motion_samples"] is None, "invented samples")
        losses = [d for d in trial["departures"] if d["outcome"]=="lost"]
        require([(d["step"],d["last_hold_step"],d["missing_steps"]) for d in losses]==[(10,7,2),(17,13,3)]
                and all(d["reason"]=="sample_gap" and d["next_owner"]==3-d["previous_owner"] and
                        d["open_delay_ms"] is None and d["open_request_step"]==(d["step"] if pending=="True" else None)
                        for d in losses), "invalid exchange chronology")
        seen = set()
        for snap in path.parents[1].glob("snapshots/*/events.jsonl"):
            report = audit(snap.parent,archive=path.parent)
            tick = report["last_step"]
            seen.add(tick)
            a,b = report["last_frame"]
            require(a["departure_missing_steps"]=={5:0,10:2,13:2,17:5}[tick] and
                    a["pending_open_step"]==(13 if tick==13 and pending=="True" else None) and
                    b["departure_missing_steps"]==0 and a["owner"]==3-b["owner"], "stale snapshot at swap")
            paired += 1
        require(seen=={5,10,13,17}, "missing exchange snapshot")
        data = list(map(json.loads,path.read_text().splitlines()))
        bad_rows = []
        for edge in (r for r in data if r["event"]=="lost"):
            for change in (dict(last_hold_step=True),dict(last_hold_step=edge["step"]-1),
                           dict(last_hold_step=edge["last_hold_step"]+1),
                           dict(step_gap=False,reason="prior_contact_invalid")):
                bad_rows.append([dict(r,**change) if r is edge else r for r in data])
        bad_rows.append([dict(data[0],departure_gap_v=True)]+data[1:])
        frame = [dict(x,departure_missing_steps=5-x["departure_missing_steps"]) for x in data[-1]["last_frame"]]
        bad_rows.append(data[:-1]+[dict(data[-1],last_frame=frame)])
        for bad in bad_rows:
            try:
                audit_streams(iter(bad),iter([]))
            except ValueError as exc:
                require("departure gap" in str(exc), str(exc))
                rejected += 1
            else:
                raise AssertionError("accepted conflicting handoff evidence")
        # The previous writer stored a loss count but no exact departure span.
        del data[0]["departure_gap_v"]
        for r in data:
            r.pop("last_hold_step",None)
        for item in data[-1]["last_frame"]:
            del item["departure_missing_steps"]
        old = audit_streams(iter(data),iter([]))
        require(old["handoffs"]==4 and all(d["missing_steps"] is None for d in old["departures"]),
                "invented legacy gap duration")
    require(paired==192 and rejected==480, "incomplete repeated exchange checks")
    print("PASS 48 repeated exchanges, 192 paired snapshots, 480 invalid departure records rejected")


def check_opening_gaps(root):
    from study import analyse
    rejected = 0
    trials = list(root.glob("*/*/events.jsonl"))
    require(len(trials)==84, "missing gap trials")
    for path in trials:
        mode, side, missing, capture = path.parents[1].name.split("-")
        missing = int(missing)
        resume = 5+missing
        snapshot, = path.parents[1].glob("snapshots/*/events.jsonl")
        audit(snapshot.parent,archive=path.parent)
        trial = analyse([path.parent])[0]
        snap = analyse([snapshot.parent])[0]
        m, s = trial["metrics"], snap["metrics"]
        holds = {w["id"]:w for w in trial["holds"]}
        retained = 0 if mode=="lost" else missing
        for metrics in (m,s):
            require(metrics["retained_missing_steps"]==retained and metrics["gap_departures"]==(mode=="lost")
                    and not metrics["training_eligible"] and metrics["length_mm"] is None and
                    metrics["simultaneous_peak"]==2, "gap hidden by capture setting")
        require(trial["next"]["evidence"]==0 and trial["trend"]["matches"]==0, "interrupted trial in prior")
        require(s["unfinished_holds"]==(1 if mode=="lost" else 2) and s["placed_fraction"] is None and
                s["pending_openings"]==int(mode in ("retry","cancel")) and not s["cancelled_openings"],
                "stale opening after gap")
        require(holds[101]["owner"]==int(side) and holds[101]["retained_missing_steps"]==retained and
                holds[102]["retained_missing_steps"]==0 and holds[102]["coverage"]==(None if capture=="off" else 1),
                "gap charged to other hand")
        require(m["cancelled_openings"]==int(mode in ("cancel","reopen")) and not m["pending_openings"] and
                m["drops"]==int(mode in ("slip","lost")), "misclassified opening after gap")
        if mode=="stop":
            require(m["placed_fraction"] is None and m["unfinished_holds"]==2, "stop settled a hold")
        else:
            edge, = [d for d in trial["departures"] if d["object_id"]==101]
            delay = None if mode in ("lost","slip") else 20 if mode=="retry" else 40
            require(edge["open_delay_ms"]==delay and edge["open_request_step"]!=3, "old opening replayed")
        if mode=="lost":
            continue
        data = list(map(json.loads,path.read_text().splitlines()))
        gap, = [r for r in data if r["event"]=="hold_gap"]
        require(gap["step"]==resume and gap["previous_step"]==4 and
                gap["wait_since"]==(None if mode=="normal" else 3), "wrong gap endpoints")
        variants = []
        for change in (dict(previous_step=resume-1),dict(previous_step=True),dict(owner=3),
                       dict(object_id=102),dict(wait_since=4),dict(x_m=0),dict(valid=False)):
            variants.append([dict(r,**change) if r is gap else r for r in data])
        frame = [dict(r,retained_missing_steps=0) if r["object_id"]==101 else r for r in data[-1]["last_frame"]]
        variants.append(data[:-1]+[dict(data[-1],last_frame=frame)])
        variants.append([dict(data[0],hold_gap_v=True)]+data[1:])
        if mode=="retry":
            variants.append([dict(r,wait_since=3) if r["event"]=="opening_wait" and r["step"]==resume
                             else r for r in data])
        for bad in variants:
            try:
                audit_streams(iter(bad),iter([]))
            except ValueError as exc:
                require("gap" in str(exc) or "opening" in str(exc), str(exc))
                rejected += 1
            else:
                raise AssertionError("accepted inconsistent gap record")
    require(rejected==660, "missing gap negatives")
    print("PASS 84 two-hand gap trials, 84 paired snapshots, 660 invalid gap records rejected")


def check_concurrent(root):
    from study import analyse
    expected = {"cancel":(19,19,2,0,0),"missing":(18,19,2,0,0),"off":(None,None,2,0,0),
                "pending":(9,9,0,1,2),"interrupted":(9,9,0,1,2),"held":(12,12,0,0,2),
                "released_one":(41,41,2,0,1),"resume_loss":(15,15,0,0,0)}
    keys = ("motion_samples","motion_expected","cancelled_openings","pending_openings","unfinished_holds")
    rejected = 0
    for first in (1,2):
        for mode,values in expected.items():
            folders = []
            for order in (0,1):
                directory = root/f"{mode}-{first}-{order}"
                path, = directory.glob("*/events.jsonl")
                snapshot, = directory.glob("snapshots/*/events.jsonl")
                folders.append(path.parent)
                trial = analyse([path.parent])[0]
                m = trial["metrics"]
                require(tuple(m[k] for k in keys)==values and m["simultaneous_peak"]==2, "concurrent coverage "+mode)
                holds = {h["id"]:h for h in trial["holds"]}
                require(len(holds)==2 and holds[101]["side"]!=holds[102]["side"], "lost concurrent owner")
                require(m["drops"]==int(mode=="resume_loss") and
                        (m["placed_fraction"] is None)==bool(values[-1]), "false stop outcome")
                if values[-1]:
                    require(not m["training_eligible"] and m["length_mm"] is None, "unfinished training result")
                if mode=="missing":
                    require(holds[101]["coverage"]==1 and holds[102]["coverage"]==11/12 and
                            not m["training_eligible"], "missed position charged to wrong hand")
                if mode=="cancel":
                    require([len(s["points"]) for s in trial["segments"] if s["id"]==101]==[3,2,2]
                            and m["open_delay_ms"]==40 and m["length_mm"]==230, "bridged cancelled motion")
                snap = analyse([snapshot.parent])[0]["metrics"]
                require(snap["pending_openings"]==int(mode!="held") and snap["unfinished_holds"]==2 and
                        snap["placed_fraction"] is None and not snap["training_eligible"], "snapshot settled a hold")
                audit(snapshot.parent,archive=path.parent)
                if mode not in ("cancel","pending","held"):
                    continue
                data = list(map(json.loads,path.read_text().splitlines()))
                variants = []
                if mode=="cancel":
                    edge = next(r for r in data if r["event"]=="opening_cancelled")
                    for change in (dict(wait_since=5),dict(owner=3),dict(side="none"),
                                   dict(object_id=102),dict(valid=False),dict(x_m=0)):
                        variants.append([dict(r,**change) if r is edge else r for r in data])
                if mode=="pending":
                    for value in (None,5,True):
                        frame = [dict(x,pending_open_step=value) if x["object_id"]==101 else x
                                 for x in data[-1]["last_frame"]]
                        variants.append(data[:-1]+[dict(data[-1],last_frame=frame)])
                if mode=="held":
                    side = holds[101]["side"]
                    variants.append([dict(r,side=side,owner=first) if r["object_id"]==102
                                     and r["event"] in ("grab","lift","motion") else r for r in data])
                for bad in variants:
                    try:
                        audit_streams(iter(bad),iter([]))
                    except ValueError as exc:
                        require(any(k in str(exc) for k in ("opening","same hand")),str(exc))
                        rejected += 1
                    else:
                        raise AssertionError("accepted invalid concurrent hold")
            pair = analyse(folders)
            require(pair[0]["metrics"]["length_mm"]==pair[1]["metrics"]["length_mm"] and
                    (mode!="cancel" or pair[1]["trend"]["matches"]==2), "enumeration affected analysis")
    require(rejected==40, "missing concurrent negatives")
    print("PASS 32 concurrent trials, 32 paired snapshots, 40 invalid waits and owners rejected")


def check_drift(root):
    seen, bad = set(), 0
    for path in root.glob("*/events.jsonl"):
        data = list(map(json.loads,path.read_text().splitlines()))
        result = audit(path.parent)
        watch, = (row for row in data if row["event"]=="slip_warning")
        loss, = result["tool_detachments"]
        require(watch["step"]==6 and loss["step"]==10 and loss["reason"]=="slip"
                and result["placed"]==[], "warning changed hard limit")
        seen.add((watch["side"],watch["tool_id"],round(1/data[0]["fixed_dt_s"])))
        for k,v in (("side","none"),("slip_m",0),("clamp_owner",0),("left_dot",.5),("grip_fresh",False)):
            damaged = [dict(r,**{k:v}) if r is watch else r for r in data]
            try:
                audit_streams(iter(damaged),iter(()))
            except ValueError:
                bad += 1
        for step in (4,5):
            damaged = (dict(r,step=step,t_us=round(data[0]["fixed_dt_s"]*step*1e6))
                       if r is watch else r for r in data)
            try:
                audit_streams(damaged, iter(()))
            except ValueError as exc:
                require("early jaw trend" in str(exc),str(exc))
                bad += 1
    require(len(seen)==12 and bad==84, "slip matrix incomplete")
    print(f"PASS {len(seen)} drift trials, {bad} inconsistent warnings rejected")


def check_release_delays(root):
    count = rejected = 0
    for path in root.glob("*/events.jsonl"):
        report = audit(path.parent)
        edge, = report["departures"]
        rows = list(map(json.loads,path.read_text().splitlines()))
        index = next(i for i,r in enumerate(rows) if r["event"] in ("release","lost"))
        key, tick = report["layout"], edge["step"]
        delay = None if key in ("fault","rollover") else 0 if key=="cancel" else (tick-3)*20
        require(edge["open_delay_ms"]==delay and bool(report["placed"])==(key in ("clean","cancel")),
                "wrong open latency or credit")
        count += 1
        for invalid in (1,True,tick+1,None):
            corrupted = [r.copy() for r in rows]
            corrupted[index]["open_request_step"] = invalid
            try:
                audit_streams(iter(corrupted),iter(()))
            except ValueError as exc:
                require("opening time" in str(exc), "unexpected timing error")
                rejected += 1
    require(count==36 and rejected==144, "incomplete delay matrix")
    print(f"PASS {count} delayed releases, {rejected} invalid timings rejected")


def check_departures(root):
    """An open signal cannot override a retained claim or an executor drop."""
    seen, rejected = set(), 0
    for path in root.glob("*/events.jsonl"):
        original = path.read_text()
        rows = list(map(json.loads,original.splitlines()))
        report = audit(path.parent)
        cause = report["layout"]
        edge, = report["departures"]
        seen.add((cause,edge["side"]))
        require(edge["previous_owner"]==(1 if edge["side"]=="left" else 2) and
                edge["release_signal"]==(cause!="unexpected_release") and
                edge["reason"]==(None if cause=="open" else cause) and
                (edge["outcome"]=="release")==bool(report["placed"])==(cause=="open"),
                "departure report lost cause or owner")
        i = next(i for i,r in enumerate(rows) if r["event"] in ("release","lost","slip"))
        cases = [(0,"departure_v",2),(0,"departure_v",None),(i,"physical_drop","Reset"),
                 (i,"valid",not rows[i]["valid"]),(i,"next_owner",True),(i,"next_owner",3),
                 (i,"reason","open"),(i,"event","slip" if cause=="open" else "release")]
        cases += [(i,k,None) for k in ("source_fresh","bound_after","step_gap","prior_invalid","release_signal","physical_drop")]
        if cause=="open":
            cases += [(i,"release_signal",False),(i,"bound_after",True),(i,"source_fresh",False),
                      (i,"prior_invalid",True),(i,"physical_drop","Slip")]
        try:
            for index,key,value in cases:
                bad = [r.copy() for r in rows]
                if value is None:
                    del bad[index][key]
                else:
                    bad[index][key] = value
                path.write_text("\n".join(map(json.dumps,bad)))
                try:
                    audit(path.parent)
                except ValueError:
                    rejected += 1
                else:
                    raise AssertionError(f"accepted {cause} mutation {key}={value}")
            for key in ("source_fresh","bound_after","step_gap","prior_invalid","release_signal","physical_drop","next_owner"):
                del rows[i][key]
            del rows[0]["departure_v"]
            del rows[0]["opening_v"]
            del rows[i]["open_request_step"]
            path.write_text("\n".join(map(json.dumps,rows)))
            old = audit(path.parent)
            require(old["departures"] is None and old["placed"]==report["placed"], "legacy input invented")
        finally:
            path.write_text(original)
    require(len(seen)==16 and rejected==234, "incomplete hand departure checks")
    print(f"PASS {len(seen)} hand departures, {rejected} contradictions rejected")


def check_handoffs(root):
    """Use the C# emitter, including its same-step release/grab order."""
    outcomes = set()
    rejected = 0
    for folder in root.iterdir():
        summary = audit(folder)
        path = folder/"events.jsonl"
        original = path.read_text()
        rows = list(map(json.loads, original.splitlines()))
        release = next(i for i, row in enumerate(rows) if row["event"] == "release")
        giver, recipient = rows[release], rows[release+1]
        require(giver["side"] != recipient["side"] and recipient["event"] == "grab", "bad exchange fixture")
        require(summary["handoffs"] == 1, "missing handoff")
        require([r["side"] for r in summary["acquisitions"]]==[giver["side"],recipient["side"]],
                "report lost a handoff actor")
        success = bool(summary["placed"])
        outcomes.add((giver["side"],success))
        if not success:
            continue
        require(rows[-1]["side"] == recipient["side"], "settlement lost receiver identity")
        for index, key, bad in [
            (release, "side", recipient["side"]), (release,"handoff_to",0),
            (release+1,"owner",0), (release+1,"side",giver["side"]),
            (release+1,"event","lift"), (-1,"side",giver["side"]), (-1,"transported",False)
        ]:
            damaged = [dict(row) for row in rows]
            damaged[index][key] = bad
            path.write_text("\n".join(map(json.dumps,damaged)))
            try:
                audit(folder)
            except ValueError:
                rejected += 1
            else:
                raise AssertionError(f"accepted bad exchange {index} {key}")
            finally:
                path.write_text(original)
    require(len(outcomes)==4 and rejected==14,"incomplete exchange coverage")
    print("PASS 4 handoff trials, 14 corrupt exchanges rejected")


def check_buffers(root):
    probe = root/"retry-probe"
    archive, = probe.glob("*/events.jsonl")
    final = audit(archive.parent)
    require(final["last_step"]==1024 and final["status"]=="ended", "long retry fixture")
    copies = {}
    for path in probe.glob("snapshots/*/events.jsonl"):
        snap = audit(path.parent)
        step = snap["last_step"]
        require(step not in copies and snap["status"]=="snapshot" and snap["trial_id"]==final["trial_id"],
                "lost trial identity across chunks")
        copies[step] = path.parent
    require(sorted(copies)==list(range(128,1025,128)), "missing chunked snapshot")
    for name,header,rate in (("events.jsonl",1,2), ("feedback.jsonl",0,4)):
        lines = (archive.parent/name).read_bytes().splitlines(keepends=True)
        for step, folder in copies.items():
            captured = (folder/name).read_bytes().splitlines(keepends=True)
            require((captured[:-1] if header else captured)==lines[:header+step//16*rate],
                    "retry lost or borrowed bytes across a chunk boundary")
    print("PASS 8 snapshots retained their two stream boundaries over 1024 steps")

    path, = root.glob("contact-probe/*/events.jsonl")
    report = audit(path.parent)
    require(report["status"]=="ended" and report["layout"]=="12 件 · 双手"
            and len(report["object_summaries"])==12 and report["last_step"]==512
            and report["events"]=={"O.reset":14,"O.touch":64,"H.observation":128}
            and report["cue_decisions"]=={"silent":64,"visual":64}, "chunked trial mismatch")
    simulated, = root.glob("feedback-probe/*/events.jsonl")
    result = audit(simulated.parent)
    require(result["status"]=="ended" and result["last_step"]==4096 and result["condition"]=="Fake"
            and result["events"]=={"O.reset":14,"O.touch":512,"H.observation":1024,
                                   "H.request":512,"H.simulated":512}
            and result["cue_decisions"]=={"silent":512,"request":512},"feedback lost at batch boundary")
    print("PASS 512 requests and receipts retained across simulated feedback batches")
    path, = root.glob("archives/utf8/*/events.jsonl")
    report = audit(path.parent)
    require(report["build"]=="界"*9000+'🖐\u2028\u0085\u2029\n"\\' and report["rejected"]==[(1,"test")], "UTF-8 truncation")
    row = json.loads(path.read_text(encoding="utf-8").split("\n")[1])
    require(row["missing"] is None and row["unavailable"] is None, "non-finite value recorded")
    print("PASS chunked trace, long multilingual metadata and missing values")


def check_archives(root):
    snapshots = [audit(p.parent) for p in root.glob("snapshots/*/events.jsonl")]
    trials = {r["stop_reason"]:r for r in (audit(p.parent) for p in root.glob("*/events.jsonl"))}
    require(len(trials) == 11 and all(r["last_step"] == 100001 for r in trials.values()), "missing trial")
    require(len(snapshots) == 2 and all(r["status"] == "snapshot" and r["last_step"] == 5
            and r["trial_id"] == trials["Manual"]["trial_id"] for r in snapshots), "snapshot provenance")
    for reason, r in trials.items():
        interrupted = reason not in ("Manual","Restart")
        require(r["status"] == ("interrupted" if interrupted else "ended")
                and r["rejected"] == ([(100001,reason)] if interrupted else []), "stop classification")
    folder = root/trials["FocusLost"]["trial_id"]
    path = folder/"events.jsonl"
    original = path.read_text()
    old = list(map(json.loads,original.splitlines()))
    require(old[-3]["peak_m"] is None and old[-3]["penetration_steps"] is None,
            "raw export fabricated penetration duration")
    old[-3]["penetration_steps"] = 0
    try:
        path.write_text("\n".join(map(json.dumps,old)))
        require(audit(folder)["object_summaries"][-1]["penetration_steps"] is None, "legacy unknown became zero")
        old[-3]["peak_m"] = 0
        path.write_text("\n".join(map(json.dumps,old)))
        require(audit(folder)["object_summaries"][-1]["penetration_steps"] == 0, "measured zero became unknown")
    finally:
        path.write_text(original)
    corrupted = [
        (-1,"event_count",0), (-1,"feedback_count",0), (-1,"stop_reason","Paused"),
        (-1,"status","ended"), (-1,"status","snapshot"), (-2,"valid",True),
        (-3,"penetration_steps",2), (-3,"placed",True), (-3,"drops",1), (-3,"object_id",101), (-4,"peak_m",-1),
        (0,"object_count",3), (0,"archive_v",2),
    ]
    for name in ("events","feedback"):
        path = folder/(name+".jsonl")
        original = path.read_text()
        require(bool(original),"empty archive fixture")
        for case in [None]+(corrupted if name=="events" else []):
            rows = list(map(json.loads,original.splitlines()))
            if case:
                index,key,value = case
                rows[index][key] = value
            else:
                rows.pop()
            path.write_text("\n".join(map(json.dumps,rows)))
            try:
                audit(folder)
            except ValueError:
                pass
            else:
                raise AssertionError(f"accepted damaged {name}: {case}")
            finally:
                path.write_text(original)
    print(f"PASS 2 snapshots, 11 stop reasons, {len(corrupted)+2} damaged archives rejected")


def check_contact_evidence(visual):
    """Preserve proxy consistency while changing the claimed physical reason."""
    path = visual/"feedback.jsonl"
    original = path.read_text()
    rows = list(map(json.loads,original.splitlines()))
    require([row["reason"] for row in rows]==["first","stable","slip","release"], "contact fixture")
    cases = [
        (0, dict(gap_m=.0015,proxy=.125), "first cue outside entry gap"),
        (1, dict(held=False,proxy=.5), "cue without a held contact"),
        (1, dict(gap_m=.003,proxy=0), "cue without a held contact"),
        (2, dict(held=False,proxy=.5), "cue without a held contact"),
        (2, dict(slip_m=None), "missing slip onset"),
        (2, dict(slip_m=.001), "missing slip onset"),
        (2, dict(slip_m=True), "missing slip onset"),
        (2, dict(rows[1],seq=rows[2]["seq"]), "duplicate zone cue"),
    ]
    try:
        for index, change, expected in cases:
            data = [r.copy() for r in rows]
            data[index].update(change)
            path.write_text("\n".join(map(json.dumps,data)))
            try:
                audit(visual)
            except ValueError as exc:
                require(str(exc)==expected, f"unexpected rejection {exc}")
            else:
                raise AssertionError(f"accepted invalid contact {index} {change}")
    finally:
        path.write_text(original)
    print(f"PASS {len(cases)} invalid contact reasons rejected")


def check_hand_gap_feedback(root):
    seen = set()
    rejected = 0
    for path in root.glob("*/events.jsonl"):
        report = audit(path.parent)
        main = list(map(json.loads,path.read_text().splitlines()))
        hints = list(map(json.loads,path.with_name("feedback.jsonl").read_text().splitlines()))
        loss, = report["departures"]
        cue, = (r for r in hints if r["reason"]=="drop")
        require(loss["reason"]=="sample_gap" and loss["step"]==cue["step"]
                and loss["side"]==cue["side"] and loss["object_id"]==cue["object_id"]
                and cue["output"]=="no_data" and report["cue_decisions"]=={"request":1,"no_data":1},
                "missing or replayed hand loss")
        seen.add((cue["side"],cue["zone"],cue["step"],loss["next_owner"]))
        other="right" if cue["side"]=="left" else "left"
        for k,v in (("side",other),("held",True),("x",.2),("slip_m",.01)):
            changed = (dict(r,**{k:v}) if r is cue else r for r in hints)
            try:
                audit_streams(iter(main),changed)
            except ValueError as exc:
                require("hand gap drop" in str(exc),str(exc))
                rejected += 1
    require(len(seen)==48 and rejected==384,"incomplete hand loss matrix")
    print("PASS 96 hand gap losses, 384 inconsistent drop records rejected")


def read_pair(parent):
    return [list(map(json.loads,(parent/name).read_text(encoding="utf-8").splitlines()))
            for name in ("events.jsonl","feedback.jsonl")]


def check_region_tools(root):
    cases = continued = memory = rejected = 0
    for path in root.glob("*/events.jsonl"):
        data, hints = read_pair(path.parent)
        report = audit(path.parent)
        _, incoming, _, offset, change, slip, prior = report["layout"].split("-")
        incoming, change, slip = int(incoming), int(change), int(slip)
        first = 2 + round(.18/data[0]["fixed_dt_s"]) + (int(offset)-1)
        cues = [r for r in hints if r["event"]=="observation" and r["zone"]==7]
        expected = {"first":first, "slip":slip, "stable":first+2}
        require(len(cues)==3 and {r["reason"]:r["step"] for r in cues}==expected, "lost returning cue")
        for row in cues:
            t, reason = row["step"], row["reason"]
            active = incoming==301 and (t<change or t==change and prior!="gap")
            ready = t-{"first":2,"slip":3,"stable":4}[reason]>=9
            outcome = "cooldown" if not ready else "continuing" if active else "request"
            require(row["tool_id"]==incoming and row["output"]==outcome, "tool switch altered cue")
            if outcome!="continuing":
                continue
            continued += 1
            missing = reason=="slip" and prior=="memory" and t==change
            memory += int(missing)
            require(row["continued_from"]==6 and bool(row.get("prior_slip_missing"))==missing,
                    "wrong tool or displacement history")

            # Insert an observable rebind on the original region. A change
            # on this step leaves the previous step intact. One step earlier
            # the old tool must already have lost that region's support.
            prefix = [r for r in hints if r["step"]<t]
            seq = len(prefix)+2
            invalid = dict(hints[0],seq=seq,step=t,t_us=row["t_us"],tool_id=302,
                           reason="invalid",valid=False,held=False,proxy=None,gap_m=None,
                           slip_m=None,output="no_data")
            target = dict(row,seq=seq+1)
            audit_streams(iter(data),iter([*prefix,invalid,target]))
            earlier = dict(invalid,step=t-1,t_us=round((t-1)*data[0]["fixed_dt_s"]*1e6))
            for changed, error in ((earlier,"unconfirmed supporting region"),
                                   (dict(invalid,zone=7),"conflicting region tools")):
                try:
                    audit_streams(iter(data),iter([*prefix,changed,target]))
                except ValueError as exc:
                    require(error in str(exc),str(exc))
                    rejected += 1
        cases += 1
    require((cases,continued,memory,rejected)==(360,190,10,380),
            f"tool history cases={cases} continued={continued} memory={memory} rejected={rejected}")
    print("PASS 360 tool rebind archives, 190 same-step controls, 380 contradictory tool records rejected")


def check_slip_support(root):
    rows, groups = [], {}
    rejected = 0
    mask_keys = ("slip_observed_mask","slip_memory_mask")
    for path in root.glob("*/events.jsonl"):
        data, hints = read_pair(path.parent)
        result = audit(path.parent)
        _, side, hz, zone, order, fault, lose = result["layout"].split("-")
        incoming = int(zone)
        low, high = sorted({0,2,5}-{incoming})
        a, b = 1<<low, 1<<high
        observed, memory, witness = {
            "measured": (a|b,0,low), "lower": (b,a,high), "higher": (a,b,low),
            "both": (0,a|b,low), "fallback": (0,b,high), "expired": (None,None,None),
        }[fault]
        row, = (r for r in hints if r["event"]=="observation" and r["zone"]==incoming and r["reason"]=="slip")
        continued = witness is not None
        require(result["feedback_v"]==4 and row["step"]==5+int(hz)*180//1000 and
                row["continued_from"]==witness and ("prior_slip_missing" in row)==(observed==0) and
                (row.get(mask_keys[0]),row.get(mask_keys[1]))==(observed,memory) and
                row["output"]==("continuing" if continued else "request"), "wrong slip support")
        # v3 picked the lowest active ID even with only one-step memory.
        legacy = [{k:v for k,v in r.items() if k not in mask_keys} for r in hints]
        if fault=="lower":
            legacy[hints.index(row)].update(continued_from=low,prior_slip_missing=True)
        old = [dict(data[0],feedback_v=3),*data[1:]]
        require(audit_streams(iter(old),iter(legacy))["cue_decisions"]==result["cue_decisions"],
                "v3 archive feedback changed")

        if continued:
            wrong_flag = dict(row,prior_slip_missing=True)
            if observed==0:
                del wrong_flag["prior_slip_missing"]
            invalid = [
                {k:v for k,v in row.items() if k not in mask_keys},
                dict(row,slip_observed_mask=observed | (1<<incoming)),
                dict(row,slip_memory_mask=memory | a,slip_observed_mask=observed | a),
                dict(row,slip_observed_mask=-1), dict(row,slip_memory_mask=False),
                dict(row,slip_observed_mask=0,slip_memory_mask=0), wrong_flag,
                dict(row,slip_observed_mask=observed | (1<<7)),
            ]
            if fault!="fallback":
                invalid.append(dict(row,continued_from=high if witness==low else low))
        else:
            invalid = [dict(row,slip_observed_mask=a,slip_memory_mask=0)]
        for altered in invalid:
            try:
                audit_streams(iter(data),(altered if r is row else r for r in hints))
            except ValueError as exc:
                require("continuity" in str(exc) or "supporting region" in str(exc),str(exc))
                rejected += 1
            else:
                raise AssertionError("accepted invalid slip support")
        key = (side,hz,zone,fault,lose)
        groups.setdefault(key,set()).add(order)
        rows.append(dict(input="synthetic",side=row["side"],hz=int(hz),incoming=incoming,
                         order=">".join(order),scenario=fault,prior_regions_lost=lose,
                         step=row["step"],observed_mask=observed,memory_mask=memory,
                         continued_from=witness,prior_slip_missing=row.get("prior_slip_missing"),
                         output=row["output"]))
    orders = {"025","052","205","250","502","520"}
    require(len(rows)==864 and len(groups)==144 and all(g==orders for g in groups.values())
            and rejected==6480, "incomplete slip support matrix")
    print("PASS 864 slip support archives, 864 v3 controls, 6480 corrupted records rejected")
    return sorted(rows,key=lambda r:(r["side"],r["hz"],r["incoming"],r["order"],
                                     r["scenario"],r["prior_regions_lost"]))


def check_slip_continuity(root):
    cases = marked = rejected = 0
    for path in root.glob("*/events.jsonl"):
        data, hints = read_pair(path.parent)
        result = audit(path.parent)
        _, fault, delta = result["layout"].split("-")
        delta = int(delta)
        steps = (3+delta, 3+2*delta)
        short = fault in ("missing","nan","infinite","negative")
        resumed = [r for r in hints if r.get("prior_slip_missing")]
        expected = [t for t in steps if t-3>=round(.18/data[0]["fixed_dt_s"])] if short else []
        require([r["step"] for r in resumed]==expected, "incorrect slip memory interval")
        if short:
            prior = [r for r in hints if r["step"]+1 in steps and r["event"]=="observation" and r["reason"]=="first"]
            require(len(prior)==2 and all(r["slip_m"] is None for r in prior), "invented displacement")
        for row in resumed:
            require(row["output"]=="continuing" and row["reason"]=="slip" and
                    row["continued_from"]==(0 if row["step"]==steps[0] else 2), "wrong previous region")
            marked += 1
            for mutation in (dict(prior_slip_missing=1),dict(prior_slip_missing=False),
                             dict(continued_from=None),dict(reason="stable")):
                changed = (dict(r,**mutation) if r is row else r for r in hints)
                try:
                    audit_streams(iter(data),changed)
                except ValueError as exc:
                    require("invalid slip memory" in str(exc), str(exc))
                    rejected += 1
                else:
                    raise AssertionError("accepted corrupt slip memory")
        cases += 1
    require((cases,marked,rejected)==(48,40,160),"incomplete slip continuity matrix")
    print("PASS 48 three-region archives, 40 short losses, 160 invalid slip records rejected")


def check_regions(root):
    switches = 0
    for path in root.with_name("region-transition").glob("*/events.jsonl"):
        audit(path.parent)
        _, hints = read_pair(path.parent)
        lost, = (r["step"] for r in hints if r["reason"]=="invalid")
        results = [(r["step"],r["output"]) for r in hints if r["event"]=="observation"
                   and r["step"]>=14 and r["reason"]!="invalid"]
        require(results==[(t,"continuing" if t<=lost else "request") for t in (14,15,16)],
                "incoming region used current step instead of previous step")
        switches += 1
    require(switches==96, "incomplete same-step region transitions")
    print("PASS 96 same-step changes of supporting region")
    trials = continuations = rejected = legacy = 0
    for path in root.glob("*/events.jsonl"):
        data, hints = read_pair(path.parent)
        result = audit(path.parent)
        trials += 1
        rows = [r for r in hints if r.get("output")=="continuing"]
        offset, continuous, sliding = result["layout"].split("-",2)[2].rsplit("-",2)
        expected = 2 + (sliding=="True") if continuous=="True" and int(offset)>=0 else 0
        require(len(rows)==expected and result["feedback_v"]==4, "incomplete region recovery")
        if not rows:
            # v2 has the same cooldown rule but no continuity field.
            earlier = [dict(data[0],feedback_v=2), *data[1:]]
            stripped = ({k:v for k,v in r.items() if k!="continued_from"} for r in hints)
            require(audit_streams(iter(earlier),stripped)["feedback_v"]==2,"v2 archive changed")
            legacy += 1
        for row in rows:
            continuations += 1
            require(row["continued_from"]==(0 if row["tool_id"]==0 else 6),
                    "incorrect region evidence")
            for altered in (dict(row,continued_from=None),dict(row,continued_from=row["zone"]),
                            dict(row,continued_from=1),dict(row,continued_from=False),
                            dict(row,output="request"),dict(row,output="cooldown")):
                try:
                    audit_streams(iter(data),(altered if r is row else r for r in hints))
                except ValueError as exc:
                    require(any(k in str(exc) for k in ("continuity","supporting region","cue output")),str(exc))
                    rejected += 1
                else:
                    raise AssertionError("invalid region evidence accepted")
    require((trials,continuations,rejected,legacy)==(96,90,540,60),"incomplete region matrix")
    print("PASS 96 region archives, 90 continued cues, 540 inconsistent records rejected, 60 v2 controls")


def check_cooldown(root):
    trials = {}
    rejected = legacy = 0
    for path in root.glob("*/events.jsonl"):
        report = audit(path.parent)
        clock, scenario = report["layout"].split("-")
        data = list(map(json.loads, path.read_text().splitlines()))
        hints = list(map(json.loads, path.with_name("feedback.jsonl").read_text().splitlines()))
        trials[clock, scenario] = data, hints
        ready = scenario=="swap" or not clock.endswith("_early")
        cues = [r for r in hints if r["event"]=="observation" and r["reason"]=="first"]
        expected = [("left","request"),("left","cooldown")]
        if scenario=="return":
            expected += [("right","request"),("right","cooldown")]
        side = "right" if scenario=="swap" else "left"
        expected += [(side,"request" if ready else "cooldown"),(side,"cooldown")]
        require(report["feedback_v"]==4 and [(r["side"],r["output"]) for r in cues]==expected,
                "unexpected rebind cue order")
        require(report["cue_decisions"]["request"]==1+(scenario=="return")+ready,
                "duplicate request on rebind")
        changed = (dict(r,output="cooldown" if ready else "request") if r is cues[-2] else r for r in hints)
        try:
            audit_streams(iter(data), changed)
        except ValueError as exc:
            require("cue output" in str(exc),str(exc))
            rejected += 1
    # The same float step was slightly below 180 ms under the v1 rule.
    # Use a suppressed control whose integer microsecond timestamps match.
    for scenario in ("return","rebind","chatter"):
        data, hints = trials["double_early", scenario]
        dt = trials["50_exact", scenario][0][0]["fixed_dt_s"]
        for version in (1,2):
            trial = [dict(data[0],feedback_v=version,fixed_dt_s=dt), *data[1:]]
            if version==1:
                require(audit_streams(iter(trial),iter(hints))["feedback_v"]==1,"legacy cooldown changed")
                legacy += 1
            else:
                try:
                    audit_streams(iter(trial),iter(hints))
                except ValueError as exc:
                    require("cue output" in str(exc),str(exc))
                    rejected += 1
    require((len(trials),rejected,legacy)==(48,51,3),"incomplete cooldown matrix")
    print("PASS 48 rebind archives, 51 incorrect cooldown decisions rejected, 3 legacy controls")


def check_cues(root):
    path, = root.glob("*/feedback.jsonl")
    report = audit(path.parent)
    require(report["cue_decisions"] == {"request":1,"cooldown":1,"no_data":1,"silent":1},
            "feedback did not distinguish suppressed cues")
    original = path.read_text()
    rows = list(map(json.loads,original.splitlines()))
    require([r["event"] for r in rows] == ["observation","request","simulated"]+["observation"]*3,
            "unexpected cue fixture")
    cases = [
        (0,"algorithm","unknown"), (0,"held",False), (0,"gap_m",.0005), (0,"proxy",.4),
        (0,"zone",8), (0,"latency_basis","measured"), (3,"output","request"),
        (4,"proxy",.2), (4,"output","request"), (5,"output","cooldown"), (5,"side","none"),
    ]
    for case in cases + [None]:
        damaged = [r.copy() for r in rows]
        if case:
            i,k,v = case
            damaged[i][k] = v
        else:
            # Even when request and receipt agree, both may contradict the contact.
            damaged[1]["amplitude"] = damaged[2]["amplitude"] = .12
        path.write_text("\n".join(map(json.dumps,damaged)))
        try:
            audit(path.parent)
        except ValueError:
            pass
        else:
            raise AssertionError(f"accepted invalid cue {case}")
        finally:
            path.write_text(original)
    # Pre-versioned logs do not have enough information for a decision breakdown.
    start_path = path.parent/"events.jsonl"
    start = json.loads(start_path.read_text())
    for key in ("feedback_v","ownership_v"):
        del start[key]
    start_path.write_text(json.dumps(start))
    for r in rows:
        for key in ("held","output"):
            r.pop(key,None)
    path.write_text("\n".join(map(json.dumps,rows)))
    require(audit(path.parent)["cue_decisions"] is None, "invented decisions on a legacy trial")
    print(f"PASS cue decisions and legacy fallback, {len(cases)+1} invalid cues rejected")


def check_settling(root):
    """Re-grasps invalidate a release, even if its former target scores on a later attempt."""
    seen, rejected = set(), 0
    for path in root.glob("*/events.jsonl"):
        result = audit(path.parent)
        scenario = result["layout"]
        original = path.read_text()
        rows = list(map(json.loads,original.splitlines()))
        tool = rows[0].get("jaw_tool",0)
        side = result["acquisitions"][0]["side"]
        seen.add((scenario,tool,side))
        summary = {r["object_id"]:r for r in result["object_summaries"]}
        order = [(r["object_id"],r["release_step"],r["stable_from_step"],r["placed_step"])
                 for r in result["placements"]]
        if scenario=="lost_giver":
            require(not order and result["handoffs"]==0 and summary[101]["drops"]==1 and
                    result["rejected"]==[(3,"prior_contact_invalid")], "missing giver classified as exchange")
        elif scenario=="airborne":
            require(order==[(101,4,7,26)] and result["handoffs"]==1 and
                    result["placements"][0]["side"]!=side, "interrupted cup settling credited early")
        elif scenario=="overlap":
            if tool==301:
                refused, = (r for r in rows if r["event"]=="rejected")
                require(result["selection_counts"]=={"retry_grip":1} and refused["side"]!=side and
                        refused["step"]==5 and refused["reference_id"]==310, "lost reverse hand contention")
            require(order==[(311,16,16,31),(310,8,20,35)] and
                    [r["placed_step"] for r in result["plate_routes"]]==[35,31], "mixed overlapping releases")
        elif scenario=="retry":
            require(order==[(310,16,16,31)] and
                    [r["placed_step"] for r in result["plate_routes"]]==[None,31], "stale first release")
        else:
            lost = scenario=="lost_after_score"
            require(order==[(310,8,8,23)] and summary[310]["drops"]==int(lost) and
                    summary[310]["placement_current"] is not lost, "cumulative credit confused with current rest")
            if not lost:
                require([r["placed_step"] for r in result["plate_routes"]]==[23,None], "double score")
        require(result["placed"]==sorted(r[0] for r in order), "inconsistent placements")
        # Mutations keep the other records and global sequence intact.
        changes = [("version",None), ("roster",None), ("policy",None), ("summary",None)]
        if order:
            changes += [("release_step",8 if scenario=="retry" else 1),
                        ("stable_from_step",None), ("stable_steps",True), ("immediate",None)]
        try:
            for field,value in changes:
                data = json.loads(json.dumps(rows))
                if field=="version":
                    del data[0]["settle_v"]
                elif field=="roster":
                    data[0]["settle_rules"][1]["id"] = data[0]["settle_rules"][0]["id"]
                elif field=="policy":
                    data[0]["settle_rules"][1]["steps"] = 1
                elif field=="summary":
                    row = next(r for r in data if r["event"]=="reset" and r["object_id"]==(310 if tool else 101))
                    if scenario in ("lost_after_score","lost_giver"):
                        row["placement_current"] = True
                    else:
                        del row["placement_current"]
                else:
                    row = next(r for r in data if r["event"]=="placed")
                    if field=="immediate":
                        row.update(step=row["release_step"],t_us=row["release_step"]*20000)
                    else:
                        row[field] = value
                path.write_text("\n".join(map(json.dumps,data)))
                try:
                    audit(path.parent)
                except ValueError:
                    rejected += 1
                else:
                    raise AssertionError(f"accepted {scenario} mutation {field}")
        finally:
            path.write_text(original)
    expected = {(name,tool,side) for name in ("overlap","retry","after_score","lost_after_score")
                for tool in (301,302) for side in ("left","right")}
    expected.update((name,0,side) for name in ("airborne","lost_giver") for side in ("left","right"))
    require(seen==expected and rejected==152, "settling matrix incomplete")
    print(f"PASS {len(seen)} release histories and {rejected} rejected settling mutations")


def insert_silent_tool_event(events, index, marker, at, hz):
    """Preserve the global sequence and archive counts. Off has no linked H records."""
    seq = events[index]["seq"]
    altered = [dict(e,seq=e["seq"]+int(e["seq"]>=seq)) for e in events]
    altered.insert(index,dict(marker,seq=seq,step=at,t_us=at*1000000//hz))
    altered[-1]["event_count"] += 1
    return altered


def check_jaw_return(root):
    from collections import Counter
    from study import analyse

    groups, results = set(), []
    attempts, accepted = Counter(), Counter()

    def corrupt(kind, events, hints):
        attempts[kind] += 1
        try:
            audit_streams(iter(events),iter(hints))
        except ValueError as exc:
            require("tip contact" in str(exc), f"wrong jaw return rejection for {kind}: {exc}")
            return
        accepted[kind] += 1

    for path in root.glob("*/events.jsonl"):
        events, hints = read_pair(path.parent)
        trial = analyse([path.parent])[0]
        m = trial["metrics"]
        _, tool, first, incoming, target, lead, lag, hz, variant = m["layout"].split("_")
        tool, first, incoming, target, lead, lag, hz = map(int,(tool,first,incoming,target,lead,lag,hz))
        groups.add((tool,first,incoming,target,lead,lag,hz,variant))
        resume = 8+hz*360//1000
        both, close = resume+lag, resume+lag+2
        end = close+3
        actor = "left" if incoming==1 else "right"
        expected = [(310,3,4,7,"slip" if tool==301 else "lost")]
        if tool==301:
            expected.append((310,3-first,7,8,"release"))
        expected.append((target,3,close,end,"release"))
        require([(w["id"],w["owner"],w["start"],w["stop"],w["outcome"]) for w in trial["holds"]]==expected and
                trial["holds"][-1]["side"]==actor and m["drops"]==1 and m["placed"]==0,
                "wrong owner or duplicated loss through rebind")
        contacts = [e for e in events if e["event"]=="tip_contact" and e["step"]>=8]
        require([(e["step"],e["left_tip"],e["right_tip"]) for e in contacts]==
                [(8,0,0),(resume,target if lead==6 else 0,target if lead==7 else 0),(both,target,target)],
                "wrong staggered contact evidence")
        # A single tip cannot identify an opposed pair, even in silent mode.
        corrupt("pair",[dict(e,object_id=target) if e is contacts[1] else e for e in events],hints)
        active = [r for r in hints if r["step"]>=8 and r["event"]=="observation"]
        if variant=="Off":
            require(not hints,"disabled feedback resumed after a gap")
            # Without H.first the tool log is the only independent evidence.
            # Break each of the three dwell samples, keeping counts and times
            # consistent. A one-sided sample just outside the window is legal.
            pair = contacts[-1]
            other = 621-target
            for kind, left, right, batch in (("substitute",other,other,True),
                                             ("ambiguous",-1,target,True),
                                             ("blind",0,0,False),
                                             ("unilateral",target,0,True)):
                change = dict(pair,object_id=left if left==right else 0,left_tip=left,right_tip=right,
                              valid=left>=0 and right>=0,tip_batch=batch)
                corrupt(kind,[change if e is pair else e for e in events],hints)
                for at in (close-1,close):
                    index = next(i for i,e in enumerate(events) if e["step"]>=at)
                    corrupt(kind,insert_silent_tool_event(events,index,change,at,hz),hints)
            index = next(i for i,e in enumerate(events) if e["step"]==close and e["event"]=="clamp")
            corrupt("late",insert_silent_tool_event(events,index+1,pair,close,hz),hints)
        else:
            stop = variant=="Stop"
            expected = [(resume+1,lead,"first"),(both+1,13-lead,"first")]
            if not stop:
                expected.extend((t,z,c) for t,c in ((close+1,"slip"),(close+2,"stable"),(end,"release"))
                                for z in (6,7))
            require([(r["step"],r["zone"],r["reason"]) for r in active]==expected and
                    all(r["object_id"]==target and r["side"]==actor for r in active),
                    "recovered cue used a stale grip, target or zone")
            require(hints[-1]["event"]=="stop" and hints[-1]["step"]==(close if stop else end) and
                    hints[-1]["reason"]==("User" if stop else "TrialEnd"), "wrong feedback cutoff")
            requests = [r["step"] for r in hints if r["event"]=="request" and r["step"]>=8]
            require(requests==([] if variant=="Visual" else [resume+1] if stop else [resume+1,close+1,close+2]),
                    "unexpected repeated or post-stop requests")
            # Preserve sequence, request/receipt links, intensity and cooling.
            # At lag 1 both tips are now valid, but only the leader has two samples.
            corrupt("zone",events,[dict(r,zone=13-lead) if r["step"]==resume+1 else r for r in hints])
            corrupt("target",events,[dict(r,object_id=621-target) if r["step"]>=8 and r.get("reason")=="first"
                                      else r for r in hints])
        results.append(dict(source="synthetic",tool=tool,original_hand=first,incoming_hand=incoming,
                            recovered_target=target,first_zone=lead,delay_steps=lag,hz=hz,condition=m["condition"],
                            missing_batches=resume-8,first_contact_step=resume,paired_step=both,clamp_step=close,
                            release_step=end,feedback_stop_step=hints[-1]["step"] if hints else None,
                            recovery_requests=sum(r["event"]=="request" and r["step"]>=8 for r in hints),
                            drops=m["drops"]))
    expected_counts = dict(pair=640,zone=512,target=512,substitute=384,ambiguous=384,
                           blind=384,unilateral=384,late=128)
    require(len(groups)==len(results)==640 and attempts==expected_counts and not accepted,
            f"jaw return accepted {dict(accepted)} of {dict(attempts)}")
    print(f"PASS {len(results)} jaw returns and {sum(attempts.values())} corrupt tip records rejected")
    return sorted(results,key=lambda r:(r["tool"],r["original_hand"],r["incoming_hand"],r["recovered_target"],
                     r["first_zone"],r["delay_steps"],r["hz"],r["condition"],r["feedback_stop_step"] or 0))


def check_jaw_restarts(root):
    from collections import Counter

    groups, rejected = set(), Counter()
    for path in root.glob("*/events.jsonl"):
        events, hints = read_pair(path.parent)
        result = audit(path.parent)
        layout = result["layout"]
        _, tool, first, incoming, target, lead, lag, hz, mode, cause, dwell = layout.split("_")
        groups.add(layout)
        hz, target = int(hz), int(target)
        resume = 8+hz*360//1000
        both = resume+int(lag)
        cancel = both+int(dwell)
        opened = cancel+int(cause=="spacing")
        close = opened+3
        end = close+3
        tool_rows = [e for e in events if e["module"]=="T" and e["step"]>=both]
        expected = [(both,"tip_contact")]
        if cause=="spacing":
            expected.append((cancel,"rejected"))
        expected.extend([(opened,"tool_open"),(close,"clamp"),(end,"unclamp"),(end,"tool_open"),(end,"reset")])
        require([(e["step"],e["event"]) for e in tool_rows]==expected and
                all(e["left_tip"]==e["right_tip"]==target for e in tool_rows) and
                [(r["step"],r["outcome"]) for r in result["tool_detachments"]]==[(7,"lost"),(end,"unclamp")],
                f"incorrect jaw restart sequence {layout}")
        marker = tool_rows[1]
        require(marker["valid"]==(cause=="open") and
                marker["reason"]==("slider" if cause=="open" else "spacing"), "wrong jaw cancellation")
        if mode=="Fake":
            requests = [h["step"] for h in hints if h["event"]=="request" and h["step"]>=resume]
            require(requests==[resume+1,close+1,close+2], "extra request after jaw cancellation")
            continue

        # In silent trials the tool log alone must prevent stale holds.
        # Insert the actual cancellation before any of the three samples,
        # after the clamp in that step, or during the following held step.
        require(mode=="Off" and not hints, "unexpected restart feedback")
        for point, at in (("first",close-2),("second",close-1),("third",close),("late",close),("held",close+1)):
            if point=="late":
                index = next(i for i,e in enumerate(events) if e["step"]==close and e["event"]=="clamp")+1
            else:
                index = next(i for i,e in enumerate(events) if e["step"]>=at)
            altered = insert_silent_tool_event(events,index,marker,at,hz)
            try:
                audit_streams(iter(altered),iter(()))
            except ValueError as exc:
                why = "during active clamp" if point in ("late","held") else "interrupted clamp dwell"
                require(str(exc)=="jaw cancellation "+why, f"wrong jaw restart rejection {exc}")
                rejected[cause,point] += 1
            else:
                raise AssertionError(f"accepted {cause} at {point} in {layout}")
    points = ("first","second","third","late","held")
    require(len(groups)==1024 and rejected=={(c,p):256 for c in ("open","spacing") for p in points},
            f"missing jaw restart cases {len(groups)} {rejected}")
    print(f"PASS {len(groups)} jaw restarts and {sum(rejected.values())} contradictory cancellations rejected")


def check_jaw_cutoffs(root):
    """Interrupt while cancelling, awaiting the third sample or newly attached."""
    from collections import Counter

    layouts, phases, contradictions = set(), Counter(), Counter()

    def refuse(events, feedback, expected):
        try:
            audit_streams(iter(events),iter(feedback))
        except ValueError as exc:
            require(str(exc)==expected, f"wrong jaw cutoff rejection {exc}")
            contradictions[expected] += 1
        else:
            raise AssertionError(f"accepted {expected}")

    for path in root.glob("*/*/events.jsonl"):
        folder = path.parent
        final = audit(folder)
        layout = final["layout"]
        _, tool, first, incoming, target, lead, lag, hz, mode, cause, dwell, phase = layout.split("_")
        layouts.add(layout)
        phases[phase] += 1
        tool, incoming, target = int(tool), int(incoming), int(target)
        actor, other = ("left","right") if incoming==1 else ("right","left")
        resume = 8+int(hz)*360//1000
        cancel = resume+int(lag)+int(dwell)
        close = cancel+int(cause=="spacing")+3
        last = {"cancel":cancel,"pending":close-1,"held":close}[phase]
        holds = [dict(object_id=tool,owner=incoming,side=actor)]
        if phase=="held":
            holds.append(dict(object_id=target,owner=3,side=actor))
        require(final["status"]=="interrupted" and final["stop_reason"]=="FocusLost" and
                final["last_step"]==last and final["last_handle_side"]==actor and
                final["last_observed_holds"]==holds and final["active_clamp"]==0 and
                [(e["step"],e["outcome"]) for e in final["tool_detachments"]]==[(7,"lost")],
                f"cleanup changed the final ownership or release evidence {layout}")
        copies = [(p.parent,audit(p.parent,folder)) for p in folder.parent.glob("snapshots/*/events.jsonl")]
        require(len(copies)==2 and sum(s["feedback_stop"] is not None for _,s in copies)==int(mode=="Fake"),
                "wrong feedback snapshot boundary")
        for _, snap in copies:
            require(snap["last_step"]==last and snap["last_frame"]==final["last_frame"] and
                    snap["last_observed_holds"]==holds and snap["last_handle_side"]==actor and
                    snap["active_clamp"]==(target if phase=="held" else 0), "snapshot invented or lost a hold")
        if mode=="Fake":
            stop = final["feedback_stop"]
            require(stop and stop["step"]==last and stop["reason"]=="TrialEnd" and
                    all(s["feedback_stop"] in (None,stop) for _,s in copies), "wrong feedback termination")
        for directory, _ in [(folder,final),*copies]:
            events, hints = read_pair(directory)
            marker = next(e for e in events if e["module"]=="T" and e["step"]==cancel
                          and e["event"] in ("tool_open","rejected"))
            for changes in (dict(clamp_owner=target),dict(object_id=target),dict(handle_owner=3-incoming),
                            dict(side=other,handle_owner=3-incoming),dict(valid=not marker["valid"])):
                altered = [dict(e,**changes) if e is marker else e for e in events]
                refuse(altered,hints,"inconsistent jaw cancellation")

            if mode=="Off" and phase!="held":
                # Keep T internally consistent, including the recipient and reset.
                # Only the independent O history now identifies the true hand.
                altered = []
                for e in events:
                    if e["module"]=="T" and e["step"]>=resume-1:
                        e = dict(e,handle_owner=3-incoming,side=e["side"] if e["event"]=="tool_release" else other)
                    altered.append(e)
                refuse(altered,hints,"handle owner contradicts grip at cutoff")
    require(len(layouts)==384 and phases==dict(cancel=128,pending=128,held=128) and
            contradictions=={"inconsistent jaw cancellation":5760,"handle owner contradicts grip at cutoff":384},
            f"incomplete jaw cutoff matrix {phases} {contradictions}")
    print(f"PASS {len(layouts)} jaw interruptions, {2*len(layouts)} snapshots and "
          f"{sum(contradictions.values())} contradictory cutoff records rejected")


def check_jaw_retries(root):
    """A queued click can share its step and even its bytes with a second click."""
    from collections import Counter, defaultdict

    def copies(path):
        groups = defaultdict(list)
        for entry in path.glob("snapshots/*/events.jsonl"):
            with entry.open(encoding="utf-8-sig") as stream:
                groups[json.loads(next(stream))["trial_id"]].append(entry.parent)
        return groups

    def streams(folder):
        return tuple((folder/name).read_bytes() for name in ("events.jsonl","feedback.jsonl"))

    queued = copies(root/"retry")
    approach = copies(root/"reference")
    trials = {p.parent.name:p.parent for p in (root/"retry").glob("*/events.jsonl")}
    require(len(trials)==128 and trials.keys()==queued.keys()==approach.keys(), "mixed jaw retry batches")
    direct = positions = 0
    cli_checked = False
    for trial, final in trials.items():
        control = root.parent/"jaw-cutoff"/trial
        require(streams(final)==streams(control/trial), "retry changed the interrupted jaw archive")
        archive = audit(final)
        extra = int(archive["layout"].endswith("_1_held"))
        direct += extra
        fake = archive["condition"]=="Fake"
        last_copies = [p.parent for p in control.glob("snapshots/*/events.jsonl")]
        expected = approach[trial]+last_copies
        if extra:
            expected.append(next(path for path in last_copies if not fake or audit(path)["feedback_stop"]))
        # A set would miss dropped identical Off snapshots. Order of successful
        # disk publication is not a substitute for the recorded step and sequence.
        require(len(expected)==5+extra and Counter(map(streams,expected))==Counter(map(streams,queued[trial])),
                "retry changed or lost a jaw snapshot")
        last = archive["last_step"]
        cancel = last-(4 if "_spacing_" in archive["layout"] else 3)
        # Feed the newest captures first and repeat a path. An identical copy
        # in a different directory must count, a duplicate argument must not.
        paths = sorted(queued[trial],key=lambda p:sum(audit(p)["events"].values()),reverse=True)
        timeline = audit_timeline(final,paths+[paths[0]])["snapshot_history"]
        positions += len(timeline)
        require([s["step"] for s in timeline]==[cancel,last-2,last-1,last]+([last] if fake else []) and
                [s["copies"] for s in timeline]==[1,1,1]+([1,1+extra] if fake else [2+extra]),
                "wrong capture order or duplicate count")
        for snap in timeline:
            held = snap["step"]==last
            require(snap["active_clamp"]==(310 if held else 0) and
                    snap["holds"]==archive["last_observed_holds"][:2 if held else 1],
                    "later ownership leaked into a pending jaw snapshot")
        stops = [s for s in timeline if s["feedback_stop"] is not None]
        require(len(stops)==int(fake) and
                (not fake or stops==timeline[-1:] and stops[0]["feedback_stop"]==archive["feedback_stop"] and
                 stops[0]["through_seq"]==archive["feedback_stop"]["seq"]==timeline[-2]["through_seq"]+1),
                "retry moved the feedback boundary")
        if extra and fake and not cli_checked:
            raw = subprocess.check_output([sys.executable, HERE/"report.py", final,
                                           "--snapshots", *reversed(paths), "--rejection-limit", "0"])
            require(json.loads(raw)["snapshot_history"]==timeline, "CLI depends on snapshot order")
            cli_checked = True
    require(cli_checked and direct==64 and positions==576, "wrong interleaved batch totals")
    one, other = list(trials)[:2]
    try:
        audit_timeline(trials[one],[queued[one][0],queued[other][0]])
    except ValueError as exc:
        require("different trials" in str(exc), "unrelated timeline rejection")
    else:
        raise AssertionError("accepted a foreign snapshot")
    print("PASS 64 immediate saves ahead of queued copies, 704 snapshots at 576 verified capture points")
    print("PASS 640 queued jaw snapshots and 128 interrupted archives matched immediate exports byte for byte")


def check_jaw_catch(root):
    from collections import Counter
    from study import analyse

    groups, results = set(), []
    attempts, accepted = Counter(), Counter()

    def corrupt(kind, main, feedback):
        attempts[kind] += 1
        try:
            audit_streams(iter(main),iter(feedback))
        except ValueError as exc:
            require(kind in str(exc), f"wrong release-overlap rejection for {kind}: {exc}")
            return
        accepted[kind] += 1

    for path in root.glob("*/events.jsonl"):
        events, hints = read_pair(path.parent)
        trial = analyse([path.parent])[0]
        m = trial["metrics"]
        _, tool, hand, reverse, delay, hz, cycles, offset = m["layout"].split("_")
        tool, hand, delay, hz, cycles, offset = map(int,(tool,hand,delay,hz,cycles,offset))
        mode, side = m["condition"], "left" if hand==1 else "right"
        groups.add((tool,side,reverse,delay,hz,cycles,offset,mode))
        interval = cycles*(hz*180//1000)+offset
        again = 5+interval
        expected = [(3,4,7,"release" if delay else "slip" if tool==301 else "lost")]
        if tool==301:
            expected.append((3-hand,7+delay,8+delay,"release"))
        expected.append((3,again-1,again+2,"release"))
        require([(w["owner"],w["start"],w["stop"],w["outcome"]) for w in trial["holds"]]==expected and
                m["drops"]==1-delay and m["placed"]==m["handoffs"]==0, "jaw overlap changed ownership")
        edges = [r for r in events if r["module"]=="T" and r["event"] in ("lost","unclamp")]
        require([(r["step"],r["reason"]) for r in edges]==[(7,"open" if delay else "owned"),(again+2,"open")],
                "opening won over a claim on the same step")
        obs = [r for r in hints if r["event"]=="observation"]
        if mode=="Off":
            require(not hints, "disabled jaw feedback emitted events")
            result="off"
        else:
            require(all(r["side"]==side and r["zone"] in (6,7) and r["object_id"]==310 and
                        not 8<=r["step"]<again-2 for r in obs), "contact carried through absent batches")
            outputs = ["visual","visual"] if mode=="Visual" else [
                "request" if interval*1000>=180*hz else "cooldown","cooldown"]
            for tick, cue in ((again-2,"first"),(again,"slip"),(again+1,"stable")):
                at = [r for r in obs if r["step"]==tick]
                require([(r["reason"],r["output"]) for r in at]==[(cue,out) for out in outputs] and
                        sorted(r["zone"] for r in at)==[6,7], "incorrect contact restart or cooldown")
            result = "/".join(outputs)
            # Keep the request and receipt intact. A tool's active clamp
            # cannot double as a hand grip of the very same target.
            corrupt("hand cue without ownership",events,
                    [dict(r,zone=0) if r["step"]==again+1 and r.get("zone")==6 else r for r in hints])
            exits = [r for r in obs if r["step"]==7]
            require([r["reason"] for r in exits]==["release" if delay else "drop"]*2, "false jaw exit")
            if not delay:
                silent = exits[-1]
                corrupt("release cue on jaw loss",events,
                        [dict(r,reason="release",output="silent") if r is silent else r for r in hints])

        if tool==302 and delay:
            # Add an internally consistent one-step manual hold of a miniature
            # after clean unclamp. Preserve chronology, all links and counts.
            grab = next(r for r in events if r["event"]=="grab" and r["object_id"]==310)
            other = "right" if hand==1 else "left"
            changed = []
            for r in events:
                # Only the handle has a motion sample at each of these two steps.
                t = r["step"]
                seq = r["seq"]+min(2,max(0,t-8))
                if t in (8,9):
                    row = dict(grab,side=other,seq=seq,step=t,t_us=r["t_us"],owner=3-hand)
                    if t==9:
                        row.update(event="release",owner=0,open_request_step=9,release_signal=True,bound_after=False,
                                   source_fresh=True,prior_invalid=False,step_gap=False,next_owner=0,
                                   physical_drop=None,last_hold_step=8)
                    changed.append(row)
                    seq+=1
                changed.append(dict(r,seq=seq))
            changed[-1]["event_count"]+=2
            altered = [dict(r) for r in hints]
            for r in altered:
                if r["step"]>9:
                    r["seq"]+=2
                    if "source_seq" in r:
                        r["source_seq"]+=2
            corrupt("miniature hand takeover",changed,altered)
        results.append(dict(source="synthetic",tool=tool,side=side,reverse=reverse,condition=mode,
                            claim_delay_steps=delay,exit=edges[0]["reason"],hand_hold_steps=int(tool==301),
                            hz=hz,missing_tip_steps=again-11,interval_ms=interval*1000//hz,
                            restored_slip=result,drops=m["drops"],placed=m["placed"]))
    require(len(results)==len(groups)==1152 and attempts=={"miniature hand takeover":288,
            "hand cue without ownership":864,"release cue on jaw loss":432} and not accepted,
            f"jaw catch accepted {dict(accepted)} of {dict(attempts)}")
    print(f"PASS {len(results)} brief jaw claims and {sum(attempts.values())} corrupt release records rejected")
    return sorted(results,key=lambda r:(r["tool"],r["side"],r["reverse"],r["condition"],
                                        r["claim_delay_steps"],r["hz"],r["interval_ms"]))


def check_alternating(root):
    from collections import Counter
    from study import analyse

    rows, groups = [], set()
    attempts, accepted = Counter(), Counter()

    def corrupt(kind, events, changed):
        attempts[kind] += 1
        try:
            audit_streams(iter(events),iter(changed))
        except ValueError as exc:
            require("patch observation" in str(exc), f"wrong rejection for {kind}: {exc}")
            return
        accepted[kind] += 1

    for path in root.glob("*/events.jsonl"):
        events, hints = read_pair(path.parent)
        trial = analyse([path.parent])[0]
        m = trial["metrics"]
        _, hand, reverse, missing, hz, offset = m["layout"].split("_")
        missing, hz, offset = int(missing), int(hz), int(offset)
        side = "left" if hand=="1" else "right"
        mode = m["condition"]
        groups.add((side,reverse,missing,hz,offset,mode))
        middle = 5+hz*180//1000+offset
        third, last = middle+5, middle+8
        holds = trial["holds"]
        require([w["start"] for w in holds]==[1,5,6,middle,middle+1,third,third+1] and
                [w["cancelled"] for w in holds]==[0,0,1,0,1,0,1] and m["drops"]==6 and
                trial["causes"]=={"physical_slip":6} and m["unfinished_holds"]==1 and
                not m["training_eligible"] and not m["pending_openings"], "incorrect alternating hold windows")
        obs = [h for h in hints if h["event"]=="observation"]
        require(all(h["side"]==side and h["reason"]!="release" for h in obs),
                "unconfirmed catch or cancelled opening emitted a cue")
        zones = [5,0] if reverse=="True" else [0,5]
        sent, outcomes = -hz, []
        for step in (5,middle,third):
            drops = [h for h in obs if h["step"]==step]
            if mode=="Off":
                require(not hints, "feedback while disabled")
                outcomes.append("off")
                continue
            require([(h["reason"],h["zone"]) for h in drops]==[("drop",z) for z in zones],
                    "missing or repeated departure patch")
            outputs = []
            for h in drops:
                absent = step==middle and bool(missing & (1<<(h["zone"]//5)))
                expected = ("no_data" if absent else "visual" if mode=="Visual" else
                            "request" if (step-sent)*1000>=180*hz else "cooldown")
                require(h["output"]==expected and h["valid"]!=absent and (h["gap_m"] is None)==absent,
                        "unmeasured drop advanced cooldown or displaced a measured drop")
                if expected=="request":
                    sent=step
                outputs.append(expected)
            outcomes.append("/".join(outputs))
            if step!=third:
                continue
            # Keep receipt links intact. Forge two different endings for a single patch.
            extra = next(h for h in reversed(drops) if h["output"]!="request")
            other = next(h for h in drops if h is not extra)
            fake = dict(extra,zone=other["zone"],reason="release",
                        output="silent")
            corrupt("ending",events,[fake if r is extra else r for r in hints])
        if mode!="Off":
            final = [r for r in obs if r["step"]==last]
            require([(r["zone"],r["reason"]) for r in final]==
                    [(z,k) for z in zones for k in ("stable","slip")] and hints[-1]["event"]=="stop",
                    "wrong simultaneous cue order after cancellation")
            stable, slip = final[:2]
            corrupt("sample",events,[dict(r,slip_m=.003) if r is slip else r for r in hints])
            if mode=="Visual":
                corrupt("order",events,[dict(slip,seq=r["seq"]) if r is stable else
                                        dict(stable,seq=r["seq"]) if r is slip else r for r in hints])
        rows.append(dict(source="synthetic",condition=mode,first_side=side,reverse=reverse,hz=hz,
                         interval_ms=(middle-5)*1000//hz,missing_zones="/".join(
                             str(z) for i,z in enumerate((0,5)) if missing & 1<<i) or "none",
                         drops=m["drops"],cancelled=m["cancelled_openings"],unfinished=m["unfinished_holds"],
                         training_eligible=m["training_eligible"],first=outcomes[0],middle=outcomes[1],third=outcomes[2]))
    require(len(rows)==len(groups)==384 and attempts==dict(ending=288,sample=288,order=96) and not accepted,
            f"alternating holds accepted {dict(accepted)} of {dict(attempts)}")
    print(f"PASS {len(rows)} alternating holds and {sum(attempts.values())} corrupt patch records rejected")
    return sorted(rows,key=lambda r:(r["condition"],r["first_side"],r["hz"],r["interval_ms"],
                                     r["missing_zones"],r["reverse"]))


def check_brief_hold(root):
    from study import analyse

    groups, rows = set(), []
    for path in root.glob("*/events.jsonl"):
        events, hints = read_pair(path.parent)
        trial = analyse([path.parent])[0]
        m = trial["metrics"]
        _, hand, reverse, skip, warm, hz, offset = m["layout"].split("_")
        skip, warm, hz, offset = skip=="True", int(warm), int(hz), int(offset)
        first, second = ("left","right") if hand=="1" else ("right","left")
        mode = m["condition"]
        groups.add((first,reverse,skip,warm,hz,offset,mode))
        interval = hz*180//1000+offset
        last = 5+interval
        require([(h["side"],h["start"],h["stop"],h["outcome"]) for h in trial["holds"]]==
                [(first,1,5,"slip"),(second,5,6,"slip"),(first,6,last,"slip")],
                "one-step hold changed the departure window")
        require(m["drops"]==3 and trial["causes"]=={"physical_slip":3} and
                m["handoffs"]==m["unfinished_holds"]==m["placed"]==m["pending_openings"]==0 and
                m["retained_missing_steps"]==int(skip) and m["cancelled_openings"]==int(not skip)
                and m["training_eligible"] is not skip, "an interrupted opening became a cancellation")
        opening = [(r["step"],r["event"],r["side"],r["wait_since"]) for r in events if "wait_since" in r]
        require(opening==[(7,"opening_wait",first,7),
                          (9 if skip else 8,"hold_gap" if skip else "opening_cancelled",first,7)],
                "wrong opening evidence after brief catch")
        require([p[0] for s in trial["segments"] for p in s["points"]]==
                [t for t in range(1,last) if t!=7 and not (skip and t==8)], "invented motion on missed step")

        # The incoming hand can only lose contact on patches that have
        # actually completed dwell. The physical loss itself is unconditional.
        observed = [r for r in hints if r["event"]=="observation"]
        before = [r for r in observed if r["side"]==second]
        expected_zones = [0,5][:warm] if mode!="Off" else []
        require(sorted((r["step"],r["reason"],r["zone"]) for r in before)==
                [(step,reason,z) for step,reason in ((5,"first"),(6,"drop")) for z in expected_zones],
                "unconfirmed region completed dwell or released on departure")
        require(len(observed)-len(before)==(0 if mode=="Off" else 12) and
                not any(r["reason"]=="release" for r in observed),"extra cue after one-step hold")
        if mode=="Off":
            require(not hints, "feedback in silent mode")
        for step, reason in ((2,"first"),(4,"stable"),(5,"drop")):
            for shift in (0,interval):
                patch = [r for r in observed if r["side"]==first and r["step"]==step+shift]
                outputs = [] if mode=="Off" else ["visual"]*2 if mode=="Visual" else [
                    "cooldown" if shift and shift*1000<180*hz else "request","cooldown"]
                require([r["output"] for r in patch]==outputs and
                        sorted(r["zone"] for r in patch)==([0,5] if outputs else []) and
                        all(r["reason"]==reason for r in patch), "wrong simultaneous recovery order")
        requests = sum(h["step"]==6 and h["event"]=="request" for h in hints)
        require(requests==int(warm>0 and mode in ("Fake","Unsupported")), "extra request at brief drop")
        rows.append(dict(source="synthetic",condition=mode,first_side=first,reverse=reverse,
                         skipped=skip,confirmed_regions=warm,hz=hz,interval_ms=interval*1000//hz,
                         drops=m["drops"],brief_drop_cues=sum(r["reason"]=="drop" for r in before),brief_requests=requests,
                         cancelled=m["cancelled_openings"],missing=m["retained_missing_steps"],
                         training_eligible=m["training_eligible"]))
    require(len(groups)==len(rows)==576,"incomplete one-step recatch matrix")
    print(f"PASS {len(rows)} one-step holds, missed cancellations and paired-region recoveries")
    return sorted(rows,key=lambda r:(r["condition"],r["first_side"],r["hz"],r["interval_ms"],
                                     r["confirmed_regions"],r["skipped"],r["reverse"]))


def check_recatch(root):
    from collections import Counter
    from study import measure

    rows, groups = [], set()
    attempts, accepted = Counter(), Counter()

    def corrupt(kind, main, hints):
        attempts[kind] += 1
        try:
            audit_streams(iter(main),iter(hints))
        except ValueError as exc:
            error = {"interleaved":"interleaved feedback transaction",
                     "cancel":"invalid opening evidence"}.get(kind,"wrong drop count at ownership transition")
            require(error in str(exc), f"wrong recatch rejection for {kind}: {exc}")
            return
        accepted[kind] += 1

    for path in root.glob("*/events.jsonl"):
        events, hints = read_pair(path.parent)
        trial = measure(path.parent)
        stats = trial["metrics"]
        _, hand, reverse, delayed, hz, offset = stats["layout"].split("_")
        hz, offset, first = int(hz), int(offset), int(hand)
        mode = stats["condition"]
        groups.add((first,reverse,delayed,hz,offset,mode))
        third = 5+hz*180//1000+offset
        steps = [5,9,third,third+3,third+6]
        owners = [first,3-first,first,3-first,first]
        holds = trial["holds"]
        require(stats["drops"]==5 and stats["handoffs"]==stats["unfinished_holds"]==stats["placed"]==0 and
                stats["simultaneous_peak"]==1 and stats["cancelled_openings"]==2 and stats["motion_coverage"]==1 and
                trial["causes"]=={"physical_slip":5}, "recatch totals")
        require([w["owner"] for w in holds]==owners and [w["stop"] for w in holds]==steps and
                [w["start"] for w in holds]==[1,6 if delayed=="True" else 5,9,third,third+3] and
                [w["cancelled"] for w in holds]==[0,1,1,0,0], "cancellation crossed a recatch")
        require([p[0] for s in trial["segments"] for p in s["points"]]==
                [t for t in range(1,steps[-1]) if t not in (7,10) and not (delayed=="True" and t==5)],
                "missing or invented recatch motion")

        # Use integer milliseconds as an oracle independent of float fixed steps.
        sent, outcomes = {}, []
        for tick, owner in zip(steps,owners):
            side = "left" if owner==1 else "right"
            cues = [r for r in hints if r["step"]==tick and r.get("reason")=="drop"]
            require(all(r["side"]==side and r["object_id"]==101 for r in cues), "drop moved to recipient")
            if mode=="Off":
                require(not hints, "silent feedback emitted a cue")
                outcomes.append("off")
                continue
            observed = [r for r in cues if r["event"]=="observation"]
            require(sorted(r["zone"] for r in observed)==[0,5], "recatch patch loss")
            elapsed = (tick-sent.get(side,-hz))*1000//hz
            request = mode!="Visual" and elapsed>=180
            receipt = "simulated" if mode=="Fake" else "unsupported"
            if request:
                sent[side] = tick
            output = "visual" if mode=="Visual" else "cooldown"
            expected = ["observation","request",receipt,"observation"] if request else ["observation"]*2
            require([r["event"] for r in cues]==expected and
                    [r["output"] for r in observed]==["request" if request else output,output],
                    "cooldown shifted after suppressed drop")
            outcomes.append(receipt if request else output)
            if request and tick==5:
                # Keep references, timestamps and global sequence contiguous.
                # Only move the other patch's observation ahead of the receipt.
                a,b = cues[-2:]
                changed = [dict(r,seq=b["seq"]) if r is a else dict(r,seq=a["seq"]) if r is b else r for r in hints]
                corrupt("interleaved",events,sorted(changed,key=lambda r:r["seq"]))

        require(not any(h.get("reason")=="release" for h in hints), "cancellation emitted release")
        for kind, edge in (("departure","slip"),("arrival","grab")):
            corrupt(kind,[dict(e,drops=2) if e["event"]==edge and e["step"]==third else e
                          for e in events],hints)
        corrupt("cancel",[dict(e,wait_since=7) if e["event"]=="opening_cancelled" and e["step"]==11
                          else e for e in events],hints)
        rows.append(dict(source="synthetic",condition=mode,first_side=first,hz=hz,offset_steps=offset,
                         reverse=reverse,delayed=delayed,return_interval_ms=(third-5)*1000//hz,
                         cancelled=stats["cancelled_openings"],drops=stats["drops"],
                         **{f"drop_{n+1}":outcome for n,outcome in enumerate(outcomes)}))

    require(len(rows)==len(groups)==192 and attempts==dict(interleaved=96,departure=192,arrival=192,cancel=192)
            and not accepted, f"recatch accepted {dict(accepted)} of {dict(attempts)}")
    print(f"PASS {len(rows)} recatch trials and {sum(attempts.values())} corrupt recatch records rejected")
    return sorted(rows,key=lambda r:(r["condition"],r["first_side"],r["hz"],r["offset_steps"],r["reverse"],r["delayed"]))


def check_double_loss(root):
    from collections import Counter
    from study import measure

    trials, rows, snapshots = {}, [], set()
    attempts, accepted = Counter(), Counter()
    errors = {"hidden_catch":"undeclared same-step acquisition", "held_drop":"departing patch still marked held",
              "wrong_hand":"drop without matching departure"}

    def corrupt(kind, main, feedback):
        attempts[kind] += 1
        try:
            audit_streams(iter(main),iter(feedback))
        except ValueError as exc:
            require(errors[kind] in str(exc), f"{kind} failed for the wrong reason: {exc}")
            return
        accepted[kind] += 1

    for path in root.glob("*/events.jsonl"):
        data, hints = read_pair(path.parent)
        study = measure(path.parent)
        stats = study["metrics"]
        trials[stats["trial_id"]] = path.parent
        _, hand, reverse, motion, scenario = stats["layout"].split("-")
        mode = stats["condition"]
        losses = {"clean":0,"mixed":1}.get(scenario,2)
        caught = {"swap":2,"late":2,"clean":2,"one":1,"mixed":1}.get(scenario,0)
        departures = {r["object_id"]:r for r in study["departures"]}
        require(len(departures)==2 and stats["drops"]==losses and stats["simultaneous_peak"]==2 and
                stats["unfinished_holds"]==caught and stats["handoffs"]==(2 if scenario=="clean" else 0) and
                stats["placed"]==0 and stats["usable"]==(caught==0), "dual trial outcome changed")
        cause = "tracking" if scenario=="tracking" else "physical_slip"
        require(study["causes"]==({cause:losses} if losses else {}), "loss cause collapsed across objects")
        for obj in (101,102):
            old = int(hand) if obj==101 else 3-int(hand)
            side = "left" if old==1 else "right"
            loss = obj-101<losses
            catch = obj-101<caught
            immediate = catch and scenario!="late"
            d = departures[obj]
            outcome = "handoff" if scenario=="clean" else "release" if not loss else (
                "lost" if scenario=="tracking" else "slip")
            require(d["side"]==side and d["last_hold_step"]==5 and d["step"]==6 and
                    d["outcome"]==outcome and d["next_owner"]==(3-old if immediate else 0),
                    "departure assigned to the incoming hand")
            holds = [w for w in study["holds"] if w["id"]==obj]
            require(len(holds)==1+catch and holds[0]["side"]==side and holds[0]["stop"]==6 and
                    holds[0]["outcome"]==outcome and (not catch or
                    holds[1]["start"]==(6 if immediate else 7) and holds[1]["owner"]==3-old),
                    "hold windows overlap or skip the catch")
            actual = [(s["side"],s["points"][0][0],s["points"][-1][0]) for s in study["segments"] if s["id"]==obj]
            expected = [(w["side"],w["start"],w["stop"]-1) for w in holds] if motion=="True" else []
            require(actual==expected, "trajectory crosses the ownership boundary")
            cues = [h for h in hints if h["object_id"]==obj and h["event"]=="observation"
                    and h["reason"] in ("drop","release")]
            require([(h["step"],h["side"],h["reason"],h["held"]) for h in cues]==(
                [] if scenario=="tracking" else [(6,side,"drop" if loss else "release",False)]*2),
                "wrong, missing or duplicate departure cue")
            if not loss:
                continue
            require(all(h["proxy"]==.5 and h["slip_m"] is None for h in cues),
                    "stale load contaminated the departure cue")

            if immediate:
                # The grab still exists. A loss that says nobody took over
                # must not allow an undeclared acquisition at the same tick.
                corrupt("hidden_catch",[dict(r,next_owner=0,bound_after=False)
                        if r["event"]=="slip" and r["object_id"]==obj else r for r in data],hints)
            if cues:
                # Preserve the entire request/receipt chain and recompute the
                # proxy so a stale hold cannot be caught by arithmetic alone.
                changed = []
                for r in hints:
                    if r["object_id"]==obj and r.get("reason")=="drop":
                        r = dict(r,held=True,proxy=.68) if r["event"]=="observation" else dict(r,amplitude=.3316)
                    changed.append(r)
                corrupt("held_drop",data,changed)
                corrupt("wrong_hand",data,[dict(r,side="left" if old==2 else "right")
                        if r["object_id"]==obj and r.get("reason")=="drop" else r for r in hints])

        requests = sum(r["step"]==6 and r["event"]=="request" for r in hints)
        require(requests==(0 if mode=="Visual" or scenario=="tracking" else losses), "wrong loss request count")
        rows.append(dict(source="synthetic",scenario=scenario,condition=mode,side_101=hand,reverse=reverse,
                         motion=motion,drops=stats["drops"],handoffs=stats["handoffs"],caught=caught,
                         next_101=departures[101]["next_owner"],next_102=departures[102]["next_owner"],
                         loss_requests=requests,motion_samples=stats["motion_samples"]))

    for path in root.glob("snapshots/*/events.jsonl"):
        trial = read_pair(path.parent)[0][0]["trial_id"]
        snap = audit(path.parent,trials[trial])
        step = snap["last_step"]
        snapshots.add((trial,step))
        _, hand, _, _, scenario = snap["layout"].split("-")
        for item in snap["last_frame"]:
            i = item["object_id"]-101
            old = int(hand) if i==0 else 3-int(hand)
            catch = scenario in ("clean","swap") or scenario=="late" and step>=7 or (
                i==0 and scenario in ("one","mixed"))
            loss = scenario!="clean" and (i==0 or scenario!="mixed")
            require(item["owner"]==(old if step<6 else 3-old if catch else 0) and
                    item["drops"]==int(step>=6 and loss), "snapshot changed after the catch")
    require(len(rows)==len(trials)==168 and snapshots=={(t,s) for t in trials for s in (5,6,7)},
            "incomplete dual loss matrix")
    require(attempts==dict(hidden_catch=96,held_drop=216,wrong_hand=216) and not accepted,
            f"dual loss accepted {dict(accepted)} of {dict(attempts)}")
    print(f"PASS {len(rows)} dual trials, {len(snapshots)} paired snapshots, {sum(attempts.values())} contradictions rejected")
    return sorted(rows,key=lambda r:(r["scenario"],r["condition"],r["side_101"],r["reverse"],r["motion"]))


def check_exit_feedback(root):
    trials, groups, rows = {}, set(), []
    rejected = attempted = 0
    for path in root.glob("*/events.jsonl"):
        data, hints = read_pair(path.parent)
        result = audit(path.parent)
        _, hand, reverse, stop, end = result["layout"].split("-")
        mode = result["condition"]
        trials[result["trial_id"]] = path.parent
        groups.add((hand,reverse,stop,end,mode))
        departures = result["departures"]
        loss = end in ("slip","invalid","gap")
        departed = loss or end=="release"
        expected = {"release":"release","slip":"slip","invalid":"lost","gap":"lost"}
        require([r["outcome"] for r in departures]==([expected[end]] if departed else []),
                "terminal release and loss disagree")
        holds = result["last_observed_holds"]
        frame = {r["object_id"]:r for r in result["last_frame"]}
        require([r["object_id"] for r in holds]==([102] if departed else [101,102]) and
                frame[102]["owner"]==3-int(hand) and frame[101]["owner"]==(0 if departed else int(hand)) and
                frame[101]["pending_open_step"]==(5 if end=="waiting" else None) and
                frame[101]["drops"]==int(loss) and frame[102]["drops"]==0 and not result["placed"],
                "cleanup changed a hold, pending request or score")
        require(result["events"].get("O.opening_cancelled",0)==int(end=="cancel") and
                result["stop_reason"]==stop and result["feedback_stop"]["reason"]=="TrialEnd" and
                hints[-1]["event"]=="stop" and hints[-1]["step"]==6, "wrong stop boundary")
        final = [r for r in hints if r["step"]==6 and r["event"]=="observation"]
        require([(r["object_id"],r["reason"]) for r in final if r["object_id"]==101]==
                ([(101,"drop" if loss else "release")]*2 if departed else []) and
                [r["reason"] for r in final if r["object_id"]==102]==["slip","slip"],
                "terminal cues mixed across cups")
        requests = sum(r["step"]==6 and r["event"]=="request" for r in hints)
        require(requests==(0 if mode=="Visual" else 1+int(end=="slip")), "repeated terminal request")
        rows.append(dict(source="synthetic",condition=mode,side_101=hand,reverse=reverse,
                         stop=stop,scenario=end,held_at_end=len(holds),pending=frame[101]["pending_open_step"],
                         departure=departures[0]["outcome"] if departed else None,drops=frame[101]["drops"],
                         final_requests=requests,feedback_stop=hints[-1]["reason"]))

        def contradict(changed, expected_error, main=data):
            nonlocal rejected, attempted
            attempted += 1
            try:
                audit_streams(iter(main),iter(changed))
            except ValueError as exc:
                require(expected_error in str(exc), str(exc))
                rejected += 1

        for key, value in (("zone",0),("held",False),("gap_m",0),("slip_m",.002),("x",.01),
                           ("output","request"),("continued_from",0),("slip_observed_mask",1)):
            contradict([*hints[:-1],dict(hints[-1],**{key:value})], "stop must not carry")
        # Mutate request and receipt together with their observation. The
        # feedback stream alone looks valid, the object stream contradicts it.
        def change_loss(**fields):
            return [dict(r,**fields) if r["step"]==6 and r.get("reason")=="drop" else r for r in hints]
        if loss:
            contradict(change_loss(object_id=102),"drop without matching departure")
            contradict(change_loss(tool_id=301),"drop without matching departure")
            contradict([dict(r,zone=6 if r["zone"]==0 else 7) if r.get("reason")=="drop" else r
                        for r in hints], "drop without matching departure")
            # Preserve a consecutive global stream and all request references
            # while moving the first loss observation before its source.
            cause, = (r for r in data if r["object_id"]==101 and r["event"] in ("lost","slip"))
            cue = next(r for r in hints if r.get("reason")=="drop")
            def swap(row):
                changed = row.copy()
                if row is cause:
                    changed["seq"] = cue["seq"]
                if row is cue:
                    changed["seq"] = cause["seq"]
                if row.get("source_seq")==cue["seq"]:
                    changed["source_seq"] = cause["seq"]
                return changed
            contradict(sorted(map(swap,hints),key=lambda r:r["seq"]), "drop without matching departure",
                       sorted(map(swap,data),key=lambda r:r["seq"]))
            if end!="gap":
                contradict(change_loss(side="right" if hand=="1" else "left"),"drop without matching departure")
        if mode=="Visual" and end=="release":
            contradict([dict(r,reason="drop",output="visual") if r.get("reason")=="release" else r
                        for r in hints], "drop without matching departure")
        if mode=="Visual":
            contradict([dict(r,reason="drop",held=False,proxy=.5) if r.get("reason")=="slip" else r
                        for r in hints], "drop without matching departure")

    paired = set()
    for path in root.glob("snapshots/*/events.jsonl"):
        trial_id = read_pair(path.parent)[0][0]["trial_id"]
        snap = audit(path.parent,trials[trial_id])
        require(snap["feedback_stop"] is None and snap["last_step"]==6, "late stop in snapshot")
        paired.add(trial_id)
    require(len(trials)==len(groups)==len(rows)==168 and paired==set(trials), "incomplete terminal matrix")
    require(rejected==attempted==1744, f"exit feedback rejected {rejected}/{attempted}")
    print(f"PASS {len(rows)} paired trial exits and {rejected} inconsistent final feedback records rejected")
    return sorted(rows,key=lambda r:(r["condition"],r["side_101"],r["reverse"],r["stop"],r["scenario"]))


def check_feedback_stops(root):
    seen, trials, rejected = set(), {}, 0
    for path in root.glob("*/events.jsonl"):
        folder = path.parent
        report = audit(folder)
        reason = report["layout"].removeprefix("stop-")
        seen.add((report["condition"],reason))
        trials[report["trial_id"]] = report
        stop = report["feedback_stop"]
        require(stop and stop["reason"]==reason and stop["step"]==(2 if reason=="StaleFrame" else 3),
                "stop reason or clock lost")
        hints = folder/"feedback.jsonl"
        main_source, hint_source = path.read_text(), hints.read_text()
        main = list(map(json.loads,main_source.splitlines()))
        feedback = list(map(json.loads,hint_source.splitlines()))
        require(feedback[-1]["event"]=="stop" and feedback[-1]["seq"]==stop["seq"], "stop not terminal")
        missing = {r["side"] for r in feedback if r.get("reason")=="invalid"}
        require(missing=={"TrackingLeft":{"left"},"TrackingRight":{"right"},"TrackingBoth":{"left","right"}}.get(
            reason,set()), "incorrect affected side")
        try:
            for variant,expected in (("duplicate","feedback after stop"),("late","feedback after stop"),
                                     ("omit","missing feedback stop"),("owner","invalid feedback stop"),
                                     ("strength","stop must not carry feedback intensity or measurements")):
                events = [r.copy() for r in main]
                data = [r.copy() for r in feedback]
                if variant in ("duplicate","late","omit"):
                    delta = -1 if variant=="omit" else 1
                    if delta>0:
                        extra = data[-1] if variant=="duplicate" else data[0]
                        data.append(dict(extra,seq=stop["seq"]+1,step=4,t_us=80000))
                    else:
                        data.pop()
                    for row in events:
                        if row["seq"]>stop["seq"]:
                            row["seq"] += delta
                    events[-1]["feedback_count"] += delta
                elif variant=="owner":
                    data[-1]["side"] = "left"
                else:
                    data[-1]["amplitude"] = .1
                path.write_text("\n".join(map(json.dumps,events)))
                hints.write_text("\n".join(map(json.dumps,data)))
                try:
                    audit(folder)
                except ValueError as exc:
                    require(str(exc)==expected, f"wrong rejection for {variant}: {exc}")
                    rejected += 1
                else:
                    raise AssertionError(f"accepted invalid stop {variant}")
        finally:
            path.write_text(main_source)
            hints.write_text(hint_source)
    copies = [audit(p.parent) for p in root.glob("snapshots/*/events.jsonl")]
    require(len(trials)==len(seen)==21 and len(copies)==42 and rejected==105, "incomplete feedback stop matrix")
    for snap in copies:
        trial = trials[snap["trial_id"]]
        require(snap["feedback_stop"]==(None if snap["last_step"]==2 else trial["feedback_stop"]),
                "stop leaked into earlier snapshot or was lost")
    print(f"PASS {len(trials)} feedback stops, {len(copies)} snapshots, {rejected} invalid endings rejected")


def check_rejection_window(root):
    folder, = root.iterdir()
    full = audit(folder)
    expected = full["rejected"]
    require(len(expected)==512 and full["selection_counts"]=={"no_support":256,"dwell":256},
            "wrong stress fixture totals")
    for limit in (0,1,31,512,513):
        limited = audit(folder,rejection_limit=limit)
        size = min(limit,len(expected))
        require(limited.pop("rejected_total")==512 and limited.pop("rejected_omitted")==512-size,
                "truncation not reported")
        require(limited==dict(full,rejected=expected[512-size:]), "window changed audit results")
    for invalid in (-1,True,1.5,sys.maxsize+1):
        try:
            audit(folder,rejection_limit=invalid)
        except ValueError:
            continue
        raise AssertionError("accepted invalid refusal limit")
    # Limiting the displayed tail must never skip validation of earlier records.
    path = folder/"events.jsonl"
    original = path.read_text()
    try:
        for index, key, value in ((1,"ready",9),(2,"step",1000),(3,"reference_id",-1)):
            lines = original.splitlines()
            row = json.loads(lines[index])
            row[key] = value
            lines[index] = json.dumps(row)
            path.write_text("\n".join(lines))
            try:
                audit(folder,rejection_limit=0)
            except ValueError:
                continue
            raise AssertionError(f"hidden damaged record {key}")
    finally:
        path.write_text(original)
    print("PASS 5 refusal limits retained full audit results, 3 hidden corruptions rejected")


def check_dense(root):
    matrix, controls, rejected = set(), {}, 0
    for path in root.glob("*/events.jsonl"):
        result = audit(path.parent)
        grab, = result["acquisitions"]
        source = path.read_text()
        rows = list(map(json.loads,source.splitlines()))
        size = rows[0]["object_count"]
        key = result["seed"],size,grab["side"]
        order = int(result["layout"].split("-")[1])
        matrix.add(key+(order,))
        require(grab["reference_id"]==102 and grab["object_id"]==101 and grab["reference_match"] is False
                and result["last_totals"]["wrong"]==1, "reference changed the winner or hid an error")
        require(result["selection_counts"]==dict(no_support=2,tracking=1,dwell=1,ambiguous=1)
                and result["rejected"]==[(2,"no_support"),(5,"no_support"),(6,"tracking"),(7,"dwell"),(9,"ambiguous")],
                "incorrect refusal onsets")
        evidence = [{k:v for k,v in r.items() if k!="trial_id"} for r in rows[1:]]
        require(controls.setdefault(key,evidence)==evidence,"order changed a selection or its recorded evidence")
        tie = next(r for r in rows if r.get("reason")=="ambiguous")
        require(tie["leaders"]==[101,102] and tie["ready"]==tie["qualified"]==size,"incomplete tie evidence")
        if order or result["seed"]!=17:
            continue
        try:
            for tick, event, field, value in (
                (9,"rejected","leaders",[102,101]), (9,"rejected","leaders",[101,101]),
                (9,"rejected","leaders",[101]), (9,"rejected","ready",size+1),
                (9,"rejected","selection_v",True), (6,"rejected","qualified",0),
                (7,"rejected","ready",1), (5,"rejected","qualified",1),
                (11,"grab","reference_id",999), (11,"grab","reference_id",False),
                (11,"grab","reference_id",101), (11,"grab","wrong",0)):
                data = [r.copy() for r in rows]
                row = next(r for r in data if r["step"]==tick and r["event"]==event)
                row[field] = value
                path.write_text("\n".join(map(json.dumps,data)))
                try:
                    audit(path.parent)
                except ValueError:
                    rejected += 1
                else:
                    raise AssertionError(f"accepted bad selection {tick} {field}")
        finally:
            path.write_text(source)
    expected = {(seed,size,hand,order) for seed in (17,81) for size in (2,6,12)
                for hand in ("left","right") for order in range(3)}
    require(matrix==expected and rejected==72, "incomplete dense coverage")
    print(f"PASS {len(matrix)} selection histories reconciled, {rejected} invalid rankings rejected")


def check_pairs(root):
    """Individually valid records can still disagree about one trial."""
    pairs, rejected, examples = 0, 0, {}
    for name in ("retry","retry-probe","stops","archives/published"):
        base = root/name
        for path in base.glob("snapshots/*/events.jsonl"):
            copy = path.parent
            final = base/copy.name.split("-")[0]
            result = audit(copy,final)
            match = result["archive_match"]
            require(match["event_rows"]+match["feedback_rows"]==sum(result["events"].values())-1,
                    "private footer counted as a live observation")
            pairs += 1
            if name=="retry" and result["condition"]=="Fake" and match["last_step"]==30:
                examples.setdefault(final,{})[result["last_step"]] = copy
    require(pairs==292 and len(examples)==6, "incomplete paired fixture")

    def refuse(copy, final, expected):
        nonlocal rejected
        try:
            audit(copy,final)
        except ValueError as exc:
            require(expected in str(exc), f"unexpected rejection for {expected}: {exc}")
            rejected += 1
        else:
            raise AssertionError(f"expected rejection for {expected}")

    for final, frames in examples.items():
        refuse(final,final,"expected a snapshot")
        refuse(frames[5],frames[30],"expected a final archive")
        refuse(frames[5],next(other for other in examples if other!=final),"different trials")
        for tick, name, old, new, expected in (
            (5,"events",'"seed":17','"seed":81',"events.jsonl differs"),
            (5,"feedback",'"x":null','"x":0.25',"feedback.jsonl differs"),
            (5,"events",'"peak_m":0.0003','"peak_m":0.2',"snapshot peak_m exceeds"),
            (30,"events",'"peak_m":0.0003','"peak_m":0.2',"same-step solver frames differ"),
            (5,"events",'"seed":17','"seed":81,"seed":17',"duplicate JSON field"),
            (5,"events",'"owner":','"owner":9,"owner":',"duplicate JSON field"),
            (5,"feedback",'"held":','"held":false,"held":',"duplicate JSON field"),
            (5,"feedback",'"x":null','"x":1e999',"non-finite JSON number"),
            (5,"feedback",'"x":null','"x":NaN',"non-finite JSON number"),
        ):
            path = frames[tick]/(name+".jsonl")
            original = path.read_text()
            lines = original.splitlines()
            index = -1 if old.startswith(('"peak_m"','"owner"')) else 0
            require(old in lines[index],"missing corruption target")
            lines[index] = lines[index].replace(old,new,1)
            try:
                path.write_text("\n".join(lines))
                paired = "JSON" not in expected
                if paired:
                    audit(path.parent)
                refuse(path.parent,final if paired else None,expected)
            finally:
                path.write_text(original)
        for tick, forward, expected in ((5,8,"snapshot omitted"),(10,31,"snapshot newer")):
            path = frames[tick]/"events.jsonl"
            original = path.read_text()
            lines = original.splitlines()
            footer = json.loads(lines[-1])
            footer.update(step=forward,t_us=forward*20000)
            for item in footer["last_frame"]:
                item["step"] = forward
                if item["awaiting_rest"]:
                    item["stable_from_step"] = forward-item["stable_steps"]+1
            lines[-1] = json.dumps(footer)
            try:
                path.write_text("\n".join(lines))
                audit(path.parent)
                refuse(path.parent,final,expected)
            finally:
                path.write_text(original)
    require(rejected==84,"incomplete paired audit negative controls")
    print(f"PASS {pairs} snapshots matched their archives, {rejected} invalid records or pairs rejected")


def check_quiet_depth(root):
    """A private footer can hide a reversal between two valid archive prefixes."""
    accepted = cases = trials = 0
    expected = {1:(None,None), 3:(0,0), 6:(.0001,3), 8:(.0001,5), 9:(.0001,5),
                12:(.0004,5), 18:(.0004,9), 30:(.0004,20), 40:(.0004,20)}
    for trial in root.iterdir():
        final = trial/trial.name
        paths = {audit(p)["last_step"]:p for p in (trial/"snapshots").iterdir()}
        result = audit_timeline(final,[paths[t] for t in sorted(paths,reverse=True)])
        history = result["snapshot_history"]
        require([s["step"] for s in history]==list(expected) and
                all(s["through_seq"]==1 and s["copies"]==1 for s in history),
                "collapsed captures across quiet physical steps")
        for point in history:
            step, frame = point["step"], point["penetration"]
            require(len(frame)==int(result["layout"].split("-")[1]), "missing object depth")
            require(all((row["peak_m"],row["penetration_steps"])==
                        (expected[step] if i%2==0 else (None,None)) for i,row in enumerate(frame)),
                    "changed observed zero, missing depth or longest run")
        trials += 1
        for step,peak,duration in [(8,.00005,5),(8,.0001,2),(8,None,None),
                                   (6,None,None),(6,.0001,5),(18,.0004,6)]:
            path = paths[step]/"events.jsonl"
            original = path.read_bytes()
            lines = original.splitlines(keepends=True)
            footer = json.loads(lines[-1])
            footer["last_frame"][-2].update(peak_m=peak,penetration_steps=duration)
            try:
                path.write_bytes(b"".join(lines[:-1])+json.dumps(footer).encode()+b"\n")
                audit(paths[step],final)  # independently plausible against the archive
                cases += 1
                try:
                    audit_timeline(final,paths.values())
                except ValueError as exc:
                    require("snapshot penetration" in str(exc), "unrelated quiet timeline rejection")
                else:
                    accepted += 1
            finally:
                path.write_bytes(original)
    print(f"quiet depth trials={trials} contradictory={cases} accepted={accepted}")
    require(trials==6 and cases==36 and not accepted, "unchecked penetration between snapshots")


def check_depth_gaps(root):
    """A longest streak can survive a gap, but cannot continue through it."""
    trials = cases = accepted = 0
    for trial in root.iterdir():
        final = trial/trial.name
        paths = {audit(p)["last_step"]:p for p in (trial/"snapshots").iterdir()}
        result = audit_timeline(final, paths.values())
        mode, index, skipped = result["layout"].split("-")
        index, resume = int(index), 7+int(skipped)
        if mode=="repeat":
            resume += int(skipped)+2
        for point in result["snapshot_history"]:
            step, frame = point["step"], point["penetration"]
            require(frame[index]["penetration_steps"]==max(6,step-resume+1) and
                    frame[1-index]["penetration_steps"]==step, "depth break affected the wrong object")
        trials += 1
        # A zero or absent depth resets Transfer, but its cause cannot be
        # reconstructed from running maxima alone. Only use explicit gaps.
        if mode not in ("retained","lost","repeat"):
            continue
        step = resume+2
        path = paths[step]/"events.jsonl"
        original = path.read_bytes()
        lines = original.splitlines(keepends=True)
        footer = json.loads(lines[-1])
        footer["last_frame"][index]["penetration_steps"] = 7
        try:
            path.write_bytes(b"".join(lines[:-1])+json.dumps(footer).encode()+b"\n")
            audit(paths[step],final)
            for prior in ([6],[6,resume]):
                cases += 1
                try:
                    audit_timeline(final,[paths[t] for t in [step,*prior]])
                except ValueError as exc:
                    require("snapshot penetration run grew too fast" in str(exc), "unrelated gap rejection")
                else:
                    accepted += 1
        finally:
            path.write_bytes(original)
    print(f"depth gaps trials={trials} impossible={cases} accepted={accepted}")
    require(trials==40 and cases==48 and not accepted, "depth streak bridged an explicit gap")


def check_retries(root):
    """Compare both streams with an immediate export made at the original solver step."""
    def index(*folders):
        result = {}
        for folder in folders:
            for path in folder.rglob("events.jsonl"):
                report = audit(path.parent)
                key = report["trial_id"], report["status"], report["last_step"]
                require(key not in result, "retried the same copy twice")
                result[key] = path.parent
        return result

    reference = index(root/"frames",root/"frame-feedback")
    recovered = index(root/"retry")
    require(reference.keys()==recovered.keys() and len(reference)==336, "lost or mixed pending trial")
    for key, folder in reference.items():
        for name in ("events.jsonl","feedback.jsonl"):
            require((folder/name).read_bytes()==(recovered[key]/name).read_bytes(),
                    f"retry changed the captured {name} for {key}")
    print("PASS 240 retried snapshots and 96 final archives matched both original streams byte for byte")

    # Both intermediate frames can pass a single prefix comparison because
    # the exact dwell count is known only from the private snapshot footer.
    # Conflicting observations of the same solver step must not be coalesced.
    conflicts = jumps = 0
    for (trial,status,step), final in reference.items():
        if status!="ended" or step!=30:
            continue
        key = trial,"snapshot",10
        first, second = reference[key], recovered[key]
        path = second/"events.jsonl"
        original = path.read_bytes()
        lines = original.splitlines(keepends=True)
        footer = json.loads(lines[-1])
        footer["last_frame"][1].update(stable_steps=1, stable_from_step=10)
        try:
            path.write_bytes(b"".join(lines[:-1])+json.dumps(footer).encode()+b"\n")
            audit(second,final)
            try:
                audit_timeline(final,[second,first])
            except ValueError as exc:
                require("conflicting snapshot frames" in str(exc), "unexpected snapshot rejection")
                conflicts += 1
            else:
                raise AssertionError("collapsed inconsistent same-step solver observations")
            # The release at step 8 recorded a longest run of four steps.
            # At step 10 it can be at most six, even if the final value is 26.
            footer = json.loads(lines[-1])
            footer["last_frame"][1]["penetration_steps"] = 7
            path.write_bytes(b"".join(lines[:-1])+json.dumps(footer).encode()+b"\n")
            audit(second,final)
            try:
                audit_timeline(final,[second])
            except ValueError as exc:
                require("snapshot penetration run grew too fast" in str(exc), "unrelated depth rejection")
                jumps += 1
            else:
                raise AssertionError("accepted impossible growth after a release event")
        finally:
            path.write_bytes(original)
    require(conflicts==24, "missing same-step conflict controls")
    print("PASS 24 contradictory same-step settling snapshots rejected")
    require(jumps==24, "missing event-to-snapshot duration controls")
    print("PASS 24 impossible penetration runs after release rejected")


def object_tool_history(data):
    """Exclude stream bookkeeping only. ArchiveAudit checks both stream counts separately."""
    ignore={"condition","feedback_stop_v","feedback_count","seq","trial_id"}
    return [{k:v for k,v in row.items() if k not in ignore} for row in data]


def check_frame_feedback(root):
    """A simulated stop during lift must not change any subsequent O/T evidence."""
    def normalized(path):
        return object_tool_history(map(json.loads,path.read_text().splitlines()))

    controls, finals, copies, matrix = {}, {}, set(), set()
    for path in (root/"frames").rglob("events.jsonl"):
        report = audit(path.parent)
        key = report["layout"], report["last_step"], report["status"]
        data = normalized(path)
        require(data==controls.setdefault(key,data), "silent copies diverged")
    branch = root/"frame-feedback"
    for path in list(branch.glob("*/events.jsonl")) + list(branch.glob("snapshots/*/events.jsonl")):
        report = audit(path.parent)
        mode, layout, trial = report["condition"], report["layout"], report["trial_id"]
        step, status = report["last_step"], report["status"]
        require(normalized(path)==controls[layout,step,status], "feedback changed O/T evidence")
        stop = report["feedback_stop"]
        if status=="snapshot":
            require((trial,step) not in copies, "duplicated integration snapshot")
            copies.add((trial,step))
            end, final_stop = finals[trial]
            require(stop==(final_stop if step>=5 and end>5 else None), "stale snapshot feedback stop")
        else:
            require(trial not in finals, "repeated integration trial")
            matrix.add((layout,mode,step))
            finals[trial] = step,stop
            require(stop and stop["step"]==min(5,step) and stop["reason"]==("User" if step>5 else "TrialEnd"),
                    "wrong feedback cutoff during transfer")
        counts = report["events"]
        require(counts.get("H.observation",0)==(0 if not step else 1 if layout.startswith("boundary-0-") else 2),
                "unexpected observation after stopping")
        requests = int(step>0 and mode!="Visual")
        require(counts.get("H.request",0)==requests and
                counts.get("H.simulated",0)==(requests if mode=="Fake" else 0) and
                counts.get("H.unsupported",0)==(requests if mode=="Unsupported" else 0),
                "unexpected receipt during stop")
    expected = {(f"boundary-{tool}-{side}",mode,step) for tool in (0,301,302) for side in (1,2)
                for mode in ("Visual","Fake","Unsupported") for step in (0,5,10,30)}
    require(matrix==expected and len(finals)==72, "missing integrated stop trial")
    require(copies=={(trial,t) for trial,(end,_) in finals.items() for t in (0,5,10,30) if t<=end},
            "incomplete integration snapshots")
    print(f"PASS {len(finals)} feedback trials and {len(copies)} snapshots matched silent O/T controls")


def check_frames(root):
    """Only completed solver observations can describe ownership at termination."""
    trials, snapshots, rejected = {}, {}, 0
    # Read the final copies first to select the Manual runs by trial ID.
    paths = list(root.glob("*/events.jsonl")) + list(root.glob("snapshots/*/events.jsonl"))
    for path in paths:
        result = audit(path.parent)
        _, tool, side = result["layout"].split("-")
        tool, side = int(tool), int(side)
        actor = "left" if side==1 else "right"
        other = "right" if side==1 else "left"
        step = result["last_step"]
        trial = result["trial_id"]
        snapshot = result["status"]=="snapshot"
        if snapshot:
            require((trial,step) not in snapshots, "duplicate fixture snapshot")
            snapshots[trial,step] = result
        else:
            require(trial not in trials, "reused trial")
            trials[trial] = result
            require(result["stop_reason"]=={0:"Restart",5:"FocusLost",10:"Disabled",30:"Manual"}[step],
                    "stop reason mismatch")
        frame = result["last_frame"]
        require(result["last_handle_side"]==(("none" if step==0 else actor) if tool else None),
                "handle missing before cleanup")
        expected = []
        if step:
            expected.append(dict(object_id=tool or 101,owner=side if tool else 3-side,side=actor if tool else other))
        if step==5:
            expected.append(dict(object_id=310 if tool else 102,owner=3 if tool else side,side=actor))
        require(result["last_observed_holds"]==expected, "wrong holders before cleanup")
        require(result["active_clamp"]==(310 if snapshot and step==5 and tool else 0),
                "forced cleanup left a clamp active")
        if step==0:
            require(frame is None, "invented pre-start measurements")
        else:
            require(frame[0]["peak_m"] is None and frame[1]["peak_m"]==.0003 and
                    frame[1]["penetration_steps"]==step-4 and frame[1]["drops"]==0, "stale frame metrics")
            require(frame[1]["awaiting_rest"]==(step==10) and frame[1]["placement_current"]==(step==30)
                    and frame[1]["placed"]==(step==30), "incorrect release phase")
            count = 0 if step==5 else 2 if step==10 else 16 if tool else 20
            require(frame[1]["stable_steps"]==count and frame[1]["stable_from_step"]==(9 if count else None),
                    "incorrect dwell progress")
        if not snapshot:
            if step==30:
                original = path.read_text()
                try:
                    for key,value in (("placement_current",False), ("peak_m",.001)):
                        rows = list(map(json.loads,original.splitlines()))
                        summary = next(r for r in rows if r["event"]=="reset" and r["object_id"]==(310 if tool else 102))
                        summary[key] = value
                        path.write_text("\n".join(map(json.dumps,rows)))
                        try:
                            audit(path.parent)
                        except ValueError as exc:
                            require("frame disagrees with summary" in str(exc), "unexpected terminal rejection")
                            rejected += 1
                        else:
                            raise AssertionError("accepted a summary contradicting the last solver frame")
                finally:
                    path.write_text(original)
            continue
        # One snapshot of each phase per tool and hand, from the longest trials.
        if trials[trial]["stop_reason"]!="Manual":
            continue
        original = path.read_text()
        rows = list(map(json.loads,original.splitlines()))
        cases = {
            0:[("last_frame",[]), ("frame_v",2)],
            5:[("owner",0),("side",other),("object_id",tool or 101),("step",4),
               ("stable_steps",1),("peak_m",None)],
            10:[("release_step",6),("stable_from_step",8),("stable_steps",True),("awaiting_rest",False)],
            30:[("drops",1),("placed",False),("placement_current",False),("stable_from_step",10),("side",actor)],
        }
        try:
            for key,value in cases[step]:
                data = [r.copy() for r in rows]
                if key=="frame_v":
                    data[0][key] = value
                elif key=="last_frame":
                    data[-1][key] = value
                else:
                    entries = [r.copy() for r in rows[-1]["last_frame"]]
                    entries[1][key] = value
                    data[-1]["last_frame"] = entries
                path.write_text("\n".join(map(json.dumps,data)))
                try:
                    audit(path.parent)
                except ValueError:
                    rejected += 1
                else:
                    raise AssertionError(f"accepted frame mutation {step} {key}")
        finally:
            path.write_text(original)
    require(len(trials)==24 and len(snapshots)==60 and rejected==114, "frame matrix incomplete")
    for trial, final in trials.items():
        snap = snapshots[trial,final["last_step"]]
        require(all(final[k]==snap[k] for k in ("last_frame","last_handle_side","last_observed_holds")),
                "shutdown rewrote the last solver frame")
    print(f"PASS {len(trials)} trials and {len(snapshots)} snapshots, {rejected} invalid frames rejected")


def check_tool_reset(root):
    """Use one complete archive for each tool and holder, including old jaw_v records."""
    seen, rejected = set(), 0
    for path in root.glob("*/events.jsonl"):
        original = path.read_text()
        rows = list(map(json.loads,original.splitlines()))
        if rows[0]["condition"]!="Off" or rows[0]["layout"]!="clear":
            continue
        index = next(i for i,r in enumerate(rows) if r["module"]=="T" and r["event"]=="reset")
        reset = rows[index]
        seen.add((reset["tool_id"],reset["side"]))
        report = audit(path.parent)
        require(report["last_handle_side"]==reset["side"] and report["last_observed_holds"]==[],
                "pre-reset grip lost")
        cases = [(index,"side","none"), (index,"handle_owner",0), (index,"clamp_owner",311),
                 (index,"object_id",310), (index,"reason","wrong"), (index,"event","tip_contact"),
                 (index+1,"tool_id",999), (index,"handle_owner",True), (index,"clamp_owner",False)]
        try:
            for i,key,value in cases:
                damaged = [r.copy() for r in rows]
                damaged[i][key] = value
                path.write_text("\n".join(map(json.dumps,damaged)))
                try:
                    audit(path.parent)
                except ValueError:
                    rejected += 1
                else:
                    raise AssertionError(f"accepted terminal mutation {i} {key} {value}")
        finally:
            path.write_text(original)
    require(len(seen)==4 and rejected==36, "terminal matrix incomplete")
    print(f"PASS 4 tool/hand shutdown cases, {rejected} invalid cleanup records rejected")


def check_plates(root):
    """Reconcile two pickups on a continuous grip under all four offline cue modes."""
    controls, trials, rejected = {}, set(), 0
    cues = {
        "Off": {}, "Visual": {"H.observation":12},
        "Fake": {"H.observation":12, "H.request":4, "H.simulated":4},
        "Unsupported": {"H.observation":12, "H.request":4, "H.unsupported":4},
    }
    for path in root.glob("*/events.jsonl"):
        folder = path.parent
        report = audit(folder)
        original = path.read_text()
        main = list(map(json.loads, original.splitlines()))
        routes = report["plate_routes"]
        require(routes and len(routes) == 2 and report["jaw_contact_checks"]==6, "missing plate routes or contact checks")
        side, tool = routes[0]["side"], main[0]["jaw_tool"]
        mode, layout = report["condition"], report["layout"]
        actual = {k:v for k,v in report["events"].items() if k.startswith("H.")}
        require(actual == cues.get(mode), "unexpected two-pick feedback counts")
        key = side, tool, layout
        require(key+(mode,) not in trials, "duplicate two-pick trial")
        trials.add(key+(mode,))
        normalized = [{k:v for k,v in r.items() if k not in ("seq","trial_id","condition","feedback_count")}
                      for r in main]
        require(normalized == controls.setdefault(key, normalized), "feedback changed a plate transition")
        require(report["placed"] == ([310,311] if layout=="clear" else [310]), "lip credited as plate")
        for index, route in enumerate(routes):
            shift = index*28
            ok = index==0 or layout=="clear"
            require(route == dict(object_id=310+index, tool_id=tool, side=side, clamp_step=4+shift,
                    lift_step=5+shift, outside_step=5+shift if ok else None, inside_step=8+shift if ok else None,
                    release_step=10+shift, placed_step=26+shift if ok else None), "unexpected plate chronology")
        if mode!="Off" or layout!="clear":
            continue
        cases = [
            (0,"reset","plate_v",2), (0,"reset","plate_v","omit"),
            (310,"tool_lift","event","tip_contact"), (310,"tool_lift","left_tip",311),
            (310,"lift","event","push"), (310,"lift","tool_id",999),
            (310,"unclamp","right_tip",311), (310,"unclamp","slip_m",.0031),
            (310,"release","outside_step","omit"), (310,"release","outside_step",True),
            (310,"release","inside_step",5), (310,"release","inside_step",10),
            (310,"release","inside_step",None), (310,"release","transported",False),
            (311,"release","outside_step",5), (311,"release","inside_step",8),
            (310,"placed","step",24), (310,"placed","stable_steps",15),
            (311,"placed","stable_steps","omit"),
        ]
        cases.extend((310,event,key,value)
                     for event in ("clamp","tool_lift","unclamp")
                     for key,value in (("gap_mm",999),("gap_mm",0),("grip_fresh",False),
                                       ("left_dot",.74),("right_dot",-1),("right_dot",1.2),
                                       ("contact_span_m",0),("contact_span_m","omit"),
                                       ("max_tip_depth_m",.0021),("max_tip_depth_m",True)))
        try:
            for obj,event,key,value in cases:
                data = [r.copy() for r in main]
                row = next(r for r in data if r["object_id"]==obj and r["event"]==event)
                if value=="omit":
                    del row[key]
                else:
                    row[key] = value
                    if key=="step":
                        row["t_us"] = value*20000
                path.write_text("\n".join(map(json.dumps,data)))
                try:
                    audit(folder)
                except ValueError:
                    rejected += 1
                else:
                    raise AssertionError(f"accepted invalid plate evidence: {obj} {event} {key}")
            # Pre-versioned trials remain readable without reconstructing their path.
            old_keys = {"jaw_slip_v","slip_target","jaw_claim_v","tether_reserved","left_reserved","right_reserved","jaw_detach_v","pinching","joint_broken","reserved","jaw_contact_v","left_dot","right_dot","max_tip_depth_m","contact_span_m","grip_fresh"}
            prior = [{k:v for k,v in r.items() if k not in old_keys} for r in main]
            path.write_text("\n".join(map(json.dumps,prior)))
            old = audit(folder)
            require(old["jaw_contact_checks"] is None and old["plate_routes"]==routes, "legacy contact invented")
            legacy = [{k:v for k,v in r.items() if k not in ("plate_v","outside_step","inside_step","stable_steps")}
                      for r in prior]
            path.write_text("\n".join(map(json.dumps,legacy)))
            old = audit(folder)
            require(old["plate_routes"] is None and old["placements"] is None and old["placed"]==report["placed"], "legacy route changed")
        finally:
            path.write_text(original)
    expected = {(side,tool,layout,mode) for side in ("left","right") for tool in (301,302)
                for layout in ("clear","lip") for mode in ("Off","Visual","Fake","Unsupported")}
    require(trials==expected and rejected==196, "plate matrix incomplete")
    print(f"PASS {len(trials)} two-pick plate trials, {rejected} corrupt routes rejected")


def check_detachments(root):
    trials, rejected = set(), 0
    for path in root.glob("*/events.jsonl"):
        original = path.read_text()
        rows = list(map(json.loads,original.splitlines()))
        report = audit(path.parent)
        detach, = report["tool_detachments"]
        departure, = report["departures"]
        fault = report["layout"]
        trials.add((fault,detach["tool_id"],detach["side"],detach["pinching"]))
        reason = "different_targets" if fault=="neighbor" else fault
        require(detach["reason"]==reason and detach["outcome"]=="lost" and departure["previous_owner"]==3
                and not departure["release_signal"] and departure["side"]==detach["side"]
                and not report["placed"] and not report["active_clamp"], "incorrect jaw attribution")
        takeover = fault=="owned" and detach["tool_id"]==301
        require(len(report["acquisitions"])==(2 if takeover else 1) and report["handoffs"]==0,
                "competing binding counted as clean handoff")
        if takeover:
            new = report["acquisitions"][1]
            require(new["step"]==detach["step"] and new["side"]!=detach["side"] and
                    new["owner"]==departure["next_owner"], "wrong hand after tool loss")
        i = next(i for i,r in enumerate(rows) if r["module"]=="T" and r["event"]=="lost")
        for tip in ("left","right"):
            require((rows[i][tip+"_dot"] is not None)==(rows[i][tip+"_tip"]>0), "missing contact was filled")
        cases = [(0,"jaw_detach_v",2),(0,"jaw_detach_v",None),(i,"reason","open"),
                 (i,"pinching",None),(i,"joint_broken",0),(i,"reserved",None),
                 (i,"grip_fresh",not rows[i]["grip_fresh"]),(i,"handle_owner",0),
                 (i+1,"release_signal",True),(i+1,"physical_drop","Slip")]
        if fault in ("no_batch","no_pair","different_targets"):
            cases.append((i,"contact_span_m",0))
        if fault=="neighbor":
            require(rows[i]["left_tip"]==rows[i]["right_tip"]==311 and detach["object_id"]==310 and
                    rows[i]["slip_m"] is None and rows[i]["slip_target"] is None,
                    "neighbor displacement recorded as slip")
            for target in (310,311,None):
                shifted=[dict(r,slip_m=.071,slip_target=target) if r is rows[i] else r for r in rows]
                try:
                    audit_streams(iter(shifted),iter(()))
                except ValueError as exc:
                    require("jaw slip" in str(exc),str(exc))
                    rejected+=1
                else:
                    raise AssertionError("accepted slip across neighboring objects")
            legacy=[{k:v for k,v in r.items() if k not in ("jaw_slip_v","slip_target")} for r in rows]
            legacy[i]["slip_m"]=.071
            old,=audit_streams(iter(legacy),iter(()))["tool_detachments"]
            require(old["slip_m"] is None and old["slip_target"] is None,"credited legacy displacement")
        if fault=="slip":
            require(detach["slip_target"]==310 and abs(detach["slip_m"]-.004)<1e-8,"lost real slip")
            cases.extend([(i,"slip_target",311),(i,"slip_target",None),(0,"jaw_slip_v",True)])
        try:
            for index,key,value in cases:
                bad = [r.copy() for r in rows]
                if value is None:
                    del bad[index][key]
                else:
                    bad[index][key] = value
                path.write_text("\n".join(map(json.dumps,bad)))
                try:
                    audit(path.parent)
                except ValueError:
                    rejected += 1
                else:
                    raise AssertionError(f"accepted jaw fault {fault} mutation {key}={value}")
        finally:
            path.write_text(original)
    require(len(trials)==84 and rejected==912, "incomplete detachment matrix")
    print(f"PASS {len(trials)} jaw faults with competing inputs, {rejected} contradictions rejected")


def check_staggered(path):
    seen=set()
    counts={"owned":0,"retry_pinch":0,"":0}
    with path.open(encoding="utf-8",newline="") as f:
        for row in csv.DictReader(f):
            free,contact=int(row["free_at"]),int(row["contact_at"])
            first=1 if row["contact_gap"] in ("left","right") else contact
            retry=row["target"]=="310" and free>1
            reason=("owned" if first<free else "retry_pinch") if retry else ""
            require(row["source"]=="synthetic" and row["losses"]=="1" and row["reason"]==reason,
                    "incorrect stale closure verdict")
            require(row["rejected_at"]==(str(first) if retry else "") and row["retry_at"]==("9" if retry else "")
                    and int(row["acquired_at"])==(11 if retry else contact+2), "incorrect recovery step")
            counts[reason]+=1
            seen.add(tuple(row[k] for k in ("tool","original_hand","incoming_hand","reverse_order",
                                            "contact_gap","free_at","contact_at","target")))
    require(len(seen)==3200 and counts=={"owned":960,"retry_pinch":320,"":1920},"incomplete staggered cases")
    print("PASS 3200 staggered records, 960 current claims and 320 past claims distinguished")


def move_visual_cue(data, hints, cue, step, reason, **fields):
    # Only Visual trials. No request references need to be renumbered.
    altered = dict(cue, step=step, t_us=round(step*data[0]["fixed_dt_s"]*1e6),
                   reason=reason, held=True, proxy=cue["proxy"]+.18, output="visual", **fields)
    stream = sorted((altered if r is cue else r for r in data+hints), key=lambda r:(r["step"],r["seq"]))
    main, feedback = [], []
    for seq, r in enumerate(stream, 1):
        (feedback if r["module"]=="H" else main).append(dict(r, seq=seq))
    return main, feedback


def check_regrip_cues(data, hints):
    rejected=0
    require(data[0].get("jaw_slip_v")==2,"missing regrip evidence version")
    partial = {k:v for k,v in data[0].items() if k not in ("feedback_v","feedback_stop_v")}
    try:
        audit_streams(iter([partial,*data[1:]]),iter(hints))
    except ValueError as exc:
        require("missing jaw feedback version" in str(exc),str(exc))
        rejected+=1
    else:
        raise AssertionError("accepted missing feedback metadata")
    for cue in (r for r in hints if r["reason"]=="release"):
        # The clamp at step 16 establishes a new reference, even though
        # both the hand and the object ID match the earlier acquisition.
        main, feedback=move_visual_cue(data,hints,cue,17,"slip",slip_m=.002)
        require(audit_streams(iter(main),iter(feedback))["jaw_slip_v"]==2,"lost jaw version")
        for step,reason,fields in [(15,"slip",dict(slip_m=.002)),(16,"slip",dict(slip_m=.002)),
                                   (17,"stable",dict(slip_m=0)),(17,"slip",dict(slip_m=.0031)),
                                   (17,"slip",dict(slip_m=.002,object_id=cue["tool_id"]))]:
            main, feedback=move_visual_cue(data,hints,cue,step,reason,**fields)
            if step==16:
                # Archived v1 records may contain this old approach cue.
                legacy=audit_streams(iter([dict(main[0],jaw_slip_v=1),*main[1:]]),iter(feedback))
                require(legacy["jaw_slip_v"]==1,"upgraded archived slip evidence")
            try:
                audit_streams(iter(main),iter(feedback))
            except ValueError as exc:
                require("current hold" in str(exc) or "early jaw stability" in str(exc),str(exc))
                rejected+=1
            else:
                raise AssertionError("accepted impossible cue after regrip")
    return rejected


def check_alternating_tips(root):
    from study import analyse
    trials=sorted(root.glob("*/*/events.jsonl"))
    evidence=[]
    comparisons={}
    snapshots=rejected=regrip_errors=0
    for path in trials:
        tool,hand,kept,reverse,free,mode=path.parents[1].name.split("-")
        tool,hand,kept=int(tool),int(hand),int(kept)
        side="left" if hand==1 else "right"
        trial=analyse([path.parent])[0]
        m=trial["metrics"]
        require(m["condition"]==mode and m["tool"]==tool and m["drops"]==1 and m["placed"]==0
                and trial["causes"]=={"no_pair":1}, "alternating tip score or loss")
        target=[(e["t"],e["event"]) for e in trial["timeline"] if e["id"]==310]
        require(target==[(4,"clamp"),(4,"grab"),(6,"lost"),(16,"clamp"),(16,"grab"),
                         (18,"unclamp"),(18,"release")], "unexpected alternating tip recovery")
        data=list(map(json.loads,path.read_text().splitlines()))
        hints=list(map(json.loads,path.with_name("feedback.jsonl").read_text().splitlines()))
        # An indicator cannot change the grip, ownership, motion or scoring.
        key=tool,hand,kept,free
        group=comparisons.setdefault(key,{})
        require(data[-1]["feedback_count"]==len(hints),"incorrect alternating feedback count")
        group[reverse,mode]=object_tool_history(data)
        seen=set()
        for snap in path.parents[1].glob("snapshots/*/events.jsonl"):
            report=audit(snap.parent,archive=path.parent)
            step=report["last_step"]
            seen.add(step)
            require({r["object_id"]:r["owner"] for r in report["last_frame"]}==
                    {tool:hand,310:3 if step==16 else 0}, "premature one-tip hold")
            snapshots+=1
        require(seen=={6,12,16},"missing one-tip snapshot")
        loss,=[r for r in data if r["event"]=="lost" and r["module"]=="T"]
        require((loss["left_tip"],loss["right_tip"])==((310,0) if kept==6 else (0,310))
                and loss["side"]==side and loss["step"]==6,"missing one-tip loss")
        if mode=="Visual":
            regrip_errors+=check_regrip_cues(data,hints)
        at=[h for h in hints if h["step"]==loss["step"]]
        cues=[h for h in at if h["event"]=="observation"]
        outputs=[r for r in at if r["event"]!="observation"]
        zones={cue["zone"]:cue["output"] for cue in cues}
        regrip=max(t for t,event in target if event=="clamp")
        release,=[t for t,event in target if event=="release"]
        # Occupancy timing is the synthetic input. Outcome columns come from
        # the audited streams. An absent request or receipt stays empty.
        evidence.append(dict(source=m["source"],clock=m["clock"],tool_id=tool,side=side,mode=mode,
            fixture_first_zone=7 if reverse=="True" else 6,fixture_free_step=int(free),fixture_return_step=12,
            loss_step=loss["step"],loss_reason=loss["reason"],visible_zone=kept,
            zone6_output=zones.get(6),zone7_output=zones.get(7),
            request_zone=outputs[0]["zone"] if outputs else None,
            receipt=outputs[-1]["event"] if outputs else None,
            regrip_step=regrip,release_step=release,drops=m["drops"],placed=m["placed"]))
        if mode=="Off":
            require(not hints,"output while off")
            continue
        require([r["zone"] for r in cues]==([7,6] if reverse=="True" else [6,7]) and
                all(r["reason"]=="drop" and r["side"]==side and r["object_id"]==310 and
                    r["valid"]==(r["zone"]==kept) for r in cues), "drop assigned to the wrong tip")
        expected=[] if mode=="Visual" else ["request","simulated" if mode=="Fake" else "unsupported"]
        require([r["event"] for r in outputs]==expected and all(r["zone"]==kept for r in outputs)
                and not any(6<r["step"]<13 and r["event"]=="request" for r in hints),
                "missing tip or stale contact generated a command")
        active,=[r for r in cues if r["valid"]]
        missing,=[r for r in cues if not r["valid"]]
        dot="left_dot" if kept==6 else "right_dot"
        for row,change in [(loss,{dot:.1}),(active,dict(slip_m=.001)),(missing,dict(x=.01)),
                           (missing,dict(held=True)),(missing,dict(gap_m=-.003)),(None,None)]:
            # Flip both zones together, including their requests and receipts.
            main=(dict(r,**change) if r is row else r for r in data)
            feedback=(dict(r,zone=13-r["zone"]) if row is None and r["step"]==6 else
                      dict(r,**change) if r is row else r for r in hints)
            try:
                audit_streams(main,feedback)
            except ValueError as exc:
                require("jaw tip" in str(exc),str(exc))
                rejected+=1
            else:
                raise AssertionError("accepted contradictory jaw tip evidence")
    require(len(trials)==192 and len(comparisons)==24 and snapshots==576 and rejected==864,
            "incomplete alternating tip regression")
    for group in comparisons.values():
        require(len(group)==8 and all(rows==group["False","Off"] for rows in group.values()),
                "feedback or tip order changed object/tool history")
    require(regrip_errors==528,"incomplete jaw regrip audit")
    print("PASS 480 impossible regrip cues and 48 incomplete headers rejected, 96 onset and 96 legacy controls accepted")
    print("PASS 192 alternating tip trials, 576 paired snapshots, 864 contradictory jaw records rejected")
    return evidence


def check_jaw_gaps(root):
    from study import analyse
    trials = list(root.glob("*/*/events.jsonl"))
    combinations = set()
    snapshots = rejected = 0
    for path in trials:
        trial = analyse([path.parent])[0]
        m = trial["metrics"]
        a,b,release = trial["tool_detachments"]
        missing = a["step"]-7
        swapped = a["side"]!=b["side"]
        combinations.add((m["tool"],a["side"],swapped,missing,a["reserved"],m["condition"]))
        require(missing in (1,3) and b["step"]==15+2*missing and a["reserved"]==b["reserved"] and
                all(d["outcome"]=="lost" and d["reason"]=="tracking" and not d["pinching"]
                    for d in (a,b)), "missing repeated gap or inherited pinch")
        require(m["drops"]==m["gap_departures"]==2 and m["handle_gap_departures"]==2*swapped and
                m["departure_missing_steps"]==2*missing and trial["causes"]=={"sample_gap":2}
                and not m["training_eligible"] and not m["placed"], "handle counted as a target or gap ignored")
        target = [e for e in trial["timeline"] if e["id"]==310]
        require([e["t"] for e in target if e["event"]=="clamp"]==[4,12+missing,20+2*missing] and
                [(e["t"],e["side"],e["reason"],e["tool_reason"],e["missing_steps"])
                 for e in target if e["event"] in ("lost","slip")]==
                [(d["step"],d["side"],"sample_gap","tracking",missing) for d in (a,b)],
                "duplicate target loss or early re-grip")
        require(release["side"]==a["side"] and release["outcome"]=="unclamp" and
                release["reason"]=="open" and
                [e["t"] for e in target if e["event"]=="release"]==[23+2*missing],
                "cancelled opening mistaken for a release")
        seen = set()
        for snap in path.parents[1].glob("snapshots/*/events.jsonl"):
            report = audit(snap.parent,archive=path.parent)
            seen.add(report["last_step"])
            item, = [r for r in report["last_frame"] if r["object_id"]==310]
            require(item["owner"]==0 and item["departure_missing_steps"]==
                    (1 if report["last_step"]==a["step"] else 2)*missing, "stale gap snapshot")
            snapshots += 1
        require(seen=={a["step"],b["step"]},"missing gap snapshots")
        data = list(map(json.loads,path.read_text().splitlines()))
        hints = list(map(json.loads,(path.parent/"feedback.jsonl").read_text().splitlines()))
        for d in (a,b):
            at = [r for r in hints if r["step"]==d["step"]]
            require(len(at)==2 and {r["zone"] for r in at}=={6,7} and
                    all(r["event"]=="observation" and r["reason"]=="drop" and
                        r["side"]==d["side"] and r["object_id"]==310 and r["output"]=="no_data"
                        for r in at), "incorrect jaw gap cue")
            for key,value in (("held",True),("slip_m",.001),("gap_m",-.003),("x",.1),("y",.1),("z",.1)):
                bad = (dict(r,**{key:value}) if r is at[0] else r for r in hints)
                try:
                    audit_streams(iter(data),bad)
                except ValueError as exc:
                    require("jaw gap" in str(exc),str(exc))
                    rejected += 1
                else:
                    raise AssertionError("accepted stale jaw contact during missing step")
    require(len(trials)==len(combinations)==64 and snapshots==128 and rejected==768, "incomplete jaw gaps")
    print("PASS 64 repeated jaw gaps, 128 paired snapshots, 768 stale contact records rejected")


def check_jaw_exchanges(root):
    from study import analyse
    trials = list(root.glob("*/*/events.jsonl"))
    require(len(trials)==96, "missing jaw exchange cases")
    rejected = snapshots = 0
    for path in trials:
        tool, first, swap, _, claim = path.parents[1].name.split("-")
        tool,first = int(tool),int(first)
        incoming = 3-first if swap=="True" else first
        side = "left" if first==1 else "right"
        tether = claim in ("target","blind","dual")
        reserved = ([310] if tether else []) + ([311] if claim in ("split","dual") else [])
        trial = analyse([path.parent])[0]
        edge, = trial["tool_detachments"]
        require(edge["step"]==7 and edge["outcome"]=="lost" and edge["reason"]=="grip_changed"
                and edge["side"]==side and edge["handle_owner"]==incoming and not edge["pinching"]
                and edge["reserved_ids"]==reserved and edge["tether_reserved"]==tether, "wrong jaw claimant")
        require(trial["metrics"]["drops"]==1 and not trial["metrics"]["placed"] and
                not trial["metrics"]["training_eligible"] and trial["causes"]=={"grip_changed":1},
                "mistaken jaw credit or double loss")
        require(sum(e["event"] in ("lost","slip") for e in trial["timeline"])==1 and
                [e["t"] for e in trial["timeline"] if e["event"]=="clamp"]==[4,12],
                "duplicate jaw loss or premature recovery")
        seen = set()
        for snap in path.parents[1].glob("snapshots/*/events.jsonl"):
            report = audit(snap.parent,archive=path.parent)
            t = report["last_step"]
            seen.add(t)
            owners = {r["object_id"]:r["owner"] for r in report["last_frame"]}
            takeover = tool==301 and t!=12
            require(owners=={tool:incoming,310:3 if t==12 else 3-incoming if takeover and tether else 0,
                             311:3-incoming if takeover and claim in ("neighbor","split") else 0},
                    "competing reservation promoted to a grip")
            snapshots += 1
        require(seen=={7,8,12},"incomplete jaw snapshot sequence")
        data = list(map(json.loads,path.read_text().splitlines()))
        hints = list(map(json.loads,(path.parent/"feedback.jsonl").read_text().splitlines()))
        at_change = [r for r in hints if r["step"]==7]
        require({r["zone"] for r in at_change}=={6,7} and len(at_change)==2 and
                all(r["event"]=="observation" and r["side"]==side and r["reason"]=="drop" and
                    r["output"]=="no_data" and r["proxy"] is None for r in at_change),
                "inherited contact or pulse on handle exchange")
        events = {r["event"]:r for r in data if r["step"]==7 and r["module"]=="T"}
        loss = events["lost"]
        # Change all matching tip claims as well, so only the outgoing
        # object's independent binding evidence exposes the contradiction.
        conflict = dict(tether_reserved=not tether,reserved=not tether or 311 in reserved)
        for tip in ("left","right"):
            if loss[tip+"_tip"]==310:
                conflict[tip+"_reserved"] = not tether
        changes = [(loss,dict(reserved=not loss["reserved"])),(loss,dict(left_reserved=None)),
                   (loss,dict(tether_reserved=not tether)),(loss,dict(pinching=True)),(loss,conflict),
                   (events["tool_release"],dict(handle_owner=0)),
                   (events["tool_release"],dict(handle_owner=3-incoming)),
                   (events["tool_release"],dict(clamp_owner=0)),(events["tool_grab"],dict(clamp_owner=0)),
                   (data[0],dict(jaw_claim_v=True))]
        for row,change in changes:
            bad = [dict(r,**change) if r is row else r for r in data]
            try:
                audit_streams(iter(bad),iter(hints))
            except ValueError as exc:
                require(any(word in str(exc) for word in ("claim","recipient","handle transition","stale pinch")),str(exc))
                rejected += 1
            else:
                raise AssertionError("accepted contradictory jaw evidence")
        for row in data:
            for key in ("jaw_claim_v","left_reserved","right_reserved","tether_reserved"):
                row.pop(key,None)
        legacy = audit_streams(iter(data),iter(hints))
        require(legacy["tool_detachments"][0]["reserved_ids"] is None, "invented legacy claimant")
    require(rejected==960 and snapshots==288,"incomplete jaw exchange regression")
    print("PASS 96 jaw exchanges, 288 paired snapshots, 960 invalid reservation and handle records rejected")


def check_jaw_loss(root):
    trials, accepted, rejected = set(), [], 0
    for path in root.glob("*/events.jsonl"):
        folder = path.parent
        report = audit(folder)
        scenario = report["layout"].removeprefix("jaw-")
        main = list(map(json.loads,path.read_text().splitlines()))
        hint_path = folder/"feedback.jsonl"
        hints = list(map(json.loads,hint_path.read_text().splitlines()))
        clamp = next(r for r in main if r["event"]=="clamp")
        tool, side = clamp["tool_id"], clamp["side"]
        opposite = "right" if side=="left" else "left"
        trials.add((scenario,tool,side))
        require(not report["placed"] and not report["active_clamp"], "unclosed jaw target")
        cues = [r for r in hints if r["step"]==7 and r["event"]=="observation"]
        require(len(cues)==2 and {r["zone"] for r in cues}=={6,7}, "missing jaw zones")
        require(all(r["side"]==side and r["reason"]==("release" if scenario=="open" else "drop")
                    for r in cues), "jaw loss attributed to wrong hand")
        require(clamp["tip_batch"] is True,"missing clamp evidence")
        original = path.read_text()
        try:
            damaged = [dict(r,tip_batch=False) if r["event"]=="clamp" else r for r in main]
            path.write_text("\n".join(map(json.dumps,damaged)))
            try:
                audit(folder)
            except ValueError as exc:
                require("stale jaw contacts" in str(exc),"unexpected stale jaw rejection")
                rejected += 1
            else:
                accepted.append((scenario,"clamp","tip_batch"))
        finally:
            path.write_text(original)
        detach, = report["tool_detachments"]
        require(detach["outcome"]==("unclamp" if scenario=="open" else "lost"), "wrong detach outcome")
        if scenario=="open":
            cases = [(path,main,"unclamp",key,value) for key,value in (
                ("reason","joint_lost"),("pinching",True),("joint_broken",True),("reserved",True))]
        else:
            cases = [(path,main,"lost","side",opposite), (path,main,"lost","reason","open"),
                     (path,main,"slip","event","release")]
        if scenario not in ("open","broken"):
            require(all(r["output"]=="no_data" and r["proxy"] is None for r in cues),
                    "contact claimed after grip interruption")
            if scenario=="hand_open":
                require(report["rejected"]==[(7,"handle_opening")],"opening must cancel plate credit")
                cases.append((path,main,"lost","handle_opening",False))
            else:
                cases.append((path,main,"tool_release","side",opposite))
            cases += [(hint_path,hints,"observation","side",opposite),
                      (hint_path,hints,"observation","tool_id",999)]
        for file, stream, event, key, bad in cases:
            original = file.read_text()
            rows = [dict(r) for r in stream]
            next(r for r in rows if r["step"]==7 and r["event"]==event)[key] = bad
            file.write_text("\n".join(map(json.dumps,rows)))
            try:
                audit(folder)
            except ValueError:
                rejected += 1
            else:
                accepted.append((scenario,event,key))
            finally:
                file.write_text(original)
    require(not accepted, f"accepted {len(accepted)} corrupt jaw records, e.g. {accepted[:4]}")
    require(len(trials)==24 and rejected==148, "jaw matrix incomplete")
    print(f"PASS {len(trials)} jaw transitions and {rejected} rejected cross-stream mismatches")


def check_streaming(folder, fake, scored):
    """Each invalid version has its own file pair. Never edit the original controls."""
    folder.mkdir()
    def verify(events, feedback, reason):
        for name, stream in (("events",events),("feedback",feedback)):
            (folder/(name+".jsonl")).write_text("\n".join(map(json.dumps,stream)),encoding="utf-8")
        try:
            audit(folder)
        except ValueError as ex:
            require(reason in str(ex), f"wrong rejection: {reason} vs {ex}")
            return
        raise AssertionError(f"accepted stream error {reason}")

    main, hints = read_pair(fake)
    first, request, reply = hints[:3]
    require([r["seq"] for r in (first,request,reply)]==[2,3,4],"unexpected cue ordering")
    # These two prefixes have no serial gaps. An incomplete last step still fails.
    verify(main[:1], [first], "missing cue request")
    verify(main[:1], [first,request], "unmatched requests")
    late = dict(reply,step=reply["step"]+1,t_us=reply["t_us"]+20000)
    verify(main[:1], [first,request,late], "unmatched requests")
    verify(main[:1], [first,request,reply,reply], "duplicate / reordered")
    verify(main[:1], [first,reply], "gap or reversal")
    verify([dict(main[0],seq=2)], [dict(first,seq=1)], "missing initial event")
    events, feedback = read_pair(scored)
    footer = events[-1]
    extra = dict(feedback[0],seq=footer["seq"]+1,step=footer["step"],t_us=footer["t_us"])
    verify(events,feedback+[extra],"records after archive footer")
    print("PASS 7 invalid stream boundaries rejected for the expected reasons")


def main():
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--tip-report",type=Path,help="write audited synthetic jaw trials to a new CSV after all checks pass")
    cli.add_argument("--support-report",type=Path,help="write audited synthetic slip support trials to a new CSV")
    cli.add_argument("--exit-report",type=Path,help="write audited synthetic final-step trials to a new CSV")
    cli.add_argument("--loss-report",type=Path,help="write audited synthetic two-hand loss trials to a new CSV")
    cli.add_argument("--recatch-report",type=Path,help="write audited repeated catches to a new CSV")
    cli.add_argument("--brief-report",type=Path,help="write audited one-step catch trials to a new CSV")
    cli.add_argument("--alternating-report",type=Path,help="write audited alternating holds at cooldown to a new CSV")
    cli.add_argument("--jaw-catch-report",type=Path,help="write audited jaw release and recovery trials to a new CSV")
    cli.add_argument("--jaw-return-report",type=Path,help="write audited staggered tip recovery trials to a new CSV")
    args=cli.parse_args()
    outputs=[path.resolve() for path in (args.tip_report,args.support_report,args.exit_report,args.loss_report,args.recatch_report,
                                        args.brief_report,args.alternating_report,args.jaw_catch_report,args.jaw_return_report) if path]
    if len(outputs)!=len(set(outputs)) or any(path.exists() for path in outputs):
        cli.error("report paths must be distinct and unused")
    subprocess.run([sys.executable, str(HERE/"baseline.py")], cwd=ROOT, check=True)
    subprocess.run([sys.executable, str(HERE/"test_study.py")], cwd=ROOT, check=True)
    subprocess.run([sys.executable, str(HERE/"test_evidence.py")], cwd=ROOT, check=True)
    revision = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    with tempfile.TemporaryDirectory() as temp:
        subprocess.run(["dotnet","run","--project",str(HERE/"Check.csproj"),"--",temp,revision],
                       cwd=ROOT, check=True)
        check_study(Path(temp)/"study")
        check_study_exchanges(Path(temp)/"cross")
        check_concurrent(Path(temp)/"concurrent")
        check_opening_gaps(Path(temp)/"gaps")
        check_repeated_exchanges(Path(temp)/"swaps")
        check_buffers(Path(temp))
        check_dense(Path(temp)/"dense")
        check_rejection_window(Path(temp)/"refusals")
        check_departures(Path(temp)/"departures")
        check_release_delays(Path(temp)/"delays")
        check_drift(Path(temp)/"drift")
        check_detachments(Path(temp)/"detachments")
        check_jaw_loss(Path(temp)/"jaw")
        check_jaw_exchanges(Path(temp)/"jaw-exchanges")
        check_jaw_gaps(Path(temp)/"jaw-gaps")
        tip_rows=check_alternating_tips(Path(temp)/"alternating")
        check_staggered(Path(temp)/"staggered.csv")
        check_plates(Path(temp)/"plates")
        check_tool_reset(Path(temp)/"plates")
        check_settling(Path(temp)/"settling")
        check_frames(Path(temp)/"frames")
        check_quiet_depth(Path(temp)/"quiet-depth")
        check_depth_gaps(Path(temp)/"depth-gaps")
        check_frame_feedback(Path(temp))
        check_retries(Path(temp))
        check_pairs(Path(temp))
        check_feedback_stops(Path(temp)/"stops")
        exit_rows=check_exit_feedback(Path(temp)/"exit-feedback")
        loss_rows=check_double_loss(Path(temp)/"double-loss")
        recatch_rows=check_recatch(Path(temp)/"recatch")
        brief_rows=check_brief_hold(Path(temp)/"brief")
        alternating_rows=check_alternating(Path(temp)/"alternating")
        catch_rows=check_jaw_catch(Path(temp)/"jaw-catch")
        return_rows=check_jaw_return(Path(temp)/"jaw-return")
        check_jaw_restarts(Path(temp)/"jaw-restart")
        check_jaw_cutoffs(Path(temp)/"jaw-cutoff")
        check_jaw_retries(Path(temp)/"jaw-sequence")
        check_handoffs(Path(temp)/"exchange")
        check_hand_gap_feedback(Path(temp)/"hand-loss")
        check_cooldown(Path(temp)/"cooldown")
        check_regions(Path(temp)/"regions")
        check_region_tools(Path(temp)/"tool-change")
        check_slip_continuity(Path(temp)/"slip-continuity")
        support_rows=check_slip_support(Path(temp)/"support")
        check_cues(Path(temp)/"decisions")
        check_archives(Path(temp)/"archives"/"published")
        reports = {r["condition"]:r for r in (audit(path.parent) for path in Path(temp).glob("*/events.jsonl"))}
        require(set(reports)=={"Off","Fake","Visual","Unsupported"}, "missing comparison")
        scored = [audit(p.parent) for p in Path(temp).glob("scored/*/events.jsonl")]
        require(len(scored)==4 and {r["condition"] for r in scored}==set(reports), "missing archived condition")
        for final in scored:
            earlier = reports[final["condition"]]
            stats = {r["object_id"]:r for r in final["object_summaries"]}
            require(stats[310]["peak_m"]==.001 and stats[310]["penetration_steps"]==3
                    and stats[310]["drops"]==0 and stats[310]["placed"], "incorrect object summary")
            require(stats[311]["peak_m"] is None and stats[311]["penetration_steps"] is None
                    and earlier["object_summaries"] is None, "invented missing measurements")
            require(final["acquisitions"]==[dict(step=3,object_id=310,side="right",owner=3,tool_id=301)]
                    and final["last_totals"]==dict(wrong=0,extra=0,switches=0), "missing tool acquisition")
            require(final["status"]=="ended" and earlier["status"]=="unspecified"
                    and final["placed"]==earlier["placed"] and final["rejected"]==earlier["rejected"],
                    "finalizing changed task results")
        print("PASS 4 scored archives matched their unsealed controls")
        for condition, report in reports.items():
            require(report["placed"]==[310] and report["build"]==revision, "unexpected result")
            print(condition, report["events"])
        check_contact_evidence(Path(temp)/reports["Visual"]["trial_id"])
        fake = Path(temp)/reports["Fake"]["trial_id"]
        scored_fake = next(r for r in scored if r["condition"]=="Fake")
        check_streaming(Path(temp)/"boundaries", fake, Path(temp)/"scored"/scored_fake["trial_id"])
        cases = [
            ("placed","seq",1), ("placed","t_us",0), ("placed","trial_id","mix"),
            ("simulated","source_seq",-1), ("simulated","measurement",2),
            ("simulated","event","driver_ack"), ("simulated","amplitude",2),
            ("simulated","amplitude",.15), ("simulated","valid",False),
            ("request","valid",False), ("request","amplitude",True),
            ("clamp","side","left"), ("clamp","valid",False),
            ("unclamp","tool_id",302), ("unclamp","handle_owner",1),
            ("unclamp","event","lost"), ("unclamp","clamp_owner",310),
            ("placed","valid",False), ("placed","tool_id",302),
            ("release","transported",False), ("placed","peak_m",.0001),
            ("placed","penetration_steps",2), ("grab","wrong",1),
        ]
        accepted = []
        for event, key, new in cases:
            path = fake/("feedback.jsonl" if event in {"request","simulated"} else "events.jsonl")
            original = path.read_text()
            data = list(map(json.loads,original.splitlines()))
            next(row for row in data if row["event"] == event)[key] = new
            path.write_text("\n".join(map(json.dumps,data)))
            try:
                audit(fake)
            except ValueError:
                pass
            else:
                accepted.append((event,key,new))
            finally:
                path.write_text(original)
        require(not accepted, f"accepted corrupt evidence {accepted}")
        check_failed_trial(Path(temp)/reports["Off"]["trial_id"])
        print(f"PASS 4 condition comparisons, 1 loss variant retained, {len(cases)+2} corrupted streams rejected")
    kitchen()
    for path, rows in ((args.tip_report,tip_rows),(args.support_report,support_rows),(args.exit_report,exit_rows),
                       (args.loss_report,loss_rows),(args.recatch_report,recatch_rows),(args.brief_report,brief_rows),
                       (args.alternating_report,alternating_rows),(args.jaw_catch_report,catch_rows),
                       (args.jaw_return_report,return_rows)):
        if path:
            with path.open("x",encoding="utf-8-sig",newline="") as f:
                writer=csv.DictWriter(f,fieldnames=list(rows[0]))
                writer.writeheader()
                writer.writerows(rows)
    print("PASS offline checks (no Unity, hardware or physical outcomes)")


if __name__ == "__main__":
    main()
